using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    // The decoration system is additive. The existing Farming/Expansion systems remain the owners of
    // clock, money, energy, crops, tools, the shop interaction E and the 5 save slots.
    [DisallowMultipleComponent]
    public sealed class MiniFarmDecorationSystem : MonoBehaviour
    {
        [Serializable] public sealed class Cell { public int x, y; }
        [Serializable] public sealed class Placement { public int kind, x, y; public int fineX, fineY; }
        [Serializable] public sealed class State
        {
            public int version = 2;
            // Legacy flag kept ONLY for migration of experimental auto-pruned paths.
            public bool coreRoadInitialized;
            public int[] inventory = new int[CatalogSlotCount];
            public List<Cell> created = new List<Cell>();
            public List<Cell> reverted = new List<Cell>();
            public List<Cell> paved = new List<Cell>();
            public List<Placement> placed = new List<Placement>();
        }
        // No forest generation, map clearing or automatic road removal in this edition.
        // All decorations must be purchased. Existing MainFarm stays exactly unchanged.
        private static readonly string[] Names = {
            "Hoa trắng", "Hoa đỏ", "Hoa hồng", "Hoa vàng", "Nấm đỏ", "Nấm nâu",
            "Cỏ ngắn", "Cỏ cao", "Bụi hoa", "Kiện rơm", "Cuộn rơm", "Thùng gỗ",
            "Biển chỉ đường", "Bù nhìn", "Xe cút kít", "Giàn hoa gỗ", "Xe bán tải",
            "Cối xay gió", "Tháp đồng hồ", "Đá lát đường", null,
            "Hàng rào hoa ngang", "Hàng rào hoa dọc", "Cây lá nhọn xanh",
            "Cây lá nhọn ôliu", "Cây tán xanh", "Cây tán hồng", "Cây tán vàng"
        };
        private static readonly int[] Prices = {
            50, 60, 45, 45, 55, 35, 20, 32, 120, 140, 300, 110,
            185, 450, 550, 1200, 4500, 5000, 6000, 35, 0, 130, 130,
            350, 350, 450, 500, 500
        };
        private static readonly int[] Volumes = {
            1,1,1,1,1,1,1,1,2,2,4,2,2,3,4,6,12,12,18,1,0,3,3,3,3,4,4,4
        };
        private const int CatalogSlotCount = 28;
        private const int PreTreeCatalogSlotCount = 23;
        private static readonly string[] DecorCategories = {
            "Sân vườn", "Hoa/Nấm/Cỏ", "Rơm/Vật dụng", "Công trình", "Đá lát", "Cây cảnh"
        };
        public static int DecorCategoryCount => DecorCategories.Length;
        public static string DecorCategoryName(int category) =>
            category >= 0 && category < DecorCategories.Length ? DecorCategories[category] : "Trang trí";
        private const int PavingId = 19;
        // Older saves used item 20 for a decorative swamp. It is no
        // longer a game item; only the old numeric value is read during migration.
        // Never reuse this reserved slot. New flower fences are IDs 21 and 22.
        private const int LegacySwampId = 20;
        private const int LegacySwampPurchasePrice = 85;
        private int pendingLegacyRefundGold;
        private const int MaxPlacements = 260;
        private const int MaxRoutes = 1000;
        // Older maps contained grass tiles in the Paths layer.
        // Removing that paint must not hide a paving stone already bought/saved
        // there. These cells are only a legacy render allowance; they are NOT
        // dirt and never authorize buying/placing a new stone on grass.
        private static readonly HashSet<string> LegacyGrassPathCells = new HashSet<string> {
            "-11:-4", "-9:-3", "-8:-3", "-7:-3", "-6:-3", "-5:-3", "-4:-3", "-3:-3", "-2:-3",
            "-9:-2", "-8:-2", "-7:-2", "-6:-2", "-5:-2", "-4:-2", "-3:-2", "-2:-2",
            "21:0", "22:0", "23:0", "24:0", "25:0", "26:0", "27:0", "28:0", "29:0",
            "30:0", "31:0", "32:0", "33:0", "-2:9"
        };

        public static MiniFarmDecorationSystem Instance { get; private set; }
        private static string pendingJson;
        public static bool InputModal => Instance != null && Instance.ownsInput;
        public static int StoredVolumeCurrent => Instance == null ? 0 : Instance.StockVolume;
        public static bool BlockOldInput => InputModal;
        public static bool HasPurchasedGroundCoverInArea(int x, int y, int width, int height)
        {
            if (Instance==null || Instance.state==null) return false;
            foreach (Placement item in Instance.state.placed)
                if (MiniFarmDecorationVisual.IsGroundCover(item.kind) &&
                    Overlap(x,y,width,height,item.x,item.y,1,1)) return true;
            return false;
        }

        // Exact saved footprints, not a sprite/collider radius, are authoritative
        // when the legacy decoration menu checks the newer catalog.
        public static bool HasPurchasedSolidDecorationInArea(int x,int y,int width,int height)
        {
            if(Instance==null || Instance.state==null) return false;
            foreach(Placement item in Instance.state.placed)
                if(MiniFarmDecorationVisual.IsPlaceable(item.kind) &&
                    !MiniFarmDecorationVisual.IsGroundCover(item.kind) &&
                    MiniFarmDecorationVisual.ContactsOverlap(new Rect(x,y,width,height),
                        MiniFarmDecorationVisual.Contact(item.kind,item.x,item.y,item.fineX,item.fineY))) return true;
            return false;
        }

        public static bool OwnsPurchasedDecoration(Transform candidate) =>
            Instance!=null && Instance.decorRoot!=null && candidate!=null && candidate.IsChildOf(Instance.decorRoot);

        // Read-only: the barn move preview must never leave purchased hay behind,
        // or be moved/placed over a hay footprint that happens to have a small collider.
        public static bool HasPurchasedHayInArea(int x, int y, int width, int height)
        {
            if (Instance==null || Instance.state==null) return false;
            return MiniFarmPaddockLayout.HayOverlapsArea(Instance.state.placed,x,y,width,height);
        }

        private State state = new State();
        private Tilemap ground, paths, pavingMap;
        private TileBase pathTile;
        private Tile generatedPathTile;
        private readonly Dictionary<string, TileBase> originalPaths = new Dictionary<string, TileBase>();
        // Tracks runtime paths drawn by the decoration system, so removing a path also erases its old Tilemap sprite.
        private readonly HashSet<string> renderedCreatedPaths = new HashSet<string>();
        private Tile sharedPavingTile;
        private int shovelModeBeforePaving;
        private readonly Dictionary<int, Sprite> spriteCache = new Dictionary<int, Sprite>();
        private Transform decorRoot;
        private MiniFarmPlayerController player;
        private bool previewMode, ownsInput;
        private int selected, moving=-1;
        // 0 ordinary shovel, 1 dig path, 2 restore grass, 3 lay paving, 4 lift paving.
        private int routeMode;
        private bool previewRoad;
        private bool draggingCells;
        private int dragStartX, dragStartY, dragEndX, dragEndY;
        private int previewCount;
        private readonly List<SpriteRenderer> areaIndicators = new List<SpriteRenderer>();
        private int previewLastX=int.MinValue, previewLastY=int.MinValue;
        private int previewLastEndX=int.MinValue, previewLastEndY=int.MinValue;
        private const int MaxBrushSide = 8;
        private const int MaxBrushCells = 64;
        private int previewX, previewY;
        private Vector2Int previewFine;
        private bool previewValid;
        private string previewReason="";
        private GameObject preview;
        private SpriteRenderer previewRenderer;
        private int blockFrame=-1;
        private GUIStyle textStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnScene;
            SceneManager.sceneLoaded += OnScene;
        }
        private static void OnScene(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "MainMenu")
            {
                pendingJson = null;
                if (Instance != null) Destroy(Instance.gameObject);
                return;
            }
            if (scene.name != "MainFarm" && scene.name != "FarmHouse") return;
            if (Instance == null)
            {
                GameObject host = new GameObject("LandscapeDecorSystem");
                Instance = host.AddComponent<MiniFarmDecorationSystem>();
                DontDestroyOnLoad(host);
            }
            Instance.StopAllCoroutines();
            Instance.StartCoroutine(Instance.SetupSceneAfterOneFrame());
        }
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance=this;
            if (pendingJson != null) SetState(pendingJson);
        }
        private void OnDestroy()
        {
            if (Instance == this) Instance=null;
            RemoveVisuals();
            ReleasePreviewVisuals();
        }
        private bool OnFarm => SceneManager.GetActiveScene().name == "MainFarm";
        private int StockVolume
        {
            get
            {
                int result=0;
                if (state == null || state.inventory == null) return 0;
                for (int i=0;i<Mathf.Min(state.inventory.Length, Volumes.Length);i++)
                    result+=state.inventory[i]*Volumes[i];
                return result;
            }
        }
        public static string ExportJson()
        {
            return Instance == null ? pendingJson : JsonUtility.ToJson(Instance.state);
        }
        public static void ValidateJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            if (json.Length > 300000) throw new ArgumentException("Du lieu trang tri qua lon.");
            State candidate=JsonUtility.FromJson<State>(json);
            if (candidate==null || (candidate.version!=1 && candidate.version!=2) || candidate.inventory==null ||
                (candidate.inventory.Length != CatalogSlotCount &&
                 candidate.inventory.Length != PreTreeCatalogSlotCount &&
                 candidate.inventory.Length != PavingId + 1 &&
                 candidate.inventory.Length != LegacySwampId + 1) || candidate.created==null ||
                candidate.reverted==null || candidate.paved==null || candidate.placed==null ||
                candidate.created.Count>MaxRoutes || candidate.reverted.Count>MaxRoutes ||
                candidate.paved.Count>MaxRoutes || candidate.placed.Count>MaxPlacements)
                throw new ArgumentException("Save trang tri khong hop le.");
            foreach (int count in candidate.inventory)
                if (count<0 || count>999) throw new ArgumentException("Kho trang tri sai.");
            List<Placement> checkedPlacements=new List<Placement>();
            foreach (Placement p in candidate.placed)
            {
                if (p==null || (!MiniFarmDecorationVisual.IsPlaceable(p.kind) &&
                     p.kind != LegacySwampId) || (p.kind != LegacySwampId &&
                     p.kind >= candidate.inventory.Length) ||
                    p.x < -20 || p.y < -20 || p.x > 39 || p.y > 21)
                    throw new ArgumentException("Vi tri trang tri sai.");
                if (MiniFarmDecorationVisual.FineOffset(p.kind,p.fineX,p.fineY) != new Vector2Int(p.fineX,p.fineY))
                    throw new ArgumentException("Do lech trang tri khong hop le.");
                Rect area=MiniFarmDecorationVisual.Contact(p.kind,p.x,p.y,p.fineX,p.fineY);
                foreach(Placement previous in checkedPlacements)
                    if(MiniFarmDecorationVisual.PlacementLayersConflict(p.kind,previous.kind) &&
                        MiniFarmDecorationVisual.ContactsOverlap(area,MiniFarmDecorationVisual.Contact(
                            previous.kind,previous.x,previous.y,previous.fineX,previous.fineY)) &&
                        !MiniFarmDecorationVisual.WasDisjointGridPair(p.kind,p.x,p.y,p.fineX,p.fineY,
                            previous.kind,previous.x,previous.y,previous.fineX,previous.fineY))
                        throw new ArgumentException("Trang tri de trung.");
                checkedPlacements.Add(p);
            }
            CheckCells(candidate.created);CheckCells(candidate.reverted);CheckCells(candidate.paved);
        }
        private static void CheckCells(List<Cell> cells)
        {
            HashSet<string> keys=new HashSet<string>();
            foreach (Cell cell in cells)
            {
                if (cell==null || cell.x < -20 || cell.x > 39 || cell.y < -20 ||
                    cell.y > 21 || !keys.Add(Key(cell.x,cell.y)))
                    throw new ArgumentException("O duong sai hoac bi lap.");
            }
        }
        public static void RestoreFromJson(string json)
        {
            ValidateJson(json);
            pendingJson=json ?? "";
            if (Instance!=null) Instance.SetState(json);
        }
        private void SetState(string json)
        {
            State next=string.IsNullOrEmpty(json) ? new State() : JsonUtility.FromJson<State>(json);
            state = UpgradeState(next, out pendingLegacyRefundGold);
            if (OnFarm) { ApplyPathChanges(); DrawDecorations(); }
        }
        // Pure state migration also used by the Editor audit; never touches Scene,
        // active gameplay or save files. Callers validate external JSON first.
        private static State UpgradeState(State next, out int refundGold)
        {
            if (next==null) next=new State();
            if (next.inventory == null) next.inventory = new int[Names.Length];
            // remove the withdrawn swamp item from the public economy.
            // Preserve the first 20 legacy IDs (19 = paving); never reindex.
            // For older slots, refund unplaced and placed swamp units once
            // per load from the original saved gold balance, before rewriting JSON.
            int legacySwampCount = next.inventory.Length > LegacySwampId ?
                Mathf.Max(0, next.inventory[LegacySwampId]) : 0;
            if (next.inventory.Length != Names.Length)
            {
                int[] compatible = new int[Names.Length];
                Array.Copy(next.inventory, compatible,
                    Mathf.Min(next.inventory.Length, compatible.Length));
                next.inventory = compatible;
            }
            // Clear the retired slot before export: loading the migrated save again
            // must not refund those swamp items twice or turn them into new fences.
            next.inventory[LegacySwampId] = 0;
            if (next.placed != null)
            {
                for (int i = next.placed.Count - 1; i >= 0; i--)
                {
                    if (next.placed[i].kind == LegacySwampId)
                    {
                        next.placed.RemoveAt(i);
                        legacySwampCount++;
                    }
                }
            }
            refundGold = Mathf.Min(99999,
                legacySwampCount * LegacySwampPurchasePrice);
            if (next.created==null) next.created=new List<Cell>();
            if (next.reverted==null) next.reverted=new List<Cell>();
            if (next.paved==null) next.paved=new List<Cell>();
            if (next.placed==null) next.placed=new List<Placement>();
            // Earlier saves may omit original path cells.
            // Restore those original paths on a fresh Scene load. User-created paths,
            // purchased decorations and paving are preserved. The old reverted set
            // cannot distinguish automatically cleared roads from user edits.
            if (next.coreRoadInitialized)
            {
                next.reverted.Clear();
                next.coreRoadInitialized = false;
                Debug.Log("[Decoration] Restored starter Scene paths from old experimental auto-prune.");
            }
            // Schema v1 is readable; layered placements require the schema v2 reader.
            // IDs, amounts and coordinates are preserved, never copied back to older schemas.
            next.version = 2;
            return next;
        }
        private IEnumerator SetupSceneAfterOneFrame()
        {
            ownsInput=previewMode=false;
            routeMode=0; moving=-1;
            ReleasePreviewVisuals();
            RemoveVisuals();
            yield return null;
            if (!OnFarm) yield break;
            player=FindFirstObjectByType<MiniFarmPlayerController>();
            GameObject g=GameObject.Find("Ground");
            GameObject p=GameObject.Find("Paths");
            ground=g!=null?g.GetComponent<Tilemap>():null;
            paths=p!=null?p.GetComponent<Tilemap>():null;
            if (ground==null || paths==null)
            { Notice("Decoration: Thiếu Tilemap Ground / Paths."); yield break; }
            CaptureOriginalPaths();
            if (pathTile==null)
            { Notice("Thiếu hình đường đất WorldDecor/SandPath; kiểm tra tài nguyên bản cài."); yield break; }
            GameObject pave=new GameObject("Paving");
            Grid grid=paths.GetComponentInParent<Grid>();
            pave.transform.SetParent(grid!=null?grid.transform:null,false);
            pavingMap=pave.AddComponent<Tilemap>();
            TilemapRenderer render=pave.AddComponent<TilemapRenderer>();
            TilemapRenderer pathRenderer=paths.GetComponent<TilemapRenderer>();
            if (pathRenderer!=null)
            {
                render.sortingLayerID=pathRenderer.sortingLayerID;
                render.sortingOrder=pathRenderer.sortingOrder+1;
            }
            // Authored dirt roads and player-made changes share the same path layer.
            ApplyPathChanges();
            DrawDecorations();
        }
        private void CaptureOriginalPaths()
        {
            originalPaths.Clear();
            pathTile=null;
            if (paths==null) return;
            // Snapshot bounds before removing invalid paint. Grass belongs to
            // Ground; it must not become an invisible road/placement exclusion.
            BoundsInt bounds=paths.cellBounds;
            foreach (Vector3Int pos in bounds.allPositionsWithin)
            {
                TileBase tile=paths.GetTile(pos);
                if (tile==null) continue;
                Sprite sprite=paths.GetSprite(pos);
                if (sprite!=null && sprite.name=="Grass_SeamSafe")
                { paths.SetTile(pos,null); continue; }
                originalPaths[Key(pos.x,pos.y)]=tile;
                // Pick the centre dirt tile explicitly, never an arbitrary first
                // cell (which was sometimes grass or a border in older scenes).
                if (pathTile==null && (tile.name=="Path_Dirt_Center" ||
                    sprite!=null && (sprite.name=="Dirt_SeamSafe" || sprite.name=="SandPath")))
                    pathTile=tile;
            }
            if (pathTile==null)
            {
                if (generatedPathTile==null)
                {
                    Sprite fallback=Resources.Load<Sprite>("WorldDecor/SandPath");
                    if (fallback==null) return;
                    generatedPathTile=ScriptableObject.CreateInstance<Tile>();
                    generatedPathTile.name="Runtime_DirtPath";
                    generatedPathTile.hideFlags=HideFlags.DontSave;
                    generatedPathTile.sprite=fallback;
                    generatedPathTile.colliderType=Tile.ColliderType.None;
                }
                pathTile=generatedPathTile;
            }
        }
        private void RemoveVisuals()
        {
            if (decorRoot!=null) Destroy(decorRoot.gameObject);
            if (pavingMap!=null) Destroy(pavingMap.gameObject);
            decorRoot=null;pavingMap=null;
            originalPaths.Clear();renderedCreatedPaths.Clear();pathTile=null;
            if (generatedPathTile!=null)
            {
                if (Application.isPlaying) Destroy(generatedPathTile);
                else DestroyImmediate(generatedPathTile);
            }
            generatedPathTile=null;
            if (sharedPavingTile!=null) Destroy(sharedPavingTile);
            sharedPavingTile=null;
        }
        private static string Key(int x,int y) => x+":"+y;
        private static int Width(int id) => MiniFarmDecorationVisual.Width(id);
        private static int Height(int id) => MiniFarmDecorationVisual.Height(id);
        private static bool IsCatalogItem(int id) => id == PavingId ||
            MiniFarmDecorationVisual.IsPlaceable(id);
        private static bool Contains(List<Cell> cells,int x,int y)
        { foreach (Cell cell in cells) if (cell.x==x && cell.y==y) return true;return false; }
        private static void RemoveCell(List<Cell> cells,int x,int y)
        { for(int i=cells.Count-1;i>=0;i--) if(cells[i].x==x && cells[i].y==y) cells.RemoveAt(i); }
        private static void AddCell(List<Cell> cells,int x,int y)
        { if (!Contains(cells,x,y)) cells.Add(new Cell{x=x,y=y}); }
        // The decoration system owns paving. Older stock and already
        // placed garden pavers are adopted in-memory only after a safe Save import.
        public static int StockCount(int id)
        {
            if (Instance==null || !IsCatalogItem(id)) return 0;
            return Instance.state.inventory[id];
        }
        // Farming.Load calls this immediately AFTER restoring the base gold.
        // A second Load reads the slot's original gold again, so no duplication.
        public static int TakeLegacySwampRefund()
        {
            if (Instance == null) return 0;
            int value = Instance.pendingLegacyRefundGold;
            Instance.pendingLegacyRefundGold = 0;
            return value;
        }
        public static string ItemName(int id)
        {
            return IsCatalogItem(id) ? Names[id] : "Vật phẩm không hợp lệ";
        }
        // Shop icons, K icons and placement previews share the same resource lookup.
        public static Sprite ItemSprite(int id)
        {
            if (!IsCatalogItem(id)) return null;
            if (Instance != null) return Instance.GetSprite(id);
            return id == PavingId ? Resources.Load<Sprite>("GardenDecor/PavingStone") :
                MiniFarmDecorationVisual.LoadSprite(id);
        }
        public static int AbsorbLegacyPavingStock(int count)
        {
            if (Instance==null || count<=0) return 0;
            int available=Mathf.Max(0,999-Instance.state.inventory[PavingId]);
            int moved=Mathf.Min(count,available);
            Instance.state.inventory[PavingId]+=moved;
            return moved;
        }
        public static bool AbsorbLegacyPavingCell(int x,int y)
        {
            if (Instance==null) return false;
            if (Contains(Instance.state.paved,x,y)) return true;
            if (Instance.state.paved.Count>=MaxRoutes) return false;
            // A legacy placed paving square can be located at any existing road tile.
            // Keep a non-road legacy square in the legacy garden list rather than hiding it.
            if (Instance.paths!=null && !Instance.Dirt(x,y)) return false;
            AddCell(Instance.state.paved,x,y);
            Instance.ApplyPathChanges();
            return true;
        }
        public static List<string> InventoryLines()
        {
            List<string> result=new List<string>();
            if (Instance==null) return result;
            for (int id=0;id<Names.Length;id++)
            {
                if (!IsCatalogItem(id)) continue;
                int count=Instance.state.inventory[id];
                if (count>0)result.Add(Names[id]+" ×"+count+
                    " • "+(count*Volumes[id])+" thể tích");
            }
            return result;
        }
        public static string StockSummary()
        {
            if (Instance==null) return "Chưa có";
            List<string> parts=new List<string>();
            for (int i=0;i<Names.Length;i++)
                if (IsCatalogItem(i) && Instance.state.inventory[i]>0)
                    parts.Add(Names[i]+" ×"+Instance.state.inventory[i]);
            return parts.Count==0?"Chưa có":string.Join(" • ",parts.ToArray());
        }

        public static bool IsDirtCell(int x, int y)
        {
            return Instance != null && Instance.OnFarm && Instance.Dirt(x,y);
        }
        public static bool IsPavedCell(int x, int y)
        {
            return Instance != null && Instance.OnFarm && Contains(Instance.state.paved, x, y);
        }
        // Called by the garden paving validator: tolerate adjacent Shop/house
        // colliders but reject a tile that is not path terrain or already occupied.
        public static bool CanPlacePaving(int x, int y, out string reason)
        {
            reason = "";
            if (Instance == null || !Instance.OnFarm || Instance.ground == null ||
                !MiniFarmPlacementGrid.HasGroundForCell(Instance.ground, x, y))
            { reason = "Không có nền đất phù hợp."; return false; }
            if (!Instance.Dirt(x, y))
            { reason = "Đá lát chỉ đặt trên đường đất vàng."; return false; }
            if (Contains(Instance.state.paved, x, y))
            { reason = "Ô đường này đã được lát đá."; return false; }
            if (Instance.OccupiedByExistingSystems(x,y,1,1))
            { reason = "Ô đã có cây hoặc vật phẩm khác."; return false; }
            if (Instance.GroundSurfaceForbidden(x,y,true))
            { reason = "Không thể lát trên nước hoặc ruộng."; return false; }
            return true;
        }
        private bool Dirt(int x,int y)
        {
            string k=Key(x,y);
            return Contains(state.created,x,y) || originalPaths.ContainsKey(k) && !Contains(state.reverted,x,y);
        }
        private void ApplyPathChanges()
        {
            if (paths==null) return;
            // remove previously painted path tiles first. Otherwise a deleted
            // created-path entry leaves an orphan yellow tile visible for the whole session.
            foreach (string key in renderedCreatedPaths)
            {
                string[] xy=key.Split(':');
                paths.SetTile(new Vector3Int(int.Parse(xy[0]),int.Parse(xy[1]),0),null);
            }
            renderedCreatedPaths.Clear();
            // Restore starter-road tiles or reveal the grass tilemap below for reverted paths.
            foreach (var item in originalPaths)
            {
                string[] coords=item.Key.Split(':');
                int x=int.Parse(coords[0]), y=int.Parse(coords[1]);
                paths.SetTile(new Vector3Int(x,y,0),Contains(state.reverted,x,y)?null:item.Value);
            }
            foreach (Cell c in state.created)
            {
                paths.SetTile(new Vector3Int(c.x,c.y,0),pathTile);
                renderedCreatedPaths.Add(Key(c.x,c.y));
            }
            if (pavingMap!=null)
            {
                pavingMap.ClearAllTiles();
                // Both paving catalogs now use the same 16x16 art.
                if (sharedPavingTile==null)
                {
                    sharedPavingTile=ScriptableObject.CreateInstance<Tile>();
                    sharedPavingTile.sprite=Resources.Load<Sprite>("GardenDecor/PavingStone");
                }
                foreach (Cell c in state.paved)
                    if (Dirt(c.x,c.y) || LegacyGrassPathCells.Contains(Key(c.x,c.y)))
                        pavingMap.SetTile(new Vector3Int(c.x,c.y,0),sharedPavingTile);
            }
        }
        private static bool Overlap(int ax,int ay,int aw,int ah,int bx,int by,int bw,int bh)
        {return ax<bx+bw && ax+aw>bx && ay<by+bh && ay+ah>by;}
        private static bool NearHouse(int x,int y)
        {
            // Check actual scene visuals instead of assuming coordinates.
            foreach (string name in new[]{"House_Visual","Shop_Visual","Warehouse_Visual","Dock_Visual","Canopy_Visual","Well_Visual"})
            {
                GameObject obj=GameObject.Find(name);
                if (obj==null) continue;
                SpriteRenderer sr=obj.GetComponentInChildren<SpriteRenderer>();
                Vector2 pt=sr!=null?(Vector2)sr.bounds.center:(Vector2)obj.transform.position;
                float radius=name=="House_Visual"?3.6f:name=="Shop_Visual"||name=="Warehouse_Visual"?2.8f:2.2f;
                if (Mathf.Abs(x+.5f-pt.x)<radius && Mathf.Abs(y+.5f-pt.y)<radius)
                    return true;
            }
            return false;
        }
        // Inspect existing legacy placements without changing their Save representation.
        private bool OccupiedByExistingSystems(int x, int y, int w, int h, int placementKind = -1)
        {
            MiniFarmExpansionSystem exp=MiniFarmExpansionSystem.Instance;
            if(exp==null)return false;
            FieldInfo dataField=typeof(MiniFarmExpansionSystem).GetField("data",
                BindingFlags.NonPublic|BindingFlags.Instance);
            if(dataField==null)return false;
            object data=dataField.GetValue(exp);
            if(data==null)return false;
            Type type=data.GetType();
            bool[] placed=type.GetField("placed")?.GetValue(data) as bool[];
            int[] px=type.GetField("placeX")?.GetValue(data) as int[];
            int[] py=type.GetField("placeY")?.GetValue(data) as int[];
            if(placed!=null && px!=null && py!=null)
                for(int i=0;i<Mathf.Min(placed.Length,Mathf.Min(px.Length,py.Length));i++)
                {
                    if(!placed[i])continue;
                    int ew=i<3?3:i==7?5:12;
                    int eh=i<3?4:i==7?4:9;
                    if(!Overlap(x,y,w,h,px[i],py[i],ew,eh))continue;
                    // only purchased hay IDs 9/10 can use the usable yard
                    // of the owned main barn. Keep every other site/tree/prop check.
                    if(i==3 && exp.CanPlaceHayInPaddock(placementKind,x,y))continue;
                    return true;
                }
            IEnumerable orchard=type.GetField("orchardTrees")?.GetValue(data) as IEnumerable;
            if(orchard!=null)
                foreach(object tree in orchard)
                {
                    if(tree==null)continue;
                    int tx=(int)tree.GetType().GetField("x").GetValue(tree);
                    int ty=(int)tree.GetType().GetField("y").GetValue(tree);
                    if(Overlap(x,y,w,h,tx,ty,1,1))return true;
                }
            if(exp.HasStandardDecorationInRect(new Rect(x,y,w,h)))return true;
            return false;
        }
        private bool IsBlocked(int x,int y,int w,int h,int ignore, bool allowPath,
            int placementKind, out string reason)
        {
            reason="";
            bool groundCover=MiniFarmDecorationVisual.IsGroundCover(placementKind);
            if (ground==null || x < -15 || y < -14 || x+w > 33 || y+h > 16)
            {reason="Ngoài phạm vi đất hợp lệ.";return true;}
            for(int dx=0;dx<w;dx++) for(int dy=0;dy<h;dy++)
            {
                int px=x+dx,py=y+dy;
                if(!MiniFarmPlacementGrid.HasGroundForCell(ground,px,py)) {reason="Không có nền đất.";return true;}
                if(!allowPath && (Dirt(px,py) || Contains(state.paved,px,py)))
                {reason="Vị trí nằm trên đường đi hoặc đá lát.";return true;}
                if(!groundCover && NearHouse(px,py)){reason="Quá gần công trình có sẵn.";return true;}
                foreach (Tilemap map in FindObjectsByType<Tilemap>(FindObjectsSortMode.None))
                    if (map.name!="Ground" && map.name!="Paths" &&
                        (map.name=="Water" || map.name=="Collision" ||
                         map.name.Contains("FarmPlot") || map.name=="Extra_FarmTilemap_Runtime") &&
                         MiniFarmPlacementGrid.OverlapsCell(map,px,py))
                    {reason="Nước, ruộng hoặc vùng cấm.";return true;}
            }
            if(!groundCover && OccupiedByExistingSystems(x,y,w,h,placementKind))
            {reason=MiniFarmPaddockLayout.IsHay(placementKind)
                ? "Chỉ đặt rơm trên đất trống hoặc sân chuồng; tránh nhà chuồng, hàng rào và cổng."
                : "Đã có công trình, cây hoặc trang trí cũ.";return true;}
            if (!groundCover && player!=null && Overlap(x,y,w,h, Mathf.FloorToInt(player.transform.position.x),
                Mathf.FloorToInt(player.transform.position.y),1,1))
            { reason="Không đặt đè người chơi.";return true;}
            for(int i=0;i<state.placed.Count;i++)
            {
                if(i==ignore)continue;
                Placement p=state.placed[i];
                if (MiniFarmDecorationVisual.PlacementLayersConflict(placementKind,p.kind) &&
                    MiniFarmDecorationVisual.ContactsOverlap(new Rect(x,y,w,h),
                        MiniFarmDecorationVisual.Contact(p.kind,p.x,p.y,p.fineX,p.fineY)))
                {reason="Có trang trí khác.";return true;}
            }
            foreach(MiniFarmClearable c in FindObjectsByType<MiniFarmClearable>(FindObjectsSortMode.None))
            {
                if(c==null || !c.gameObject.activeInHierarchy) continue;
                bool existingGrass=MiniFarmDecorationVisual.IsGroundCoverObject(c);
                if (groundCover)
                {
                    // Editor-authored grass is not in state.placed. Prevent a
                    // second ground-cover unit at its actual cell as well.
                    if (!existingGrass) continue;
                    SpriteRenderer grass=c.GetComponent<SpriteRenderer>();
                    if (grass==null) continue;
                    int gx=Mathf.FloorToInt(grass.bounds.center.x);
                    int gy=Mathf.FloorToInt(grass.bounds.min.y+.01f);
                    if (Overlap(x,y,w,h,gx,gy,1,1))
                    {reason="Ô này đã có cỏ trang trí.";return true;}
                    continue;
                }
                if (existingGrass) continue;
                // Catalog props placed through Tools use the same reserved cells
                // as bought props. Their raised sprite pivot is not an obstruction
                // radius: exact neighboring footprints may touch without a gap.
                if(MiniFarmDecorationVisual.TryGetAuthoredFootprint(c,out Rect authored))
                {
                    if(new Rect(x,y,w,h).Overlaps(authored))
                    {reason="Có trang trí trên map; hãy dọn hoặc chọn ô bên cạnh.";return true;}
                    continue;
                }
                Vector2 point=c.transform.position;
                if(point.x>=x-.35f && point.x<x+w+.35f && point.y>=y-.35f && point.y<y+h+.35f)
                {reason="Cần dọn vật cản trước.";return true;}
            }
            // Query the whole ground footprint for every prop. Broad-phase edge
            // contact is allowed; a positive-area intersection with any real solid
            // still blocks placement. No artificial clearance or inset is needed.
            Vector2 checkSize=new Vector2(w,h);
            Rect footprint=new Rect(x,y,w,h);
            Collider2D[] hits=Physics2D.OverlapBoxAll(new Vector2(x+w*.5f,y+h*.5f),checkSize,0f);
            foreach(Collider2D hit in hits)
            {
                if(hit==null||!hit.enabled||hit.isTrigger||!hit.gameObject.activeInHierarchy)continue;
                if(!MiniFarmDecorationVisual.HasInteriorOverlap(footprint,hit.bounds))continue;
                if(player!=null&&(hit.transform==player.transform||hit.transform.IsChildOf(player.transform)))
                {
                    if(!groundCover)
                    { reason="Không đặt trang trí đè người chơi.";return true; }
                    continue;
                }
                if(decorRoot!=null&&hit.transform.IsChildOf(decorRoot))continue;
                if(placementKind>=0 && MiniFarmExpansionSystem.Instance!=null &&
                    MiniFarmExpansionSystem.Instance.OwnsStandardDecoration(hit.transform))continue;
                if(hit is TilemapCollider2D && hit.GetComponent<Tilemap>()==ground)continue;
                if(groundCover && AllowsGroundCoverBelow(hit))continue;
                reason="Có vật cản hoặc Collider công trình.";return true;
            }
            // Existing placed livestock buildings and orchard are checked using their actual visuals/colliders above.
            return false;
        }

        // Shared by both shop catalogs: ground constraints remain tile-based,
        // but decorations reserve only their actual ground contact rectangle.
        public static bool CanPlaceFreeDecoration(Rect area,int ignoreNew,int ignoreLegacy,out string why)
        {
            why="Khong tim thay he thong dat trang tri.";
            return Instance!=null && Instance.OnFarm &&
                Instance.FreeDecorationValid(area,ignoreNew,ignoreLegacy,out why);
        }

        private bool FreeDecorationValid(Rect area,int ignoreNew,int ignoreLegacy,out string why)
        {
            why="";
            if(ground==null || !MiniFarmDecorationVisual.ContactInMap(area))
            {why="Ngoài phạm vi đất hợp lệ.";return false;}
            Tilemap[] maps=FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
            for(int x=Mathf.FloorToInt(area.xMin);x<Mathf.CeilToInt(area.xMax);x++)
            for(int y=Mathf.FloorToInt(area.yMin);y<Mathf.CeilToInt(area.yMax);y++)
            {
                if(!MiniFarmPlacementGrid.HasGroundForCell(ground,x,y))
                {why="Không có nền đất.";return false;}
                if(Dirt(x,y)||Contains(state.paved,x,y))
                {why="Không đặt trên đường đất hoặc đá lát.";return false;}
                foreach(Tilemap map in maps)
                    if((map.name=="Water" || map.name=="Collision" || map.name=="Paving" ||
                        map.name.StartsWith("Path_") || map.name.Contains("FarmPlot") ||
                        map.name=="Extra_FarmTilemap_Runtime") && MiniFarmPlacementGrid.OverlapsCell(map,x,y))
                    {why="Nước, ruộng hoặc vùng cấm.";return false;}
            }
            // Keep entrances and interaction anchors accessible without reserving
            // a broad invisible radius around every fixed building.
            foreach(MiniFarmScenePortal portal in FindObjectsByType<MiniFarmScenePortal>(FindObjectsSortMode.None))
            {
                Vector2 p=portal.transform.position;
                if(MiniFarmDecorationVisual.ContactsOverlap(area,new Rect(p.x-.5f,p.y-.5f,1f,1f)))
                {why="Giữ lối vào nhà thông thoáng.";return false;}
            }
            foreach(MiniFarmInteractionSpot spot in FindObjectsByType<MiniFarmInteractionSpot>(FindObjectsSortMode.None))
            {
                Vector2 p=spot.transform.position;
                if(MiniFarmDecorationVisual.ContactsOverlap(area,new Rect(p.x-.5f,p.y-.5f,1f,1f)))
                {why="Giữ điểm tương tác thông thoáng.";return false;}
            }
            var exp=MiniFarmExpansionSystem.Instance;
            if(exp==null){why="Thiếu hệ thống trang trại.";return false;}
            if(exp.HasSiteOrOrchardInRect(area))
            {why="Có ruộng, chuồng, công trình hoặc cây ăn quả.";return false;}
            if(exp.HasStandardDecorationInRect(area,ignoreLegacy))
            {why="Chân trang trí chồng lên vật khác.";return false;}
            for(int i=0;i<state.placed.Count;i++)
            {
                if(i==ignoreNew)continue;
                Placement p=state.placed[i];
                if(MiniFarmDecorationVisual.IsGroundCover(p.kind))continue;
                if(MiniFarmDecorationVisual.ContactsOverlap(area,
                    MiniFarmDecorationVisual.Contact(p.kind,p.x,p.y,p.fineX,p.fineY)))
                {why="Chân trang trí chồng lên vật khác.";return false;}
            }
            foreach(MiniFarmClearable item in FindObjectsByType<MiniFarmClearable>(FindObjectsSortMode.None))
            {
                if(item==null || !item.gameObject.activeInHierarchy || MiniFarmDecorationVisual.IsGroundCoverObject(item))continue;
                if(!MiniFarmDecorationVisual.TryGetAuthoredContact(item,out Rect body))
                {
                    // Unknown scene objects keep a conservative local exclusion;
                    // exact blocking colliders are also tested below.
                    Vector2 p=item.transform.position;
                    body=new Rect(p.x-.35f,p.y-.35f,.70f,.70f);
                }
                if(MiniFarmDecorationVisual.ContactsOverlap(area,body))
                {why="Có vật cản hoặc trang trí trên map.";return false;}
            }
            foreach(Collider2D hit in Physics2D.OverlapBoxAll(area.center,area.size,0f))
            {
                if(hit==null || !hit.enabled || hit.isTrigger || !hit.gameObject.activeInHierarchy)continue;
                if(OwnsPurchasedDecoration(hit.transform) || exp.OwnsStandardDecoration(hit.transform))continue;
                if(hit is TilemapCollider2D && hit.GetComponent<Tilemap>()==ground)continue;
                Bounds b=hit.bounds;
                if(!MiniFarmDecorationVisual.ContactsOverlap(area,
                    Rect.MinMaxRect(b.min.x,b.min.y,b.max.x,b.max.y)))continue;
                why="Có nhân vật, công trình hoặc vật cản.";return false;
            }
            return true;
        }

        private static bool AllowsGroundCoverBelow(Collider2D hit)
        {
            // Only known objects may cover grass. Keep actual terrain, water and
            // map-boundary physics checks, including the lake's large box collider.
            if (hit==null || hit is TilemapCollider2D) return false;
            for (Transform t=hit.transform;t!=null;t=t.parent)
            {
                string name=t.name;
                if (name.IndexOf("Water",StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("Pond",StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("Lake",StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("Boundary",StringComparison.OrdinalIgnoreCase)>=0) return false;
            }
            if (hit.GetComponentInParent<MiniFarmClearable>()!=null) return true;
            MiniFarmExpansionSystem expansion=MiniFarmExpansionSystem.Instance;
            if (expansion!=null && expansion.OwnsPlacedVisual(hit.transform)) return true;
            for (Transform t=hit.transform;t!=null;t=t.parent)
                if (t.name=="House_Visual" || t.name=="Shop_Visual" ||
                    t.name=="Warehouse_Visual" || t.name=="Dock_Visual" ||
                    t.name=="Canopy_Visual" || t.name=="Well_Visual") return true;
            return false;
        }
        private Sprite GetSprite(int id)
        {
            if (!IsCatalogItem(id)) return null;
            if(spriteCache.TryGetValue(id,out Sprite result))return result;
            result=id == PavingId ? Resources.Load<Sprite>("GardenDecor/PavingStone") :
                MiniFarmDecorationVisual.LoadSprite(id);
            spriteCache[id]=result;return result;
        }
        private void DrawDecorations()
        {
            if(decorRoot!=null){decorRoot.gameObject.SetActive(false);Destroy(decorRoot.gameObject);}
            if(!OnFarm || ground==null)return;
            GameObject root=new GameObject("PurchasedDecorations");
            MiniFarmRuntimeHierarchy.Attach(root, SceneManager.GetActiveScene());
            decorRoot=root.transform;
            foreach(Placement p in state.placed)
                if(MiniFarmDecorationVisual.IsPlaceable(p.kind))
                    MiniFarmDecorationVisual.Create(p.kind,p.x,p.y,decorRoot,
                        "PurchasedDecor_"+MiniFarmDecorationVisual.SpriteNames[p.kind]+"_"+p.x+"_"+p.y,p.fineX,p.fineY);
        }
        public static void StartPlacementFromK(int id,bool removePaving=false)
        {
            if(Instance==null || !Instance.OnFarm || Instance.previewMode)return;
            if(!IsCatalogItem(id))return;
            if(id!=PavingId && Instance.state.inventory[id]<1)
            {Instance.Notice("Chưa mua "+Names[id]+" trong Shop.");return;}
            // do not start an invisible placement if the sprite is missing.
            if (id != PavingId && ItemSprite(id) == null)
            { Instance.Notice("Thiếu hình " + Names[id] + "; kiểm tra tài nguyên bản cài."); return; }
            if(id==PavingId && !removePaving && Instance.state.inventory[id]<1)
            {Instance.Notice("Chưa có đá lát; mua tại Shop > Trang trí.");return;}
            MiniFarmExpansionSystem exp=MiniFarmExpansionSystem.Instance;
            if(exp==null)return;
            exp.CloseUnifiedDecorMenu();
            Instance.selected=id;
            Instance.moving=-1;
            if(id==PavingId)
            {
                Instance.shovelModeBeforePaving=Instance.routeMode<=2?Instance.routeMode:0;
                Instance.routeMode=removePaving?4:3;
                Instance.previewRoad=true;
            }
            else Instance.previewRoad=false;
            Instance.StartPreview();
        }
        public static void OpenDecorFromExisting()
        {
            MiniFarmExpansionSystem exp=MiniFarmExpansionSystem.Instance;
            if(exp!=null)exp.OpenUnifiedDecorMenu();
        }
        public static bool TryToolG()
        {
            if(Instance==null || !Instance.OnFarm || Instance.routeMode==0 ||
               Instance.routeMode>2)return false;
            Instance.BeginRoadPreview();
            return true;
        }
        private void BeginRoadPreview()
        {
            MiniFarmExpansionSystem exp=MiniFarmExpansionSystem.Instance;
            if(exp==null || MiniFarmFarmGameplay.Instance==null) return;
            FieldInfo tool=typeof(MiniFarmExpansionSystem).GetField("data",
                BindingFlags.NonPublic|BindingFlags.Instance);
            if(tool==null)return;
            object data=tool.GetValue(exp);
            FieldInfo sel=data.GetType().GetField("selectedTool");
            FieldInfo uses=data.GetType().GetField("shovelUses");
            if(sel==null||uses==null || ((routeMode==1||routeMode==2) && (int)sel.GetValue(data)!=0))
            {Notice("Chọn xẻng bằng Tab để đào/lấp đường.");return;}
            if((routeMode==1||routeMode==2) && (int)uses.GetValue(data)<1)
            {Notice("Xẻng đã hết lượt; mua trong Shop.");return;}
            previewRoad=true;
            StartPreview();
        }
        private void StartPreview()
        {
            ReleasePreviewVisuals();
            previewMode=true;
            ownsInput=true;
            player=FindFirstObjectByType<MiniFarmPlayerController>();
            if(player!=null)player.SetInputBlocked(true);
            preview=new GameObject("Decor_Preview");
            MiniFarmRuntimeHierarchy.Attach(preview, SceneManager.GetActiveScene());
            previewRenderer=preview.AddComponent<SpriteRenderer>();
            previewRenderer.sortingOrder=700;
            previewRenderer.sprite=previewRoad?null:GetSprite(selected);
            previewLastX=previewLastY=previewLastEndX=previewLastEndY=int.MinValue;
            draggingCells=false;
            previewFine=!previewRoad && moving>=0 && moving<state.placed.Count
                ? new Vector2Int(state.placed[moving].fineX,state.placed[moving].fineY) : Vector2Int.zero;
            UpdatePreview();
        }
        private bool GroundSurfaceForbidden(int x,int y,bool paving=false)
        {
            foreach (Tilemap map in FindObjectsByType<Tilemap>(FindObjectsSortMode.None))
                if ((map.name == "Water" || (!paving && map.name == "Collision") ||
                    map.name.Contains("FarmPlot") || map.name=="Extra_FarmTilemap_Runtime") && MiniFarmPlacementGrid.OverlapsCell(map,x,y)) return true;
            return false;
        }
        private bool RoadValid(int x,int y,out string why)
        {
            why="";
            if(!previewRoad && MiniFarmDecorationVisual.IsFreeDecor(selected))
                return FreeDecorationValid(MiniFarmDecorationVisual.Contact(selected,x,y,previewFine.x,previewFine.y),moving,-1,out why);
            if (ground == null || !MiniFarmPlacementGrid.HasGroundForCell(ground,x,y))
            {why="Không có đất hợp lệ.";return false;}
            if (GroundSurfaceForbidden(x,y,previewRoad && routeMode>=2 || !previewRoad && selected==PavingId))
            {why="Đây là nước, ruộng hoặc vùng chặn.";return false;}
            if (previewRoad && player != null &&
                Vector2.Distance(player.transform.position,new Vector2(x+.5f,y+.5f)) > 9f)
            {why="Hãy đứng gần vùng cần sửa đường.";return false;}
            if (previewRoad)
            {
                if (routeMode==1)
                {
                    if (Dirt(x,y)) {why="Đã là đường đất.";return false;}
                    return !IsBlocked(x,y,1,1,-1,false,-1,out why);
                }
                if (routeMode==2)
                {
                    if (!Dirt(x,y)){why="Không phải đường đất.";return false;}
                    if (Contains(state.paved,x,y)){why="Cần gỡ đá lát trước.";return false;}
                    // Existing starter roads next to Shop are allowed to be reclaimed.
                    return true;
                }
                if (routeMode==3)
                {
                    if (!Dirt(x,y)){why="Đá lát chỉ đặt trên đường đất vàng.";return false;}
                    if (Contains(state.paved,x,y)){why="Đã có đá lát.";return false;}
                    if (OccupiedByExistingSystems(x,y,1,1))
                    {why="Đã có vật phẩm khác.";return false;}
                    return true;
                }
                if (routeMode==4)
                {
                    if (!Contains(state.paved,x,y)){why="Không có đá lát đường.";return false;}
                    return true;
                }
                why="Chưa chọn chế độ đường."; return false;
            }
            if(selected==PavingId)
            {
                if(!Dirt(x,y)) {why="Đá lát chỉ được đặt trên đường đất vàng.";return false;}
                if(Contains(state.paved,x,y)){why="Ô này đã lát đá.";return false;}
                if(OccupiedByExistingSystems(x,y,1,1))
                {why="Vị trí đã có vật thể.";return false;}
                return true;
            }
            return !IsBlocked(x,y,Width(selected),Height(selected),moving,
                MiniFarmDecorationVisual.IsGroundCover(selected),selected,out why);
        }
        private bool MouseTile(out int x, out int y)
        { return MouseTile(out x,out y,out _); }

        private bool MouseTile(out int x,out int y,out Vector3 world)
        {
            x=y=0;world=Vector3.zero;
            if(Camera.main==null || Mouse.current==null) return false;
            Vector2 screen=Mouse.current.position.ReadValue();
            world=Camera.main.ScreenToWorldPoint(new Vector3(screen.x,screen.y,
                Mathf.Abs(Camera.main.transform.position.z)));
            x=Mathf.FloorToInt(world.x);
            y=Mathf.FloorToInt(world.y);
            return true;
        }
        private void BrushBounds(out int minX,out int minY,out int maxX,out int maxY)
        {
            minX=Mathf.Min(dragStartX,dragEndX);
            minY=Mathf.Min(dragStartY,dragEndY);
            maxX=Mathf.Max(dragStartX,dragEndX);
            maxY=Mathf.Max(dragStartY,dragEndY);
        }
        private bool ValidateBrush(out int amount,out string error)
        {
            amount=0;error="";
            int x0,y0,x1,y1;
            BrushBounds(out x0,out y0,out x1,out y1);
            int w=x1-x0+1,h=y1-y0+1;
            if(w>MaxBrushSide || h>MaxBrushSide || w*h>MaxBrushCells)
            {error="Vùng quá rộng: tối đa 8 × 8 ô.";return false;}
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                string cause;
                if(!RoadValid(x,y,out cause))
                {error="Ô ("+x+","+y+"): "+cause;return false;}
                amount++;
            }
            return true;
        }
        private void RebuildAreaIndicators()
        {
            // Pool at most 64 SpriteRenderers: no per-mouse-move Destroy/Create spikes.
            foreach(SpriteRenderer sr in areaIndicators)
                if(sr!=null)sr.gameObject.SetActive(false);
            if(!previewRoad || preview==null) return;
            int x0,y0,x1,y1;
            BrushBounds(out x0,out y0,out x1,out y1);
            if (x1-x0>=MaxBrushSide || y1-y0>=MaxBrushSide)
            {previewValid=false;previewReason="Tối đa vùng 8 × 8 ô.";return;}
            Sprite sprite=Resources.Load<Sprite>(routeMode==3||routeMode==4?
                "GardenDecor/PavingStone":"WorldDecor/SandPath");
            int index=0;
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                SpriteRenderer sr=index<areaIndicators.Count ? areaIndicators[index] : null;
                if(sr==null)
                {
                    GameObject square=new GameObject("AreaPreviewCell");
                    square.transform.SetParent(preview.transform,false);
                    sr=square.AddComponent<SpriteRenderer>();
                    sr.sortingOrder=699;
                    if(index<areaIndicators.Count) areaIndicators[index]=sr;
                    else areaIndicators.Add(sr);
                }
                index++;
                string cause;bool valid=RoadValid(x,y,out cause);
                sr.transform.position=new Vector3(x+.5f,y+.5f,0f);
                sr.sprite=routeMode==2 && ground!=null
                    ? MiniFarmPlacementGrid.GetSpriteAtCell(ground,x,y) : sprite;
                sr.color=valid?new Color(.33f,1f,.50f,.70f):new Color(1f,.28f,.30f,.72f);
                sr.gameObject.SetActive(true);
            }
        }
        private void UpdatePreview()
        {
            if(!previewMode)return;
            int x,y;
            if(!MouseTile(out x,out y,out Vector3 world))return;
            if(previewRoad)
            {
                if(!draggingCells)
                {dragStartX=dragEndX=x;dragStartY=dragEndY=y;}
                else {dragEndX=x;dragEndY=y;}
                previewX=x;previewY=y;
                // Area renderer positions are in world space; root remains at zero.
                preview.transform.position=Vector3.zero;
                if(previewLastX!=dragStartX || previewLastY!=dragStartY ||
                   previewLastEndX!=dragEndX || previewLastEndY!=dragEndY)
                {
                    previewLastX=dragStartX;previewLastY=dragStartY;
                    previewLastEndX=dragEndX;previewLastEndY=dragEndY;
                    previewValid=ValidateBrush(out previewCount,out previewReason);
                    RebuildAreaIndicators();
                }
            }
            else
            {
                if(MiniFarmDecorationVisual.IsFreeDecor(selected))
                    MiniFarmDecorationVisual.CursorContact(world,MiniFarmDecorationVisual.LocalContact(selected),out x,out y,out previewFine);
                else if(MiniFarmDecorationVisual.FineModeHeld())
                {
                    Vector2Int request=MiniFarmDecorationVisual.FineRequest(world,x,y);
                    previewFine=MiniFarmDecorationVisual.FineOffset(selected,request.x,request.y);
                }
                previewX=x;previewY=y;
                previewValid=RoadValid(x,y,out previewReason);
                if(previewRenderer!=null)
                {
                    // Preview, first placement, move and reload use the same art
                    // transform, including the measured hay padding correction.
                    MiniFarmDecorationVisual.ApplyPlacementTransform(preview.transform,
                        previewRenderer.sprite,selected,x,y,previewFine.x,previewFine.y);
                    previewRenderer.color=previewValid?new Color(.4f,1f,.65f,.6f):
                        new Color(1f,.23f,.23f,.7f);
                }
            }
        }
        private bool UseShovel(int cells)
        {
            var exp=MiniFarmExpansionSystem.Instance;
            var energy=MiniFarmEnergySystem.Instance;
            if(exp==null || energy==null || cells<1)return false;
            object data=typeof(MiniFarmExpansionSystem).GetField("data",
                BindingFlags.NonPublic|BindingFlags.Instance).GetValue(exp);
            FieldInfo uses=data.GetType().GetField("shovelUses");
            int remain=(int)uses.GetValue(data);
            if(remain<cells){Notice("Xẻng chỉ còn "+remain+" lượt; cần "+cells+" lượt.");return false;}
            if(energy.Energy+0.001f<cells){Notice("Thiếu năng lượng: cần "+cells+".");return false;}
            if(!energy.TrySpend(cells)){Notice("Không đủ năng lượng.");return false;}
            uses.SetValue(data,remain-cells);
            return true;
        }
        private void CommitBrush()
        {
            int count;string error;
            if(!ValidateBrush(out count,out error))
            {Notice("Không thể áp dụng vùng: "+error);return;}
            if(count<1 || count>MaxBrushCells) return;
            MiniFarmExpansionSystem expansion=MiniFarmExpansionSystem.Instance;
            if(expansion==null)return;
            if(routeMode==1 || routeMode==2)
            {
                if (routeMode==1 && state.created.Count+count>MaxRoutes)
                {Notice("Đã đạt giới hạn ô đường có thể lưu.");return;}
                if(!UseShovel(count))return;
            }
            else if(routeMode==3)
            {
                if(state.inventory[PavingId]<count)
                {Notice("Cần "+count+" đá lát, hiện có "+state.inventory[PavingId]+".");return;}
            }
            else if(routeMode==4)
            {
                if(!expansion.CanStoreAdditionalVolume(count*Volumes[PavingId]))
                {Notice("Kho không đủ chỗ thu hồi "+count+" viên đá.");return;}
            }
            else return;
            int x0,y0,x1,y1;
            BrushBounds(out x0,out y0,out x1,out y1);
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                if(routeMode==1)
                {
                    RemoveCell(state.reverted,x,y);
                    if(!originalPaths.ContainsKey(Key(x,y))) AddCell(state.created,x,y);
                }
                else if(routeMode==2)
                {
                    RemoveCell(state.created,x,y);
                    if(originalPaths.ContainsKey(Key(x,y))) AddCell(state.reverted,x,y);
                }
                else if(routeMode==3) AddCell(state.paved,x,y);
                else if(routeMode==4) RemoveCell(state.paved,x,y);
            }
            if(routeMode==3)state.inventory[PavingId]-=count;
            if(routeMode==4)state.inventory[PavingId]+=count;
            ApplyPathChanges();
            MiniFarmAudioSystem.Play(routeMode==1 ? "dig" : routeMode==2 ? "fill" : routeMode==3 ? "pave" : "remove");
            Notice((routeMode==1?"Đã đào ":routeMode==2?"Đã hoàn nguyên ":
                routeMode==3?"Đã lát ":"Đã gỡ ")+count+" ô thành công.");
            ClosePreview();blockFrame=Time.frameCount;
        }
        private void CommitPreview()
        {
            if(previewRoad){CommitBrush();return;}
            if(!previewValid){Notice(previewReason);return;}
            if(player==null || Vector2.Distance(player.transform.position,
                MiniFarmDecorationVisual.IsFreeDecor(selected) ?
                    MiniFarmDecorationVisual.Contact(selected,previewX,previewY,previewFine.x,previewFine.y).center :
                    new Vector2(previewX+.5f,previewY+.5f))>5.5f)
            {Notice("Đứng lại gần điểm muốn đặt.");return;}
            if(selected==PavingId)
            {
                if(state.inventory[PavingId]<1){Notice("Hết đá lát.");return;}
                state.inventory[PavingId]--;
                AddCell(state.paved,previewX,previewY);
                ApplyPathChanges();
                Notice("Đã đặt đá lát trên đường đất.");
            }
            else if(moving>=0)
            {
                state.placed[moving].x=previewX;
                state.placed[moving].y=previewY;
                state.placed[moving].fineX=previewFine.x;
                state.placed[moving].fineY=previewFine.y;
                Notice("Đã di dời đồ trang trí.");
                DrawDecorations();
            }
            else
            {
                if(state.placed.Count>=MaxPlacements){Notice("Đã đạt giới hạn đồ trang trí.");return;}
                if(state.inventory[selected]<1){Notice("Chưa mua vật phẩm này.");return;}
                state.inventory[selected]--;
                state.placed.Add(new Placement{kind=selected,x=previewX,y=previewY,fineX=previewFine.x,fineY=previewFine.y});
                DrawDecorations();
                Notice("Đã đặt "+Names[selected]+".");
            }
            MiniFarmAudioSystem.Play(selected==PavingId ? "pave" : "place");
            ClosePreview();blockFrame=Time.frameCount;
        }
        // A road preview owns every renderer in the pool. Clear references before
        // destroying its root, including when G starts another preview or a scene
        // transition interrupts placement. Destroyed Unity objects must not be reused.
        private void ReleasePreviewVisuals()
        {
            areaIndicators.Clear();
            previewRenderer=null;
            if(preview!=null)
            {
                preview.SetActive(false);
                if(Application.isPlaying) Destroy(preview);
                else DestroyImmediate(preview);
            }
            preview=null;
        }
        private void ClosePreview()
        {
            if(routeMode>=3) routeMode=shovelModeBeforePaving;
            draggingCells=false;
            previewMode=previewRoad=false;
            ReleasePreviewVisuals();
            moving=-1;
            ownsInput=false;
            if(player!=null)player.SetInputBlocked(false);
        }
        private int NearestPlacement(float radius)
        {
            if(player==null)return -1;
            float best=radius*radius;
            int found=-1;
            for(int i=0;i<state.placed.Count;i++)
            {
                Placement p=state.placed[i];
                if (MiniFarmDecorationVisual.IsGroundCover(p.kind) && HasUpperDecoration(p)) continue;
                Vector3 fine=MiniFarmDecorationVisual.OffsetWorld(MiniFarmDecorationVisual.FineOffset(p.kind,p.fineX,p.fineY));
                Vector2 center=MiniFarmDecorationVisual.IsFreeDecor(p.kind)?
                    MiniFarmDecorationVisual.Contact(p.kind,p.x,p.y,p.fineX,p.fineY).center:
                    new Vector2(p.x+Width(p.kind)*.5f+fine.x,p.y+.5f+fine.y);
                float dist=(center-(Vector2)player.transform.position).sqrMagnitude;
                if(dist<best){best=dist;found=i;}
            }
            return found;
        }
        private bool HasUpperDecoration(Placement grass)
        {
            // The Shift+M / Shift+Backspace shortcuts select their upper
            // item first. Legacy props use unmodified shortcuts, so they do not
            // hide the grass from selection here. Fixed houses/roads must not
            // trap purchased grass permanently either.
            foreach (Placement other in state.placed)
                if (!MiniFarmDecorationVisual.IsGroundCover(other.kind) &&
                    MiniFarmDecorationVisual.ContactsOverlap(new Rect(grass.x,grass.y,1,1),
                        MiniFarmDecorationVisual.Contact(other.kind,other.x,other.y,other.fineX,other.fineY)))
                    return true;
            return false;
        }
        private void BeginMove()
        {
            int i=NearestPlacement(2.5f);
            if(i<0){Notice("Đến gần vật phẩm cần di dời.");return;}
            moving=i;
            selected=state.placed[i].kind;
            previewRoad=false;
            CloseMenu();
            StartPreview();
        }
        private void Reclaim()
        {
            int i=NearestPlacement(2.5f);
            if(i>=0)
            {
                Placement p=state.placed[i];
                if(!MiniFarmExpansionSystem.Instance.CanStoreAdditionalVolume(Volumes[p.kind]))
                {Notice("Kho đầy; không thể thu hồi trang trí.");return;}
                state.inventory[p.kind]++;
                state.placed.RemoveAt(i);
                MiniFarmAudioSystem.Play("remove");
                DrawDecorations();Notice("Đã thu hồi "+Names[p.kind]+".");return;
            }
            if(player==null)return;
            int x=Mathf.FloorToInt(player.transform.position.x),
                y=Mathf.FloorToInt(player.transform.position.y);
            if(Contains(state.paved,x,y))
            {
                if(!MiniFarmExpansionSystem.Instance.CanStoreAdditionalVolume(Volumes[PavingId]))
                {Notice("Kho đầy; không thể gỡ đá lát.");return;}
                RemoveCell(state.paved,x,y);
                state.inventory[PavingId]++;
                MiniFarmAudioSystem.Play("remove");
                ApplyPathChanges();Notice("Đã gỡ đá lát và trả lại vào kho.");return;
            }
            Notice("Đến gần trang trí hoặc ô đá lát cần thu hồi.");
        }
        private void CloseMenu()
        {
            ownsInput=false;
            if(player!=null)player.SetInputBlocked(false);
            blockFrame=Time.frameCount;
        }
        private void Buy(int id,int qty)
        {
            if (!IsCatalogItem(id)) return;
            MiniFarmExpansionSystem exp=MiniFarmExpansionSystem.Instance;
            MiniFarmFarmGameplay farm=MiniFarmFarmGameplay.Instance;
            if(exp==null||farm==null)return;
            if(qty<1||qty>99||state.inventory[id]+qty>999)
            {Notice("Số lượng không hợp lệ.");return;}
            if(!exp.CanStoreAdditionalVolume(Volumes[id]*qty))
            {Notice("Kho không đủ sức chứa.");return;}
            if(!farm.TrySpendGold(Prices[id]*qty))
            {Notice("Không đủ xu để mua.");return;}
            state.inventory[id]+=qty;
            MiniFarmAudioSystem.Play("purchase");
            Notice("Đã mua "+qty+" "+Names[id]+".");
        }
        private void Update()
        {
            if(!OnFarm || Instance!=this || MiniFarmGameMenu.IsPaused)return;
            Keyboard k=Keyboard.current;
            if(k==null)return;
            if(Time.frameCount==blockFrame)return;
            if(previewMode)
            {
                if(k.escapeKey.wasPressedThisFrame)
                {ClosePreview();Notice("Đã hủy đặt vật phẩm.");return;}
                Mouse mouse=Mouse.current;
                if(previewRoad)
                {
                    if(mouse!=null && mouse.leftButton.wasPressedThisFrame)
                    {
                        draggingCells=true;
                        int tx,ty;
                        if(MouseTile(out tx,out ty))
                        {dragStartX=dragEndX=tx;dragStartY=dragEndY=ty;}
                    }
                    UpdatePreview();
                    if(draggingCells && mouse!=null && mouse.leftButton.wasReleasedThisFrame)
                    {draggingCells=false;CommitBrush();}
                    else if(k.enterKey.wasPressedThisFrame||k.numpadEnterKey.wasPressedThisFrame)
                    {draggingCells=false;CommitBrush();}
                }
                else
                {
                    UpdatePreview();
                    if((mouse!=null && mouse.leftButton.wasPressedThisFrame)||
                        k.enterKey.wasPressedThisFrame||k.numpadEnterKey.wasPressedThisFrame)
                        CommitPreview();
                }
                return;
            }
            if(ownsInput)
            {
                if(k.escapeKey.wasPressedThisFrame || k.eKey.wasPressedThisFrame)
                {CloseMenu();return;}
                return;
            }
            if(MiniFarmExpansionSystem.IsUIBlocking ||
                (MiniFarmFarmGameplay.Instance!=null && MiniFarmFarmGameplay.Instance.IsModalOpen))return;
            // V cycles shovel's landscape mode without changing the existing Tab/G tool menu.
            if(k.vKey.wasPressedThisFrame)
            {
                routeMode=(routeMode+1)%3;
                Notice("CHẾ ĐỘ G: "+RouteLabel()+" • nhấn G để chọn vùng (V đổi chế độ).");
                return;
            }
            // K is the only placement inventory; Shift+K is not a second UI.
            // M/Delete are only for world decorations with Shift modifier;
            // unmodified M/Delete still belong to garden decorations and zones.
            if((k.leftShiftKey.isPressed||k.rightShiftKey.isPressed) && k.mKey.wasPressedThisFrame)
            {BeginMove();return;}
            if((k.leftShiftKey.isPressed||k.rightShiftKey.isPressed) && k.backspaceKey.wasPressedThisFrame)
            {Reclaim();return;}
        }
        private string RouteLabel()
        {
            if(routeMode==1)return "XẺNG – TẠO ĐƯỜNG";
            if(routeMode==2)return "XẺNG – LẤP ĐƯỜNG VỀ CỎ";
            if(routeMode==3)return "LÁT ĐÁ TRÊN ĐƯỜNG ĐẤT";
            if(routeMode==4)return "THU HỒI ĐÁ LÁT";
            return "THAO TÁC DỤNG CỤ BÌNH THƯỜNG";
        }
        public static void DrawShopTab(float x,float y,float width,int qty)
        {
            if(Instance==null || !Instance.OnFarm) return;
            Instance.DrawShopTabInternal(x,y,width,qty);
        }
        private void DrawShopTabInternal(float x,float y,float width,int qty)
        {
            EnsureStyle();
            float tabWidth=width/DecorCategoryCount;
            for(int i=0;i<DecorCategoryCount;i++)
            {
                int index=i;
                if(MiniFarmUITheme.TabButton(new Rect(x+i*tabWidth,y,tabWidth-4f,37f),
                    DecorCategoryName(i),i==shopPage,true))shopPage=index;
            }
            GUI.Label(new Rect(x+6f,y+43f,width-12f,26f),
                "MUA ĐỒ TRANG TRÍ • SỐ LƯỢNG "+qty+" • K ĐỂ ĐẶT",textStyle);
            int[] ids=UnifiedPageItems(shopPage);
            const float rowH=52f;
            float cardWidth=(width-18f)*.5f;
            for(int i=0;i<ids.Length;i++)
            {
                int id=ids[i];
                bool isLegacy=id<0;
                int legacyId=-id-1;
                string name=isLegacy?MiniFarmExpansionSystem.LegacyDecorName(legacyId):Names[id];
                int price=isLegacy?MiniFarmExpansionSystem.LegacyDecorPrice(legacyId):Prices[id];
                int count=isLegacy?MiniFarmExpansionSystem.Instance.LegacyDecorStock(legacyId):state.inventory[id];
                string label="Mua "+qty+" • "+price*qty+" xu  |  Có "+count;
                Rect card=new Rect(x+5f+(i%2)*(cardWidth+8f),y+76f+(i/2)*rowH,cardWidth,rowH-5f);
                if(MiniFarmUITheme.CatalogButton(card,name,label,MiniFarmUITheme.DecorIcon(id)))
                {
                    if(isLegacy)MiniFarmExpansionSystem.Instance.BuyLegacyDecor(legacyId);
                    else Buy(id,qty);
                }
            }
        }
        private static int[] UnifiedPageItems(int category)
        {
            if(category==0)return new[]{-1,-2,21,22,-3,-4,-5}; // Garden stock unchanged; world decoration IDs are append-only.
            if(category==1)return new[]{0,1,2,3,4,5,6,7,8};
            if(category==2)return new[]{9,10,11,12,13,14};
            if(category==3)return new[]{15,16,17,18};
            if(category==4)return new[]{19};
            if(category==5)return new[]{23,24,25,26,27};
            return Array.Empty<int>();
        }
        public static int[] KPageItems(int category)
        { return UnifiedPageItems(category); }
        private int shopPage;
        private void EnsureStyle()
        {
            if(textStyle!=null)return;
            textStyle=new GUIStyle(GUI.skin.label){fontSize=14,wordWrap=true};
            textStyle.normal.textColor=MiniFarmUITheme.Text;
        }
        private static void Shade(Rect r)
        {
            MiniFarmUITheme.Panel(r);
        }
        private void Notice(string text)
        {
            MiniFarmAudioSystem.NotifyFailure(text);
            // Every result is displayed once by the existing highest-priority toast.
            MiniFarmExpansionSystem exp=MiniFarmExpansionSystem.Instance;
            if(exp!=null)exp.PostToast(text);
            else Debug.Log("[Decoration] "+text);
        }
        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if(!OnFarm || Instance!=this || MiniFarmGameMenu.IsPaused)return;
                EnsureStyle();
                int old=GUI.depth;
                Matrix4x4 oldMatrix=GUI.matrix;
                GUI.matrix=Matrix4x4.identity;
                GUI.depth=-2500; // existing Expansion toast (-3000) remains above the preview
                // Shop/K panels are drawn ONLY by Expansion's native menu.
                // No second translucent overlay or button is drawn here.
                if(previewMode)
                {
                    float w=Mathf.Min(480f,Screen.width-32f);
                    string info=(previewRoad?RouteLabel():Names[selected])+
                        " • "+(previewRoad?previewCount+" ô":Width(selected)+"×"+Height(selected)+" ô")+
                        "\n"+(previewValid?"Vị trí hợp lệ":previewReason)+
                        (previewRoad?"\nKéo/thả chuột: chọn vùng tối đa 8×8 • Esc: hủy":
                            (selected==9 || selected==10 || selected==PavingId ? "\nClick / Enter: đặt • Esc: hủy" :
                             (MiniFarmDecorationVisual.IsFreeDecor(selected) ?
                              "\nRê chuột: đặt tự do • Click: đặt • Esc: hủy" :
                              "\nOption/Alt: căn cỏ • Click: đặt • Esc: hủy")));
                    float h=Mathf.Clamp(textStyle.CalcHeight(new GUIContent(info),w-24f)+16f,70f,110f);
                    Rect b=new Rect((Screen.width-w)*.5f,Screen.height-144f-h,w,h);
                    Shade(b);
                    GUI.Label(new Rect(b.x+12f,b.y+8f,w-24f,h-16f),info,textStyle);
                }
                if(!ownsInput && routeMode!=0 && !MiniFarmExpansionSystem.IsUIBlocking)
                {
                    Rect bar=new Rect(14f,112f,Mathf.Min(360f,Screen.width-28f),31f);
                    Shade(bar);
                    GUI.Label(new Rect(bar.x+10f,bar.y+4f,bar.width-20f,23f),
                        "Xẻng: "+(routeMode==1?"Đào đường":"Lấp đường")+
                        " • G: chọn vùng • V: đổi",textStyle);
                }
                GUI.depth=old;
                GUI.matrix=oldMatrix;
            
            }
        }
    }
}
