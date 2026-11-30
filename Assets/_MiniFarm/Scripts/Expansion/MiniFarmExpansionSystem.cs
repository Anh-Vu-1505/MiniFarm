using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    /// <summary>
    /// Integrated land clearing, tool-shop, warehouse, unlock permits and placeable
    /// expansion land. Works with the shared gold, energy, crops and five-slot save.
    /// No new time, energy, inventory or save manager is created.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmExpansionSystem : MonoBehaviour
    {
        [Serializable] public sealed class ExtraCell
        {
            public bool tilled;
            public int crop; // 0 empty, 1 carrot, 2 cabbage
            public int growth;
            public bool watered;
        }

        [Serializable] public sealed class AnimalUnit
        {
            public int kind; // 1 chicken, 2 cow
            public bool fed;
            public int fedDays;
            public int storedProduct;
        }
        [Serializable] public sealed class AnimalState
        {
            // Legacy fields retained ONLY to migrate existing Save JSON.
            public int kind;
            public bool fed;
            public int fedDays;
            public int storedProduct;
            public int level = 1;
            public int focus;
            public List<AnimalUnit> residents = new List<AnimalUnit>();
        }

        [Serializable] public sealed class OrchardTree
        {
            public int x, y;
            public int kind; // 0 = an empty dug pit, 1 = apple, 2 = orange
            public int growth;
            public int regrowth;
            public bool watered;
            public bool fruitReady;
            public bool stump;
        }

        // decoration records are part of the SAME five existing Save/Load slots.
        [Serializable] public sealed class GardenDecor
        {
            public int kind;
            public int x, y;
            public int fineX, fineY;
        }

        [Serializable] public sealed class ExpansionSave
        {
            public int version = 2;
            // Missing in older saves => zero. Preserve old hay at the new entrance
            // until the player moves it; no automatic removal/refund or item loss.
            public int paddockLayoutVersion;
            public int selectedTool;
            public int shovelUses;
            public int axeUses;
            public int rockCharges;
            public int rodUses;
            public int warehouseLevel = 1;
            public int wood;
            public int stone;
            public int nails;
            public int clearedCount;
            public int observedDay;
            // Optional save fields: older JSON deserializes them as zero.
            public int lastPavilionRestDay;
            public int totalFishCaught;
            public string gd11bJson; // serialized decoration data; keep field name for compatibility
            public int[] decorStock = new int[6];
            public List<GardenDecor> decorations = new List<GardenDecor>();
            // Optional orchard data: older saves deserialize to null; never reset crops.
            public List<OrchardTree> orchardTrees = new List<OrchardTree>();
            public List<string> clearedIds = new List<string>();
            public bool[] unlocked = new bool[9];
            // 0..2 fields, 3..6 animal sites, 7 resting pavilion. Earlier versions
            // save slots used 7 entries; ImportJson expands them without data loss.
            public bool[] placed = new bool[8];
            public int[] placeX = new int[8];
            public int[] placeY = new int[8];
            public ExtraCell[] extraCells = new ExtraCell[36];
            // Optional in older saves. Loaded with default empty pens.
            public AnimalState[] animals = new AnimalState[4];
        }

        private static readonly string[] ToolNames = { "Xẻng", "Rìu", "TNT trong game" };
        private static readonly string[] ZoneNames = {
            "Hồ câu cá", "Đình nghỉ dưỡng", "Ruộng phụ 2", "Ruộng phụ 3",
            "Ruộng phụ 4", "Chuồng chính", "Khu thú cũ 2", "Khu thú cũ 3", "Khu thú cũ 4" };
        private static readonly int[] ZonePrice = { 360, 650, 380, 720, 1100, 520, 860, 1280, 1770 };
        private static readonly int[] ZoneCleared = { 5, 10, 3, 7, 12, 6, 10, 15, 20 };
        private static readonly int[] ZoneWarehouse = { 1, 2, 1, 1, 2, 1, 2, 3, 4 };
        private static readonly int[] WarehouseCapacity = { 0, 200, 350, 600, 1000, 1500 };
        private static readonly int[] UpgradeGold = { 0, 0, 180, 360, 650, 1080 };
        private static readonly int[] UpgradeWood = { 0, 0, 4, 6, 9, 14 };
        private static readonly int[] UpgradeNails = { 0, 0, 2, 3, 4, 6 };
        private static readonly int[] PenCapacity = { 0, 8, 16, 28, 48, 80 };
        private static readonly int[] PenGold = { 0, 0, 250, 450, 750, 1100 };
        private static readonly int[] PenWood = { 0, 0, 2, 4, 6, 8 };
        private static readonly int[] PenNails = { 0, 0, 1, 2, 3, 4 };
        private const int MaxTradeQuantity = 99;
        // The authored forest now has 524 independent clearable objects. Keep a
        // bounded allowance for later manual map additions and old saved IDs.
        public const int MaximumClearedObstacles = 10000;
        // Type 0/1: fence horizontal/vertical, 2 lamp, 3 bench, 4 flowerpot, 5 paving.
        private static readonly string[] DecorNames = {
            "Hàng rào ngang", "Hàng rào dọc", "Đèn vườn", "Ghế ngoài trời", "Chậu hoa", "Đường lát" };
        private static readonly string[] DecorSprites = {
            "FenceHorizontal", "FenceVertical", "GardenLamp", "GardenBench", "FlowerPot", "PavingStone" };
        private static readonly int[] DecorPrices = { 65, 65, 220, 360, 145, 35 };
        private static readonly int[] DecorVolumes = { 2, 2, 3, 4, 2, 1 };
        private const int DecorLimit = 220;

        public static MiniFarmExpansionSystem Instance { get; private set; }
        public static bool IsUIBlocking => Instance != null && Instance.AnyMenu;
        private ExpansionSave data;
        private MiniFarmPlayerController player;
        private Transform shopPoint;
        private Transform warehousePoint;
        private Transform dockPoint;
        private Tilemap originalPlot;
        private Tilemap extraPlotTiles;
        private Transform visualRoot;
        private SpriteRenderer[] cropVisuals;
        private SpriteRenderer[] tilledVisuals;
        private SpriteRenderer[] siteRoofs;
        private SpriteRenderer[] siteVisuals;
        private SpriteRenderer[] animalVisuals; // 4 pens x 10 occupants
        [SerializeField] private Sprite chickenPenSprite;
        [SerializeField] private Sprite cowPenSprite;
        [SerializeField] private Sprite chickenPortrait;
        [SerializeField] private Sprite cowPortrait;
        [SerializeField] private Sprite pavilionSprite;
        [SerializeField] private Sprite fenceHorizontal;
        [SerializeField] private Sprite fenceVertical;
        [SerializeField] private Sprite fencePost;
        private Sprite fenceHorizontalRail, fenceVerticalRail;
        private Transform paddockRoot;
        [SerializeField] private Sprite barnRoofSprite;
        [SerializeField] private Sprite pavilionRoofSprite;
        [SerializeField] private Sprite orchardSeedling;
        [SerializeField] private Sprite orchardAppleGreen;
        [SerializeField] private Sprite orchardAppleRipe;
        [SerializeField] private Sprite orchardOrangeGreen;
        [SerializeField] private Sprite orchardOrangeRipe;
        [SerializeField] private Sprite orchardPit;
        [SerializeField] private Sprite orchardStump;
        private Transform orchardVisualRoot;
        private int orchardSelected = 1; // 1 apple, 2 orange
        // independently preview ONE orchard cell; do not edit the Scene tilemap.
        private bool orchardPreviewMode;
        private int orchardPreviewX, orchardPreviewY;
        private bool orchardPreviewValid;
        private string orchardPreviewReason = "";
        private GameObject orchardPreviewObject;
        private SpriteRenderer orchardPreviewRenderer;
        private Sprite orchardPreviewSprite;
        private Texture2D orchardPreviewTexture;
        // Hold mouse input ownership for the confirmation frame as well.
        private int orchardConfirmationFrame = -1;
        private bool placementMode;
        private bool relocating;
        private int previewX, previewY;
        private Transform previewRoot;
        private SpriteRenderer[] previewTiles;
        private Sprite previewSprite;
        private string previewReason = "";
        private bool previewValid;
        private bool menuAnimal;
        private int activeAnimalSlot = -1;
        private int shopSelectedPen; // Always 0; retained for old UI / save compatibility.
        private bool shopAnimalPermits;
        private bool shopAnimalProducts;
        private bool confirmSellAnimal;
        private int tradeQuantity = 1;
        private int warehouseTab;
        private int decorPage;
        private Vector2 warehouseScroll;
        private string announcement = "";
        private float announcementUntil;
        private bool pendingLegacyGateNotice;
        private bool menuShop, menuWarehouse, menuUnlock, menuFishing, menuRest, menuDecor;
        private bool decorPreviewMode;
        private int decorSelected;
        private int decorMovingIndex = -1;
        private int decorX, decorY;
        private Vector2Int decorFine;
        private bool decorValid;
        private string decorReason = "";
        private Transform decorRoot;
        private GameObject decorGhost;
        private SpriteRenderer decorGhostRenderer;
        private int decorLastConfirmationFrame = -1;
        private int decorPreviewOpenedFrame = -1;
        // a short, accessible bite-timing minigame. Not part of save data.
        private enum FishingPhase { Idle, Waiting, Bite, Result }
        private FishingPhase fishingPhase = FishingPhase.Idle;
        private float biteAt, biteDeadline;
        private string fishingResult = "";
        private SpriteRenderer canopyRenderer;
        private bool showHelp;
        private int shopTab; // 0 seeds, 1 tools, 2 materials, 3 fields, 4 animals
        private int handledEFrame = -1;
        // Input de-duplication: opening a modal never counts as an in-modal E action.
        // This is important when the Unity Update order changes between components.
        private int openedMenuFrame = -1;
        // Ignore the same E keystroke in Farming if Expansion just closed a menu.
        public bool EHandledThisFrame => handledEFrame == Time.frameCount;
        public int WarehouseCapacityCurrent => Cap;
        public string BagToolsAndMaterialsSummary()
        {
            return "DỤNG CỤ / VẬT LIỆU (cùng kho):\n" +
                "Xẻng: " + data.shovelUses + " lượt  •  Rìu: " + data.axeUses + " lượt  •  " +
                "TNT trong game: " + data.rockCharges + " lượt  •  Cần câu: " + data.rodUses + " lượt\n" +
                "Gỗ: " + data.wood + "  •  Đinh: " + data.nails +
                "\nTRANG TRÍ CHƯA ĐẶT: " + DecorStockSummary();
        }
        private int targetPermit = -1;
        private int selectedPlacement;
        private GUIStyle heading, body, small;
        private bool AnyMenu =>menuShop || menuWarehouse || menuUnlock || menuAnimal || menuFishing || menuRest || menuDecor || MiniFarmDecorationSystem.InputModal;
        // Read-only ownership check used when grass is placed beneath existing
        // purchased structures, their fences or ordinary garden decorations.
        public bool OwnsPlacedVisual(Transform candidate) => candidate != null &&
            visualRoot != null && candidate.IsChildOf(visualRoot);

        public bool OwnsStandardDecoration(Transform candidate) => candidate!=null &&
            decorRoot!=null && candidate.IsChildOf(decorRoot);

        public bool CanPlaceHayInPaddock(int kind, int x, int y) => data != null &&
            data.placed[3] && data.unlocked[5] && MiniFarmPaddockLayout.CanPlaceHay(
                kind, x, y, data.placeX[3], data.placeY[3]);

        // Farming input owner must not respond to mouse clicks used by either preview.
        public bool IsPlacementMode => placementMode || orchardPreviewMode || decorPreviewMode ||
            Time.frameCount == orchardConfirmationFrame || Time.frameCount == decorLastConfirmationFrame;

        /// <summary>Shared E input owner: warehouse and placed animal pens.</summary>
        public bool HandleSecondaryE()
        {
            if (!OnFarm || player == null || AnyMenu) return false;
            if (IsNear(warehousePoint, 3.0f))
            {
                menuWarehouse = true;
                menuShop = menuUnlock = menuAnimal = false;
                openedMenuFrame = Time.frameCount;
                BlockMovement(true);
                return true;
            }
            // Only one active barn. Approach its gate or the front of the building.
            if (data.placed[3])
            {
                Vector2 entrance = new Vector2(data.placeX[3], data.placeY[3]) +
                    MiniFarmPaddockLayout.GateCenter;
                Vector2 barnDoor = new Vector2(data.placeX[3] + 3.1f, data.placeY[3] + 5.2f);
                if (Vector2.Distance(player.transform.position, entrance) <= 2.3f ||
                    Vector2.Distance(player.transform.position, barnDoor) <= 3.4f)
                {
                    activeAnimalSlot = 3;
                    confirmSellAnimal = false;
                    menuAnimal = true;
                    menuWarehouse = menuShop = menuUnlock = false;
                    openedMenuFrame = Time.frameCount;
                    BlockMovement(true);
                    return true;
                }
            }
            // the pavilion is a placed facility; the lake uses the existing dock.
            if (data.placed[7])
            {
                Vector2 entrance = new Vector2(data.placeX[7] + 2.5f, data.placeY[7] + .5f);
                if (Vector2.Distance(player.transform.position, entrance) <= 2.25f)
                {
                    menuRest = true;
                    openedMenuFrame = Time.frameCount;
                    BlockMovement(true);
                    return true;
                }
            }
            if (IsNear(dockPoint, 3.2f))
            {
                if (!data.unlocked[0])
                {
                    Notice("Hồ còn khóa. Mua giấy phép Hồ câu cá trong Shop (E).");
                    return true;
                }
                menuFishing = true;
                fishingPhase = FishingPhase.Idle;
                fishingResult = "";
                openedMenuFrame = Time.frameCount;
                BlockMovement(true);
                return true;
            }
            return false;
        }
        // Called from Farming's existing E interaction point, guaranteeing one shop UI.
        public void OpenUnifiedShop()
        {
            if (!OnFarm || !IsNear(shopPoint, 3.0f)) return;
            menuShop = true;
            menuWarehouse = menuUnlock = menuAnimal = false;
            openedMenuFrame = Time.frameCount;
            shopTab = 0;
            shopSelectedPen = 0;
            shopAnimalPermits = false;
            shopAnimalProducts = false;
            BlockMovement(true);
        }
        private bool OnFarm => SceneManager.GetActiveScene().name == "MainFarm";
        private MiniFarmFarmGameplay Farm => MiniFarmFarmGameplay.Instance;
        private MiniFarmEnergySystem Energy => MiniFarmEnergySystem.Instance;
        private const int FieldWidth = 3;
        private const int FieldHeight = 4;
        private const int FieldCells = 12;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            data = FreshState();
            // Authored managers are grouped under Systems in Edit Mode.
            transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += SceneLoaded;
        }
        private void Start() { BindScene(); }
        private void OnDestroy()
        {
            if (Instance != this) return;
            SceneManager.sceneLoaded -= SceneLoaded;
            CancelOrchardPreview();
            if (fenceHorizontalRail != null) Destroy(fenceHorizontalRail);
            if (fenceVerticalRail != null) Destroy(fenceVerticalRail);
            Instance = null;
        }
        private static ExpansionSave FreshState()
        {
            ExpansionSave s = new ExpansionSave();
            s.paddockLayoutVersion = MiniFarmPaddockLayout.NorthGateLayoutVersion;
            for (int i = 0; i < s.extraCells.Length; i++) s.extraCells[i] = new ExtraCell();
            for (int i = 0; i < s.animals.Length; i++) s.animals[i] = new AnimalState();
            return s;
        }
        public string ExportJson()
        {
            ConsolidatePavingStockAndPlacements();
            data.gd11bJson=MiniFarmDecorationSystem.ExportJson();
            PromotePaddockLayoutVersion(data);
            return JsonUtility.ToJson(data);
        }
        // Migration: old garden paving stock and placed stones become world
        // paving in-memory. Both K and the saved nested decoration JSON then agree.
        // No user Save file changes until F5 is explicitly used.
        private void ConsolidatePavingStockAndPlacements()
        {
            if(data==null || data.decorStock==null)return;
            if(data.decorStock[5]>0)
            {
                int transferred=MiniFarmDecorationSystem.AbsorbLegacyPavingStock(data.decorStock[5]);
                data.decorStock[5]-=transferred;
            }
            if(data.decorations==null)return;
            for(int i=data.decorations.Count-1;i>=0;i--)
            {
                GardenDecor item=data.decorations[i];
                if(item.kind==5 && MiniFarmDecorationSystem.AbsorbLegacyPavingCell(item.x,item.y))
                    data.decorations.RemoveAt(i);
            }
        }
        public void ImportJson(string json)
        {
            // Old save files may lack the expansion JSON: start expansion fresh, never
            // invalidate or overwrite gold, crops, clock, old slots or old V4 saves.
            if (string.IsNullOrEmpty(json))
            {
                pendingLegacyGateNotice=false;
                data=FreshState();
                MiniFarmDecorationSystem.RestoreFromJson(null);
                BindScene();
                return;
            }
            ExpansionSave parsed = ParseValidatedSnapshot(json);
            data = parsed;
            MiniFarmDecorationSystem.RestoreFromJson(parsed.gd11bJson);
            ConsolidatePavingStockAndPlacements();
            BindScene();
            // Farming posts its load-success toast after this method returns.
            // Queue this notice once instead of letting that toast overwrite it.
            pendingLegacyGateNotice=CountLegacyHayAtNorthGate(data)>0;
        }
        /// <summary>Validate an isolated save snapshot without changing the running
        /// farm, Scene, inventory or save files. Shared by the save import and validation routines.</summary>
        public static void ValidateImportSnapshotJson(string json)
        {
            if (!string.IsNullOrEmpty(json)) ParseValidatedSnapshot(json);
        }

        private static ExpansionSave ParseValidatedSnapshot(string json)
        {
            ExpansionSave parsed = JsonUtility.FromJson<ExpansionSave>(json);
            if (parsed == null || (parsed.version != 1 && parsed.version != 2) ||
                parsed.paddockLayoutVersion < 0 ||
                parsed.paddockLayoutVersion > MiniFarmPaddockLayout.NorthGateLayoutVersion || parsed.unlocked == null ||
                parsed.unlocked.Length != 9 || parsed.placed == null ||
                (parsed.placed.Length != 7 && parsed.placed.Length != 8) ||
                parsed.placeX == null || parsed.placeX.Length != parsed.placed.Length ||
                parsed.placeY == null || parsed.placeY.Length != parsed.placed.Length ||
                parsed.extraCells == null || parsed.extraCells.Length != 36 ||
                parsed.clearedIds == null || parsed.clearedIds.Count > MaximumClearedObstacles ||
                parsed.warehouseLevel < 1 || parsed.warehouseLevel > 5 ||
                parsed.wood < 0 || parsed.stone < 0 || parsed.nails < 0 ||
                // Legacy saves may legitimately exceed the NEW shared volume limit.
                // Never delete stored items; block acquiring more until room is freed.
                parsed.wood > 100000 || parsed.stone > 100000 || parsed.nails > 100000 ||
                parsed.shovelUses < 0 || parsed.axeUses < 0 || parsed.rockCharges < 0 ||
                parsed.rodUses < 0 || parsed.lastPavilionRestDay < 0 || parsed.totalFishCaught < 0 ||
                parsed.clearedCount < 0 || parsed.clearedCount > MaximumClearedObstacles)
                throw new ArgumentException("Du lieu khai hoang khong hop le.");
            foreach (ExtraCell c in parsed.extraCells)
                if (c == null || c.crop < 0 || c.crop > 2 || c.growth < 0 || c.growth > 3)
                    throw new ArgumentException("Du lieu ruong mo rong khong hop le.");
            // Backwards-compatible upgrade: old 7-slot JSON adds an unused pavilion slot.
            if (parsed.placed.Length == 7)
            {
                Array.Resize(ref parsed.placed, 8);
                Array.Resize(ref parsed.placeX, 8);
                Array.Resize(ref parsed.placeY, 8);
            }
            // Older slots had no animal state; migrate non-destructively.
            if (parsed.animals == null)
                parsed.animals = FreshState().animals;
            if (parsed.animals.Length != 4)
                throw new ArgumentException("Du lieu khu chan nuoi khong hop le.");
            for (int i = 0; i < parsed.animals.Length; i++)
            {
                if (parsed.animals[i] == null) parsed.animals[i] = new AnimalState();
                AnimalState pen = parsed.animals[i];
                if (pen.kind < 0 || pen.kind > 2 || pen.fedDays < 0 || pen.fedDays > 100000 ||
                    pen.storedProduct < 0 || pen.storedProduct > 3)
                    throw new ArgumentException("Du lieu vat nuoi khong hop le.");
                if (pen.residents == null) pen.residents = new List<AnimalUnit>();
                if (parsed.version == 1 && pen.residents.Count == 0 && pen.kind != 0)
                    pen.residents.Add(new AnimalUnit {
                        kind = pen.kind, fed = pen.fed,
                        fedDays = pen.fedDays, storedProduct = pen.storedProduct
                    });
                if (pen.level < 1) pen.level = 1;
                if (pen.level > 5 || pen.residents.Count > 80 ||
                    (!parsed.placed[i + 3] && pen.residents.Count > 0))
                    throw new ArgumentException("Trang thai chuong khong hop le.");
                int occupied = 0;
                foreach (AnimalUnit unit in pen.residents)
                {
                    if (unit == null || unit.kind < 1 || unit.kind > 2 ||
                        unit.fedDays < 0 || unit.fedDays > 100000 ||
                        unit.storedProduct < 0 || unit.storedProduct > 3)
                        throw new ArgumentException("Thong tin ga/bo khong hop le.");
                    occupied += AnimalCost(unit.kind);
                }
                if (occupied > PenCapacity[pen.level])
                    throw new ArgumentException("So vat nuoi vuot suc chua chuong.");
                pen.focus = Mathf.Clamp(pen.focus, 0, Mathf.Max(0, pen.residents.Count - 1));
            }
            if (parsed.orchardTrees == null) parsed.orchardTrees = new List<OrchardTree>();
            if (parsed.orchardTrees.Count > 12)
                throw new ArgumentException("Vườn cây ăn quả vượt quá 12 vị trí.");
            HashSet<string> orchardPositions = new HashSet<string>();
            foreach (OrchardTree tree in parsed.orchardTrees)
            {
                if (tree == null || tree.kind < 0 || tree.kind > 2 || tree.growth < 0 ||
                    tree.growth > 4 || tree.regrowth < 0 || tree.regrowth > 10 ||
                    tree.x < -15 || tree.x > 32 || tree.y < -14 || tree.y > 15 ||
                    !orchardPositions.Add(tree.x + ":" + tree.y))
                    throw new ArgumentException("Dữ liệu cây ăn quả không hợp lệ.");
            }
            // Additive migration: older JSON may omit decoration fields.
            if (parsed.decorStock == null) parsed.decorStock = new int[6];
            if (parsed.decorations == null) parsed.decorations = new List<GardenDecor>();
            if (parsed.decorStock.Length != 6 || parsed.decorations.Count > DecorLimit)
                throw new ArgumentException("Du lieu trang tri khong hop le.");
            for (int t = 0; t < 6; t++)
                if (parsed.decorStock[t] < 0 || parsed.decorStock[t] > 999)
                    throw new ArgumentException("Kho trang tri khong hop le.");
            List<GardenDecor> checkedDecor = new List<GardenDecor>();
            foreach (GardenDecor decor in parsed.decorations)
            {
                if (decor == null || decor.kind < 0 || decor.kind >= DecorNames.Length ||
                    decor.x < -16 || decor.y < -15 || decor.x > 33 || decor.y > 16 ||
                    ((decor.x < -15 || decor.y < -14) && !MiniFarmDecorationVisual.ContactInMap(
                        LegacyContact(decor.kind,decor.x,decor.y,decor.fineX,decor.fineY))))
                    throw new ArgumentException("Vi tri trang tri luu khong hop le.");
                if (LegacyFineOffset(decor.kind,decor.fineX,decor.fineY)!=new Vector2Int(decor.fineX,decor.fineY))
                    throw new ArgumentException("Do lech trang tri khong hop le.");
                Rect area=LegacyContact(decor.kind,decor.x,decor.y,decor.fineX,decor.fineY);
                foreach(GardenDecor previous in checkedDecor)
                    if(MiniFarmDecorationVisual.ContactsOverlap(area,
                        LegacyContact(previous.kind,previous.x,previous.y,previous.fineX,previous.fineY)))
                        throw new ArgumentException("Hai vat trang tri de len nhau.");
                checkedDecor.Add(decor);
            }
            // merge old 4 small coops into ONE main barn. Nothing is discarded.
            NormalizeSingleBarn(parsed);
            parsed.version = 2;
            // Validate placements before changing current state.
            for (int i = 0; i < parsed.placed.Length; i++)
            {
                // Accept the 2x2 pen footprint of older saves. Such a pen may need
                // relocating if its NEW 4x3 artwork now approaches the boundary.
                bool oldPenFits = i >= 3 && i < 7 && parsed.placeX[i] >= -15 &&
                    parsed.placeY[i] >= -14 && parsed.placeX[i] + 2 <= 33 &&
                    parsed.placeY[i] + 2 <= 16;
                if (parsed.placed[i] && !PlacementInBounds(i, parsed.placeX[i], parsed.placeY[i]) &&
                    !oldPenFits)
                    throw new ArgumentException("Vi tri khu da dat nam ngoai ban do.");
            }
            MiniFarmDecorationSystem.ValidateJson(parsed.gd11bJson);
            ValidatePaddockHaySnapshot(parsed);
            return parsed;
        }

        private static void ValidatePaddockHaySnapshot(ExpansionSave snapshot)
        {
            if (!snapshot.placed[3] || string.IsNullOrEmpty(snapshot.gd11bJson)) return;
            var decor = JsonUtility.FromJson<MiniFarmDecorationSystem.State>(snapshot.gd11bJson);
            foreach (MiniFarmDecorationSystem.Placement item in decor.placed)
            {
                if (!MiniFarmPaddockLayout.IsHay(item.kind)) continue;
                int width = MiniFarmDecorationVisual.Width(item.kind);
                int height = MiniFarmDecorationVisual.Height(item.kind);
                if (!MiniFarmPaddockLayout.OverlapsPen(item.x,item.y,width,height,
                    snapshot.placeX[3],snapshot.placeY[3])) continue;
                bool northSafe = MiniFarmPaddockLayout.CanPlaceHay(
                    item.kind,item.x,item.y,snapshot.placeX[3],snapshot.placeY[3]);
                bool retainedLegacy = snapshot.paddockLayoutVersion == 0 &&
                    MiniFarmPaddockLayout.CanPlaceLegacyHay(
                        item.kind,item.x,item.y,snapshot.placeX[3],snapshot.placeY[3]);
                if (!snapshot.unlocked[5] || (!northSafe && !retainedLegacy))
                    throw new ArgumentException("Rơm trong chuồng nằm trên nhà, hàng rào hoặc lối cổng.");
                // The exception cannot bypass a crop plot, pavilion, orchard or
                // older garden decoration in a hand-edited/legacy snapshot.
                for (int slot = 0; slot < snapshot.placed.Length; slot++)
                    if (slot != 3 && snapshot.placed[slot] && OverlapRect(item.x,item.y,width,height,
                        snapshot.placeX[slot],snapshot.placeY[slot],SiteWidth(slot),SiteHeight(slot)))
                        throw new ArgumentException("Rơm trong chuồng chồng lên khu khác.");
                foreach (OrchardTree tree in snapshot.orchardTrees)
                    if (OverlapRect(item.x,item.y,width,height,tree.x,tree.y,1,1))
                        throw new ArgumentException("Rơm trong chuồng chồng lên cây ăn quả.");
                foreach (GardenDecor oldDecor in snapshot.decorations)
                    if (MiniFarmDecorationVisual.ContactsOverlap(new Rect(item.x,item.y,width,height),
                        LegacyContact(oldDecor.kind,oldDecor.x,oldDecor.y,oldDecor.fineX,oldDecor.fineY)))
                        throw new ArgumentException("Rơm trong chuồng chồng lên trang trí cũ.");
            }
        }

        // Legacy hay is grandfathered only while it still occupies the new north
        // corridor. Mixed old/new yard placements remain loadable during that
        // transition. Once the corridor is clear, future saves use the strict rule.
        private static int CountLegacyHayAtNorthGate(ExpansionSave snapshot)
        {
            if(snapshot==null || !snapshot.placed[3] || string.IsNullOrEmpty(snapshot.gd11bJson)) return 0;
            var decor=JsonUtility.FromJson<MiniFarmDecorationSystem.State>(snapshot.gd11bJson);
            int count=0;
            if(decor==null || decor.placed==null) return 0;
            foreach(var item in decor.placed)
                if(item!=null && MiniFarmPaddockLayout.IsHay(item.kind) &&
                    MiniFarmPaddockLayout.OverlapsPen(item.x,item.y,
                        MiniFarmDecorationVisual.Width(item.kind),MiniFarmDecorationVisual.Height(item.kind),
                        snapshot.placeX[3],snapshot.placeY[3]) &&
                    !MiniFarmPaddockLayout.CanPlaceHay(item.kind,item.x,item.y,
                        snapshot.placeX[3],snapshot.placeY[3])) count++;
            return count;
        }

        private static void PromotePaddockLayoutVersion(ExpansionSave snapshot)
        {
            if(CountLegacyHayAtNorthGate(snapshot)==0)
                snapshot.paddockLayoutVersion=MiniFarmPaddockLayout.NorthGateLayoutVersion;
        }

        /// <summary>
        /// Migrates older four-pen saves into one facility, retaining every cow,
        /// chicken, feed timer and uncollected product. Changes only in-memory data
        /// until the player explicitly saves with F5.
        /// </summary>
        private static void NormalizeSingleBarn(ExpansionSave save)
        {
            bool permit = false;
            bool placed = false;
            int first = -1;
            int maxLevel = 1;
            for (int i = 0; i < 4; i++)
            {
                permit |= save.unlocked[i + 5];
                if (save.placed[i + 3] && first < 0) first = i;
                placed |= save.placed[i + 3];
                maxLevel = Mathf.Max(maxLevel, save.animals[i].level);
            }
            if (permit) save.unlocked[5] = true;
            AnimalState primary = save.animals[0];
            for (int i = 1; i < 4; i++)
            {
                AnimalState source = save.animals[i];
                foreach (AnimalUnit resident in source.residents)
                    primary.residents.Add(resident);
                source.residents.Clear();
                source.focus = 0;
                save.placed[i + 3] = false;
            }
            if (primary.residents.Count > 80)
                throw new ArgumentException("Qua 80 vat nuoi, khong duoc phep tu dong chuyen Save.");
            // Respect upgrades already purchased for any former pen.
            primary.level = maxLevel;
            while (primary.level < 5 && PenUsed(primary) > PenCapacity[primary.level])
                primary.level++;
            if (PenUsed(primary) > PenCapacity[5])
                throw new ArgumentException("So luong vat nuoi vuot suc chua cho phep; Save cu giu nguyen.");
            if (placed && first >= 0)
            {
                save.placeX[3] = save.placeX[first + 3];
                save.placeY[3] = save.placeY[first + 3];
                save.placed[3] = true;
                save.unlocked[5] = true;
            }
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CloseMenus();
            BindScene();
        }
        private void BindScene()
        {
            CancelPreview();
            CancelDecorPreview();
            player = FindFirstObjectByType<MiniFarmPlayerController>();
            if (!OnFarm)
            {
                shopPoint = warehousePoint = dockPoint = null;
                originalPlot = null;
                extraPlotTiles = null;
                visualRoot = null;
                cropVisuals = tilledVisuals = siteVisuals = siteRoofs = animalVisuals = null;
                paddockRoot = null;
                decorRoot = null;
                canopyRenderer = null;
                return;
            }
            shopPoint = SpotOnObject("Shop_Visual");
            warehousePoint = SpotOnObject("Warehouse_Visual");
            dockPoint = FindPoint("Dock_Visual");
            GameObject canopy = GameObject.Find("Canopy_Visual");
            canopyRenderer = canopy != null ? canopy.GetComponent<SpriteRenderer>() : null;
            GameObject existing = GameObject.Find("FarmPlot_Visual");
            originalPlot = existing != null ? existing.GetComponent<Tilemap>() : null;
            // observedDay is initialized in Update; never use the pre-load clock here.
            ApplyClearedSceneObjects();
            BuildExpansionVisuals();
        }
        private static Transform FindPoint(string objectName)
        {
            GameObject obj = GameObject.Find(objectName);
            return obj != null ? obj.transform : null;
        }
        private static Transform SpotOnObject(string name)
        {
            GameObject obj = GameObject.Find(name);
            if (obj == null) return null;
            MiniFarmInteractionSpot[] spots = obj.GetComponentsInChildren<MiniFarmInteractionSpot>(true);
            return spots.Length > 0 ? spots[0].transform : obj.transform;
        }
        private void ApplyClearedSceneObjects()
        {
            if (!OnFarm) return;
            HashSet<string> cleared = new HashSet<string>(data.clearedIds);
            foreach (MiniFarmClearable c in FindObjectsByType<MiniFarmClearable>(FindObjectsInactive.Include,
                         FindObjectsSortMode.None))
                if (c != null) c.SetCleared(cleared.Contains(c.PersistentId));
        }
        private static GameObject FindSceneObjectEvenIfInactive(string name)
        {
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include,
                FindObjectsSortMode.None))
                if (t != null && t.name == name && t.gameObject.scene.name == "MainFarm")
                    return t.gameObject;
            return null;
        }
        private bool IsNear(Transform target, float distance = 2.3f)
        {
            return player != null && target != null &&
                Vector2.Distance(player.transform.position, target.position) <= distance;
        }
        private void Update()
        {
            if (Instance != this) return;
            if (MiniFarmDecorationSystem.BlockOldInput) return;
            if (MiniFarmGameMenu.IsPaused) return;
            MiniFarmGameClock clock = MiniFarmGameClock.Instance;
            if (clock != null)
            {
                if (data.observedDay <= 0) data.observedDay = clock.Day;
                if (clock.Day > data.observedDay)
                {
                    int days = Mathf.Min(40, clock.Day - data.observedDay);
                    for (int day = 0; day < days; day++)
                        {
                            foreach (ExtraCell c in data.extraCells)
                            {
                                if (c.crop != 0 && c.watered && !Ready(c)) c.growth++;
                                c.watered = false;
                            }
                            // only a watered tree advances. Mature trees regrow fruit
                            // every two watered days; harvesting does NOT remove the tree.
                            foreach (OrchardTree tree in data.orchardTrees)
                            {
                                if (tree.kind > 0 && !tree.stump && tree.watered)
                                {
                                    int matureDays = tree.kind == 1 ? 3 : 4;
                                    if (tree.growth < matureDays)
                                    {
                                        tree.growth++;
                                        if (tree.growth >= matureDays) tree.fruitReady = true;
                                    }
                                    else if (!tree.fruitReady)
                                    {
                                        tree.regrowth++;
                                        if (tree.regrowth >= 2) { tree.fruitReady = true; tree.regrowth = 0; }
                                    }
                                }
                                tree.watered = false;
                            }
                            for (int a = 0; a < 4; a++)
                            {
                                foreach (AnimalUnit unit in data.animals[a].residents)
                                {
                                    if (unit.fed)
                                    {
                                        unit.fedDays++;
                                        int need = unit.kind == 1 ? 1 : 2;
                                        if (unit.fedDays >= need && unit.storedProduct < 3)
                                        { unit.storedProduct++; unit.fedDays = 0; }
                                    }
                                    unit.fed = false;
                                }
                            }
                        }
                    data.observedDay = clock.Day;
                    DrawExtraFarm();
                }
                if (clock.Day < data.observedDay) data.observedDay = clock.Day;
            }
            if (!OnFarm) return;
            UpdateCoverVisibility();
            if (!Application.isFocused) return;
            if (Farm != null && Farm.IsModalOpen) return;
            if(pendingLegacyGateNotice && !AnyMenu && !IsPlacementMode &&
                Time.unscaledTime>=announcementUntil)
            {
                pendingLegacyGateNotice=false;
                Notice("Cổng chuồng đã chuyển lên phía trên. Rơm cũ ở lối cổng vẫn được giữ; đến gần, nhấn Shift+M để di chuyển hoặc Shift+Backspace để thu hồi.");
            }
            Keyboard k = Keyboard.current;
            if (k == null) return;
#if UNITY_EDITOR
            if (k.f10Key.wasPressedThisFrame && Farm != null)
            {
                Farm.CreditGold(15000); // QA only; excluded from release builds.
                Notice("THỬ NGHIỆM: +15.000 xu (Editor). Không dùng khi nghiệm thu cân bằng kinh tế.");
                return;
            }
#endif
            // Farming can close its own Bag/Save modal earlier this frame. Never
            // interpret that exact same E press as a fresh world interaction.
            if (k.eKey.wasPressedThisFrame && Farm != null && Farm.EHandledThisFrame)
                return;
            if (AnyMenu)
            {
                if (k.escapeKey.wasPressedThisFrame || menuDecor && k.kKey.wasPressedThisFrame)
                { CloseMenus(); return; }
                // A freshly opened modal must survive the opening E keystroke.
                if (k.eKey.wasPressedThisFrame && openedMenuFrame == Time.frameCount)
                    return;
                if (menuFishing)
                {
                    FishingPhase phaseAtKeyStart = fishingPhase;
                    // E is contextual: cast, hook on bite, and close after a result.
                    // E during Waiting is ignored so a premature press cannot close
                    // the minigame and silently consume bait/rod uses.
                    UpdateFishingBite(k);
                    if (k.eKey.wasPressedThisFrame)
                    {
                        handledEFrame = Time.frameCount;
                        if (phaseAtKeyStart == FishingPhase.Idle) StartFishingCast();
                        else if (phaseAtKeyStart == FishingPhase.Result) CloseMenus();
                    }
                }
                else if (k.eKey.wasPressedThisFrame)
                {
                    handledEFrame = Time.frameCount;
                    CloseMenus();
                }
                return;
            }
            if (decorPreviewMode)
            {
                if (k.escapeKey.wasPressedThisFrame || k.kKey.wasPressedThisFrame)
                { CancelDecorPreview(); Notice("Đã hủy xem trước trang trí."); return; }
                UpdateDecorPreview();
                Mouse mouse = Mouse.current;
                if ((mouse != null && mouse.leftButton.wasPressedThisFrame) ||
                    k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                    ConfirmDecorPreview();
                return;
            }
            if (placementMode)
            {
                if (k.escapeKey.wasPressedThisFrame) { CancelPreview(); Notice("Đã hủy chọn vị trí."); return; }
                UpdatePreviewPosition();
                Mouse mouse = Mouse.current;
                if (k.pKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame ||
                    k.numpadEnterKey.wasPressedThisFrame ||
                    (mouse != null && mouse.leftButton.wasPressedThisFrame))
                    ConfirmPreview();
                return;
            }
            if (orchardPreviewMode)
            {
                if (k.escapeKey.wasPressedThisFrame) { CancelOrchardPreview(); Notice("Đã hủy chọn vị trí hố."); return; }
                UpdateOrchardPreviewPosition();
                Mouse mouse = Mouse.current;
                if (k.gKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame ||
                    k.numpadEnterKey.wasPressedThisFrame ||
                    (mouse != null && mouse.leftButton.wasPressedThisFrame))
                    ConfirmOrchardPreview();
                return;
            }
            // One owner for all MainFarm world interactions.
            // Previously Farming and Expansion read the same E key in separate
            // Update methods. The order could suppress Shop/Warehouse or cast
            // on the SAME press that opened the fishing dialog.
            if (k.eKey.wasPressedThisFrame)
            {
                if (HandleSecondaryE())
                {
                    handledEFrame = Time.frameCount;
                    return;
                }
                if (IsNear(shopPoint, 3.0f))
                {
                    OpenUnifiedShop();
                    handledEFrame = Time.frameCount;
                    return;
                }
                return;
            }
            if ((k.leftShiftKey.isPressed || k.rightShiftKey.isPressed) &&
                (k.kKey.wasPressedThisFrame || k.mKey.wasPressedThisFrame ||
                 k.backspaceKey.wasPressedThisFrame))
            {
                if (k.kKey.wasPressedThisFrame) OpenUnifiedDecorMenu();
                return;
            }
            if (k.hKey.wasPressedThisFrame) { showHelp = !showHelp; return; }
            if (k.kKey.wasPressedThisFrame)
            {
                OpenUnifiedDecorMenu();
                return;
            }
            if (k.mKey.wasPressedThisFrame && NearestDecorIndex(2.6f) >= 0)
            { StartDecorPreview(true); return; }
            if (k.backspaceKey.wasPressedThisFrame && NearestDecorIndex(2.6f) >= 0)
            { ReclaimNearestDecor(); return; }
            if (k.uKey.wasPressedThisFrame)
            { Notice("Giấy phép ruộng và khu thú hiện bán trong Shop (E)."); return; }
            // vegetable and orchard share the same 1-4 / F actions.
            // Q selects all 4 seeds/saplings; Tab selects the clearing tool and G
            // clears obstacles, digs a fruit-tree pit, chops orchard trees, or uproots stumps.
            if (k.tabKey.wasPressedThisFrame)
            {
                data.selectedTool = (data.selectedTool + 1) % 3;
                Notice("Công cụ: " + ToolNames[data.selectedTool] + " • G để sử dụng.");
            }
            if (k.gKey.wasPressedThisFrame) {
                if (MiniFarmDecorationSystem.TryToolG()) return;
                HandleUnifiedToolG();
            }
            if (k.jKey.wasPressedThisFrame)
            {
                // Three fields + one barn + rest pavilion. Old coop slots are retired.
                selectedPlacement = selectedPlacement == 0 ? 1 :
                    selectedPlacement == 1 ? 2 :
                    selectedPlacement == 2 ? 3 :
                    selectedPlacement == 3 ? 7 : 0;
                Notice("Đã chọn " + SiteName(selectedPlacement) + ". P: đặt | M: di dời.");
            }
            if (k.pKey.wasPressedThisFrame) BeginPreview(false);
            if (k.mKey.wasPressedThisFrame) BeginPreview(true);
        }
        private void BlockMovement(bool shouldBlock)
        {
            if (player != null) player.SetInputBlocked(shouldBlock);
        }
        private OrchardTree NearestOrchard(float maxDistance = 2.2f)
        {
            if (player == null || data.orchardTrees == null) return null;
            OrchardTree nearest = null;
            float best = maxDistance * maxDistance;
            foreach (OrchardTree tree in data.orchardTrees)
            {
                Vector2 point = new Vector2(tree.x + .5f, tree.y + .5f);
                float distance = ((Vector2)player.transform.position - point).sqrMagnitude;
                if (distance < best) { best = distance; nearest = tree; }
            }
            return nearest;
        }

        private bool OrchardSpotValid(int x, int y, out string reason)
        {
            reason = "";
            if (x < -14 || x > 31 || y < -13 || y > 14)
            { reason = "Ngoài vùng trồng cây cho phép."; return false; }
            Tilemap ground = GameObject.Find("Ground")?.GetComponent<Tilemap>();
            if (ground == null || !MiniFarmPlacementGrid.HasGroundForCell(ground, x, y))
            { reason = "Chỉ được trồng trên đất cỏ."; return false; }
            if (originalPlot != null && MiniFarmPlacementGrid.OverlapsCell(originalPlot, x, y))
            { reason = "Không trồng cây trong ô ruộng chính."; return false; }
            if(HasStandardDecorationInRect(new Rect(x,y,1,1)) ||
                MiniFarmDecorationSystem.HasPurchasedSolidDecorationInArea(x,y,1,1))
            {reason="Di dời hoặc thu hồi đồ trang trí trước khi đào.";return false;}
            // Different orchard cells may touch. Only an IDENTICAL cell is forbidden.
            // Existing tree canopies may visually overlap when planted side by side.
            foreach (OrchardTree tree in data.orchardTrees)
                if (tree.x == x && tree.y == y)
                { reason = "Ô này đã có hố hoặc cây. Chọn ô khác."; return false; }
            if (extraPlotTiles != null && MiniFarmPlacementGrid.OverlapsCell(extraPlotTiles, x, y))
            { reason = "Không đặt hố đè ruộng phụ."; return false; }
            foreach (int zone in new [] { 0, 1, 2, 3, 7 })
                if (data.placed[zone] && x >= data.placeX[zone] - 1 &&
                    x <= data.placeX[zone] + SiteWidth(zone) + 1 &&
                    y >= data.placeY[zone] - 1 &&
                    y <= data.placeY[zone] + SiteHeight(zone) + 1)
                { reason = "Quá gần khu đã đặt."; return false; }
            foreach (Tilemap path in FindObjectsByType<Tilemap>(FindObjectsSortMode.None))
                if ((path.name == "Paths" || path.name == "Paving" || path.name.StartsWith("Path_")) &&
                    MiniFarmPlacementGrid.OverlapsCell(path, x, y))
                { reason = "Không trồng lên đường đi."; return false; }
            foreach (MiniFarmClearable obj in FindObjectsByType<MiniFarmClearable>(FindObjectsSortMode.None))
                if (obj != null && obj.gameObject.activeInHierarchy &&
                    !MiniFarmDecorationVisual.IsGroundCoverObject(obj) &&
                    Vector2.Distance(obj.transform.position, new Vector2(x + .5f, y + .5f)) < .68f)
                { reason = "Dọn vật cản trước khi đào."; return false; }
            Vector2 center = new Vector2(x + .5f, y + .5f);
            foreach (Collider2D hit in Physics2D.OverlapCircleAll(center, .55f))
            {
                if (hit == null || hit.isTrigger || !hit.gameObject.activeInHierarchy) continue;
                if (player != null && (hit.transform == player.transform || hit.transform.IsChildOf(player.transform)))
                    continue;
                if (visualRoot != null && hit.transform.IsChildOf(visualRoot)) continue;
                if (hit.name == "Ground" || hit is TilemapCollider2D && hit.GetComponent<Tilemap>() == ground)
                    continue;
                reason = "Bị công trình, hàng rào hoặc mặt nước chắn."; return false;
            }
            foreach (string name in new [] { "House_Visual", "Shop_Visual", "Warehouse_Visual",
                "Well_Visual", "Dock_Visual", "Canopy_Visual" })
            {
                GameObject obj = FindSceneObjectEvenIfInactive(name);
                if (obj != null && obj.activeInHierarchy &&
                    Vector2.Distance(obj.transform.position, center) < 2.8f)
                { reason = "Quá gần công trình."; return false; }
            }
            return true;
        }


        private void RemoveOrchardStump(OrchardTree tree)
        {
            if (data.shovelUses < 1) { Notice("Hết lượt xẻng. Mua tại Shop."); return; }
            if (!TryEnergy(3f)) return;
            data.shovelUses--;
            data.orchardTrees.Remove(tree);
            DrawOrchard();
            MiniFarmAudioSystem.Play("dig");
            Notice("Đã đào gốc cây. Xẻng + G để chọn hố mới.");
        }

        // Green/red ONE-cell preview, independent from the large-building J/P/M preview.
        private void BeginOrchardPreview()
        {
            if (player == null || originalPlot == null || AnyMenu || placementMode) return;
            if (data.shovelUses < 1) { Notice("Bạn cần xẻng có lượt sử dụng để đào hố."); return; }
            if (data.orchardTrees.Count >= 12) { Notice("Vườn cây đã đủ 12 vị trí."); return; }
            CancelOrchardPreview();
            orchardPreviewMode = true;
            Vector3Int start = MiniFarmPlacementGrid.CellFromWorld(player.transform.position + Vector3.up * 1.25f);
            orchardPreviewX = start.x;
            orchardPreviewY = start.y;
            orchardPreviewTexture = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            orchardPreviewTexture.filterMode = FilterMode.Point;
            orchardPreviewTexture.wrapMode = TextureWrapMode.Clamp;
            for (int py = 0; py < 16; py++)
                for (int px = 0; px < 16; px++)
                    orchardPreviewTexture.SetPixel(px, py,
                        px < 2 || px >= 14 || py < 2 || py >= 14 ?
                        Color.white : new Color(1f, 1f, 1f, .30f));
            orchardPreviewTexture.Apply();
            orchardPreviewSprite = Sprite.Create(orchardPreviewTexture,
                new Rect(0, 0, 16, 16), new Vector2(.5f, .5f), 16f);
            orchardPreviewObject = new GameObject("OrchardPit_Preview");
            MiniFarmRuntimeHierarchy.Attach(orchardPreviewObject, SceneManager.GetActiveScene());
            orchardPreviewRenderer = orchardPreviewObject.AddComponent<SpriteRenderer>();
            orchardPreviewRenderer.sprite = orchardPreviewSprite;
            orchardPreviewRenderer.sortingOrder = 250;
            DrawOrchardPreview();
            Notice("Di chuột chọn hố: xanh = hợp lệ. Click/G/Enter: đào; Esc: hủy.");
        }

        private void UpdateOrchardPreviewPosition()
        {
            if (originalPlot == null || Camera.main == null || Mouse.current == null) return;
            Vector2 screen = Mouse.current.position.ReadValue();
            if (screen.x < 0 || screen.x >= Screen.width || screen.y < 0 || screen.y >= Screen.height)
                return;
            if (Mouse.current.delta.ReadValue().sqrMagnitude >= .01f)
            {
                Vector3 world = Camera.main.ScreenToWorldPoint(new Vector3(screen.x, screen.y,
                    -Camera.main.transform.position.z));
                Vector3Int cell = MiniFarmPlacementGrid.CellFromWorld(world);
                if (cell.x != orchardPreviewX || cell.y != orchardPreviewY)
                {
                    orchardPreviewX = cell.x;
                    orchardPreviewY = cell.y;
                    DrawOrchardPreview();
                }
            }
        }

        private void DrawOrchardPreview()
        {
            if (orchardPreviewRenderer == null || originalPlot == null) return;
            orchardPreviewValid = OrchardSpotValid(orchardPreviewX, orchardPreviewY,
                out orchardPreviewReason);
            orchardPreviewObject.transform.position = MiniFarmPlacementGrid.CellCenter(orchardPreviewX, orchardPreviewY);
            orchardPreviewRenderer.color = orchardPreviewValid ?
                new Color(.24f, 1f, .42f, .75f) : new Color(1f, .25f, .23f, .82f);
        }

        private void ConfirmOrchardPreview()
        {
            // Validate again when clicked, because the world may change during preview.
            if (!orchardPreviewMode) return;
            if (!OrchardSpotValid(orchardPreviewX, orchardPreviewY, out string reason))
            { DrawOrchardPreview(); Notice(reason); return; }
            if (data.shovelUses < 1) { Notice("Hết lượt xẻng."); CancelOrchardPreview(); return; }
            if (data.orchardTrees.Count >= 12) { Notice("Đã đủ 12 hố/cây."); CancelOrchardPreview(); return; }
            if (player == null || Vector2.Distance(player.transform.position,
                new Vector2(orchardPreviewX + .5f, orchardPreviewY + .5f)) > 3.2f)
            { Notice("Đứng lại gần vị trí hố để đào (tối đa 3,2 ô)."); return; }
            if (!TryEnergy(3f)) return;
            data.shovelUses--;
            data.orchardTrees.Add(new OrchardTree { x = orchardPreviewX, y = orchardPreviewY });
            orchardConfirmationFrame = Time.frameCount;
            CancelOrchardPreview();
            DrawOrchard();
            MiniFarmAudioSystem.Play("dig");
            Notice("Đã đào hố. Q chọn táo/cam, nhấn 2 + F để trồng.");
        }

        private void CancelOrchardPreview()
        {
            orchardPreviewMode = false;
            if (orchardPreviewObject != null) Destroy(orchardPreviewObject);
            if (orchardPreviewSprite != null) Destroy(orchardPreviewSprite);
            if (orchardPreviewTexture != null) Destroy(orchardPreviewTexture);
            orchardPreviewObject = null;
            orchardPreviewRenderer = null;
            orchardPreviewSprite = null;
            orchardPreviewTexture = null;
        }

        private void PlantOrchard()
        {
            OrchardTree near = NearestOrchard();
            if (near == null || near.kind != 0 || near.stump)
            { Notice("Đứng gần hố trống; 2 + F để trồng cây."); return; }
            string id = orchardSelected == 1 ? "sapling_apple" : "sapling_orange";
            if (Farm == null || Farm.ItemCount(id) < 1)
            { Notice("Thiếu " + MiniFarmFarmGameplay.ItemDisplayName(id) + ". Mua trong Shop > Cây quả."); return; }
            if (Energy == null || Energy.Energy < 2f) { Notice("Không đủ năng lượng để trồng."); return; }
            if (!Farm.TryConsumeItem(id, 1)) return;
            if (!TryEnergy(2f)) { Farm.TryAwardItem(id, 1); return; }
            near.kind = orchardSelected;
            near.watered = false;
            near.growth = 0;
            DrawOrchard();
            MiniFarmAudioSystem.Play("seed");
            Notice("Đã trồng cây " + (orchardSelected == 1 ? "táo" : "cam") + ". 3+F tưới, 4+F hái quả.");
        }

        private void TendOrHarvestOrchard()
        {
            OrchardTree near = NearestOrchard();
            if (near == null || near.kind == 0 || near.stump)
            { Notice("Đứng gần cây ăn quả đã trồng."); return; }
            if (near.fruitReady)
            {
                string id = near.kind == 1 ? "apple" : "orange";
                if (Farm == null || !Farm.CanReceiveItem(id, 2))
                { Notice("Kho thiếu chỗ cho 2 quả."); return; }
                if (Energy == null || Energy.Energy < 3f) { Notice("Không đủ 3 năng lượng."); return; }
                if (!Farm.TryAwardItem(id, 2)) return;
                if (!TryEnergy(3f)) return;
                near.fruitReady = false;
                near.regrowth = 0;
                DrawOrchard();
                MiniFarmAudioSystem.Play("harvest");
                Notice("Thu hoạch +2 " + MiniFarmFarmGameplay.ItemDisplayName(id) + ". Cây sẽ tiếp tục ra quả.");
            }
            else if (!near.watered)
            {
                if (!TryEnergy(1.5f)) return;
                near.watered = true;
                DrawOrchard();
                MiniFarmAudioSystem.Play("water");
                Notice("Đã tưới cây. Cây lớn qua ngày nếu được tưới.");
            }
            else Notice("Cây đã tưới hôm nay. Chờ chuyển ngày.");
        }

        private void ChopOrchard()
        {
            OrchardTree near = NearestOrchard();
            if (near == null || near.kind == 0 || near.stump)
            { Notice("Không có cây ăn quả cần chặt gần đây."); return; }
            if (data.axeUses < 1) { Notice("Hết lượt rìu."); return; }
            if (!HasRoom(9)) { Notice("Kho không đủ chỗ cho 3 gỗ."); return; }
            if (!TryEnergy(6f)) return;
            data.axeUses--;
            data.wood += 3;
            near.kind = 0; near.stump = true;
            near.fruitReady = false; near.watered = false;
            DrawOrchard();
            MiniFarmAudioSystem.Play("chop");
            Notice("Đã chặt cây, nhận 3 gỗ. Tab chọn xẻng, nhấn G để đào gốc.");
        }

        private void DrawOrchard()
        {
            if (visualRoot == null || !OnFarm) return;
            if (orchardVisualRoot != null) Destroy(orchardVisualRoot.gameObject);
            GameObject root = new GameObject("Orchard");
            orchardVisualRoot = root.transform;
            orchardVisualRoot.SetParent(visualRoot, false);
            foreach (OrchardTree tree in data.orchardTrees)
            {
                Sprite picture = orchardPit;
                if (tree.stump) picture = orchardStump;
                else if (tree.kind > 0)
                {
                    if (tree.growth == 0) picture = orchardSeedling;
                    else if (tree.kind == 1)
                        picture = tree.fruitReady ? orchardAppleRipe : orchardAppleGreen;
                    else picture = tree.fruitReady ? orchardOrangeRipe : orchardOrangeGreen;
                }
                if (picture == null) continue;
                GameObject obj = new GameObject("Orchard_" + tree.x + "_" + tree.y);
                obj.transform.SetParent(orchardVisualRoot, false);
                obj.transform.position = new Vector3(tree.x + .5f,
                    tree.y + .5f + (tree.kind > 0 ? 1f : 0f), 0);
                SpriteRenderer sprite = obj.AddComponent<SpriteRenderer>();
                sprite.sprite = picture;
                sprite.color = tree.watered ? new Color(.86f, .95f, 1f) : Color.white;
                // Pits/stumps are on the GROUND under Player (Y-sorted 1..95).
                // Only live trees use Y-sorting for their canopy/trunk depth.
                if (tree.kind == 0) sprite.sortingOrder = -58;
                else SetGroundSorting(sprite);
                // Keep the interaction zone open at the base, but block the trunk.
                if (tree.kind > 0 && tree.growth > 0)
                {
                    BoxCollider2D collider = obj.AddComponent<BoxCollider2D>();
                    collider.size = new Vector2(.55f, .35f);
                    collider.offset = new Vector2(0f, -1.17f);
                }
            }
        }

        private void UpdateCoverVisibility()
        {
            if (player == null) return;
            // Pavilion body is kept opaque; only the roof goes translucent when
            // the player walks under the roof toward the bench.
            SpriteRenderer roof = siteRoofs != null && siteRoofs.Length > 7 ? siteRoofs[7] : null;
            SpriteRenderer bodyRenderer = siteVisuals != null && siteVisuals.Length > 7 ? siteVisuals[7] : null;
            if (roof != null && roof.enabled && bodyRenderer != null && bodyRenderer.enabled)
            {
                Vector2 p = player.transform.position - bodyRenderer.transform.position;
                bool underneath = Mathf.Abs(p.x) < 1.86f && p.y > -2.85f && p.y < .80f;
                Color c = roof.color;
                c.a = Mathf.MoveTowards(c.a, underneath ? .30f : 1f,
                    Time.unscaledDeltaTime * 4f);
                roof.color = c;
                // the pavilion body includes the bench/front rail. When the
                // player enters, draw this foreground body BEHIND the player;
                // otherwise only the feet were visible beneath the railing.
                // Return to normal Y-sort automatically on leaving the pavilion.
                if (underneath)
                {
                    SpriteRenderer actor = player.GetComponentInChildren<SpriteRenderer>();
                    if (actor != null) bodyRenderer.sortingOrder = actor.sortingOrder - 2;
                }
                else
                {
                    MiniFarmYSort2D sorter = bodyRenderer.GetComponent<MiniFarmYSort2D>();
                    if (sorter != null) sorter.ApplySorting();
                }
            }
            // Preserve the fishing shelter art. The EXISTING canopy soft-fades
            // when it overlaps the player; it never changes its collider.
            if (canopyRenderer != null && canopyRenderer.enabled)
            {
                Bounds b = canopyRenderer.bounds;
                Vector2 pos = player.transform.position;
                bool underneath = pos.x > b.min.x - .15f && pos.x < b.max.x + .15f &&
                    pos.y > b.min.y - .65f && pos.y < b.max.y + .15f;
                Color c = canopyRenderer.color;
                c.a = Mathf.MoveTowards(c.a, underneath ? .4f : 1f,
                    Time.unscaledDeltaTime * 4f);
                canopyRenderer.color = c;
            }
        }

        // one public K-menu owner, invoked by both normal and Shift+K.
        public void OpenUnifiedDecorMenu()
        {
            if(!OnFarm || AnyMenu || decorPreviewMode)return;
            menuDecor=true;
            openedMenuFrame=Time.frameCount;
            BlockMovement(true);
        }
        public void CloseUnifiedDecorMenu()
        {
            CloseMenus();
        }
        public static string LegacyDecorName(int kind)
        { return kind>=0 && kind<5?DecorNames[kind]:"?"; }
        public static int LegacyDecorPrice(int kind)
        { return kind>=0 && kind<5?DecorPrices[kind]:0; }
        public int LegacyDecorStock(int kind)
        { return data!=null && kind>=0 && kind<5?data.decorStock[kind]:0; }
        public void BuyLegacyDecor(int kind)
        { if(kind>=0 && kind<5)BuyDecor(kind); }

        private void CloseMenus()
        {
            fishingPhase = FishingPhase.Idle;
            fishingResult = "";
            openedMenuFrame = -1;
            menuShop = menuWarehouse = menuUnlock = menuAnimal = menuFishing = menuRest = menuDecor = false;
            activeAnimalSlot = -1;
            confirmSellAnimal = false;
            BlockMovement(false);
        }
        public void PostToast(string message) { Notice(message); }

        private void Notice(string message)
        {
            MiniFarmAudioSystem.NotifyFailure(message);
            announcement = message;
            announcementUntil = Time.unscaledTime + 4.7f;
        }
        private static string SiteName(int i) => i < 3 ? "Ruộng phụ " + (i + 2) :
            i < 7 ? "Chuồng chính" : "Đình nghỉ dưỡng";
        // All resources share ONE warehouse: tools, seeds, crops, products, feed, materials.
        // A tool occupies volume while remaining uses exist; no real-world explosives.
        private int ToolVolume => Mathf.CeilToInt(data.shovelUses / 9f) * 3 +
            Mathf.CeilToInt(data.axeUses / 7f) * 4 +
            Mathf.CeilToInt(data.rockCharges / 3f) * 5 +
            Mathf.CeilToInt(data.rodUses / 15f) * 4;
        private int DecorStockVolume
        {
            get
            {
                if (data == null || data.decorStock == null) return 0;
                int volume = 0;
                for (int i = 0; i < DecorVolumes.Length; i++)
                    volume += data.decorStock[i] * DecorVolumes[i];
                return volume;
            }
        }
        public int UsedSpace => MiniFarmDecorationSystem.StoredVolumeCurrent + data.wood * 3 + data.nails + ToolVolume + DecorStockVolume +
            (Farm != null ? Farm.StoredVolume : 0);
        private int Cap => WarehouseCapacity[data.warehouseLevel];
        public bool CanStoreAdditionalVolume(int volume) => volume >= 0 && (long)UsedSpace + volume <= Cap;
        private bool HasRoom(int volume) => CanStoreAdditionalVolume(volume);
        private static int AnimalCost(int kind) => kind == 2 ? 2 : 1;
        private static int PenUsed(AnimalState pen)
        {
            int n = 0;
            foreach (AnimalUnit unit in pen.residents) n += AnimalCost(unit.kind);
            return n;
        }
        private bool TryEnergy(float amount)
        {
            if (Energy != null && Energy.TrySpend(amount)) return true;
            Notice("Không đủ năng lượng. Hãy nghỉ ngơi."); return false;
        }
        private static int ToolFor(MiniFarmClearable.ObstacleKind kind)
        {
            switch (kind)
            {
                case MiniFarmClearable.ObstacleKind.Tree: return 1;
                case MiniFarmClearable.ObstacleKind.Rock: return 2;
                default: return 0;
            }
        }
        private float NearestObstacleDistanceSq()
        {
            if (player == null) return float.PositiveInfinity;
            float closest = float.PositiveInfinity;
            foreach (MiniFarmClearable c in FindObjectsByType<MiniFarmClearable>(FindObjectsSortMode.None))
            {
                if (c == null || !c.gameObject.activeInHierarchy) continue;
                float sq = ((Vector2)c.transform.position - (Vector2)player.transform.position).sqrMagnitude;
                if (sq < closest) closest = sq;
            }
            return closest;
        }

        private void HandleUnifiedToolG()
        {
            if (player == null) return;
            OrchardTree orchard = NearestOrchard();
            float orchardSq = orchard == null ? float.PositiveInfinity :
                ((Vector2)player.transform.position -
                 new Vector2(orchard.x + .5f, orchard.y + .5f)).sqrMagnitude;
            float obstacleSq = NearestObstacleDistanceSq();
            if (data.selectedTool == 0)
            {
                if (orchard != null && orchard.stump && orchardSq <= obstacleSq)
                { RemoveOrchardStump(orchard); return; }
                if (obstacleSq <= 2.1f * 2.1f) { ClearNearest(); return; }
                BeginOrchardPreview();
                return;
            }
            if (data.selectedTool == 1 && orchard != null &&
                orchard.kind > 0 && !orchard.stump && orchardSq <= obstacleSq)
            { ChopOrchard(); return; }
            ClearNearest();
        }

        private void ClearNearest()
        {
            if (player == null) return;
            MiniFarmClearable target = null;
            float best = 2.1f * 2.1f;
            foreach (MiniFarmClearable c in FindObjectsByType<MiniFarmClearable>(FindObjectsSortMode.None))
            {
                if (!c.gameObject.activeInHierarchy) continue;
                Vector2 diff = (Vector2)c.transform.position - (Vector2)player.transform.position;
                float distance = diff.sqrMagnitude;
                if (distance < best) { best = distance; target = c; }
            }
            if (target == null) { Notice("Không có vật cản gần đây."); return; }
            int required = ToolFor(target.Kind);
            if (required != data.selectedTool)
            { Notice("Cần dùng " + ToolNames[required] + ". Nhấn Tab để đổi."); return; }
            if (required == 0 && data.shovelUses < 1 || required == 1 && data.axeUses < 1 ||
                required == 2 && data.rockCharges < 1)
            { Notice("Công cụ hết lượt. Đến Shop nhấn E."); return; }
            int wood = target.Kind == MiniFarmClearable.ObstacleKind.Tree ? 3 :
                target.Kind == MiniFarmClearable.ObstacleKind.Stump ? 1 :
                target.Kind == MiniFarmClearable.ObstacleKind.Bush ? 1 : 0;
            // Rocks disappear after clearing; they do NOT drop tradable stone.
            if (wood > 0 && !HasRoom(wood * 3))
            { Notice("Kho vật liệu đã đầy. Đến kho nhấn E để nâng cấp."); return; }
            if (!TryEnergy(required == 2 ? 8f : required == 1 ? 6f : 4f)) return;
            if (required == 0) data.shovelUses--;
            else if (required == 1) data.axeUses--;
            else data.rockCharges--;
            data.wood += wood;
            data.clearedIds.Add(target.PersistentId);
            data.clearedCount++;
            target.SetCleared(true);
            MiniFarmAudioSystem.Play(required == 1 ? "chop" : required == 2 ? "rock" : "dig");
            Notice("Đã dọn chướng ngại! +" + wood + " gỗ.");
        }
        private const int BaitGold = 9;
        private const int RestGold = 55;
        private const float RestEnergy = 40f;
        private const float FishEnergy = 5f;

        private void BuyBait()
        {
            if (Farm == null) return;
            int quantity = tradeQuantity;
            if (!Farm.CanReceiveItem("fishing_bait", quantity))
            { Notice("Kho đã đầy hoặc không nhận thêm mồi."); return; }
            if (!Farm.TrySpendGold(BaitGold * quantity))
            { Notice("Không đủ xu để mua mồi."); return; }
            if (!Farm.TryAwardItem("fishing_bait", quantity))
            { Farm.CreditGold(BaitGold * quantity); Notice("Không thể thêm mồi, đã hoàn xu."); return; }
            MiniFarmAudioSystem.Play("purchase");
            Notice("Đã mua " + quantity + " mồi câu.");
        }

        private void StartFishingCast()
        {
            if (fishingPhase == FishingPhase.Waiting || fishingPhase == FishingPhase.Bite) return;
            if (Farm == null || Energy == null || !data.unlocked[0]) return;
            if (data.rodUses <= 0) { Notice("Cần câu đã hết lượt. Hãy mua cần tại Shop."); return; }
            if (Farm.ItemCount("fishing_bait") < 1) { Notice("Bạn đã hết mồi câu. Shop > Dụng cụ có bán mồi."); return; }
            if (Energy.Energy < FishEnergy) { Notice("Không đủ 5 năng lượng để thả câu."); return; }
            // Reserve enough volume for ANY of the three fish. No lost fish to a full bag.
            if (!Farm.CanReceiveItem("fish_legendary", 1))
            { Notice("Kho không đủ 3 thể tích trống. Hãy dọn kho trước khi câu."); return; }
            if (!Farm.TryConsumeItem("fishing_bait", 1))
            { Notice("Không thể sử dụng mồi. Hãy kiểm tra Túi đồ."); return; }
            if (!Energy.TrySpend(FishEnergy))
            {
                Farm.TryAwardItem("fishing_bait", 1);
                Notice("Không đủ năng lượng. Mồi đã được hoàn lại.");
                return;
            }
            data.rodUses--;
            fishingPhase = FishingPhase.Waiting;
            biteAt = Time.unscaledTime + UnityEngine.Random.Range(1.5f, 3.0f);
            fishingResult = "Đang thả câu... Quan sát thông báo cá cắn!";
            MiniFarmAudioSystem.Play("fish_cast");
            Notice("Đang thả câu... Hãy chuẩn bị nhấn E khi cá cắn.");
        }

        private void TryHookFish()
        {
            if (fishingPhase != FishingPhase.Bite) return;
            if (Time.unscaledTime > biteDeadline) { MissFishingBite(); return; }
            int roll = UnityEngine.Random.Range(0, 100);
            string fish = roll < 70 ? "fish_common" : roll < 95 ? "fish_rare" : "fish_legendary";
            if (Farm == null || !Farm.TryAwardItem(fish, 1))
            {
                fishingResult = "Không thể nhận cá vì Kho không đủ chỗ.";
                Notice(fishingResult);
            }
            else
            {
                data.totalFishCaught++;
                fishingResult = "Câu được " + MiniFarmFarmGameplay.ItemDisplayName(fish) + "!";
                MiniFarmAudioSystem.Play("fish_catch");
                Notice(fishingResult + " Cá đã được đưa vào túi đồ.");
            }
            fishingPhase = FishingPhase.Result;
        }

        private void MissFishingBite()
        {
            if (fishingPhase != FishingPhase.Bite) return;
            fishingPhase = FishingPhase.Result;
            fishingResult = "Cá đã thoát! Bạn mất một mồi và một lượt cần.";
            MiniFarmAudioSystem.Play("fish_fail");
            Notice(fishingResult);
        }

        private void UpdateFishingBite(Keyboard keyboard)
        {
            if (!menuFishing) return;
            if (fishingPhase == FishingPhase.Waiting && Time.unscaledTime >= biteAt)
            {
                fishingPhase = FishingPhase.Bite;
                biteDeadline = Time.unscaledTime + UnityEngine.Random.Range(.85f, 1.2f);
                MiniFarmAudioSystem.Play("fish_bite");
                Notice("CÁ CẮN CÂU! NHẤN E NGAY!");
            }
            if (fishingPhase != FishingPhase.Bite) return;
            if (Time.unscaledTime > biteDeadline) { MissFishingBite(); return; }
            if (keyboard != null && keyboard.eKey.wasPressedThisFrame) TryHookFish();
        }

        private void RestAtPavilion()
        {
            MiniFarmGameClock clock = MiniFarmGameClock.Instance;
            if (clock == null || Farm == null || Energy == null || !data.placed[7]) return;
            if (data.lastPavilionRestDay == clock.Day)
            { Notice("Hôm nay bạn đã nghỉ ở đình. Ngày mai hãy ghé lại."); return; }
            if (Energy.Energy >= Energy.MaxEnergy - .01f)
            { Notice("Bạn đang đầy năng lượng; không cần trả tiền nghỉ."); return; }
            if (!Farm.TrySpendGold(RestGold)) { Notice("Không đủ 55 xu để nghỉ."); return; }
            Energy.RestoreFromSave(Mathf.Min(Energy.MaxEnergy, Energy.Energy + RestEnergy), clock.Day);
            data.lastPavilionRestDay = clock.Day;
            MiniFarmAudioSystem.Play("sleep");
            Notice("Nghỉ tại đình: +40 năng lượng (tối đa 100), -55 xu.");
            CloseMenus();
        }

        private void BuyTool(int type)
        {
            if (Farm == null) return;
            int unitPrice = type == 0 ? 90 : type == 1 ? 180 : type == 2 ? 290 : 480;
            int volume = type == 0 ? 3 : type == 1 ? 4 : type == 2 ? 5 : 4;
            int qty = tradeQuantity;
            if (!HasRoom(volume * qty)) { Notice("Kho khong du the tich cho cong cu."); return; }
            if (!Farm.TrySpendGold(unitPrice * qty)) { Notice("Không đủ xu mua công cụ."); return; }
            if (type == 0) data.shovelUses += 9 * qty;
            if (type == 1) data.axeUses += 7 * qty;
            if (type == 2) data.rockCharges += 3 * qty;
            if (type == 3) data.rodUses += 15 * qty;
            MiniFarmAudioSystem.Play("purchase");
            Notice("Mua " + qty + " công cụ thành công, đã tính dung tích kho.");
        }
        private void BuyMaterial(int type)
        {
            // 0 wood, 2 nails. Stone is not sold or dropped anymore.
            if (type != 0 && type != 2) return;
            int qty = tradeQuantity;
            int volume = type == 0 ? 3 : 1;
            if (!HasRoom(qty * volume)) { Notice("Kho đã đầy."); return; }
            int price = type == 0 ? 60 : 45;
            if (Farm == null || !Farm.TrySpendGold(qty * price))
            { Notice("Không đủ xu."); return; }
            if (type == 0) data.wood += qty;
            if (type == 2) data.nails += qty;
            MiniFarmAudioSystem.Play("purchase");
            Notice("Mua " + qty + " vật liệu vào kho.");
        }
        private void SellMaterial(int type)
        {
            // stone remains a legacy save field but never enters the shop.
            if (Farm == null || (type != 0 && type != 2)) return;
            int qty = tradeQuantity;
            int available = type == 0 ? data.wood : data.nails;
            if (available < qty) { Notice("Không đủ vật liệu để bán."); return; }
            if (type == 0) data.wood -= qty;
            else data.nails -= qty;
            int unitPrice = type == 0 ? 20 : 5; // nails: low recycling value.
            Farm.CreditGold(unitPrice * qty);
            MiniFarmAudioSystem.Play("sell");
            Notice("Đã bán " + qty + " vật liệu, giải phóng kho.");
        }
        private void UpgradeWarehouse()
        {
            int target = data.warehouseLevel + 1;
            if (target > 5) { Notice("Kho đã đạt cấp 5."); return; }
            if (data.wood < UpgradeWood[target] || data.nails < UpgradeNails[target])
            { Notice("Còn thiếu gỗ hoặc đinh. Xem yêu cầu nâng cấp."); return; }
            if (Farm == null || !Farm.TrySpendGold(UpgradeGold[target]))
            { Notice("Chưa đủ tiền nâng cấp kho."); return; }
            data.wood -= UpgradeWood[target];
            data.nails -= UpgradeNails[target];
            data.warehouseLevel = target;
            MiniFarmAudioSystem.Play("upgrade");
            Notice("Kho đã lên cấp " + target + ". Sức chứa: " + Cap + ".");
        }
        private void BuyFeed()
        {
            if (Farm == null) return;
            int qty = tradeQuantity;
            if (!Farm.CanReceiveItem("animal_feed", qty))
            { Notice("Kho hoặc chồng vật phẩm đã đầy."); return; }
            if (!Farm.TrySpendGold(14 * qty)) { Notice("Không đủ xu mua cám."); return; }
            Farm.TryAwardItem("animal_feed", qty);
            MiniFarmAudioSystem.Play("purchase");
            Notice("Đã mua " + qty + " cám.");
        }
        private void BuyAnimal(int kind)
        {
            if (Farm == null || kind < 1 || kind > 2) return;
            int penId = 0;
            if (!data.placed[3])
            { Notice("Hãy chọn và đặt một khu chăn nuôi đã mua trước."); return; }
            AnimalState pen = data.animals[penId];
            int qty = tradeQuantity;
            int needed = qty * AnimalCost(kind);
            if (PenUsed(pen) + needed > PenCapacity[pen.level])
            { Notice("Chuồng không đủ chỗ. Hãy nâng cấp tại chuồng (E)."); return; }
            int price = kind == 1 ? 240 : 520;
            if (!Farm.TrySpendGold(qty * price)) { Notice("Chưa đủ xu mua vật nuôi."); return; }
            for (int i = 0; i < qty; i++) pen.residents.Add(new AnimalUnit { kind = kind });
            DrawExtraFarm();
            MiniFarmAudioSystem.Play("purchase");
            Notice("Đã đưa " + qty + (kind == 1 ? " gà" : " bò") + " vào chuồng chính.");
        }
        private AnimalUnit FocusedUnit(AnimalState pen)
        {
            return pen == null || pen.residents.Count == 0 ? null :
                pen.residents[Mathf.Clamp(pen.focus, 0, pen.residents.Count - 1)];
        }
        private void FeedAnimal(int i)
        {
            if (i < 0 || i >= 4 || Farm == null) return;
            AnimalUnit unit = FocusedUnit(data.animals[i]);
            if (unit == null) { Notice("Chuồng chưa có vật nuôi."); return; }
            if (unit.fed) { Notice("Con vật đã được cho ăn hôm nay."); return; }
            if (unit.storedProduct >= 3) { Notice("Hãy thu sản phẩm trước."); return; }
            if (Farm.ItemCount("animal_feed") < 1) { Notice("Chưa có cám."); return; }
            if (!TryEnergy(2f)) return;
            if (!Farm.TryConsumeItem("animal_feed", 1)) return;
            unit.fed = true;
            MiniFarmAudioSystem.Play("feed");
            Notice("Đã cho con vật đang chọn ăn.");
        }
        private void CollectProduct(int i)
        {
            if (i < 0 || i >= 4 || Farm == null) return;
            AnimalUnit unit = FocusedUnit(data.animals[i]);
            if (unit == null || unit.storedProduct <= 0)
            { Notice("Con vật này chưa có sản phẩm."); return; }
            string item = unit.kind == 1 ? "egg" : "milk";
            if (!Farm.CanReceiveItem(item, 1)) { Notice("Kho đã đầy."); return; }
            if (!TryEnergy(2f)) return;
            if (!Farm.TryAwardItem(item, 1)) return;
            unit.storedProduct--;
            MiniFarmAudioSystem.Play(unit.kind == 1 ? "collect_egg" : "collect_milk");
            Notice("Đã thu " + (unit.kind == 1 ? "trứng" : "sữa") + ".");
        }
        private void SellAnimal(int i)
        {
            if (i < 0 || i >= 4 || Farm == null) return;
            AnimalState pen = data.animals[i];
            AnimalUnit unit = FocusedUnit(pen);
            if (unit == null) { Notice("Chuồng trống."); return; }
            if (unit.storedProduct > 0)
            { Notice("Thu sản phẩm trước khi bán vật nuôi."); return; }
            if (!confirmSellAnimal)
            {
                confirmSellAnimal = true;
                Notice("Nhấn xác nhận bán lần nữa để giải phóng chuồng.");
                return;
            }
            confirmSellAnimal = false;
            int price = unit.kind == 1 ? 140 : 300;
            pen.residents.RemoveAt(pen.focus);
            pen.focus = Mathf.Clamp(pen.focus, 0, Mathf.Max(0, pen.residents.Count - 1));
            Farm.CreditGold(price);
            DrawExtraFarm();
            MiniFarmAudioSystem.Play("sell");
            Notice("Đã bán con vật, nhận " + price + " xu và giải phóng chỗ trong chuồng.");
        }
        private void UpgradePen(int i)
        {
            if (i < 0 || i >= 4 || Farm == null) return;
            AnimalState pen = data.animals[i];
            int next = pen.level + 1;
            if (next > 5) { Notice("Chuồng đã đạt cấp 5."); return; }
            if (data.wood < PenWood[next] || data.nails < PenNails[next])
            { Notice("Thiếu gỗ hoặc đinh nâng cấp chuồng."); return; }
            if (!Farm.TrySpendGold(PenGold[next])) { Notice("Thiếu xu nâng cấp chuồng."); return; }
            data.wood -= PenWood[next]; data.nails -= PenNails[next];
            pen.level = next;
            MiniFarmAudioSystem.Play("upgrade");
            Notice("Chuồng lên cấp " + next + ", có " + PenCapacity[next] + " chỗ.");
        }

#if UNITY_EDITOR
        // One-time editor tool binds real Sprite assets. No Resources.Load paths.
        public void EditorBindAnimalArt(Sprite chickenPen, Sprite cowPen, Sprite chicken, Sprite cow)
        {
            chickenPenSprite = chickenPen;
            cowPenSprite = cowPen;
            chickenPortrait = chicken;
            cowPortrait = cow;
        }
        public void EditorBindFacilityArt(Sprite mixedPen, Sprite cozyPavilion)
        {
            chickenPenSprite = mixedPen;
            cowPenSprite = mixedPen;
            pavilionSprite = cozyPavilion;
        }
        public void EditorBindBarnAndFenceArt(Sprite barnBody, Sprite barnRoof,
            Sprite newPavilionBody, Sprite newPavilionRoof,
            Sprite horizontalFence, Sprite verticalFence, Sprite postFence)
        {
            chickenPenSprite = barnBody;
            cowPenSprite = barnBody;
            barnRoofSprite = barnRoof;
            pavilionSprite = newPavilionBody;
            pavilionRoofSprite = newPavilionRoof;
            fenceHorizontal = horizontalFence;
            fenceVertical = verticalFence;
            fencePost = postFence;
        }

        // persist a SINGLE complete pavilion sprite instead of saving only
        // the roof. In older scenes the body field was not serialized in the Scene.
        public void EditorBindPavilion(Sprite completePavilion)
        {
            pavilionSprite = completePavilion;
            pavilionRoofSprite = null;
        }

        // two full-size transparent sprites share the exact same pivot.
        // Only the ROOF fades; columns, bench and floor stay fully visible.
        public void EditorBindPavilionLayers(Sprite transparentBody, Sprite transparentRoof)
        {
            pavilionSprite = transparentBody;
            pavilionRoofSprite = transparentRoof;
        }

        public void EditorBindOrchardArt(Sprite seedling, Sprite appleGreen, Sprite appleRipe,
            Sprite orangeGreen, Sprite orangeRipe, Sprite pit, Sprite stump)
        {
            orchardSeedling = seedling;
            orchardAppleGreen = appleGreen;
            orchardAppleRipe = appleRipe;
            orchardOrangeGreen = orangeGreen;
            orchardOrangeRipe = orangeRipe;
            orchardPit = pit;
            orchardStump = stump;
        }

        public void EditorBindLegacyBarnArt(Sprite barnBody, Sprite barnRoof,
            Sprite pavilionBody, Sprite pavilionRoof)
        {
            chickenPenSprite = barnBody;
            cowPenSprite = barnBody;
            barnRoofSprite = barnRoof;
            pavilionSprite = pavilionBody;
            pavilionRoofSprite = pavilionRoof;
        }
#endif

        private void BuyZone(int index)
        {
            if (index < 0 || index >= data.unlocked.Length) return;
            if (data.unlocked[index]) { Notice("Khu vực đã được mở."); return; }
            if (data.clearedCount < ZoneCleared[index] ||
                data.warehouseLevel < ZoneWarehouse[index])
            { Notice("Chưa đạt thành tựu khai hoang hoặc cấp kho."); return; }
            if (Farm == null || !Farm.TrySpendGold(ZonePrice[index]))
            { Notice("Chưa đủ xu để mở khu vực."); return; }
            data.unlocked[index] = true;
            MiniFarmAudioSystem.Play("unlock");
            Notice("Đã mở khóa " + ZoneNames[index] + "!");
        }
        // Every bought site may be positioned anywhere on walkable land.
        // A single barn with a sizeable fenced yard; custom pavilion 5x4 tiles.
        private static int SiteWidth(int slot) => slot < 3 ? 3 : slot == 7 ? 5 : 12;
        private static int SiteHeight(int slot) => slot < 3 ? 4 : slot == 7 ? 4 : 9;
        private static bool PlacementInBounds(int slot, int x, int y)
        {
            if (slot < 0 || slot >= 8) return false;
            return x >= -15 && y >= -14 && x + SiteWidth(slot) <= 33 &&
                   y + SiteHeight(slot) <= 16;
        }
        private static bool OverlapRect(int ax, int ay, int aw, int ah, int bx, int by, int bw, int bh)
        {
            return ax < bx + bw && ax + aw > bx && ay < by + bh && ay + ah > by;
        }
        private bool PlacementValid(int slot, int x, int y, out string reason)
        {
            reason = "Vị trí hợp lệ. P / Enter / chuột trái: xác nhận.";
            if (!PlacementInBounds(slot, x, y))
            { reason = "Ngoài ranh giới đất cho phép."; return false; }
            if (originalPlot == null)
            { reason = "Thiếu Tilemap ruộng chính."; return false; }
            Tilemap ground = GameObject.Find("Ground")?.GetComponent<Tilemap>();
            if (ground == null)
            { reason = "Thiếu Tilemap Ground."; return false; }
            int sx = SiteWidth(slot), sy = SiteHeight(slot);
            if (slot == 3 &&
                (MiniFarmDecorationSystem.HasPurchasedHayInArea(x,y,sx,sy) ||
                 relocating && data.placed[3] && MiniFarmDecorationSystem.HasPurchasedHayInArea(
                     data.placeX[3],data.placeY[3],sx,sy)))
            { reason = "Di dời hoặc thu hồi rơm trong sân trước khi đặt/di dời chuồng."; return false; }
            // Crop plots are cultivated terrain, not an upper decoration layer.
            // Keep this exclusion in both placement orders; barns/pavilions may
            // still be placed over purchased or Editor-authored grass.
            if (slot < 3 && MiniFarmDecorationSystem.HasPurchasedGroundCoverInArea(x,y,sx,sy))
            { reason = "Di dời hoặc thu hồi cỏ trang trí trước khi đặt ruộng."; return false; }
            if(HasStandardDecorationInRect(new Rect(x,y,sx,sy)) ||
                MiniFarmDecorationSystem.HasPurchasedSolidDecorationInArea(x,y,sx,sy))
            {reason="Di dời hoặc thu hồi đồ trang trí trước khi đặt khu.";return false;}
            for (int px = x; px < x + sx; px++)
            for (int py = y; py < y + sy; py++)
            {
                if (!MiniFarmPlacementGrid.HasGroundForCell(ground, px, py)) { reason = "Chỉ được đặt trên nền đất."; return false; }
                if (MiniFarmPlacementGrid.OverlapsCell(originalPlot, px, py)) { reason = "Không đặt đè ruộng chính."; return false; }
            }
            for (int i = 0; i < data.placed.Length; i++)
            {
                if (!data.placed[i] || i == slot && relocating) continue;
                if (OverlapRect(x, y, sx, sy, data.placeX[i], data.placeY[i], SiteWidth(i), SiteHeight(i)))
                { reason = "Chồng lên khu đã đặt."; return false; }
            }
            foreach (Tilemap path in FindObjectsByType<Tilemap>(FindObjectsSortMode.None))
            {
                if (path.name != "Paths" && path.name != "Paving" && !path.name.StartsWith("Path_")) continue;
                for (int px = x; px < x + sx; px++)
                for (int py = y; py < y + sy; py++)
                    if (MiniFarmPlacementGrid.OverlapsCell(path, px, py))
                    { reason = "Không đặt lên đường đi."; return false; }
            }
            foreach (MiniFarmClearable c in FindObjectsByType<MiniFarmClearable>(FindObjectsSortMode.None))
            {
                if (!c.gameObject.activeInHierarchy) continue;
                bool groundCover = MiniFarmDecorationVisual.IsGroundCoverObject(c);
                if (groundCover && slot >= 3) continue;
                Vector2 p = c.transform.position;
                if (p.x >= x - .4f && p.x <= x + sx + .4f &&
                    p.y >= y - .4f && p.y <= y + sy + .4f)
                {
                    reason = groundCover ? "Di dời hoặc dọn cỏ trang trí trước khi đặt ruộng." :
                        "Dọn cây, đá, hoa hoặc nấm ở đây trước.";
                    return false;
                }
            }
            foreach (OrchardTree tree in data.orchardTrees)
                if (tree.x >= x - 1 && tree.x <= x + sx && tree.y >= y - 1 && tree.y <= y + sy)
                { reason = "Có cây ăn quả/hố trồng ở đây."; return false; }
            // Respect fixed objects and existing Unity colliders; ignore player.
            Collider2D[] hits = Physics2D.OverlapBoxAll(
                new Vector2(x + sx * .5f, y + sy * .5f), new Vector2(sx - .15f, sy - .15f), 0f);
            foreach (Collider2D hit in hits)
            {
                if (hit == null || hit.isTrigger || !hit.gameObject.activeInHierarchy) continue;
                if (player != null && (hit.transform == player.transform ||
                    hit.transform.IsChildOf(player.transform))) continue;
                // Placed expansion visuals have their own colliders; intersections
                // between sites are checked from data above (ignores relocation self).
                if (visualRoot != null && hit.transform.IsChildOf(visualRoot)) continue;
                if (hit.name == "Ground" || hit is TilemapCollider2D &&
                    hit.GetComponent<Tilemap>() == ground) continue;
                reason = "Có nhà, vật cản, hàng rào hoặc nước."; return false;
            }
            string[] protectedPlaces = { "House_Visual", "Shop_Visual", "Warehouse_Visual",
                "Well_Visual", "Dock_Visual", "Canopy_Visual" };
            foreach (string place in protectedPlaces)
            {
                GameObject fixedObject = FindSceneObjectEvenIfInactive(place);
                if (fixedObject == null || !fixedObject.activeInHierarchy) continue;
                SpriteRenderer sr = fixedObject.GetComponentInChildren<SpriteRenderer>();
                Vector2 p = sr != null ? (Vector2)sr.bounds.center : (Vector2)fixedObject.transform.position;
                float radius = place == "House_Visual" ? 3.5f :
                    place == "Shop_Visual" || place == "Warehouse_Visual" ? 2.5f : 1.5f;
                if (p.x >= x - radius && p.x <= x + sx + radius &&
                    p.y >= y - radius && p.y <= y + sy + radius)
                { reason = "Quá gần công trình có sẵn."; return false; }
            }
            return true;
        }
        private void BeginPreview(bool move)
        {
            int slot = selectedPlacement;
            if (slot >= 4 && slot <= 6)
            { Notice("Chỉ có một chuồng chính; chọn Chuồng chính bằng J."); return; }
            int permit = slot == 7 ? 1 : slot == 3 ? 5 : slot + 2;
            if (!data.unlocked[permit])
            { Notice("Mua " + SiteName(slot) + " trong Shop (E) trước."); return; }
            if (move && !data.placed[slot])
            { Notice("Khu này chưa được đặt, nhấn P để đặt mới."); return; }
            if (!move && data.placed[slot])
            { Notice("Khu đã tồn tại, nhấn M để di dời."); return; }
            if (move && slot == 3 && MiniFarmDecorationSystem.HasPurchasedHayInArea(
                data.placeX[3],data.placeY[3],SiteWidth(3),SiteHeight(3)))
            { Notice("Di dời hoặc thu hồi rơm trong sân trước khi di dời chuồng."); return; }
            if (player == null || originalPlot == null) return;
            relocating = move;
            placementMode = true;
            Vector3Int pos = move ? new Vector3Int(data.placeX[slot], data.placeY[slot], 0) :
                MiniFarmPlacementGrid.CellFromWorld(player.transform.position);
            previewX = pos.x; previewY = pos.y;
            CreatePreview();
            DrawPreview();
            Notice("Xem trước vùng " + SiteName(slot) + ". Di chuột chọn đất; P/click để xác nhận; Esc để hủy.");
        }
        private void CreatePreview()
        {
            if (previewRoot != null) Destroy(previewRoot.gameObject);
            GameObject obj = new GameObject("Building_Preview");
            MiniFarmRuntimeHierarchy.Attach(obj, SceneManager.GetActiveScene());
            previewRoot = obj.transform;
            // Procedural 16px square makes footprint visible without editing ground tiles.
            Texture2D texture = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            for (int py = 0; py < 16; py++)
            for (int px = 0; px < 16; px++)
                texture.SetPixel(px, py, px < 2 || py < 2 || px >= 14 || py >= 14 ?
                    Color.white : new Color(1f, 1f, 1f, .31f));
            texture.Apply();
            previewSprite = Sprite.Create(texture, new Rect(0, 0, 16, 16), new Vector2(.5f, .5f), 16f);
            int count = SiteWidth(selectedPlacement) * SiteHeight(selectedPlacement);
            previewTiles = new SpriteRenderer[count];
            for (int i = 0; i < count; i++)
            {
                GameObject tile = new GameObject("Preview_Cell_" + i);
                tile.transform.SetParent(previewRoot, false);
                SpriteRenderer sr = tile.AddComponent<SpriteRenderer>();
                sr.sprite = previewSprite;
                sr.sortingOrder = 250;
                previewTiles[i] = sr;
            }
        }
        private void UpdatePreviewPosition()
        {
            if (previewRoot == null || Camera.main == null || Mouse.current == null) return;
            Vector2 pointer = Mouse.current.position.ReadValue();
            if (pointer.x < 0 || pointer.x >= Screen.width || pointer.y < 0 || pointer.y >= Screen.height)
                return;
            if (Mouse.current.delta.ReadValue().sqrMagnitude >= .01f)
            {
                Vector3 world = Camera.main.ScreenToWorldPoint(new Vector3(pointer.x, pointer.y, -Camera.main.transform.position.z));
                Vector3Int pos = MiniFarmPlacementGrid.CellFromWorld(world);
                if (pos.x != previewX || pos.y != previewY)
                { previewX = pos.x; previewY = pos.y; DrawPreview(); }
            }
        }
        private void DrawPreview()
        {
            if (previewTiles == null || originalPlot == null) return;
            previewValid = PlacementValid(selectedPlacement, previewX, previewY, out previewReason);
            Color tint = previewValid ? new Color(.18f, 1f, .40f, .69f) : new Color(1f, .20f, .22f, .72f);
            int sx = SiteWidth(selectedPlacement);
            for (int i = 0; i < previewTiles.Length; i++)
            {
                int px = previewX + i % sx, py = previewY + i / sx;
                previewTiles[i].transform.position = MiniFarmPlacementGrid.CellCenter(px, py);
                previewTiles[i].color = tint;
            }
        }
        private void ConfirmPreview()
        {
            if (!placementMode) return;
            if (!PlacementValid(selectedPlacement, previewX, previewY, out string reason))
            { previewReason = reason; previewValid = false; DrawPreview(); Notice(reason); return; }
            bool wasMove = relocating;
            data.placed[selectedPlacement] = true;
            data.placeX[selectedPlacement] = previewX;
            data.placeY[selectedPlacement] = previewY;
            CancelPreview();
            ApplyClearedSceneObjects();
            BuildExpansionVisuals();
            MiniFarmAudioSystem.Play("place");
            Notice(wasMove ? "Đã di dời khu, giữ nguyên cây trồng và vật nuôi." :
                "Đã đặt khu mới. Nhớ lưu bằng F5.");
        }
        private void CancelPreview()
        {
            placementMode = false;
            relocating = false;
            previewTiles = null;
            if (previewRoot != null)
            {
                Destroy(previewRoot.gameObject);
                previewRoot = null;
            }
            if (previewSprite != null)
            {
                Destroy(previewSprite.texture);
                Destroy(previewSprite);
                previewSprite = null;
            }
        }

        private void BuildExpansionVisuals()
        {
            if (!OnFarm || originalPlot == null) return;
            // Runtime only, scene is not modified by a save/load.
            if (visualRoot != null) Destroy(visualRoot.gameObject);
            paddockRoot = null; // Previous fence lived under the old visualRoot.
            decorRoot = null;
            orchardVisualRoot = null;
            if (orchardPreviewMode) CancelOrchardPreview();
            GameObject root = new GameObject("ExpansionVisuals");
            root.transform.SetParent(originalPlot.transform.parent, false);
            visualRoot = root.transform;
            GameObject tiles = new GameObject("Extra_FarmTilemap_Runtime");
            tiles.transform.SetParent(visualRoot, false);
            extraPlotTiles = tiles.AddComponent<Tilemap>();
            TilemapRenderer tileRenderer = tiles.AddComponent<TilemapRenderer>();
            TilemapRenderer src = originalPlot.GetComponent<TilemapRenderer>();
            tileRenderer.sortingOrder = src != null ? src.sortingOrder : -65;
            cropVisuals = new SpriteRenderer[36];
            tilledVisuals = new SpriteRenderer[36];
            siteVisuals = new SpriteRenderer[8];
            siteRoofs = new SpriteRenderer[8];
            animalVisuals = new SpriteRenderer[80];
            DrawExtraFarm();
        }
        private void DrawExtraFarm()
        {
            if (!OnFarm || originalPlot == null || extraPlotTiles == null || Farm == null) return;
            if (MiniFarmPavilionArt.TryGetSprites(out Sprite pavilionBody, out Sprite pavilionRoof))
            { pavilionSprite = pavilionBody; pavilionRoofSprite = pavilionRoof; }
            extraPlotTiles.ClearAllTiles();
            for (int i = 0; i < 3; i++)
            {
                if (!data.placed[i]) continue;
                for (int j = 0; j < FieldCells; j++)
                {
                    int x = j % 3, y = j / 3;
                    Vector3Int source = new Vector3Int(3 + x, -8 + y, 0);
                    Vector3Int target = new Vector3Int(data.placeX[i] + x, data.placeY[i] + y, 0);
                    TileBase baseTile = originalPlot.GetTile(source);
                    if (baseTile != null) extraPlotTiles.SetTile(target, baseTile);
                    int id = i * FieldCells + j;
                    ExtraCell c = data.extraCells[id];
                    SpriteRenderer soil = Ensure(ref tilledVisuals[id], "Soil_" + id, -60);
                    SpriteRenderer crop = Ensure(ref cropVisuals[id], "Crop_" + id, -20);
                    soil.transform.position = extraPlotTiles.GetCellCenterWorld(target);
                    soil.sprite = Farm.SoilSprite;
                    soil.enabled = c.tilled && soil.sprite != null;
                    soil.color = c.watered ? new Color(.64f, .78f, 1f) : Color.white;
                    crop.transform.position = extraPlotTiles.GetCellCenterWorld(target) + new Vector3(0, .12f, 0);
                    crop.sprite = c.crop == 0 ? null : Farm.CropSprite(c.crop, Ready(c) ? 2 : c.growth >= 1 ? 1 : 0);
                    crop.enabled = crop.sprite != null;
                    crop.color = c.watered ? new Color(.83f, .95f, 1f) : Color.white;
                }
            }
            // clear previous visuals/collisions before redrawing (no duplicates).
            for (int i = 3; i < siteVisuals.Length; i++)
            {
                if (siteVisuals[i] != null)
                {
                    siteVisuals[i].enabled = false;
                    BoxCollider2D legacy = siteVisuals[i].GetComponent<BoxCollider2D>();
                    if (legacy != null) legacy.enabled = false;
                }
                if (siteRoofs != null && siteRoofs[i] != null)
                    siteRoofs[i].enabled = false;
            }
            foreach (SpriteRenderer existing in animalVisuals)
            {
                if (existing == null) continue;
                existing.enabled = false;
                MiniFarmAnimalWander oldWander = existing.GetComponent<MiniFarmAnimalWander>();
                if (oldWander != null) oldWander.enabled = false;
            }
            // one combined barn; old separate coops are not drawn.
            if (data.placed[3])
            {
                AnimalState pen = data.animals[0];
                SpriteRenderer site = Ensure(ref siteVisuals[3], "Barn_Body", 40);
                site.sprite = chickenPenSprite != null ? chickenPenSprite : cowPenSprite;
                site.color = Color.white;
                site.transform.position = new Vector3(data.placeX[3] + 3.1f,
                    data.placeY[3] + 6.2f, 0f);
                site.transform.localScale = Vector3.one * 1.32f;
                site.enabled = site.sprite != null;
                DisableLegacyFullBox(site);
                // These walls match the actual building footprint, not the whole paddock.
                ConfigureBlock(site.transform, "Barn_Back", new Vector2(0f, -.08f),
                    new Vector2(3.18f, 1.17f), true);
                ConfigureBlock(site.transform, "Barn_Left", new Vector2(-1.28f, -1.27f),
                    new Vector2(.50f, 1.29f), true);
                ConfigureBlock(site.transform, "Barn_Right", new Vector2(1.28f, -1.27f),
                    new Vector2(.50f, 1.29f), true);
                SetGroundSorting(site);
                if (barnRoofSprite != null)
                {
                    SpriteRenderer roof = Ensure(ref siteRoofs[3], "Barn_Roof", 70);
                    roof.sprite = barnRoofSprite;
                    roof.transform.position = site.transform.position;
                    roof.transform.localScale = site.transform.localScale;
                    roof.enabled = true;
                    // Same ground anchor as body: player in front of the barn draws in front.
                    roof.sortingOrder = Mathf.Clamp(site.sortingOrder + 3, 1, 95);
                }
                DrawPaddock(data.placeX[3], data.placeY[3]);
                for (int j = 0; j < pen.residents.Count && j < animalVisuals.Length; j++)
                {
                    AnimalUnit unit = pen.residents[j];
                    SpriteRenderer animal = Ensure(ref animalVisuals[j], "SingleBarn_Animal_" + j, 45);
                    animal.sprite = unit.kind == 1 ? chickenPortrait : cowPortrait;
                    // these same renderer objects now walk in the existing
                    // paddock. Redraw does NOT teleport animals back to fixed rows.
                    // Residents/food/milk/eggs are owned by the expansion system.
                    animal.transform.localScale = Vector3.one;
                    animal.color = Color.white;
                    animal.enabled = animal.sprite != null;
                    if (animal.enabled)
                    {
                        MiniFarmAnimalWander wander =
                            animal.GetComponent<MiniFarmAnimalWander>();
                        if (wander == null)
                            wander = animal.gameObject.AddComponent<MiniFarmAnimalWander>();
                        wander.Configure(unit.kind, j,
                            new Vector2(data.placeX[3], data.placeY[3]));
                        wander.enabled = true;
                    }
                }
            }
            else if (paddockRoot != null)
                paddockRoot.gameObject.SetActive(false);
            if (data.placed[7])
            {
                SpriteRenderer pavilion = Ensure(ref siteVisuals[7], "Pavilion_Body", 40);
                pavilion.sprite = pavilionSprite;
                pavilion.color = Color.white;
                pavilion.transform.position = new Vector3(data.placeX[7] + 2.5f,
                    data.placeY[7] + 2.4f, 0f);
                pavilion.transform.localScale = Vector3.one;
                pavilion.enabled = pavilion.sprite != null;
                DisableLegacyFullBox(pavilion);
                ConfigureBlock(pavilion.transform, "Pavilion_LeftPost", new Vector2(-1.67f, -1.14f),
                    new Vector2(.40f, 1.90f), true);
                ConfigureBlock(pavilion.transform, "Pavilion_RightPost", new Vector2(1.67f, -1.14f),
                    new Vector2(.40f, 1.90f), true);
                ConfigureBlock(pavilion.transform, "Pavilion_Bench", new Vector2(0f, -1.15f),
                    new Vector2(1.75f, .65f), true);
                SetGroundSorting(pavilion);
                // The pavilion uses complementary body/roof slices at the same origin.
                // The original composite-art fallback has no separate roof.
                if (siteRoofs[7] != null && pavilionRoofSprite == null)
                    siteRoofs[7].enabled = false;
                if (pavilionRoofSprite != null)
                {
                    SpriteRenderer roof = Ensure(ref siteRoofs[7], "Pavilion_Roof", 60);
                    roof.sprite = pavilionRoofSprite;
                    roof.transform.position = pavilion.transform.position;
                    roof.transform.localScale = Vector3.one;
                    roof.enabled = true;
                    roof.sortingOrder = Mathf.Clamp(pavilion.sortingOrder + 3, 1, 95);
                    // roof alpha is adjusted at runtime in UpdateCoverVisibility().
                }
            }
            // When moved/removed, disable ALL old colliders as well as graphics.
            for (int i = 3; i < siteVisuals.Length; i++)
            {
                if (data.placed[i] || siteVisuals[i] == null) continue;
                foreach (Collider2D c in siteVisuals[i].GetComponentsInChildren<Collider2D>())
                    c.enabled = false;
            }
            DrawOrchard();
            DrawDecorations();
        }

        /// <summary>Reuses the original 32px art with one post per joint and a two-tile gate.</summary>
        private void DrawPaddock(int x, int y)
        {
            if (fenceHorizontal == null || fenceVertical == null || fencePost == null) return;
            if (paddockRoot != null)
            {
                if (paddockRoot.position.x == x && paddockRoot.position.y == y)
                { paddockRoot.gameObject.SetActive(true); return; }
                Destroy(paddockRoot.gameObject);
            }
            GameObject root = new GameObject("Paddock");
            paddockRoot = root.transform;
            paddockRoot.SetParent(visualRoot, false);
            paddockRoot.position = new Vector3(x, y, 0);
            if (fenceHorizontalRail == null)
                fenceHorizontalRail = MiniFarmPaddockLayout.CreateRailSlice(fenceHorizontal, true);
            if (fenceVerticalRail == null)
                fenceVerticalRail = MiniFarmPaddockLayout.CreateRailSlice(fenceVertical, false);
            MiniFarmPaddockLayout.FenceGeometry(out Vector2[] posts,
                out MiniFarmPaddockLayout.Rail[] rails);
            for (int i = 0; i < rails.Length; i++)
            {
                MiniFarmPaddockLayout.Rail rail = rails[i];
                Sprite sprite = rail.horizontal ? fenceHorizontalRail : fenceVerticalRail;
                Vector2 scale = Vector2.one;
                float length = Vector2.Distance(rail.from,rail.to);
                if (rail.horizontal) scale.x = length / sprite.bounds.size.x;
                else scale.y = length / sprite.bounds.size.y;
                FencePiece("Rail_" + i, (rail.from + rail.to) * .5f, sprite,
                    scale, Mathf.Min(rail.from.y,rail.to.y) - .16f, false);
            }
            for (int i = 0; i < posts.Length; i++)
                FencePiece("Joint_" + i, posts[i], fencePost, Vector2.one, posts[i].y - .16f, true);
            string[] names = { "FenceSouthCollider", "FenceWestCollider", "FenceEastCollider",
                "FenceNorthLeftCollider", "FenceNorthRightCollider" };
            Rect[] walls = MiniFarmPaddockLayout.FenceColliders();
            for (int i = 0; i < walls.Length; i++)
                ConfigureBlock(paddockRoot,names[i],walls[i].center,walls[i].size,true);
        }
        private void FencePiece(string name, Vector2 localPos, Sprite sprite,
            Vector2 scale, float contactY, bool post)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(paddockRoot, false);
            obj.transform.localPosition = localPos;
            obj.transform.localScale = new Vector3(scale.x,scale.y,1f);
            SpriteRenderer sr = obj.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            // A fence is static until rebuilt at a new pen location. Anchor the
            // order to the actual wall contact, with the single post above its rails.
            sr.sortingOrder = Mathf.Clamp(Mathf.RoundToInt(48f -
                (paddockRoot.position.y + contactY) * 3f) + (post ? 1 : 0),1,95);
        }

        private static void DisableLegacyFullBox(SpriteRenderer sprite)
        {
            BoxCollider2D previous = sprite.GetComponent<BoxCollider2D>();
            if (previous != null) previous.enabled = false;
        }
        private static void ConfigureBlock(Transform root, string name,
            Vector2 localPosition, Vector2 size, bool enabled)
        {
            Transform found = root.Find(name);
            if (found == null)
            {
                GameObject newBlock = new GameObject(name);
                found = newBlock.transform;
                found.SetParent(root, false);
            }
            found.localPosition = localPosition;
            found.localRotation = Quaternion.identity;
            found.localScale = Vector3.one;
            BoxCollider2D collider = found.GetComponent<BoxCollider2D>();
            if (collider == null) collider = found.gameObject.AddComponent<BoxCollider2D>();
            collider.isTrigger = false;
            collider.offset = Vector2.zero;
            collider.size = size;
            collider.enabled = enabled;
        }
        private static void SetGroundSorting(SpriteRenderer sprite)
        {
            if (sprite == null) return;
            MiniFarmYSort2D sorting = sprite.GetComponent<MiniFarmYSort2D>();
            if (sorting == null) sorting = sprite.gameObject.AddComponent<MiniFarmYSort2D>();
            sorting.Configure(null, false);
        }
        private SpriteRenderer Ensure(ref SpriteRenderer sr, string name, int order)
        {
            if (sr != null) return sr;
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(visualRoot, false);
            sr = obj.AddComponent<SpriteRenderer>();
            sr.sortingOrder = order;
            return sr;
        }
        private static bool Ready(ExtraCell c) => c.growth >= (c.crop == 1 ? 2 : 3);
        private bool TryResolveExtra(Vector3 world, out int cellId)
        {
            cellId = -1;
            if (!OnFarm || extraPlotTiles == null) return false;
            Vector3Int coordinate = extraPlotTiles.WorldToCell(world);
            for (int plot = 0; plot < 3; plot++)
            {
                if (!data.placed[plot]) continue;
                int x = coordinate.x - data.placeX[plot];
                int y = coordinate.y - data.placeY[plot];
                if (x < 0 || x >= 3 || y < 0 || y >= 4) continue;
                cellId = plot * 12 + y * 3 + x;
                return true;
            }
            return false;
        }
        public bool TryFarmByMouse(int tool, int seed, Vector3 world, Vector3 actorPosition)
        {
            if (!TryResolveExtra(world, out int index)) return false;
            if (Vector2.Distance(actorPosition, extraPlotTiles.GetCellCenterWorld(
                new Vector3Int(data.placeX[index / 12] + index % 3,
                    data.placeY[index / 12] + index % 12 / 3, 0))) > 2.05f)
            { Notice("Đến gần ô ruộng mở rộng hơn."); return true; }
            ApplyFarmTool(index, tool, seed); return true;
        }
        public float NearestExtraPlotDistanceSquared(Vector3 actorPosition)
        {
            if (!OnFarm || extraPlotTiles == null) return float.PositiveInfinity;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < 36; i++)
            {
                if (!data.placed[i / 12]) continue;
                Vector3Int cell = new Vector3Int(data.placeX[i / 12] + i % 3,
                    data.placeY[i / 12] + i % 12 / 3, 0);
                float sq = ((Vector2)extraPlotTiles.GetCellCenterWorld(cell) -
                    (Vector2)actorPosition).sqrMagnitude;
                if (sq < nearest) nearest = sq;
            }
            return nearest;
        }

        public bool TryOrchardByAction(int action, int seed, Vector3 actorPosition,
            float nearestVegetableDistanceSq)
        {
            if (!OnFarm || player == null) return false;
            OrchardTree near = NearestOrchard();
            if (near == null) return false;
            float orchardSq = ((Vector2)actorPosition -
                new Vector2(near.x + .5f, near.y + .5f)).sqrMagnitude;
            if (orchardSq > nearestVegetableDistanceSq) return false;
            if (action == 1)
            {
                Notice("Hố cây ăn quả dùng xẻng: Tab chọn xẻng, nhấn G và chọn ô.");
                return true;
            }
            if (action == 2)
            {
                if (seed < 3)
                { Notice("Đây là hố cây quả. Q chọn cây táo/cam; hạt rau chỉ dùng trên ruộng."); return true; }
                if (near.stump) { Notice("Hãy Tab chọn xẻng + G để đào gốc trước."); return true; }
                if (near.kind != 0) { Notice("Hố này đã có cây ăn quả."); return true; }
                orchardSelected = seed == 3 ? 1 : 2;
                PlantOrchard();
                return true;
            }
            if (action == 3)
            {
                if (near.kind == 0 || near.stump)
                { Notice("Chưa có cây để tưới. 2+F trồng cây giống vào hố."); return true; }
                if (near.watered) { Notice("Cây quả đã được tưới hôm nay."); return true; }
                if (!TryEnergy(1.5f)) return true;
                near.watered = true; DrawOrchard();
                MiniFarmAudioSystem.Play("water");
                Notice("Đã tưới cây ăn quả. Cây sẽ lớn qua ngày.");
                return true;
            }
            if (action == 4)
            {
                if (near.kind == 0 || near.stump || !near.fruitReady)
                { Notice("Cây ăn quả chưa chín hoặc chưa có quả để hái."); return true; }
                string id = near.kind == 1 ? "apple" : "orange";
                if (Farm == null || !Farm.CanReceiveItem(id, 2))
                { Notice("Kho không đủ chỗ cho hai quả."); return true; }
                if (Energy == null || Energy.Energy < 3f)
                { Notice("Không đủ năng lượng để hái quả."); return true; }
                if (!Farm.TryAwardItem(id, 2)) return true;
                if (!TryEnergy(3f)) return true;
                near.fruitReady = false; near.regrowth = 0;
                DrawOrchard();
                MiniFarmAudioSystem.Play("harvest");
                Notice("Đã hái +2 " + MiniFarmFarmGameplay.ItemDisplayName(id) + ".");
                return true;
            }
            return false;
        }

        public bool TryFarmByKey(int tool, int seed, Vector3 actorPosition)
        {
            if (!OnFarm || extraPlotTiles == null) return false;
            float best = 2.05f * 2.05f;
            int result = -1;
            for (int i = 0; i < 36; i++)
            {
                if (!data.placed[i / 12]) continue;
                Vector3Int pos = new Vector3Int(data.placeX[i / 12] + i % 3,
                    data.placeY[i / 12] + i % 12 / 3, 0);
                Vector2 distance = extraPlotTiles.GetCellCenterWorld(pos) - actorPosition;
                if (distance.sqrMagnitude < best) { best = distance.sqrMagnitude; result = i; }
            }
            // Prefer the original 12-cell plot if closer to the actor.
            if (result < 0) return false;
            Vector3Int nearestOriginal = new Vector3Int(Mathf.Clamp(Mathf.FloorToInt(actorPosition.x), 3, 5),
                Mathf.Clamp(Mathf.FloorToInt(actorPosition.y), -8, -5), 0);
            if (originalPlot != null && originalPlot.HasTile(nearestOriginal))
            {
                float oldSq = ((Vector2)originalPlot.GetCellCenterWorld(nearestOriginal) -
                    (Vector2)actorPosition).sqrMagnitude;
                if (oldSq < best) return false;
            }
            ApplyFarmTool(result, tool, seed);
            return true;
        }
        private void ApplyFarmTool(int index, int tool, int seed)
        {
            ExtraCell c = data.extraCells[index];
            if (Farm == null) return;
            switch (tool)
            {
                case 1:
                    if (c.tilled) { Notice("Ô này đã làm đất."); return; }
                    if (!TryEnergy(3f)) return;
                    c.tilled = true; MiniFarmAudioSystem.Play("dig"); Notice("Đã làm đất ở ruộng mới."); break;
                case 2:
                    if (!c.tilled || c.crop != 0) { Notice("Cần đất đã làm và chưa có cây."); return; }
                    if (seed > 2)
                    { Notice("Đây là ruộng rau: Q chọn cà rốt/bắp cải. Táo/cam phải trồng ở hố."); return; }
                    string id = seed == 1 ? "seed_carrot" : "seed_cabbage";
                    if (Farm.ItemCount(id) < 1) { Notice("Hết hạt. Đến Shop mua thêm."); return; }
                    if (!TryEnergy(2f)) return;
                    if (!Farm.TryConsumeItem(id, 1)) return;
                    c.crop = seed; c.growth = 0; c.watered = false;
                    MiniFarmAudioSystem.Play("seed");
                    Notice("Đã gieo hạt ở ruộng mở rộng."); break;
                case 3:
                    if (c.crop == 0 || c.watered) { Notice("Ô chưa có cây hoặc đã tưới."); return; }
                    if (!TryEnergy(1.5f)) return;
                    c.watered = true; MiniFarmAudioSystem.Play("water"); Notice("Đã tưới cây."); break;
                case 4:
                    if (c.crop == 0 || !Ready(c)) { Notice("Cây chưa chín."); return; }
                    string cropId = c.crop == 1 ? "carrot" : "cabbage";
                    if (!Farm.CanReceiveItem(cropId, 1)) { Notice("Túi đồ đã đầy."); return; }
                    if (!TryEnergy(4f)) return;
                    if (!Farm.TryAwardItem(cropId, 1)) return;
                    c.crop = 0; c.growth = 0; c.watered = false;
                    MiniFarmAudioSystem.Play("harvest");
                    Notice("Đã thu hoạch! Nông sản nằm trong túi I."); break;
            }
            DrawExtraFarm();
        }
        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if (Instance != this || !OnFarm || MiniFarmGameMenu.IsPaused) return;
                SetupStyles();
                // New decoration/road preview owns the rest of the screen, but the
                // shared toast must remain visible on top (not suppressed by InputModal).
                if (MiniFarmDecorationSystem.InputModal)
                {
                    DrawAnnouncementToast();
                    return;
                }
                // Unity OnGUI order depends on component order; lower depth always wins.
                GUI.depth = AnyMenu ? -500 : 0;
                if (AnyMenu)
                {
                    Color saved = GUI.color;
                    GUI.color = new Color(.02f, .06f, .05f, .65f);
                    GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                    GUI.color = saved;
                    DrawMenu();
                }
                else
                {
                // Compact one-line tool indicator, no more permanent 3-line panel.
                float toolY = Mathf.Max(116f, Screen.height - 48f);
                Panel(new Rect(14f, toolY, 240f, 32f));
                GUI.Label(new Rect(22f, toolY + 5f, 227f, 24f),
                    ToolNames[data.selectedTool] + "  ·  " + ToolUses(data.selectedTool) + " lượt   H: hướng dẫn", small);
                if (showHelp && !AnyMenu)
                {
                    Rect help = new Rect(14f, Mathf.Max(110f, toolY - 202f), 440f, 194f);
                    Panel(help);
                    GUI.Label(new Rect(help.x + 10f, help.y + 8f, 420f, 174f),
                        "1-4: Đất / Trồng / Tưới / Hái  |  F: Thao tác rau & cây quả\n" +
                        "Q: Đổi hạt cà rốt/bắp cải, cây táo/cam (đúng loại ô)\n" +
                        "Tab: Chọn xẻng/rìu/TNT | G: Dọn, đào hố/gốc, chặt cây\n" +
                        "V: Chọn xẻng thường/tạo đường/lấp về cỏ; G chọn vùng\n" +
                        "K: Mở trang trí, chọn đá lát/gỡ đá, kéo vùng 8×8\n" +
                        "E: Mở/đóng Shop, Kho, Chuồng, Đình, Câu cá\n" +
                        "Đồ mới/rào hoa: Shift+M dời, Shift+Backspace cất đồ đã mua\n" +
                        "Hồ: E mở, E thả, E giật khi cá cắn; Esc hủy\n" +
                        "Đồ sân vườn cũ: M/Backspace | I: Túi | F5: Lưu | F11: Menu\n" +
                        "H: Ẩn hướng dẫn | Esc: Đóng/Hủy", small);
                }
                if (placementMode)
                    DrawPlacementNotice(SiteName(selectedPlacement) + " • " +
                        (relocating ? "DI DỜI" : "ĐẶT MỚI") +
                        "\n" + (previewValid ? "Hợp lệ: " : "Chưa thể đặt: ") + previewReason +
                        "\nDi chuột chọn vị trí • Click/P: đặt • Esc: hủy");
                if (decorPreviewMode)
                    DrawPlacementNotice("TRANG TRÍ: " + DecorNames[decorSelected] +
                        "\nÔ " + decorX + ", " + decorY + " • " + (decorValid ? "Vị trí hợp lệ" : decorReason) +
                        "\nRê chuột: đặt tự do • Click: đặt • Esc/K: hủy");
                if (orchardPreviewMode)
                    DrawPlacementNotice("HỐ CÂY ĂN QUẢ • " + orchardPreviewX + ", " + orchardPreviewY +
                        "\n" + (orchardPreviewValid ? "Vị trí hợp lệ" : orchardPreviewReason) +
                        "\nClick / G / Enter: đào hố • Esc: hủy");
                } // end: no modal menu
                DrawAnnouncementToast();
            
            }
        }
        private void DrawPlacementNotice(string message)
        {
            float width = Mathf.Min(460f, Screen.width - 28f);
            float height = Mathf.Clamp(body.CalcHeight(new GUIContent(message), width - 24f) + 16f, 70f, 110f);
            Rect box = new Rect((Screen.width - width) * .5f,
                Screen.height - 144f - height, width, height);
            Panel(box);
            GUI.Label(new Rect(box.x + 12f, box.y + 8f, width - 24f, height - 16f), message, body);
        }

        private void DrawAnnouncementToast()
        {
            // Size short results to their text. Keep the bottom tool badge and
            // placement guide visible; a long result can wrap to several lines.
            if (!string.IsNullOrEmpty(announcement) && Time.unscaledTime < announcementUntil)
            {
                Matrix4x4 savedMatrix = GUI.matrix;
                int oldDepth = GUI.depth;
                GUI.matrix = Matrix4x4.identity;
                GUI.depth = -3000;
                GUIContent content = new GUIContent(announcement);
                float maxWidth = Mathf.Min(Screen.width - 24f, 500f);
                float width = Mathf.Clamp(body.CalcSize(content).x + 28f, Mathf.Min(220f, maxWidth), maxWidth);
                float height = Mathf.Clamp(body.CalcHeight(content, width - 28f) + 18f, 38f, 84f);
                Rect bar = new Rect((Screen.width - width) * .5f, Screen.height - height - 58f, width, height);
                MiniFarmUITheme.Panel(bar);
                GUI.Label(new Rect(bar.x + 14f, bar.y + 9f, width - 28f, height - 18f), content, body);
                GUI.depth = oldDepth;
                GUI.matrix = savedMatrix;
            }
        }
        private int ToolUses(int type) => type == 0 ? data.shovelUses : type == 1 ? data.axeUses : data.rockCharges;
        private void DrawMenu()
        {
            Matrix4x4 oldMatrix = GUI.matrix;
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / 768f, Screen.height / 600f));
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * oldMatrix;
            float width = 726f, height = 558f;
            Rect area = new Rect((Screen.width / scale - width) * .5f,
                (Screen.height / scale - height) * .5f, width, height);
            Panel(area);
            if (menuShop)
            {
                GUI.Label(new Rect(area.x + 18, area.y + 13, width - 30, 29),
                    "CỬA HÀNG MINI FARM", heading);
                GUI.Label(new Rect(area.x + 18, area.y + 43, width - 30, 22),
                    "Số dư: " + (Farm != null ? Farm.Gold : 0) + " xu   |   " +
                    "Kho: " + UsedSpace + "/" + Cap + "   (còn " + Mathf.Max(0, Cap - UsedSpace) + ")", body);
                string[] tabs = { "HẠT GIỐNG", "DỤNG CỤ", "VẬT LIỆU", "RUỘNG", "CHĂN NUÔI", "CÁ", "CÂY QUẢ", "TRANG TRÍ" };
                float tabsWidth = (width - 30f) / tabs.Length;
                for (int i = 0; i < tabs.Length; i++)
                {
                    int tab = i;
                    if (MiniFarmUITheme.TabButton(new Rect(area.x + 15f + tabsWidth * i, area.y + 75f,
                        tabsWidth - 3f, 40f), tabs[i], i == shopTab))
                    {
                        shopTab = tab;
                        shopAnimalPermits = false;
                        shopAnimalProducts = false;
                    }
                }
                float bx = area.x + 20f, by = area.y + 132f, bw = width - 40f;
                // Batch trade controls. Permits remain one-time purchases.
                if (shopTab == 0 || shopTab == 1 || shopTab == 2 || (shopTab == 4 && !shopAnimalPermits) || shopTab == 5 || shopTab == 6 || shopTab == 7)
                {
                    GUI.Label(new Rect(bx, by, 75, 25), "Số lượng:", body);
                    if (GUI.Button(new Rect(bx + 79, by, 38, 26), "−"))
                        tradeQuantity = Mathf.Max(1, tradeQuantity - 1);
                    GUI.Label(new Rect(bx + 121, by, 53, 26), "" + tradeQuantity, heading);
                    if (GUI.Button(new Rect(bx + 171, by, 38, 26), "+"))
                        tradeQuantity = Mathf.Min(MaxTradeQuantity, tradeQuantity + 1);
                    if (GUI.Button(new Rect(bx + 225, by, 48, 26), "1")) tradeQuantity = 1;
                    if (GUI.Button(new Rect(bx + 278, by, 48, 26), "5")) tradeQuantity = 5;
                    if (GUI.Button(new Rect(bx + 331, by, 48, 26), "10")) tradeQuantity = 10;
                    if (GUI.Button(new Rect(bx + 384, by, 48, 26), "20")) tradeQuantity = 20;
                    GUI.Label(new Rect(bx + 438, by, 100, 26), "1–99 / lần", small);
                    by += 35f;
                }
                if (shopTab == 0)
                {
                    if (GUI.Button(new Rect(bx, by + 3, bw, 43),
                        "Mua " + tradeQuantity + " hạt cà rốt • " + (12 * tradeQuantity) + " xu"))
                        Farm?.ShopBuySeedBatch("seed_carrot", 12, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 56, bw, 43),
                        "Mua " + tradeQuantity + " hạt bắp cải • " + (22 * tradeQuantity) + " xu"))
                        Farm?.ShopBuySeedBatch("seed_cabbage", 22, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 109, bw, 43),
                        "Bán " + tradeQuantity + " cà rốt • +" + (28 * tradeQuantity) + " xu (có " + Farm?.ItemCount("carrot") + ")"))
                        Farm?.ShopSellCropBatch("carrot", 28, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 162, bw, 43),
                        "Bán " + tradeQuantity + " bắp cải • +" + (52 * tradeQuantity) + " xu (có " + Farm?.ItemCount("cabbage") + ")"))
                        Farm?.ShopSellCropBatch("cabbage", 52, tradeQuantity);
                }
                else if (shopTab == 1)
                {
                    string[] names = { "Xẻng • 90 xu / 9 lượt", "Rìu • 180 xu / 7 lượt",
                        "TNT (chỉ trong game) • 290 xu / 3 lượt", "Cần câu • 480 xu / 15 lượt" };
                    for (int i = 0; i < 4; i++)
                    {
                        int id = i;
                        if (GUI.Button(new Rect(bx, by + i * 53f, bw, 44),
                            "Mua " + tradeQuantity + " × " + names[i])) BuyTool(id);
                    }
                    if (GUI.Button(new Rect(bx, by + 212f, bw, 40f),
                        "Mua " + tradeQuantity + " mồi câu • " + (BaitGold * tradeQuantity) + " xu"))
                        BuyBait();
                }
                else if (shopTab == 2)
                {
                    if (GUI.Button(new Rect(bx, by + 4, bw, 43),
                        "Mua " + tradeQuantity + " gỗ • " + (60 * tradeQuantity) + " xu")) BuyMaterial(0);
                    if (GUI.Button(new Rect(bx, by + 57, bw, 43),
                        "Mua " + tradeQuantity + " đinh • " + (45 * tradeQuantity) + " xu")) BuyMaterial(2);
                    if (GUI.Button(new Rect(bx, by + 110, bw, 43),
                        "Bán " + tradeQuantity + " gỗ • +" + (20 * tradeQuantity) + " xu")) SellMaterial(0);
                    if (GUI.Button(new Rect(bx, by + 163, bw, 43),
                        "Bán " + tradeQuantity + " đinh • +" + (5 * tradeQuantity) + " xu" +
                        " (có " + data.nails + ")")) SellMaterial(2);
                }
                else if (shopTab == 3)
                {
                    int[] permits = { 2, 3, 4, 0, 1 };
                    int count = 0;
                    foreach (int permit in permits)
                    {
                        if (data.unlocked[permit]) continue;
                        DrawPermitButton(permit, bx, by + count * 55f, bw);
                        count++;
                    }
                    if (count == 0)
                        GUI.Label(new Rect(bx, by + 25, bw, 50),
                            "Đã mua hết giấy phép ruộng, hồ và đình nghỉ dưỡng.", body);
                }
                else if (shopTab == 4)
                {
                    if (shopAnimalProducts)
                    {
                        GUI.Label(new Rect(bx, by, bw, 27), "BÁN SẢN PHẨM CHĂN NUÔI", heading);
                        if (GUI.Button(new Rect(bx, by + 55, bw, 46),
                            "Bán " + tradeQuantity + " trứng • +" + (32 * tradeQuantity) + " xu (có " + Farm?.ItemCount("egg") + ")"))
                            Farm?.ShopSellCropBatch("egg", 32, tradeQuantity);
                        if (GUI.Button(new Rect(bx, by + 113, bw, 46),
                            "Bán " + tradeQuantity + " sữa • +" + (80 * tradeQuantity) + " xu (có " + Farm?.ItemCount("milk") + ")"))
                            Farm?.ShopSellCropBatch("milk", 80, tradeQuantity);
                        if (GUI.Button(new Rect(bx, by + 200, bw, 44), "Quay lại chăn nuôi"))
                            shopAnimalProducts = false;
                    }
                    else if (shopAnimalPermits)
                    {
                        GUI.Label(new Rect(bx, by, bw, 27), "Giấy phép chuồng chính", heading);
                        if (!data.unlocked[5]) DrawPermitButton(5, bx, by + 40, bw);
                        else GUI.Label(new Rect(bx, by + 46, bw, 45),
                            "Đã mua chuồng chính. J chọn Chuồng, P đặt sân nuôi 12 × 9.", body);
                        if (GUI.Button(new Rect(bx, by + 274, bw, 40), "Quay lại mua vật nuôi"))
                            shopAnimalPermits = false;
                    }
                    else
                    {
                        GUI.Label(new Rect(bx, by, bw, 24), "CHUỒNG CHÍNH (gà và bò chung sân)", heading);
                        AnimalState target = data.animals[0];
                        GUI.Label(new Rect(bx, by + 51, bw, 43),
                            "Cấp " + target.level + " / 5   |   " + PenUsed(target) + "/" +
                            PenCapacity[target.level] + " chỗ   |   Gà = 1, bò = 2 chỗ", body);
                        if (GUI.Button(new Rect(bx, by + 103, bw / 2f - 5f, 39),
                            "Mua " + tradeQuantity + " gà • " + (240 * tradeQuantity) + " xu")) BuyAnimal(1);
                        if (GUI.Button(new Rect(bx + bw / 2f + 5f, by + 103, bw / 2f - 5f, 39),
                            "Mua " + tradeQuantity + " bò • " + (520 * tradeQuantity) + " xu")) BuyAnimal(2);
                        if (GUI.Button(new Rect(bx, by + 150, bw / 2f - 5f, 39),
                            "Mua " + tradeQuantity + " cám • " + (14 * tradeQuantity) + " xu")) BuyFeed();
                        if (GUI.Button(new Rect(bx + bw / 2f + 5f, by + 150, bw / 2f - 5f, 39),
                            "Bán trứng / sữa")) shopAnimalProducts = true;
                        if (GUI.Button(new Rect(bx, by + 207, bw, 40),
                            "Giấy phép chuồng chính (chỉ 1 công trình)")) shopAnimalPermits = true;
                    }
                }
                if (shopTab == 5)
                {
                    GUI.Label(new Rect(bx, by, bw, 27), "BÁN CÁ (cá hiếm và cực hiếm có giá cao hơn)", heading);
                    if (GUI.Button(new Rect(bx, by + 45, bw, 44),
                        "Bán " + tradeQuantity + " cá thường • +" + (28 * tradeQuantity) + " xu (có " + Farm?.ItemCount("fish_common") + ")"))
                        Farm?.ShopSellCropBatch("fish_common", 28, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 100, bw, 44),
                        "Bán " + tradeQuantity + " cá hiếm • +" + (68 * tradeQuantity) + " xu (có " + Farm?.ItemCount("fish_rare") + ")"))
                        Farm?.ShopSellCropBatch("fish_rare", 68, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 155, bw, 44),
                        "Bán " + tradeQuantity + " cá cực hiếm • +" + (145 * tradeQuantity) + " xu (có " + Farm?.ItemCount("fish_legendary") + ")"))
                        Farm?.ShopSellCropBatch("fish_legendary", 145, tradeQuantity);
                }
                if (shopTab == 7)
                    MiniFarmDecorationSystem.DrawShopTab(bx,by,bw,tradeQuantity);
                if (shopTab == 6)
                {
                    GUI.Label(new Rect(bx, by, bw, 27), "CÂY ĂN QUẢ • TRỒNG NHIỀU NGÀY, THU HOẠCH LẶP LẠI", heading);
                    if (GUI.Button(new Rect(bx, by + 43, bw, 43),
                        "Mua " + tradeQuantity + " cây giống táo • " + (48 * tradeQuantity) + " xu"))
                        Farm?.ShopBuySeedBatch("sapling_apple", 48, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 94, bw, 43),
                        "Mua " + tradeQuantity + " cây giống cam • " + (64 * tradeQuantity) + " xu"))
                        Farm?.ShopBuySeedBatch("sapling_orange", 64, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 155, bw, 43),
                        "Bán " + tradeQuantity + " táo • +" + (30 * tradeQuantity) + " xu (có " + Farm?.ItemCount("apple") + ")"))
                        Farm?.ShopSellCropBatch("apple", 30, tradeQuantity);
                    if (GUI.Button(new Rect(bx, by + 206, bw, 43),
                        "Bán " + tradeQuantity + " cam • +" + (42 * tradeQuantity) + " xu (có " + Farm?.ItemCount("orange") + ")"))
                        Farm?.ShopSellCropBatch("orange", 42, tradeQuantity);
                    GUI.Label(new Rect(bx, by + 260, bw, 50),
                        "Q: táo/cam • 2+F trồng • 3+F tưới • 4+F hái • Tab+G đào hố/chặt", small);
                }
            }
            else if (menuAnimal)
            {
                int penId = 0;
                AnimalState pen = data.placed[3] ? data.animals[0] : null;
                AnimalUnit unit = pen != null ? FocusedUnit(pen) : null;
                GUI.Label(new Rect(area.x + 20, area.y + 19, width - 35, 33),
                    "CHUỒNG CHÍNH  •  CẤP " + (pen != null ? pen.level : 1) + "/5", heading);
                if (pen != null)
                {
                    GUI.Label(new Rect(area.x + 20, area.y + 65, width - 40, 37),
                        "Đang nuôi: " + pen.residents.Count + " con  |  " + PenUsed(pen) + "/" + PenCapacity[pen.level] +
                        " chỗ • Gà 1, bò 2 chỗ", body);
                    if (unit != null)
                    {
                        if (GUI.Button(new Rect(area.x + 35, area.y + 117, 50, 35), "◀"))
                        {
                            pen.focus = (pen.focus + pen.residents.Count - 1) % pen.residents.Count;
                            confirmSellAnimal = false;
                        }
                        if (GUI.Button(new Rect(area.x + width - 85, area.y + 117, 50, 35), "▶"))
                        {
                            pen.focus = (pen.focus + 1) % pen.residents.Count;
                            confirmSellAnimal = false;
                        }
                        unit = FocusedUnit(pen);
                    }
                    GUI.Label(new Rect(area.x + 98, area.y + 119, width - 196, 53),
                        unit == null ? "Chuồng trống, mua gà hoặc bò ở Shop." :
                        "Con " + (pen.focus + 1) + "/" + pen.residents.Count + ": " +
                        (unit.kind == 1 ? "Gà mái" : "Bò sữa") +
                        "  |  Ăn: " + (unit.fed ? "rồi" : "chưa") +
                        "  |  Sản phẩm: " + unit.storedProduct + "/3", body);
                    if (unit != null)
                    {
                        if (GUI.Button(new Rect(area.x + 35, area.y + 205, width - 70, 42),
                            "CHO CON ĐANG CHỌN ĂN (1 cám)")) FeedAnimal(penId);
                        if (GUI.Button(new Rect(area.x + 35, area.y + 255, width - 70, 42),
                            "THU TRỨNG / SỮA CỦA CON ĐANG CHỌN")) CollectProduct(penId);
                        if (GUI.Button(new Rect(area.x + 35, area.y + 305, width - 70, 42),
                            confirmSellAnimal ? "XÁC NHẬN BÁN CON NÀY (nhấn lần 2)" :
                            "BÁN CON ĐANG CHỌN (gà +140 / bò +300 xu)")) SellAnimal(penId);
                    }
                    if (pen.level < 5)
                    {
                        int next = pen.level + 1;
                        if (GUI.Button(new Rect(area.x + 35, area.y + 381, width - 70, 44),
                            "NÂNG CHUỒNG CẤP " + next + ": " + PenGold[next] + " xu + " +
                            PenWood[next] + " gỗ + " + PenNails[next] + " đinh")) UpgradePen(penId);
                    }
                }
            }
            else if (menuFishing)
            {
                GUI.Label(new Rect(area.x + 26, area.y + 20, width - 52, 34),
                    "HỒ CÂU CÁ  •  MINIGAME PHẢN XẠ", heading);
                GUI.Label(new Rect(area.x + 26, area.y + 73, width - 52, 80),
                    "Cần: " + data.rodUses + " lượt  |  Mồi: " +
                    (Farm != null ? Farm.ItemCount("fishing_bait") : 0) +
                    "  |  Đã câu: " + data.totalFishCaught +
                    "\nMỗi lần thả: 1 mồi, 1 lượt cần và 5 năng lượng.\nChờ 1.5–3 giây; khi cá cắn, nhấn E trong khoảng 1 giây.", body);
                if (fishingPhase == FishingPhase.Idle || fishingPhase == FishingPhase.Result)
                {
                    if (fishingPhase == FishingPhase.Result)
                        GUI.Label(new Rect(area.x + 42, area.y + 178, width - 84, 42),
                            fishingResult, body);
                    if (GUI.Button(new Rect(area.x + 80, area.y + 254, width - 160, 55),
                        fishingPhase == FishingPhase.Result ? "THẢ CÂU TIẾP" : "THẢ CÂU (BẮT ĐẦU)"))
                        StartFishingCast();
                }
                else if (fishingPhase == FishingPhase.Waiting)
                {
                    GUI.Label(new Rect(area.x + 60, area.y + 196, width - 120, 55),
                        "ĐANG CHỜ CÁ CẮN...", heading);
                }
                else if (fishingPhase == FishingPhase.Bite)
                {
                    GUI.Label(new Rect(area.x + 60, area.y + 176, width - 120, 55),
                        "CÁ CẮN CÂU! NHẤN E NGAY!", heading);
                    if (GUI.Button(new Rect(area.x + 80, area.y + 253, width - 160, 57),
                        "GIẬT CẦN! (E / NHẤP CHUỘT)")) TryHookFish();
                }
                GUI.Label(new Rect(area.x + 45, area.y + 377, width - 90, 56),
                    "Có thể dùng nút GIẬT CẦN thay E.\nBán cá tại Shop > Cá; mua mồi ở Shop > Dụng cụ.", body);
            }
            else if (menuRest)
            {
                GUI.Label(new Rect(area.x + 26, area.y + 20, width - 52, 34),
                    "ĐÌNH NGHỈ DƯỠNG  •  NGHỈ TRONG NGÀY", heading);
                MiniFarmGameClock clock = MiniFarmGameClock.Instance;
                int day = clock != null ? clock.Day : 0;
                GUI.Label(new Rect(area.x + 26, area.y + 75, width - 52, 88),
                    "Năng lượng hiện tại: " + (Energy != null ? Mathf.CeilToInt(Energy.Energy) : 0) + "/100" +
                    "\nNghỉ một lần mỗi ngày: +40 năng lượng (tối đa 100)." +
                    "\nPhí nghỉ: 55 xu. Ngủ tại nhà vẫn hồi đầy miễn phí.", body);
                if (data.lastPavilionRestDay == day)
                    GUI.Label(new Rect(area.x + 70, area.y + 222, width - 140, 46),
                        "Hôm nay đã nghỉ tại đình. Hãy quay lại vào ngày mới.", heading);
                else if (GUI.Button(new Rect(area.x + 80, area.y + 212, width - 160, 55),
                    "NGHỈ TẠI ĐÌNH (55 XU)")) RestAtPavilion();
            }
            else if (menuDecor)
            {
                DrawDecorationMenu(area, width);
            }
            else if (menuWarehouse)
            {
                DrawCategorizedWarehouse(area, width);
            }
            if (GUI.Button(new Rect(area.x + width - 142, area.y + height - 53, 123, 39),
                "Đóng (Esc)")) CloseMenus();
            GUI.matrix = oldMatrix;
        }

        // one expandable inventory catalogue for current and future items.
        // Categories: 0 Tools, 1 Seeds, 2 Crops, 3 Products, 4 Feed, 5 Materials, 6 Other.
        private void DrawCategorizedWarehouse(Rect area, float width)
        {
            GUI.Label(new Rect(area.x + 18, area.y + 15, width - 35, 33),
                "KHO NÔNG TRẠI  •  CẤP " + data.warehouseLevel + "/5", heading);
            GUI.Label(new Rect(area.x + 18, area.y + 51, width - 35, 28),
                "Dung tích " + UsedSpace + "/" + Cap + "  |  Còn trống " +
                Mathf.Max(0, Cap - UsedSpace) + "  |  Đã khai hoang " + data.clearedCount, body);
            string[] tabs = { "CÔNG CỤ", "HẠT GIỐNG", "NÔNG SẢN", "SẢN PHẨM",
                "THỨC ĂN", "VẬT LIỆU", "KHÁC", "TRANG TRÍ" };
            float tabWidth = (width - 42f) / tabs.Length;
            for (int t = 0; t < tabs.Length; t++)
            {
                int index = t;
                if (MiniFarmUITheme.TabButton(new Rect(area.x + 18 + tabWidth * t, area.y + 95,
                    tabWidth - 5f, 44f), tabs[t], t == warehouseTab))
                { warehouseTab = index; warehouseScroll = Vector2.zero; }
            }
            List<string> lines = new List<string>();
            if (warehouseTab == 0)
            {
                AppendToolLine(lines, "Xẻng", data.shovelUses, 9, 3);
                AppendToolLine(lines, "Rìu", data.axeUses, 7, 4);
                AppendToolLine(lines, "TNT trong game", data.rockCharges, 3, 5);
                AppendToolLine(lines, "Cần câu", data.rodUses, 15, 4);
            }
            else if (warehouseTab == 7)
            {
                for (int t = 0; t < 5; t++)
                    if (data.decorStock[t] > 0)
                        lines.Add(DecorNames[t] + " ×" + data.decorStock[t] +
                            " • " + (data.decorStock[t] * DecorVolumes[t]) + " thể tích");
                lines.AddRange(MiniFarmDecorationSystem.InventoryLines());
            }
            else if (warehouseTab == 5)
            {
                if (data.wood > 0) lines.Add("Gỗ    ×" + data.wood + "   •   " +
                    (data.wood * 3) + " thể tích");
                if (data.nails > 0) lines.Add("Đinh    ×" + data.nails + "   •   " +
                    data.nails + " thể tích");
            }
            else if (Farm != null)
            {
                foreach (MiniFarmFarmGameplay.ItemStack item in Farm.InventorySnapshot())
                {
                    if (MiniFarmFarmGameplay.ItemCategory(item.id) != warehouseTab) continue;
                    int volume = MiniFarmFarmGameplay.ItemVolume(item.id) * item.count;
                    lines.Add(MiniFarmFarmGameplay.ItemDisplayName(item.id) + "   ×" +
                        item.count + "   •   " + volume + " thể tích");
                }
            }
            Rect scrollArea = new Rect(area.x + 24, area.y + 158, width - 48, 204);
            Rect content = new Rect(0, 0, scrollArea.width - 20,
                Mathf.Max(183, lines.Count * 34 + 12));
            warehouseScroll = GUI.BeginScrollView(scrollArea, warehouseScroll, content);
            if (lines.Count == 0)
                GUI.Label(new Rect(10, 12, content.width - 20, 33),
                    "Không có vật phẩm ở nhóm này.", body);
            for (int i = 0; i < lines.Count; i++)
            {
                MiniFarmUITheme.Row(new Rect(2, 7 + i * 34, content.width - 4, 31), i);
                GUI.Label(new Rect(10, 10 + i * 34, content.width - 20, 29), lines[i], body);
            }
            GUI.EndScrollView();
            if (data.warehouseLevel < 5)
            {
                int next = data.warehouseLevel + 1;
                GUI.Label(new Rect(area.x + 26, area.y + 378, width - 52, 48),
                    "Lên cấp " + next + ": " + UpgradeGold[next] + " xu + " +
                    UpgradeWood[next] + " gỗ + " + UpgradeNails[next] + " đinh" +
                    "  →  " + WarehouseCapacity[next] + " thể tích", body);
                if (GUI.Button(new Rect(area.x + 40, area.y + 435, width - 80, 42),
                    "NÂNG CẤP KHO")) UpgradeWarehouse();
            }
            else GUI.Label(new Rect(area.x + 25, area.y + 438, width - 50, 35),
                "Kho đã đạt cấp 5.", heading);
            // Legacy stone stays in JSON for backwards-compatibility, but is no
            // longer a tradable item and does not consume volume or appear in UI.
        }


        // ---------------- Garden decorations ----------------
        private static int DecorWidth(int kind) => kind == 3 ? 2 : 1;
        public static Vector2 LegacyDecorBodySize(int kind) => kind==3 ? new Vector2(1.44f,.30f) :
            kind==2 ? new Vector2(.34f,.26f) : kind==4 ? new Vector2(.32f,.26f) :
            kind==0 ? new Vector2(.64f,.24f) : new Vector2(.24f,.60f);
        public static Rect LegacyLocalContact(int kind)
        {
            int w=DecorWidth(kind);
            if(kind<0 || kind>=5)return new Rect(0,0,w,1);
            Vector2 body=LegacyDecorBodySize(kind);
            float cy=kind==2 ? .71f : .5f;
            return new Rect(w*.5f-body.x*.5f,cy-body.y*.5f,body.x,body.y);
        }
        public static Vector2Int LegacyFineOffset(int kind,int dx,int dy)
        {
            if(kind<0 || kind>=5)return Vector2Int.zero;
            return new Vector2Int(Mathf.Clamp(dx,-MiniFarmDecorationVisual.FineLimit,MiniFarmDecorationVisual.FineLimit),
                Mathf.Clamp(dy,-MiniFarmDecorationVisual.FineLimit,MiniFarmDecorationVisual.FineLimit));
        }
        public static Rect LegacyContact(int kind,int x,int y,int dx=0,int dy=0)
        {
            Rect r=LegacyLocalContact(kind);
            Vector3 d=MiniFarmDecorationVisual.OffsetWorld(LegacyFineOffset(kind,dx,dy));
            r.position+=new Vector2(x+d.x,y+d.y);
            return r;
        }
        public bool HasStandardDecorationInRect(Rect area,int ignore=-1)
        {
            if(data==null || data.decorations==null)return false;
            for(int i=0;i<data.decorations.Count;i++)
            {
                if(i==ignore)continue;
                GardenDecor p=data.decorations[i];
                if(MiniFarmDecorationVisual.ContactsOverlap(area,LegacyContact(p.kind,p.x,p.y,p.fineX,p.fineY)))return true;
            }
            return false;
        }
        public bool HasSiteOrOrchardInRect(Rect area)
        {
            if(data==null)return false;
            for(int i=0;i<data.placed.Length;i++)
                if(data.placed[i] && MiniFarmDecorationVisual.ContactsOverlap(area,
                    new Rect(data.placeX[i],data.placeY[i],SiteWidth(i),SiteHeight(i))))return true;
            foreach(OrchardTree tree in data.orchardTrees)
                if(MiniFarmDecorationVisual.ContactsOverlap(area,new Rect(tree.x,tree.y,1,1)))return true;
            return false;
        }
        private static Vector3 LegacyDecorPosition(int kind,int x,int y,Vector2Int fine) =>
            new Vector3(x+DecorWidth(kind)*.5f,y+(kind==2?1f:.5f),0f)+MiniFarmDecorationVisual.OffsetWorld(fine);
        private string DecorStockSummary()
        {
            if (data == null || data.decorStock == null) return "Chưa có";
            List<string> parts = new List<string>();
            for (int i = 0; i < 5; i++)
                if (data.decorStock[i] > 0) parts.Add(DecorNames[i] + " ×" + data.decorStock[i]);
            string more=MiniFarmDecorationSystem.StockSummary();
            if(more!="Chưa có")parts.Add(more);
            return parts.Count > 0 ? string.Join(" • ",parts.ToArray()) : "Chưa có";
        }
        private void BuyDecor(int kind)
        {
            if (Farm == null || kind < 0 || kind >= 6) return;
            int qty = tradeQuantity;
            if (data.decorStock[kind] + qty > 999)
            { Notice("Số lượng trang trí quá lớn."); return; }
            if (!HasRoom(qty * DecorVolumes[kind]))
            { Notice("Kho không đủ chỗ cho đồ trang trí."); return; }
            if (!Farm.TrySpendGold(qty * DecorPrices[kind]))
            { Notice("Không đủ xu mua đồ trang trí."); return; }
            data.decorStock[kind] += qty;
            MiniFarmAudioSystem.Play("purchase");
            Notice("Đã mua " + qty + " " + DecorNames[kind] + ". Nhấn K để đặt.");
        }
        private Sprite DecorSprite(int kind)
        {
            if (kind < 0 || kind >= DecorSprites.Length) return null;
            return Resources.Load<Sprite>("GardenDecor/" + DecorSprites[kind]);
        }
        private void DrawDecorations()
        {
            if (visualRoot == null || data == null) return;
            if (decorRoot != null) { decorRoot.gameObject.SetActive(false); Destroy(decorRoot.gameObject); }
            GameObject parent = new GameObject("StandardDecorations");
            parent.transform.SetParent(visualRoot, false);
            decorRoot = parent.transform;
            foreach (GardenDecor entry in data.decorations)
            {
                Sprite sprite = DecorSprite(entry.kind);
                if (sprite == null) continue;
                GameObject obj = new GameObject("Decor_" + entry.kind + "_" + entry.x + "_" + entry.y);
                obj.transform.SetParent(decorRoot, false);
                obj.transform.position = LegacyDecorPosition(entry.kind,entry.x,entry.y,
                    LegacyFineOffset(entry.kind,entry.fineX,entry.fineY));
                SpriteRenderer sr = obj.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingOrder = entry.kind == 5 ? -50 : 20;
                if (entry.kind != 5) SetGroundSorting(sr);
                if (entry.kind == 5) continue; // Paving is walkable.
                BoxCollider2D c = obj.AddComponent<BoxCollider2D>();
                c.isTrigger = false;
                c.size = LegacyDecorBodySize(entry.kind);
                c.offset = entry.kind == 2 ? new Vector2(0, -.29f) : Vector2.zero;
            }
        }
        private int NearestDecorIndex(float distance)
        {
            if (player == null || data == null) return -1;
            float best = distance * distance;
            int index = -1;
            for (int i = 0; i < data.decorations.Count; i++)
            {
                GardenDecor d = data.decorations[i];
                Vector2 point=LegacyContact(d.kind,d.x,d.y,d.fineX,d.fineY).center;
                float sq = ((Vector2)player.transform.position - point).sqrMagnitude;
                if (sq < best) { best = sq; index = i; }
            }
            return index;
        }
        private void ReclaimNearestDecor()
        {
            int index = NearestDecorIndex(2.6f);
            if (index < 0) { Notice("Hãy đến gần đồ trang trí để thu hồi."); return; }
            GardenDecor d = data.decorations[index];
            if (!HasRoom(DecorVolumes[d.kind]))
            { Notice("Kho đã đầy; không đủ chỗ cất đồ trang trí."); return; }
            data.decorStock[d.kind]++;
            data.decorations.RemoveAt(index);
            DrawDecorations();
            MiniFarmAudioSystem.Play("remove");
            Notice("Đã thu hồi " + DecorNames[d.kind] + " vào kho.");
        }
        private void DrawDecorationMenu(Rect area, float width)
        {
            GUI.Label(new Rect(area.x+22,area.y+18,width-44,34),
                "TRANG TRÍ • CHỌN ĐỒ TRONG KHO",heading);
            GUI.Label(new Rect(area.x+22,area.y+58,width-44,35),
                "Kho: "+UsedSpace+"/"+Cap+" • K / E / Esc: đóng",body);
            float tabWidth=(width-38f)/MiniFarmDecorationSystem.DecorCategoryCount;
            for(int i=0;i<MiniFarmDecorationSystem.DecorCategoryCount;i++)
            {
                int index=i;
                if(MiniFarmUITheme.TabButton(new Rect(area.x+19f+i*tabWidth,area.y+101f,
                    tabWidth-4f,37f),MiniFarmDecorationSystem.DecorCategoryName(i),decorPage==i,true))decorPage=index;
            }
            int[] kinds=MiniFarmDecorationSystem.KPageItems(decorPage);
            const float rowH=59f;
            float cardWidth=(width-66f)*.5f;
            for(int i=0;i<kinds.Length;i++)
            {
                int item=kinds[i];
                bool old=item<0;
                int kind=-item-1;
                string name=old?DecorNames[kind]:MiniFarmDecorationSystem.ItemName(item);
                int count=old?data.decorStock[kind]:MiniFarmDecorationSystem.StockCount(item);
                string label="Trong kho: "+count+"  •  Bấm để đặt";
                Rect card=new Rect(area.x+29f+(i%2)*(cardWidth+8f),
                    area.y+145f+(i/2)*rowH,cardWidth,rowH-5f);
                if(MiniFarmUITheme.CatalogButton(card,name,label,MiniFarmUITheme.DecorIcon(item)))
                {
                    if(count<1)Notice("Chưa có "+name+". Hãy mua trong Shop.");
                    else if(old)
                    { decorSelected=kind; CloseMenus(); StartDecorPreview(false); }
                    else MiniFarmDecorationSystem.StartPlacementFromK(item);
                }
            }
            if(decorPage==4 && GUI.Button(new Rect(area.x+29f,area.y+220f,
                width-58f,43f),"THU HỒI ĐÁ LÁT • KÉO CHỌN VÙNG"))
                MiniFarmDecorationSystem.StartPlacementFromK(19,true);
            GUI.Label(new Rect(area.x+35f,area.y+448f,width-70f,42f),
                "Đá lát cần đường đất (vùng tối đa 8×8). Đồ mới/rào hoa/cây cảnh: Shift+M dời, Shift+Backspace cất.\nRào thường, đèn, ghế, chậu: M di dời • Backspace cất món đã mua gần nhất.",small);
        }
        private void StartDecorPreview(bool move)
        {
            if (decorPreviewMode) CancelDecorPreview();
            decorMovingIndex = move ? NearestDecorIndex(2.6f) : -1;
            if (move && decorMovingIndex < 0)
            { Notice("Không có đồ trang trí gần nhân vật để di dời."); return; }
            if (data.decorations.Count >= DecorLimit && !move)
            { Notice("Đã đạt giới hạn trang trí để giữ game nhẹ."); return; }
            if (move) decorSelected = data.decorations[decorMovingIndex].kind;
            if (!move && data.decorStock[decorSelected] < 1)
            { Notice("Chưa mua " + DecorNames[decorSelected] + "."); return; }
            decorFine=move ? new Vector2Int(data.decorations[decorMovingIndex].fineX,data.decorations[decorMovingIndex].fineY) : Vector2Int.zero;
            decorPreviewMode = true;
            decorPreviewOpenedFrame = Time.frameCount;
            GameObject ghost = new GameObject("StandardDecor_Preview");
            MiniFarmRuntimeHierarchy.Attach(ghost, SceneManager.GetActiveScene());
            decorGhost = ghost;
            decorGhostRenderer = ghost.AddComponent<SpriteRenderer>();
            decorGhostRenderer.sprite = DecorSprite(decorSelected);
            decorGhostRenderer.sortingOrder = 200;
            UpdateDecorPreview();
        }
        private void CancelDecorPreview()
        {
            decorPreviewMode = false;
            decorMovingIndex = -1;
            if (decorGhost != null) Destroy(decorGhost);
            decorGhost = null; decorGhostRenderer = null;
        }
        private bool DecorSpotValid(int kind, int x, int y, int ignore, out string reason)
        {
            reason = "";
            if (kind == 5)
                return MiniFarmDecorationSystem.CanPlacePaving(x,y,out reason);
            return MiniFarmDecorationSystem.CanPlaceFreeDecoration(
                LegacyContact(kind,x,y,decorFine.x,decorFine.y),-1,ignore,out reason);
        }
        private void UpdateDecorPreview()
        {
            Mouse mouse = Mouse.current;
            Camera camera = Camera.main;
            if (mouse == null || camera == null) return;
            Vector2 pt = mouse.position.ReadValue();
            Vector3 world = camera.ScreenToWorldPoint(new Vector3(pt.x, pt.y,
                Mathf.Abs(camera.transform.position.z)));
            if(decorSelected>=0 && decorSelected<5)
                MiniFarmDecorationVisual.CursorContact(world,LegacyLocalContact(decorSelected),out decorX,out decorY,out decorFine);
            else
            {
                decorX=Mathf.FloorToInt(world.x);decorY=Mathf.FloorToInt(world.y);
                decorFine=Vector2Int.zero;
            }
            decorValid = DecorSpotValid(decorSelected, decorX, decorY,
                decorMovingIndex, out decorReason);
            if (decorGhostRenderer != null)
            {
                decorGhost.transform.position = LegacyDecorPosition(decorSelected,decorX,decorY,decorFine);
                decorGhostRenderer.color = decorValid ?
                    new Color(.4f, 1f, .55f, .65f) : new Color(1f, .25f, .25f, .7f);
            }
        }
        private void ConfirmDecorPreview()
        {
            if (Time.frameCount == decorPreviewOpenedFrame) return;
            decorLastConfirmationFrame = Time.frameCount;
            if (!decorValid) { Notice(decorReason); return; }
            if (decorMovingIndex >= 0)
            {
                data.decorations[decorMovingIndex].x = decorX;
                data.decorations[decorMovingIndex].y = decorY;
                data.decorations[decorMovingIndex].fineX = decorFine.x;
                data.decorations[decorMovingIndex].fineY = decorFine.y;
                Notice("Đã di dời " + DecorNames[decorSelected] + ".");
            }
            else
            {
                if (data.decorStock[decorSelected] <= 0)
                { Notice("Không còn vật phẩm này trong kho."); CancelDecorPreview(); return; }
                data.decorStock[decorSelected]--;
                data.decorations.Add(new GardenDecor { kind=decorSelected, x=decorX, y=decorY, fineX=decorFine.x, fineY=decorFine.y });
                Notice("Đã đặt " + DecorNames[decorSelected] + ".");
            }
            MiniFarmAudioSystem.Play(decorSelected == 5 ? "pave" : "place");
            CancelDecorPreview();
            DrawDecorations();
        }

        private static void AppendToolLine(List<string> rows, string name,
            int remainingUses, int usesPerTool, int unitVolume)
        {
            if (remainingUses <= 0) return;
            int count = Mathf.CeilToInt((float)remainingUses / usesPerTool);
            rows.Add(name + "    ×" + count + "   (còn " + remainingUses +
                " lượt)   •   " + (count * unitVolume) + " thể tích");
        }

        private void DrawPermitButton(int index, float x, float y, float width)
        {
            if (data.unlocked[index]) return;
            string text = ZoneNames[index] + "   " + ZonePrice[index] +
                " xu  |  Dọn " + ZoneCleared[index] + "  |  Kho " + ZoneWarehouse[index];
            if (GUI.Button(new Rect(x, y, width, 48f), text)) BuyZone(index);
        }
        private void SetupStyles()
        {
            if (heading != null) return;
            heading = new GUIStyle(GUI.skin.label);
            heading.fontSize = 17; heading.fontStyle = FontStyle.Bold;
            heading.normal.textColor = MiniFarmUITheme.Text; heading.wordWrap = true;
            body = new GUIStyle(heading); body.fontSize = 14; body.fontStyle = FontStyle.Normal;
            small = new GUIStyle(body); small.fontSize = 12;
        }
        private static void Panel(Rect rect)
        {
            MiniFarmUITheme.Panel(rect);
        }
    }
}
