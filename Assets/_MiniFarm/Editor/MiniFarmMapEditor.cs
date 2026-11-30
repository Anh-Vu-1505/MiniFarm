#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm.Editor
{
    /// <summary>Explicit authoring tools for the existing map. Never generates a forest on import or Play.</summary>
    public sealed class MiniFarmMapEditor : EditorWindow
    {
        private const string Menu = "Tools/MiniFarm/Map/";
        private const int PaletteCount = 15;
        private int selected;
        private Vector2 scroll;

        [MenuItem(Menu + "Mo bang do trang tri")]
        public static void Open()
        {
            GetWindow<MiniFarmMapEditor>("MiniFarm — Trang trí map");
        }

        [MenuItem(Menu + "Kiem tra Hierarchy va ID")]
        public static void AuditHierarchy()
        {
            if (!CheckMainFarm()) return;
            Transform[] all = AllSceneTransforms();
            StringBuilder report = new StringBuilder("MINIFARM — KIỂM TRA HIERARCHY\n");
            report.AppendLine("Scene: " + SceneManager.GetActiveScene().path);
            report.AppendLine("Số Transform, gồm inactive: " + all.Length);
            report.AppendLine("Báo cáo chỉ đọc; các vị trí trùng cần được xem xét trong Scene.");
            foreach (string name in new[] { "World", "Forest", "Buildings", "Lake", "Boundaries", "Systems" })
                report.AppendLine(name + ": " + all.Count(t => t.name == name));

            report.AppendLine("\nSPRITE ĐANG THIẾU:");
            foreach (Transform item in all)
            {
                SpriteRenderer renderer = item.GetComponent<SpriteRenderer>();
                if (renderer != null && renderer.sprite == null) report.AppendLine(" - " + PathOf(item));
            }
            report.AppendLine("\nID CLEARABLE TRÙNG HOẶC TRỐNG, TOÀN SCENE:");
            var ids = new Dictionary<string, string>();
            int clearables = 0, duplicateIds = 0, emptyIds = 0;
            foreach (Transform item in all)
            {
                MiniFarmClearable clearable = item.GetComponent<MiniFarmClearable>();
                if (clearable == null) continue;
                clearables++;
                string id = clearable.PersistentId;
                if (string.IsNullOrEmpty(id))
                { emptyIds++; report.AppendLine(" - ID trống: " + PathOf(item)); continue; }
                if (ids.TryGetValue(id, out string previous))
                { duplicateIds++; report.AppendLine(" - " + id + " : " + previous + " / " + PathOf(item)); }
                else ids.Add(id, PathOf(item));
            }
            report.AppendLine("Clearable: " + clearables + "; ID trùng thêm: " + duplicateIds + "; ID trống: " + emptyIds);

            report.AppendLine("\nCÙNG SPRITE VÀ VỊ TRÍ, BỎ QUA BÓNG:");
            var positions = new Dictionary<string, string>();
            foreach (Transform item in all)
            {
                SpriteRenderer renderer = item.GetComponent<SpriteRenderer>();
                if (renderer == null || renderer.sprite == null || item.name.Contains("Shadow")) continue;
                Vector3 position = item.position;
                string key = AssetDatabase.GetAssetPath(renderer.sprite) + "/" + renderer.sprite.name + "@" +
                    Mathf.RoundToInt(position.x * 100f) + ":" + Mathf.RoundToInt(position.y * 100f);
                if (positions.TryGetValue(key, out string previous))
                    report.AppendLine(" - " + previous + " / " + PathOf(item));
                else positions.Add(key, PathOf(item));
            }
            string folder = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Reports");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "HierarchyAudit.txt");
            File.WriteAllText(path, report.ToString(), Encoding.UTF8);
            Debug.Log("MiniFarm: đã tạo báo cáo Hierarchy: " + path);
            EditorUtility.RevealInFinder(path);
        }

        [MenuItem(Menu + "Sua ID trung hoac trong (Undo)")]
        public static void FixDuplicateMapIds()
        {
            if (!CheckMainFarm()) return;
            MiniFarmClearable[] clearables = AllSceneTransforms()
                .Select(t => t.GetComponent<MiniFarmClearable>()).Where(c => c != null).ToArray();
            Dictionary<string, ulong> savedOwners;
            try { savedOwners = ReadSavedOwners(); }
            catch (Exception error)
            {
                Debug.LogError("Không đọc được ID trong Scene đã lưu; dừng sửa để giữ dữ liệu hiện có. " + error.Message);
                return;
            }
            var sceneIds = clearables.ToDictionary(c => c,
                c => GlobalObjectId.GetGlobalObjectIdSlow(c).targetObjectId);
            var reserved = new HashSet<string>(clearables.Select(c => c.PersistentId)
                .Where(id => !string.IsNullOrEmpty(id)));
            var used = new HashSet<string>();
            var repair = new List<MiniFarmClearable>();
            // Forest IDs map_<GameObject fileID> identify their original owner.
            // Otherwise a unique saved-scene owner wins over an unsaved duplicate.
            // Already-saved duplicates have no original-owner metadata: use a stable
            // scene identifier as the tie-break, preserving one owner of each old ID.
            foreach (MiniFarmClearable clearable in clearables
                .OrderBy(c => OwnerRank(c, sceneIds[c], savedOwners))
                .ThenBy(c => sceneIds[c]).ThenBy(c => PathOf(c.transform), StringComparer.Ordinal))
            {
                string id = clearable.PersistentId;
                if (string.IsNullOrEmpty(id) || !used.Add(id)) repair.Add(clearable);
            }
            if (repair.Count == 0)
            {
                EditorUtility.DisplayDialog("MiniFarm", "Mọi Clearable trong Scene đều có ID riêng.", "OK");
                return;
            }
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("MiniFarm sửa ID bản sao");
            foreach (MiniFarmClearable clearable in repair)
            {
                Undo.RecordObject(clearable, "MiniFarm sửa ID bản sao");
                string id;
                do { id = "map_" + Guid.NewGuid().ToString("N"); } while (!reserved.Add(id));
                clearable.EditorConfigure(id, clearable.Kind);
                EditorUtility.SetDirty(clearable);
            }
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorUtility.DisplayDialog("MiniFarm",
                "Đã cấp ID riêng cho " + repair.Count + " bản sao/ID trống trên toàn Scene. " +
                "Mỗi ID cũ vẫn có một đối tượng giữ lại. Vị trí và loại vật thể được giữ nguyên. " +
                "Lưu Scene để giữ kết quả; Undo có thể hoàn tác.", "OK");
        }

        private static int OwnerRank(MiniFarmClearable clearable, ulong sceneId,
            Dictionary<string, ulong> owners)
        {
            string id = clearable.PersistentId;
            if (string.IsNullOrEmpty(id)) return 2;
            if (id.StartsWith("map_", StringComparison.Ordinal) &&
                ulong.TryParse(id.Substring(4), out ulong gameObjectId) &&
                gameObjectId == GlobalObjectId.GetGlobalObjectIdSlow(clearable.gameObject).targetObjectId) return 0;
            return owners.TryGetValue(id, out ulong owner) && owner == sceneId ? 1 : 2;
        }

        private static Dictionary<string, ulong> ReadSavedOwners()
        {
            var owners = new Dictionary<string, ulong>();
            var ambiguous = new HashSet<string>();
            string project = Directory.GetParent(Application.dataPath).FullName;
            string scenePath = SceneManager.GetActiveScene().path;
            if (string.IsNullOrEmpty(scenePath)) return owners;
            string source = File.ReadAllText(Path.Combine(project, scenePath));
            foreach (Match block in Regex.Matches(source,
                @"^--- !u!114 &(\d+)\r?\n(.*?)(?=^--- |\z)", RegexOptions.Multiline | RegexOptions.Singleline))
            {
                Match field = Regex.Match(block.Groups[2].Value,
                    @"^  persistentId:[ \t]*(.*?)\r?$", RegexOptions.Multiline);
                if (!field.Success || !ulong.TryParse(block.Groups[1].Value, out ulong fileId)) continue;
                string id = field.Groups[1].Value;
                if (string.IsNullOrEmpty(id) || ambiguous.Contains(id)) continue;
                if (owners.ContainsKey(id)) { owners.Remove(id); ambiguous.Add(id); }
                else owners.Add(id, fileId);
            }
            return owners;
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("Mở MainFarm và dừng Play trước khi đặt đồ. Bấm THÊM để đặt một vật " +
                "tại tâm Scene view, dùng W để di chuyển rồi lưu Scene. Đồ mới nằm trong World/Forest. " +
                "Đồ đặt bằng Editor không trừ tiền hoặc thêm hàng vào Kho.", MessageType.Info);
            if (GUILayout.Button("Kiểm tra Hierarchy và ID", GUILayout.Height(27f))) AuditHierarchy();
            if (GUILayout.Button("Sửa ID trùng hoặc trống trên toàn Scene (Undo)", GUILayout.Height(27f))) FixDuplicateMapIds();
            if (GUILayout.Button("Gom nhóm đồ hiện có trong Forest (Undo)", GUILayout.Height(27f))) GroupExistingDecor();
            GUILayout.Space(10f);
            EditorGUILayout.LabelField("15 MÓN TRANG TRÍ MAP", EditorStyles.boldLabel);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            for (int kind = 0; kind < PaletteCount; kind++)
            {
                int picked = kind;
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Toggle(kind == selected, MiniFarmDecorationVisual.DisplayNames[kind],
                    "Button", GUILayout.ExpandWidth(true))) selected = kind;
                if (GUILayout.Button("THÊM", GUILayout.Width(74f), GUILayout.Height(25f)))
                {
                    selected = picked;
                    EditorApplication.delayCall += () => AddKind(picked);
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("THÊM MÓN ĐANG CHỌN", GUILayout.Height(35f)))
            {
                int picked = selected;
                EditorApplication.delayCall += () => AddKind(picked);
            }
        }

        private static void AddKind(int kind)
        {
            if (kind < 0 || kind >= PaletteCount || !CheckMainFarm()) return;
            Transform forest = FindForest();
            if (forest == null) return;
            SceneView view = SceneView.lastActiveSceneView;
            Vector3 target = view != null ? view.pivot : Vector3.zero;
            string category = kind < 6 ? "Flowers_Mushrooms" : kind < 9 ? "Grass_Bushes" : "Props";
            GameObject obj = MiniFarmDecorationVisual.Create(kind,
                Mathf.FloorToInt(target.x), Mathf.FloorToInt(target.y), FindOrCreate(forest, category),
                "Map_" + MiniFarmDecorationVisual.SpriteNames[kind]);
            if (obj == null) return;
            Undo.RegisterCreatedObjectUndo(obj, "MiniFarm thêm trang trí map");
            MiniFarmClearable clearable = Undo.AddComponent<MiniFarmClearable>(obj);
            clearable.EditorConfigure("map_" + Guid.NewGuid().ToString("N"), MiniFarmClearable.ObstacleKind.Decor);
            EditorUtility.SetDirty(clearable);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Selection.activeGameObject = obj;
            if (view != null) view.FrameSelected();
        }

        [MenuItem(Menu + "Gom nhom Forest (Undo)")]
        public static void GroupExistingDecor()
        {
            if (!CheckMainFarm()) return;
            Transform forest = FindForest();
            if (forest == null) return;
            int changed = 0;
            foreach (MiniFarmClearable item in forest.GetComponentsInChildren<MiniFarmClearable>(true))
            {
                Transform category = FindOrCreate(forest, CategoryOf(item));
                if (item.transform.parent == category) continue;
                Undo.SetTransformParent(item.transform, category, "MiniFarm gom nhóm Forest");
                changed++;
            }
            if (changed > 0) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log("MiniFarm: đã gom " + changed + " vật thể trong Forest; giữ vị trí và ID.");
        }

        private static string CategoryOf(MiniFarmClearable item)
        {
            SpriteRenderer renderer = item.GetComponent<SpriteRenderer>();
            string sprite = renderer != null && renderer.sprite != null ? renderer.sprite.name : item.name;
            if (item.Kind == MiniFarmClearable.ObstacleKind.Tree || sprite.Contains("Tree_")) return "Trees";
            if (item.Kind == MiniFarmClearable.ObstacleKind.Rock || item.Kind == MiniFarmClearable.ObstacleKind.Stump ||
                sprite.Contains("Rock") || sprite.Contains("Stump")) return "Rocks_Stumps";
            if (item.Kind == MiniFarmClearable.ObstacleKind.Bush || sprite.Contains("Grass") ||
                sprite.Contains("Bush") || sprite.Contains("Meadow")) return "Grass_Bushes";
            if (sprite.Contains("Flower") || sprite.Contains("Mushroom")) return "Flowers_Mushrooms";
            return "Props";
        }

        private static Transform FindForest()
        {
            GameObject world = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "World");
            Transform forest = world != null ? world.transform.Find("Forest") : null;
            if (forest == null) EditorUtility.DisplayDialog("MiniFarm",
                "Không tìm thấy World/Forest trong MainFarm. Kiểm tra Scene trước khi đặt đồ.", "OK");
            return forest;
        }

        private static Transform FindOrCreate(Transform parent, string name)
        {
            Transform existing = parent.Find(name);
            if (existing != null) return existing;
            GameObject obj = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(obj, "MiniFarm tạo nhóm Forest");
            Undo.SetTransformParent(obj.transform, parent, "MiniFarm xếp Hierarchy");
            obj.transform.localPosition = Vector3.zero;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return obj.transform;
        }

        private static bool CheckMainFarm()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("MiniFarm", "Dừng Play Mode trước khi sửa map.", "OK");
                return false;
            }
            if (SceneManager.GetActiveScene().name == "MainFarm") return true;
            EditorUtility.DisplayDialog("MiniFarm", "Mở Scene Assets/_MiniFarm/Scenes/MainFarm.unity trước.", "OK");
            return false;
        }

        private static Transform[] AllSceneTransforms() => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();

        private static string PathOf(Transform item)
        {
            string path = item.name;
            while (item.parent != null) { item = item.parent; path = item.name + "/" + path; }
            return path;
        }
    }
}
#endif
