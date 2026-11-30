using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    /// <summary>
    /// one integrated small-farm loop. Uses ONLY the twelve existing tiles
    /// in FarmPlot_Visual; never writes to the user's landscape tilemaps.
    /// Input System (New), in-memory persistence between scenes and five JSON saves.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmFarmGameplay : MonoBehaviour
    {
        [Serializable]
        public sealed class ItemStack
        {
            public string id;
            public int count;
            public ItemStack(string newId, int amount) { id = newId; count = amount; }
        }

        [Serializable]
        public sealed class FarmCell
        {
            public bool tilled;
            public int crop;              // 0=empty; 1=carrot; 2=cabbage
            public int growth;
            public bool watered;
        }

        [Serializable]
        public sealed class GameSave
        {
            public int version = 1;
            public int gold;
            public int selectedSeed;
            public int clockDay;
            public int clockHour;
            public int clockMinute;
            public float energy;
            public string scene;
            public float playerX;
            public float playerY;
            public FarmCell[] cells;
            public List<ItemStack> inventory;
            // Optional, backwards-compatible expansion data. Version stays 1.
            public string gd5ExpansionJson;
        }

        public static MiniFarmFarmGameplay Instance { get; private set; }

        [SerializeField] private Tilemap farmPlot;
        [SerializeField] private Transform shopInteractionPoint;
        [SerializeField] private MiniFarmPlayerController player;
        [SerializeField] private Sprite[] carrotStages = new Sprite[3];
        [SerializeField] private Sprite[] cabbageStages = new Sprite[3];
        [SerializeField] private Sprite tilledMarker;
        [SerializeField] private float interactionDistance = 2.0f;

        private const int Width = 3;
        private const int Height = 4;
        private const int InitialX = 3;
        private const int InitialY = -8;
        private const int MaxStack = 99;
        private const int MaxKinds = 64;

        private FarmCell[] cells;
        private List<ItemStack> inventory;
        private int gold;
        private int selectedTool = 2;
        private int selectedSeed = 1;
        private int observedDay;
        private int handledModalEFrame = -1;
        public bool EHandledThisFrame => handledModalEFrame == Time.frameCount;
        private bool showingShop;
        private bool showingBag;
        private bool showingSaves;
        private int pendingLoadSlot;
        private int pendingDeleteSlot; // explicit confirmation before deleting one save.
        private string message = "";
        private float messageUntil;
        private Transform visualRoot;
        private readonly SpriteRenderer[] renderers = new SpriteRenderer[Width * Height];
        private readonly SpriteRenderer[] tilledRenderers = new SpriteRenderer[Width * Height];
        private GUIStyle titleStyle;
        private GUIStyle normalStyle;
        private GUIStyle smallStyle;

        // Expansion bridge: do not duplicate gold, crops, inventory or save files.
        public int Gold => gold;
        // 1 carrot seed, 2 cabbage seed, 3 apple sapling, 4 orange sapling.
        public int SelectedSeed => selectedSeed;
        private static string SeedDisplay(int selection)
        {
            switch (selection)
            {
                case 1: return "Hạt cà rốt";
                case 2: return "Hạt bắp cải";
                case 3: return "Cây giống táo";
                case 4: return "Cây giống cam";
                default: return "Hạt cà rốt";
            }
        }
        public void CreditGold(int amount)
        {
            if (amount > 0) gold = Mathf.Min(9999999, gold + amount);
        }
        public bool IsModalOpen => ModalOpen;
        // one shop owner; expansion draws five category tabs on E.
        public void ShopBuySeed(string itemId, int price) { BuySeed(itemId, price, 1); }
        public void ShopSellCrop(string itemId, int price) { SellCrop(itemId, price, 1); }
        public void ShopBuySeedBatch(string itemId, int price, int qty) { BuySeed(itemId, price, qty); }
        public void ShopSellCropBatch(string itemId, int price, int qty) { SellCrop(itemId, price, qty); }
        public bool TrySpendGold(int amount)
        {
            if (amount < 0 || gold < amount) return false;
            gold -= amount;
            return true;
        }
        public int ItemCount(string id) { return CountItem(id); }
        // a defensive snapshot, never expose the mutable save list to UI.
        public List<ItemStack> InventorySnapshot()
        {
            List<ItemStack> snapshot = new List<ItemStack>();
            if (inventory == null) return snapshot;
            foreach (ItemStack stack in inventory)
                if (stack != null && stack.count > 0)
                    snapshot.Add(new ItemStack(stack.id, stack.count));
            return snapshot;
        }
        public static int ItemCategory(string id)
        {
            switch (id)
            {
                case "seed_carrot": case "seed_cabbage": case "sapling_apple": case "sapling_orange": return 1;
                case "carrot": case "cabbage": case "apple": case "orange": return 2;
                case "egg": case "milk":
                case "fish_common": case "fish_rare": case "fish_legendary": return 3;
                case "animal_feed": case "fishing_bait": return 4;
                // Future crops, fish, fruit and crafting materials may register here.
                default: return 6; // Unknown items stay visible in Khác.
            }
        }
        public static string ItemDisplayName(string id)
        {
            switch (id)
            {
                case "seed_carrot": return "Hạt cà rốt";
                case "seed_cabbage": return "Hạt bắp cải";
                case "carrot": return "Cà rốt";
                case "cabbage": return "Bắp cải";
                case "sapling_apple": return "Cây giống táo";
                case "sapling_orange": return "Cây giống cam";
                case "apple": return "Táo";
                case "orange": return "Cam";
                case "egg": return "Trứng";
                case "milk": return "Sữa";
                case "animal_feed": return "Cám";
                case "fishing_bait": return "Mồi câu";
                case "fish_common": return "Cá thường";
                case "fish_rare": return "Cá hiếm";
                case "fish_legendary": return "Cá cực hiếm";
                default: return string.IsNullOrEmpty(id) ? "Vật phẩm chưa xác định" : id;
            }
        }
        public bool TryConsumeItem(string id, int amount) { return RemoveItem(id, amount); }
        public bool TryAwardItem(string id, int amount) { return AddItem(id, amount); }
        public bool CanReceiveItem(string id, int amount) { return CanAdd(id, amount); }
        public static int ItemVolume(string id)
        {
            switch (id)
            {
                case "cabbage": case "milk": case "fish_legendary": return 3;
                case "carrot": case "fish_rare": case "apple": case "orange": return 2;
                case "sapling_apple": case "sapling_orange": return 3;
                // Seeds, eggs and animal feed occupy one unit per item.
                default: return 1;
            }
        }
        public int StoredVolume
        {
            get
            {
                if (inventory == null) return 0;
                int used = 0;
                foreach (ItemStack item in inventory)
                    if (item != null && item.count > 0) used += ItemVolume(item.id) * item.count;
                return used;
            }
        }
        public Sprite CropSprite(int crop, int stage)
        {
            Sprite[] arr = crop == 1 ? carrotStages : cabbageStages;
            return arr != null && stage >= 0 && stage < arr.Length ? arr[stage] : null;
        }
        public Sprite SoilSprite => tilledMarker;
        public void MessageFromExpansion(string info) { Notify(info); }

        private bool OnFarm => SceneManager.GetActiveScene().name == "MainFarm";
        private bool ModalOpen => showingShop || showingBag || showingSaves;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            // Authored managers are grouped under Systems in Edit Mode.
            transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            StartNewGame();
        }

        private void Start()
        {
            BindScene();
            DrawFarm();
            // a title-screen Load request uses the original validated loader.
            // No second save manager or Save JSON format is introduced.
            int slot = MiniFarmLaunch.TakeRequestedSlot();
            if (slot >= 1 && slot <= 5) pendingLoadSlot = slot;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                Instance = null;
            }
        }

        private void StartNewGame()
        {
            gold = 180;
            inventory = new List<ItemStack>
            {
                new ItemStack("seed_carrot", 6),
                new ItemStack("seed_cabbage", 4)
            };
            cells = new FarmCell[Width * Height];
            for (int i = 0; i < cells.Length; i++) cells[i] = new FarmCell();
            observedDay = 0;
            selectedSeed = 1;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            showingShop = false;
            showingBag = false;
            showingSaves = false;
            pendingDeleteSlot = 0;
            BindScene();
            if (visualRoot != null) visualRoot.gameObject.SetActive(OnFarm);
            DrawFarm();
        }

        private void BindScene()
        {
            player = FindFirstObjectByType<MiniFarmPlayerController>();
            if (!OnFarm)
            {
                farmPlot = null;
                shopInteractionPoint = null;
                return;
            }
            GameObject farm = GameObject.Find("FarmPlot_Visual");
            farmPlot = farm != null ? farm.GetComponent<Tilemap>() : null;
            GameObject shop = GameObject.Find("Shop_Visual");
            shopInteractionPoint = null;
            if (shop != null)
            {
                foreach (MiniFarmInteractionSpot spot in shop.GetComponentsInChildren<MiniFarmInteractionSpot>(true))
                {
                    shopInteractionPoint = spot.transform;
                    break;
                }
            }
            if (farmPlot == null)
                Debug.LogError("[MiniFarm Farming] Khong tim thay FarmPlot_Visual.");
            if (shopInteractionPoint == null)
                Debug.LogWarning("[MiniFarm Farming] Khong tim thay diem E tai Shop_Visual.");
        }

        private void Update()
        {
            if (Instance != this || !Application.isFocused) return;
            if (MiniFarmGameMenu.IsPaused) return;

            MiniFarmGameClock clock = MiniFarmGameClock.Instance;
            if (clock != null)
            {
                if (observedDay <= 0) observedDay = clock.Day;
                if (clock.Day > observedDay)
                {
                    ProcessNewDays(clock.Day - observedDay);
                    observedDay = clock.Day;
                }
                if (clock.Day < observedDay) observedDay = clock.Day;
            }

            // Load scenes from Update rather than OnGUI to avoid GUIClip stack errors.
            if (pendingLoadSlot > 0)
            {
                int slot = pendingLoadSlot;
                pendingLoadSlot = 0;
                Load(slot);
                return;
            }
            Keyboard k = Keyboard.current;
            if (k == null) return;
            // Confirmation is cancelled by E/Esc, rather than closing the whole F5 menu.
            if (pendingDeleteSlot > 0 &&
                (k.escapeKey.wasPressedThisFrame || k.eKey.wasPressedThisFrame))
            {
                if (k.eKey.wasPressedThisFrame) handledModalEFrame = Time.frameCount;
                pendingDeleteSlot = 0;
                return;
            }

            // The placement ghost owns mouse/keyboard while active, so a click cannot
            // accidentally till/plant on the same frame as confirming a new site.
            if (MiniFarmExpansionSystem.Instance != null &&
                MiniFarmExpansionSystem.Instance.IsPlacementMode) return;
            // E toggles the same bag/save/legacy shop that it can close. Esc remains universal.
            if ((k.escapeKey.wasPressedThisFrame || k.eKey.wasPressedThisFrame) && ModalOpen)
            {
                if (k.eKey.wasPressedThisFrame) handledModalEFrame = Time.frameCount;
                CloseMenus();
                return;
            }
            if (MiniFarmExpansionSystem.IsUIBlocking) return;
            if (k.eKey.wasPressedThisFrame && MiniFarmExpansionSystem.Instance != null &&
                MiniFarmExpansionSystem.Instance.EHandledThisFrame) return;
            // The expansion system handles world E (Shop, Warehouse, Barn, Pavilion,
            // Fishing) to Expansion.Update. Only Farming-owned Bag/Save modals
            // are allowed to consume E here. No update-order race or double-cast.
            if (OnFarm && k.eKey.wasPressedThisFrame && MiniFarmExpansionSystem.Instance != null)
                return;
            if (k.iKey.wasPressedThisFrame)
            {
                bool open = !showingBag;
                CloseMenus();
                showingBag = open;
                BlockMovement();
                return;
            }
            if (k.f5Key.wasPressedThisFrame)
            {
                bool open = !showingSaves;
                CloseMenus();
                showingSaves = open;
                BlockMovement();
                return;
            }
            // Fallback solely for a scene WITHOUT Expansion. MainFarm with expansion enabled
            // delegates all world E actions to Expansion.Update instead.
            if (!MiniFarmExpansionSystem.IsUIBlocking && OnFarm &&
                MiniFarmExpansionSystem.Instance == null &&
                k.eKey.wasPressedThisFrame && ShopIsNear())
            {
                bool open = !showingShop;
                CloseMenus();
                showingShop = open;
                BlockMovement();
                return;
            }
            if (ModalOpen || MiniFarmExpansionSystem.IsUIBlocking || !OnFarm || player == null || farmPlot == null) return;

            if (k.digit1Key.wasPressedThisFrame) selectedTool = 1;
            if (k.digit2Key.wasPressedThisFrame) selectedTool = 2;
            if (k.digit3Key.wasPressedThisFrame) selectedTool = 3;
            if (k.digit4Key.wasPressedThisFrame) selectedTool = 4;
            if (k.qKey.wasPressedThisFrame)
            {
                selectedSeed = selectedSeed % 4 + 1;
                Notify("Đã chọn " + SeedDisplay(selectedSeed) +
                    (selectedSeed <= 2 ? " (dùng trên ruộng)." : " (trồng trong hố đã đào)."));
                return;
            }

            if (k.fKey.wasPressedThisFrame)
            {
                MiniFarmExpansionSystem exp = MiniFarmExpansionSystem.Instance;
                float vegetableDistance = NearestMainPlotDistanceSquared((Vector2)player.transform.position);
                if (exp != null)
                    vegetableDistance = Mathf.Min(vegetableDistance,
                        exp.NearestExtraPlotDistanceSquared(player.transform.position));
                // Whichever planting target is nearest owns F. The other type is
                // refused with an explicit warning rather than consuming a seed.
                if (exp != null && exp.TryOrchardByAction(selectedTool, selectedSeed,
                    player.transform.position, vegetableDistance)) return;
                if (exp != null && exp.TryFarmByKey(selectedTool, selectedSeed, player.transform.position))
                    return;
                int nearest = FindNearestPlot((Vector2)player.transform.position, 2.05f);
                if (nearest >= 0) ApplyTool(nearest);
                else Notify("Đứng gần ô rau hoặc cây quả rồi nhấn F. Đào hố: Tab chọn xẻng + G.");
            }
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && Camera.main != null)
            {
                Vector2 position = mouse.position.ReadValue();
                // Ignore HUD, buttons and top panels. InputSystem screen Y starts at bottom.
                if (position.y < 38f || position.y > Screen.height - 160f) return;
                Vector3 world = Camera.main.ScreenToWorldPoint(
                    new Vector3(position.x, position.y, 0f));
                if (MiniFarmExpansionSystem.Instance != null &&
                    MiniFarmExpansionSystem.Instance.TryFarmByMouse(selectedTool, selectedSeed,
                        world, player.transform.position)) return;
                Vector3Int cell = farmPlot.WorldToCell(world);
                int index = IndexFromCell(cell);
                if (index >= 0 && farmPlot.HasTile(cell))
                {
                    float distance = Vector2.Distance(player.transform.position,
                        farmPlot.GetCellCenterWorld(cell));
                    if (distance > interactionDistance)
                        Notify("Hãy lại gần ô ruộng hơn.");
                    else
                        ApplyTool(index);
                }
            }
        }

        private bool ShopIsNear()
        {
            return OnFarm && player != null && shopInteractionPoint != null &&
                Vector2.Distance(player.transform.position, shopInteractionPoint.position) < 1.65f;
        }

        private float NearestMainPlotDistanceSquared(Vector2 actor)
        {
            if (farmPlot == null) return float.PositiveInfinity;
            float closest = float.PositiveInfinity;
            for (int i = 0; i < cells.Length; i++)
            {
                Vector3Int cell = CellForIndex(i);
                if (!farmPlot.HasTile(cell)) continue;
                float sq = ((Vector2)farmPlot.GetCellCenterWorld(cell) - actor).sqrMagnitude;
                if (sq < closest) closest = sq;
            }
            return closest;
        }

        private int FindNearestPlot(Vector2 playerPosition, float maxDistance)
        {
            int best = -1;
            float closest = maxDistance * maxDistance;
            for (int i = 0; i < cells.Length; i++)
            {
                Vector3Int cell = CellForIndex(i);
                if (!farmPlot.HasTile(cell)) continue;
                Vector2 offset = (Vector2)farmPlot.GetCellCenterWorld(cell) - playerPosition;
                float sq = offset.sqrMagnitude;
                if (sq < closest) { closest = sq; best = i; }
            }
            return best;
        }

        private Vector3Int CellForIndex(int i)
        {
            return new Vector3Int(InitialX + i % Width, InitialY + i / Width, 0);
        }

        private int IndexFromCell(Vector3Int c)
        {
            int x = c.x - InitialX;
            int y = c.y - InitialY;
            return x >= 0 && x < Width && y >= 0 && y < Height ? y * Width + x : -1;
        }

        private void ApplyTool(int index)
        {
            FarmCell c = cells[index];
            switch (selectedTool)
            {
                case 1:
                    if (c.tilled) { Notify("Ô này đã làm đất."); return; }
                    if (!SpendEnergy(3f)) return;
                    c.tilled = true;
                    MiniFarmAudioSystem.Play("dig");
                    Notify("Đã làm đất. Chọn 2 để gieo hạt.");
                    break;
                case 2:
                    if (!c.tilled) { Notify("Hãy làm đất trước (phím 1)."); return; }
                    if (c.crop != 0) { Notify("Ô này đang có cây."); return; }
                    if (selectedSeed > 2)
                    { Notify("Đây là ruộng rau. Hãy Q chọn cà rốt/bắp cải; táo/cam phải trồng trong hố."); return; }
                    string seedId = selectedSeed == 1 ? "seed_carrot" : "seed_cabbage";
                    if (CountItem(seedId) < 1) { Notify("Hết hạt, hãy đến cửa hàng."); return; }
                    if (!SpendEnergy(2f)) return;
                    RemoveItem(seedId, 1);
                    c.crop = selectedSeed;
                    c.growth = 0;
                    c.watered = false;
                    MiniFarmAudioSystem.Play("seed");
                    Notify("Đã gieo " + CropName(c.crop) + ". Chọn 3 để tưới.");
                    break;
                case 3:
                    if (c.crop == 0) { Notify("Chưa gieo hạt vào ô này."); return; }
                    if (c.watered) { Notify("Ô đã được tưới hôm nay."); return; }
                    if (!SpendEnergy(1.5f)) return;
                    c.watered = true;
                    MiniFarmAudioSystem.Play("water");
                    Notify("Đã tưới. Cây sẽ lớn khi qua ngày.");
                    break;
                case 4:
                    if (c.crop == 0) { Notify("Ô ruộng chưa có cây."); return; }
                    if (!IsReady(c)) { Notify("Cây chưa chín. Hãy tưới và qua ngày."); return; }
                    string produce = c.crop == 1 ? "carrot" : "cabbage";
                    if (!CanAdd(produce, 1)) { Notify("Túi đồ đầy (tối đa 99/món)."); return; }
                    if (!SpendEnergy(4f)) return;
                    AddItem(produce, 1);
                    c.crop = 0;
                    c.growth = 0;
                    c.watered = false;
                    MiniFarmAudioSystem.Play("harvest");
                    Notify("Thu hoạch thành công! Nhấn I để xem túi đồ.");
                    break;
            }
            DrawFarm();
        }

        private bool SpendEnergy(float amount)
        {
            MiniFarmEnergySystem e = MiniFarmEnergySystem.Instance;
            if (e == null) { Notify("Chưa tìm thấy hệ thống năng lượng."); return false; }
            if (e.TrySpend(amount)) return true;
            Notify("Không đủ năng lượng. Hãy về nhà nghỉ.");
            return false;
        }

        private bool IsReady(FarmCell c) { return c.growth >= (c.crop == 1 ? 2 : 3); }
        private string CropName(int type) { return type == 1 ? "cà rốt" : "bắp cải"; }

        private void ProcessNewDays(int elapsed)
        {
            for (int d = 0; d < Mathf.Min(elapsed, 40); d++)
            {
                foreach (FarmCell c in cells)
                {
                    if (c.crop == 0) continue;
                    if (c.watered && !IsReady(c)) c.growth++;
                    c.watered = false;
                }
            }
            DrawFarm();
        }

        private void DrawFarm()
        {
            if (visualRoot == null)
            {
                GameObject root = new GameObject("CropVisuals");
                root.transform.SetParent(transform, false);
                visualRoot = root.transform;
            }
            visualRoot.gameObject.SetActive(OnFarm);
            if (!OnFarm || farmPlot == null || cells == null) return;

            for (int i = 0; i < cells.Length; i++)
            {
                FarmCell c = cells[i];
                SpriteRenderer sr = renderers[i];
                if (sr == null)
                {
                    GameObject tile = new GameObject("Crop_" + (i + 1));
                    tile.transform.SetParent(visualRoot, false);
                    sr = tile.AddComponent<SpriteRenderer>();
                    sr.sortingOrder = -20;
                    renderers[i] = sr;
                }
                SpriteRenderer soil = tilledRenderers[i];
                if (soil == null)
                {
                    GameObject patch = new GameObject("Tilled_" + (i + 1));
                    patch.transform.SetParent(visualRoot, false);
                    soil = patch.AddComponent<SpriteRenderer>();
                    soil.sortingOrder = -60; // Above old soil Tilemap (-65), below plants (-20).
                    tilledRenderers[i] = soil;
                }
                soil.transform.position = farmPlot.GetCellCenterWorld(CellForIndex(i));
                soil.sprite = tilledMarker;
                soil.enabled = c.tilled && soil.sprite != null;
                soil.color = c.watered ? new Color(.64f, .78f, 1f, 1f) : Color.white;
                sr.transform.position = farmPlot.GetCellCenterWorld(CellForIndex(i)) + new Vector3(0f, 0.12f, 0f);
                sr.sprite = null;
                if (c.crop == 0) { sr.enabled = false; continue; }
                Sprite[] sprites = c.crop == 1 ? carrotStages : cabbageStages;
                if (sprites != null && sprites.Length >= 3)
                {
                    int stage = IsReady(c) ? 2 : (c.growth >= 1 ? 1 : 0);
                    sr.sprite = sprites[stage];
                }
                sr.enabled = sr.sprite != null;
                sr.color = c.watered ? new Color(0.83f, 0.95f, 1f) : Color.white;
            }
        }

        private int CountItem(string id)
        {
            if (inventory == null) return 0;
            foreach (ItemStack s in inventory) if (s != null && s.id == id) return s.count;
            return 0;
        }

        private bool CanAdd(string id, int count)
        {
            if (inventory == null || count <= 0 || count > MaxStack) return false;
            int existing = CountItem(id);
            if (existing + count > MaxStack || (existing == 0 && inventory.Count >= MaxKinds))
                return false;
            // Shared warehouse accounting: seeds, crops, eggs, milk and feed.
            MiniFarmExpansionSystem exp = MiniFarmExpansionSystem.Instance;
            return exp == null || exp.CanStoreAdditionalVolume(ItemVolume(id) * count);
        }

        private bool AddItem(string id, int count)
        {
            if (!CanAdd(id, count)) return false;
            foreach (ItemStack s in inventory)
                if (s.id == id) { s.count += count; return true; }
            inventory.Add(new ItemStack(id, count));
            return true;
        }

        private bool RemoveItem(string id, int count)
        {
            for (int i = 0; i < inventory.Count; i++)
            {
                if (inventory[i].id != id || inventory[i].count < count) continue;
                inventory[i].count -= count;
                if (inventory[i].count == 0) inventory.RemoveAt(i);
                return true;
            }
            return false;
        }

        private void BuySeed(string id, int price, int count)
        {
            if (count < 1 || count > 99 || price < 0) return;
            int total = count * price;
            if (gold < total) { Notify("Không đủ tiền."); return; }
            if (!AddItem(id, count)) { Notify("Kho hoặc chồng vật phẩm đã đầy."); return; }
            gold -= total;
            MiniFarmAudioSystem.Play("purchase");
            Notify("Đã mua " + count + " hạt.");
        }

        private void SellCrop(string id, int price, int count)
        {
            if (count < 1 || count > 99 || price < 0) return;
            if (!RemoveItem(id, count)) { Notify("Không đủ sản phẩm để bán."); return; }
            CreditGold(price * count);
            MiniFarmAudioSystem.Play("sell");
            Notify("Bán " + count + " sản phẩm: +" + (price * count) + " xu.");
        }

        private void CloseMenus()
        {
            showingShop = false;
            showingBag = false;
            showingSaves = false;
            pendingDeleteSlot = 0;
            BlockMovement();
        }

        private void BlockMovement()
        {
            if (player != null) player.SetInputBlocked(ModalOpen || MiniFarmExpansionSystem.IsUIBlocking);
        }

        private void Notify(string content)
        {
            MiniFarmAudioSystem.NotifyFailure(content);
            message = content;
            messageUntil = Time.unscaledTime + 3.8f;
            // Farming notifications otherwise disappear whenever Expansion
            // owns the active modal. Forward them to one topmost toast layer.
            MiniFarmExpansionSystem exp = MiniFarmExpansionSystem.Instance;
            if (exp != null && OnFarm)
                exp.PostToast(content);
        }

        private string SavePath(int slot)
        {
            return MiniFarmSaveSlots.PathFor(slot);
        }

        private void Save(int slot)
        {
            if (slot < 1 || slot > 5) return;
            try
            {
                MiniFarmGameClock clock = MiniFarmGameClock.Instance;
                MiniFarmEnergySystem energy = MiniFarmEnergySystem.Instance;
                if (clock == null || energy == null)
                    throw new InvalidOperationException("Thiếu đồng hồ hoặc năng lượng.");
                GameSave save = new GameSave
                {
                    gold = gold,
                    selectedSeed = selectedSeed,
                    clockDay = clock.Day,
                    clockHour = clock.Hour,
                    clockMinute = clock.Minute,
                    energy = energy.Energy,
                    scene = SceneManager.GetActiveScene().name,
                    playerX = player != null ? player.transform.position.x : 0f,
                    playerY = player != null ? player.transform.position.y : 0f,
                    cells = cells,
                    inventory = inventory,
                    gd5ExpansionJson = MiniFarmExpansionSystem.Instance != null
                        ? MiniFarmExpansionSystem.Instance.ExportJson() : null
                };
                string path = SavePath(slot);
                Directory.CreateDirectory(Application.persistentDataPath);
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(save, true));
                if (File.Exists(path)) File.Copy(path, path + ".bak", true);
                File.Copy(temp, path, true);
                File.Delete(temp);
                MiniFarmSaveSlots.Invalidate(slot);
                MiniFarmAudioSystem.Play("save");
                Notify("Đã lưu game ở ô " + slot + ".");
            }
            catch (Exception e)
            {
                Debug.LogError("[MiniFarm Farming Save] " + e);
                Notify("Không lưu được, xem Console.");
            }
        }

        private void Load(int slot)
        {
            if (slot < 1 || slot > 5) return;
            try
            {
                string path = SavePath(slot);
                if (!File.Exists(path)) { Notify("Ô này chưa có dữ liệu."); return; }
                GameSave save = JsonUtility.FromJson<GameSave>(File.ReadAllText(path));
                if (save == null || save.version != 1 || save.cells == null ||
                    save.cells.Length != Width * Height || save.inventory == null ||
                    (save.scene != "MainFarm" && save.scene != "FarmHouse") ||
                    save.clockDay < 1 || save.clockDay > 999999)
                    throw new InvalidDataException("File lưu không hợp lệ hoặc sai phiên bản.");
                for (int i = 0; i < save.cells.Length; i++)
                {
                    FarmCell c = save.cells[i];
                    if (c == null || c.crop < 0 || c.crop > 2 || c.growth < 0 || c.growth > 3)
                        throw new InvalidDataException("Dữ liệu cây trồng không hợp lệ.");
                }
                foreach (ItemStack s in save.inventory)
                    if (s == null || string.IsNullOrEmpty(s.id) || s.count <= 0 || s.count > MaxStack)
                        throw new InvalidDataException("Dữ liệu túi đồ không hợp lệ.");

                MiniFarmGameClock clock = MiniFarmGameClock.Instance;
                MiniFarmEnergySystem energy = MiniFarmEnergySystem.Instance;
                if (clock == null || energy == null)
                    throw new InvalidOperationException("Chưa tìm thấy đồng hồ hoặc năng lượng.");
                // Validate expansion before changing any clock, player or inventory state.
                if (MiniFarmExpansionSystem.Instance != null)
                    MiniFarmExpansionSystem.Instance.ImportJson(save.gd5ExpansionJson);
                clock.RestoreFromSave(save.clockDay, save.clockHour, save.clockMinute);
                energy.RestoreFromSave(save.energy, save.clockDay);
                gold = Mathf.Max(0, save.gold);
                CreditGold(MiniFarmDecorationSystem.TakeLegacySwampRefund());
                selectedSeed = save.selectedSeed >= 1 && save.selectedSeed <= 4 ? save.selectedSeed : 1;
                cells = save.cells;
                inventory = save.inventory;
                observedDay = save.clockDay;
                CloseMenus();
                string dest = save.scene;
                Vector2 spawn = new Vector2(save.playerX, save.playerY);
                if (SceneManager.GetActiveScene().name != dest)
                {
                    MiniFarmSceneTravel.Set(dest, spawn);
                    SceneManager.LoadScene(dest, LoadSceneMode.Single);
                }
                else if (player != null)
                {
                    Rigidbody2D body = player.GetComponent<Rigidbody2D>();
                    if (body != null) { body.position = spawn; body.linearVelocity = Vector2.zero; }
                    player.transform.position = new Vector3(spawn.x, spawn.y, player.transform.position.z);
                }
                DrawFarm();
                MiniFarmAudioSystem.Play("ui_confirm");
                Notify("Đã tải ô " + slot + ".");
            }
            catch (Exception e)
            {
                Debug.LogError("[MiniFarm Farming Load] " + e);
                Notify("Không tải được, xem Console. Không xóa file lưu.");
            }
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if (Instance != this || MiniFarmGameMenu.IsPaused) return;
                PrepareStyles();
                if (MiniFarmExpansionSystem.IsUIBlocking) return;
                GUI.depth = ModalOpen ? -450 : 0;
                if (ModalOpen)
                {
                    Color saved = GUI.color;
                    GUI.color = new Color(.02f, .06f, .05f, .65f);
                    GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                    GUI.color = saved;
                }
                if (OnFarm && !ModalOpen)
                {
                    float hudWidth = Mathf.Min(360f, Screen.width - 28f);
                    Rect hud = new Rect(14f, 72f, hudWidth, 33f);
                    Panel(hud);
                    GUI.Label(new Rect(hud.x + 10f, hud.y + 4f, hud.width - 20f, 26f),
                        gold + " xu   |   " + (selectedTool == 1 ? "Cuốc" : selectedTool == 2 ? "Gieo" :
                        selectedTool == 3 ? "Tưới" : "Thu hoạch") + "   |   " +
                        SeedDisplay(selectedSeed), normalStyle);
                    // The obsolete interaction hint is intentionally removed.
                    // Approved bottom-center toast is rendered by Expansion only.
                }


                Matrix4x4 hudMatrix = GUI.matrix;
                // Fixed-size F5/Bag layouts must shrink as a whole in short
                // Game views; clamping only their backdrop leaves buttons outside.
                if (ModalOpen)
                    GUI.matrix = Matrix4x4.Scale(new Vector3(ModalScale, ModalScale, 1f)) * GUI.matrix;
                if (showingShop) DrawShop();
                if (showingBag) DrawBag();
                if (showingSaves) DrawSaveMenu();
                GUI.matrix = hudMatrix;

                if ((!OnFarm || MiniFarmExpansionSystem.Instance == null) &&
                    !string.IsNullOrEmpty(message) && Time.unscaledTime < messageUntil)
                {
                    float width = Mathf.Min(Screen.width - 30f, 520f);
                    Rect bar = new Rect((Screen.width - width) / 2f,
                        Mathf.Max(110f, Screen.height - 100f), width, 34f);
                    Panel(bar);
                    GUI.Label(new Rect(bar.x + 10f, bar.y + 4f, width - 20f, 28f), message, normalStyle);
                }
            
            }
        }

        private void DrawShop()
        {
            Rect rect = Center(475f, 338f); Panel(rect);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 12f, 400f, 35f),
                "CỬA HÀNG NÔNG TRẠI", titleStyle);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 49f, 405f, 25f),
                "Số dư: " + gold + " xu   |   Bấm nút để mua/bán", normalStyle);
            if (GUI.Button(new Rect(rect.x + 20f, rect.y + 88f, 215f, 45f), "Mua hạt cà rốt • 12 xu"))
                BuySeed("seed_carrot", 12, 1);
            if (GUI.Button(new Rect(rect.x + 244f, rect.y + 88f, 215f, 45f), "Mua hạt bắp cải • 22 xu"))
                BuySeed("seed_cabbage", 22, 1);
            if (GUI.Button(new Rect(rect.x + 20f, rect.y + 153f, 215f, 45f),
                "Bán cà rốt • 28 xu (" + CountItem("carrot") + ")")) SellCrop("carrot", 28, 1);
            if (GUI.Button(new Rect(rect.x + 244f, rect.y + 153f, 215f, 45f),
                "Bán bắp cải • 52 xu (" + CountItem("cabbage") + ")")) SellCrop("cabbage", 52, 1);
            GUI.Label(new Rect(rect.x + 20f, rect.y + 216f, 440f, 50f),
                "Chỉ mua khi đứng gần cửa hàng. Giá đã cân bằng để\ntrồng nhiều vụ trước khi tích lũy đủ tiền.", normalStyle);
            if (GUI.Button(new Rect(rect.x + 166f, rect.y + 278f, 143f, 41f), "Đóng (Esc)")) CloseMenus();
        }

        private Vector2 bagScroll;
        private void DrawBag()
        {
            // Dynamic inventory view: future item ids always appear here (with a safe
            // fallback display name). Expansion-owned tools/materials are also listed.
            Rect rect = Center(490f, 435f); Panel(rect);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 12f, 454f, 36f),
                "TÚI ĐỒ (I)  •  E / Esc: đóng", titleStyle);
            MiniFarmExpansionSystem exp = MiniFarmExpansionSystem.Instance;
            string capacity = exp == null ? "" :
                "Kho chung: " + exp.UsedSpace + " / " + exp.WarehouseCapacityCurrent +
                " (còn " + Mathf.Max(0, exp.WarehouseCapacityCurrent - exp.UsedSpace) + ")";
            GUI.Label(new Rect(rect.x + 18f, rect.y + 52f, 456f, 26f),
                gold + " xu   |   " + capacity, smallStyle);
            List<ItemStack> items = InventorySnapshot();
            int rows = items.Count + (exp != null ? 1 : 0);
            float contentHeight = Mathf.Max(240f, 18f + rows * 29f + 110f);
            Rect scrollView = new Rect(rect.x + 18f, rect.y + 88f, rect.width - 36f, 278f);
            bagScroll = GUI.BeginScrollView(scrollView, bagScroll,
                new Rect(0f, 0f, rect.width - 60f, contentHeight));
            int row = 0;
            if (items.Count == 0)
            {
                GUI.Label(new Rect(8f, 7f, 430f, 28f), "Không có vật phẩm trong túi.", normalStyle);
                row++;
            }
            foreach (ItemStack stack in items)
            {
                if (stack == null || stack.count <= 0) continue;
                MiniFarmUITheme.Row(new Rect(2f, 5f + row * 29f, rect.width - 65f, 27f), row);
                GUI.Label(new Rect(8f, 7f + row * 29f, 430f, 26f),
                    "• " + ItemDisplayName(stack.id) + "  × " + stack.count +
                    "   (" + (ItemVolume(stack.id) * stack.count) + " thể tích)", normalStyle);
                row++;
            }
            if (exp != null)
            {
                GUI.Label(new Rect(8f, 12f + row * 29f, 430f, 84f),
                    exp.BagToolsAndMaterialsSummary(), normalStyle);
            }
            GUI.EndScrollView();
            GUI.Label(new Rect(rect.x + 18f, rect.y + 377f, 445f, 24f),
                "Mỗi loại tối đa 99 món • Vật phẩm mới được thêm tự động.", smallStyle);
            if (GUI.Button(new Rect(rect.x + 329f, rect.y + 391f, 142f, 34f), "Đóng (E/Esc)"))
                CloseMenus();
        }

        private void DrawSaveMenu()
        {
            // Save/Load/Delete inside the original Farming F5 UI.
            Rect rect = Center(570f, 455f); Panel(rect);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 12f, rect.width - 36f, 35f),
                "LƯU / TẢI / XÓA GAME (5 Ô)", titleStyle);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 51f, rect.width - 36f, 31f),
                "Chọn ô để lưu hoặc tải. Xóa bản lưu cần xác nhận.", smallStyle);
            for (int i = 1; i <= 5; i++)
            {
                int index = i;
                float y = rect.y + 91f + (i - 1) * 58f;
                MiniFarmSaveSlots.SlotInfo info = MiniFarmSaveSlots.GetInfo(i);
                MiniFarmUITheme.Row(new Rect(rect.x + 12f, y, rect.width - 24f, 53f), i);
                GUI.Label(new Rect(rect.x + 18f, y + 9f, rect.width - 270f, 39f),
                    MiniFarmSaveSlots.Describe(i), smallStyle);
                GUI.enabled = pendingDeleteSlot == 0;
                if (GUI.Button(new Rect(rect.x + rect.width - 244f, y + 5f, 68f, 39f),
                    "Lưu")) Save(index);
                GUI.enabled = pendingDeleteSlot == 0 && info.valid;
                if (GUI.Button(new Rect(rect.x + rect.width - 169f, y + 5f, 68f, 39f),
                    "Tải")) pendingLoadSlot = index;
                GUI.enabled = pendingDeleteSlot == 0 && info.exists;
                if (GUI.Button(new Rect(rect.x + rect.width - 95f, y + 5f, 75f, 39f),
                    "Xóa")) pendingDeleteSlot = index;
                GUI.enabled = true;
            }
            if (GUI.Button(new Rect(rect.x + rect.width - 158f, rect.y + rect.height - 46f,
                140f, 35f), "Đóng (E/Esc)")) CloseMenus();

            if (pendingDeleteSlot > 0)
            {
                // The dialogue is above F5 and does not silently delete anything.
                GUI.depth = -2600;
                Color old = GUI.color;
                GUI.color = new Color(.015f, .035f, .025f, .79f);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.color = old;
                Rect confirm = new Rect(rect.center.x - 210f,
                    rect.center.y - 92f, 420f, 184f);
                Panel(confirm);
                GUI.Label(new Rect(confirm.x + 18f, confirm.y + 18f,
                    388f, 72f),
                    "Xóa vĩnh viễn ô " + pendingDeleteSlot + "?\n" +
                    "Dữ liệu đã lưu trong ô này sẽ mất.", normalStyle);
                if (GUI.Button(new Rect(confirm.x + 22f, confirm.y + 126f,
                    174f, 39f), "Hủy")) pendingDeleteSlot = 0;
                if (pendingDeleteSlot > 0 && GUI.Button(new Rect(confirm.x + 220f,
                    confirm.y + 126f, 177f, 39f), "XÁC NHẬN XÓA"))
                {
                    string info;
                    MiniFarmSaveSlots.DeleteConfirmed(pendingDeleteSlot, out info);
                    Notify(info);
                    pendingDeleteSlot = 0;
                }
            }
        }

        private void PrepareStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.fontSize = 17;
            titleStyle.wordWrap = true;
            titleStyle.normal.textColor = MiniFarmUITheme.Text;
            normalStyle = new GUIStyle(GUI.skin.label);
            normalStyle.fontSize = 14;
            normalStyle.wordWrap = true;
            normalStyle.normal.textColor = MiniFarmUITheme.Text;
            smallStyle = new GUIStyle(normalStyle);
            smallStyle.fontSize = 12;
        }

        private void Panel(Rect r)
        {
            MiniFarmUITheme.Panel(r);
        }

        private float ModalScale => Mathf.Max(.1f, Mathf.Min(1f,
            Mathf.Min(Screen.width / 602f, Screen.height / 487f)));

        private Rect Center(float w, float h)
        {
            float scale = ModalOpen ? ModalScale : 1f;
            float screenWidth = Screen.width / scale, screenHeight = Screen.height / scale;
            return new Rect((screenWidth - w) / 2f, (screenHeight - h) / 2f, w, h);
        }

#if UNITY_EDITOR
        public void EditorBind(Tilemap plot, Transform shop, MiniFarmPlayerController actor,
            Sprite[] carrot, Sprite[] cabbage, Sprite soilSprite)
        {
            farmPlot = plot;
            shopInteractionPoint = shop;
            player = actor;
            carrotStages = carrot;
            cabbageStages = cabbage;
            tilledMarker = soilSprite;
        }
#endif
    }
}
