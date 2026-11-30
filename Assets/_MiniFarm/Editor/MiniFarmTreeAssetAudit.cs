#if UNITY_EDITOR
using System;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm.EditorTools
{
    /// <summary>
    /// Checks real catalog assets, snapshot migration and factory geometry.
    /// Factory objects live in an isolated preview Scene and are removed in finally.
    /// No scene/save is written and no active gameplay inventory is imported.
    /// Play Mode is still required to assess movement, selection and appearance.
    /// </summary>
    public static class MiniFarmTreeAssetAudit
    {
        private const int FirstTree = 23;
        private static readonly string[] AssetNames = {
            "Tree_PineGreen", "Tree_PineOlive", "Tree_BroadGreen", "Tree_BroadPink", "Tree_BroadAutumn"
        };
        private static readonly int[] Prices = { 350, 350, 450, 500, 500 };
        private static readonly int[] Volumes = { 3, 3, 4, 4, 4 };

        [MenuItem("Tools/MiniFarm/Checks/Kiem tra cay canh va save")]
        public static void RunMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            { Debug.LogWarning("Dừng Play trước khi chạy kiểm tra cây cảnh."); return; }
            try { Debug.Log(RunChecks()); }
            catch (Exception error)
            { Debug.LogError("[Tree Asset Audit] FAIL: " + error.Message); }
        }

        // Build preflight calls only this asset check, never creates preview objects.
        public static string ValidateAssetInputs()
        {
            try
            {
                CheckAssets((condition, label) => {
                    if (!condition) throw new InvalidOperationException(label);
                });
                return null;
            }
            catch (Exception error) { return error.Message; }
        }

        public static string RunChecks()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run this audit outside Play Mode.");
            int checks = 0;
            StringBuilder report = new StringBuilder("[Tree Asset Audit]\n");
            Action<bool, string> check = (condition, label) => {
                if (!condition) throw new InvalidOperationException(label);
                checks++;
                report.AppendLine("PASS: " + label);
            };
            CheckAssets(check);
            CheckStockAndPages(check);
            CheckSnapshots(check);
            CheckFactory(check);
            report.AppendLine("COMPLETE: " + checks + " real-code assertions passed.");
            report.AppendLine("Still run Play Mode: buy/place/move/reclaim each tree, both grass orders, " +
                "trunk collision, canopy Y-sort, save/reload, water/crop exclusions. No gameplay PASS is implied.");
            return report.ToString();
        }

        private static void CheckAssets(Action<bool, string> check)
        {
            check(MiniFarmDecorationVisual.Count == 28 && MiniFarmTreeSpriteCatalog.TreeCount == 5,
                "28 stable catalog slots with five appended tree IDs");
            check(MiniFarmTreeSpriteCatalog.HasCompleteCatalog(), "Serialized tree Resources catalog is complete");
            check(MiniFarmTreeSpriteCatalog.Load(-1) == null &&
                MiniFarmTreeSpriteCatalog.Load(5) == null, "Tree sprite loader rejects out-of-range indices");
            for (int i = 0; i < AssetNames.Length; i++)
            {
                int id = FirstTree + i;
                string path = "Assets/_MiniFarm/Art/ImportedVectoRaith/DerivedDecor/" + AssetNames[i] + ".png";
                Sprite original = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Sprite loaded = MiniFarmTreeSpriteCatalog.Load(i);
                check(original != null && loaded == original, "Exact original map sprite asset: " + id);
                check(MiniFarmDecorationVisual.LoadSprite(id) == original &&
                    MiniFarmDecorationSystem.ItemSprite(id) == original, "Shop/K/factory share original sprite: " + id);
                check(original.rect.width == 48f && original.rect.height == 48f &&
                    Mathf.Approximately(original.pixelsPerUnit, 16f), "Original 48x48 canvas / 16 PPU retained: " + id);
                check(Mathf.Approximately(original.pivot.x, 24f) && Mathf.Approximately(original.pivot.y, 24f),
                    "Centered original tree pivot: " + id);
                check(MiniFarmDecorationVisual.IsPlaceable(id) && MiniFarmDecorationVisual.IsBlocking(id) &&
                    !MiniFarmDecorationVisual.IsGroundCover(id) && MiniFarmDecorationVisual.IsDecorativeTree(id),
                    "Tree is placeable upper decoration, with blocking trunk: " + id);
                check(MiniFarmDecorationVisual.Width(id) == 2 && MiniFarmDecorationVisual.Height(id) == 1,
                    "Tree reserves 2x1 footprint: " + id);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                check(importer != null && importer.filterMode == FilterMode.Point && !importer.mipmapEnabled,
                    "Original Point filtering / no mipmaps: " + id);
            }
        }

        private static void CheckStockAndPages(Action<bool, string> check)
        {
            foreach (string name in new[] { "Names", "Sprites", "Prices", "Volumes", "Hard" })
            {
                FieldInfo field = typeof(MiniFarmDecorationSystem).GetField(name,
                    BindingFlags.NonPublic | BindingFlags.Static);
                check(field != null && ((Array)field.GetValue(null)).Length == 28, "Aligned catalog array: " + name);
            }
            int[] prices = (int[])typeof(MiniFarmDecorationSystem).GetField("Prices",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            int[] volumes = (int[])typeof(MiniFarmDecorationSystem).GetField("Volumes",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            bool[] hard = (bool[])typeof(MiniFarmDecorationSystem).GetField("Hard",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            check(MiniFarmDecorationSystem.DecorCategoryCount == 6 &&
                MiniFarmDecorationSystem.DecorCategoryName(5) == "Cây cảnh", "Shared sixth category is Cây cảnh");
            int[] treePage = MiniFarmDecorationSystem.KPageItems(5);
            check(treePage.Length == 5, "Sixth shared Shop/K category has five trees");
            for (int i = 0; i < 5; i++)
            {
                int id = FirstTree + i, occurrences = 0;
                for (int page = 0; page < MiniFarmDecorationSystem.DecorCategoryCount; page++)
                    foreach (int listed in MiniFarmDecorationSystem.KPageItems(page))
                        if (listed == id) occurrences++;
                check(treePage[i] == id && occurrences == 1, "Tree occurs exactly once, in expected page/order: " + id);
                check(prices[id] == Prices[i] && volumes[id] == Volumes[i] && hard[id],
                    "Tree price/warehouse volume/blocking flag: " + id);
            }
            int[] paving = MiniFarmDecorationSystem.KPageItems(4);
            check(paving.Length == 1 && paving[0] == 19, "Existing paving category remains index 4");
        }

        private static void CheckSnapshots(Action<bool, string> check)
        {
            foreach (int version in new[] { 1, 2 })
                foreach (int slots in new[] { 20, 21, 23 })
                {
                    var before = Fresh(version, slots);
                    for (int i = 0; i < slots; i++) before.inventory[i] = i == 20 ? 0 : i + 1;
                    before.placed.Add(At(6, -2, 0));
                    before.placed.Add(At(11, 1, 0));
                    before.created.Add(new MiniFarmDecorationSystem.Cell { x = 5, y = -2 });
                    before.paved.Add(new MiniFarmDecorationSystem.Cell { x = 5, y = -2 });
                    string json = JsonUtility.ToJson(before);
                    MiniFarmDecorationSystem.ValidateJson(json);
                    var expected = JsonUtility.FromJson<MiniFarmDecorationSystem.State>(json);
                    expected.version = 2;
                    Array.Resize(ref expected.inventory, 28);
                    int refund;
                    var upgraded = Migrate(JsonUtility.FromJson<MiniFarmDecorationSystem.State>(json), out refund);
                    check(refund == 0 && JsonUtility.ToJson(upgraded) == JsonUtility.ToJson(expected),
                        "Legacy stock/placements/roads preserved, trees start zero: v" + version + "/" + slots);
                    MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(upgraded));
                }

            var saved = Fresh(2, 28);
            for (int i = 0; i < 5; i++)
            {
                saved.inventory[FirstTree + i] = i + 2;
                saved.placed.Add(At(FirstTree + i, -10 + i * 3, 2));
                saved.placed.Add(At(i % 2 == 0 ? 6 : 7, -9 + i * 3, 2));
            }
            saved.inventory[19] = 7;
            saved.created.Add(new MiniFarmDecorationSystem.Cell { x = 6, y = -2 });
            saved.paved.Add(new MiniFarmDecorationSystem.Cell { x = 6, y = -2 });
            string currentJson = JsonUtility.ToJson(saved);
            MiniFarmDecorationSystem.ValidateJson(currentJson);
            int currentRefund;
            var loaded = Migrate(JsonUtility.FromJson<MiniFarmDecorationSystem.State>(currentJson), out currentRefund);
            check(currentRefund == 0 && JsonUtility.ToJson(loaded) == currentJson,
                "All five tree placements, layered grass, stock and roads survive v2 round-trip");

            foreach (int tree in new[] { 23, 24, 25, 26, 27 })
            {
                foreach (int grass in new[] { 6, 7 })
                    foreach (bool grassFirst in new[] { true, false })
                    {
                        var layered = Fresh(2, 28);
                        var lower = At(grass, 1, 0);
                        var upper = At(tree, 0, 0);
                        layered.placed.Add(grassFirst ? lower : upper);
                        layered.placed.Add(grassFirst ? upper : lower);
                        MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(layered));
                        check(true, "Real validator accepts far-cell grass/tree both orders: " + tree + "/" + grass + "/" + grassFirst);
                    }
                var overlapping = Fresh(2, 28);
                overlapping.placed.Add(At(tree, 0, 0));
                overlapping.placed.Add(At(23, 1, 0));
                check(Rejects(overlapping), "Second reserved tree cell cannot overlap ordinary layer: " + tree);
                var missingSlot = Fresh(1, 23);
                missingSlot.placed.Add(At(tree, 0, 0));
                check(Rejects(missingSlot), "Legacy inventory cannot refer to absent tree stock slot: " + tree);
            }
            foreach (int unsupported in new[] { 22, 24, 27, 29 })
                check(Rejects(Fresh(2, unsupported)), "Reject unsupported inventory schema: " + unsupported);
            var invalid = Fresh(2, 28);
            invalid.placed.Add(At(28, 0, 0));
            check(Rejects(invalid), "ID28 remains unknown after five appended tree slots");
            invalid.placed.Clear();
            invalid.inventory[23] = -1;
            check(Rejects(invalid), "Reject negative tree inventory");
            invalid.inventory[23] = 1000;
            check(Rejects(invalid), "Reject tree inventory above 999");
        }

        private static void CheckFactory(Action<bool, string> check)
        {
            Scene preview = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            try
            {
                root = new GameObject("TreeAudit_TemporaryRoot") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(root, preview);
                for (int i = 0; i < 5; i++)
                {
                    int id = FirstTree + i;
                    GameObject tree = MiniFarmDecorationVisual.Create(id, 0, 0, root.transform, "AuditTree_" + id);
                    check(tree != null && tree.scene == preview, "Factory creates tree in isolated preview Scene: " + id);
                    tree.hideFlags = HideFlags.HideAndDontSave;
                    SpriteRenderer renderer = tree.GetComponent<SpriteRenderer>();
                    check(renderer != null && renderer.sprite == MiniFarmTreeSpriteCatalog.Load(i) &&
                        tree.transform.localScale == Vector3.one, "Factory keeps original sprite/scale: " + id);
                    Collider2D[] colliders = tree.GetComponentsInChildren<Collider2D>();
                    BoxCollider2D trunk = tree.GetComponent<BoxCollider2D>();
                    check(colliders.Length == 1 && trunk != null && trunk.enabled && !trunk.isTrigger,
                        "Exactly one solid trunk collider: " + id);
                    check(Mathf.Approximately(trunk.size.x, i < 2 ? .72f : .86f) &&
                        Mathf.Approximately(trunk.size.y, .55f), "Trunk width/depth contract: " + id);
                    Vector3 trunkCenter = tree.transform.TransformPoint(trunk.offset);
                    float bottom = trunkCenter.y - trunk.size.y * tree.transform.lossyScale.y * .5f;
                    check(Mathf.Approximately(trunkCenter.x, 1f) && Mathf.Abs(bottom - .12f) < .0001f,
                        "Trunk centered within footprint, bottom at y+0.12: " + id);
                    check(tree.GetComponent<MiniFarmYSort2D>() != null && renderer.sortingOrder >= 1 &&
                        renderer.sortingOrder <= 95, "Tree uses ordinary ground-contact Y-sort: " + id);
                    check(tree.GetComponent<MiniFarmClearable>() == null,
                        "Purchased decorative tree is not an authored clearable/resource tree: " + id);
                }
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static MiniFarmDecorationSystem.State Fresh(int version, int slots)
        { return new MiniFarmDecorationSystem.State { version = version, inventory = new int[slots] }; }
        private static MiniFarmDecorationSystem.Placement At(int kind, int x, int y)
        { return new MiniFarmDecorationSystem.Placement { kind = kind, x = x, y = y }; }
        private static bool Rejects(MiniFarmDecorationSystem.State state)
        {
            try { MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(state)); }
            catch (ArgumentException) { return true; }
            return false;
        }
        private static MiniFarmDecorationSystem.State Migrate(MiniFarmDecorationSystem.State state, out int refund)
        {
            MethodInfo method = typeof(MiniFarmDecorationSystem).GetMethod("UpgradeState",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (method == null) throw new InvalidOperationException("Missing real UpgradeState migration.");
            object[] args = { state, 0 };
            var upgraded = (MiniFarmDecorationSystem.State)method.Invoke(null, args);
            refund = (int)args[1];
            return upgraded;
        }
    }
}
#endif
