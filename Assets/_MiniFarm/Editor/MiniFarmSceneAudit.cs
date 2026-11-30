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
using UnityEngine.Tilemaps;

namespace MiniFarm.EditorTools
{
    /// <summary>
    /// Reads saved scenes in isolated preview copies, including when their editable
    /// originals are open and dirty. Never saves, fixes or closes an existing scene.
    /// </summary>
    public static class MiniFarmSceneAudit
    {
        private const string Menu = "Tools/MiniFarm/Checks/Kiem tra Scene va ID save";
        private static readonly string[] ScenePaths = {
            "Assets/_MiniFarm/Scenes/MainMenu.unity",
            "Assets/_MiniFarm/Scenes/MainFarm.unity",
            "Assets/_MiniFarm/Scenes/FarmHouse.unity"
        };
        private static readonly Type[] ManagerTypes = {
            typeof(MiniFarmGameClock), typeof(MiniFarmEnergySystem), typeof(MiniFarmFarmGameplay),
            typeof(MiniFarmExpansionSystem), typeof(MiniFarmDecorationSystem), typeof(MiniFarmMainMenu),
            typeof(MiniFarmGameMenu), typeof(MiniFarmAudioSystem), typeof(MiniFarmAtmosphere),
            typeof(MiniFarmEnvironmentEffects), typeof(MiniFarmDecorationMotion), typeof(MiniFarmPerformanceMonitor)
        };
        private static bool validating;

        private sealed class Report
        {
            public readonly StringBuilder text = new StringBuilder("MINIFARM — SAVED SCENE PREFLIGHT\n");
            public int checks, errors;
            public void Check(bool valid, string label)
            {
                checks++;
                if (!valid) errors++;
                text.AppendLine((valid ? "PASS: " : "FAIL: ") + label);
            }
            public void Note(string value) { text.AppendLine(value); }
        }

        private struct OpenScene
        {
            public Scene scene;
            public bool loaded, dirty;
            public string path;
        }

        [MenuItem(Menu)]
        public static void RunMenu()
        {
            bool valid = Validate(out string report);
            if (valid) Debug.Log(report); else Debug.LogError(report);
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            !EditorApplication.isCompiling && !BuildPipeline.isBuildingPlayer && !validating;

        public static bool Validate(out string report)
        {
            if (!CanRun())
            {
                report = "Scene preflight requires stopped Play Mode and a completed compile/build.";
                return false;
            }
            var result = new Report();
            var opened = new List<OpenScene>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                opened.Add(new OpenScene { scene = scene, loaded = scene.isLoaded,
                    dirty = scene.isDirty, path = scene.path });
            }
            Scene active = SceneManager.GetActiveScene();
            UnityEngine.Object[] selection = Selection.objects;
            int previews = EditorSceneManager.previewSceneCount;
            validating = true;
            try
            {
                result.Note("Reads disk copies only. Open unsaved edits are not included; no automatic fixes or saves.");
                CheckBuildScenes(result);
                var clearableIds = new Dictionary<string, string>();
                int farmClearables = 0;
                foreach (string path in ScenePaths)
                {
                    int count = CheckSavedScene(path, clearableIds, result);
                    if (path.EndsWith("/MainFarm.unity", StringComparison.Ordinal)) farmClearables = count;
                }
                CheckClearanceParser(farmClearables, result);
            }
            catch (Exception error) { result.Check(false, "Audit exception: " + error.Message); }
            finally
            {
                // Preview loading does not replace the editable scene setup. Only
                // restore focus/selection; never use RestoreSceneManagerSetup here.
                if (active.IsValid() && active.isLoaded && SceneManager.GetActiveScene().handle != active.handle)
                    SceneManager.SetActiveScene(active);
                Selection.objects = selection;
                result.Check(EditorSceneManager.previewSceneCount == previews, "All owned preview scenes were released");
                result.Check(SceneManager.sceneCount == opened.Count, "Original open-scene count retained");
                foreach (OpenScene original in opened)
                    result.Check(original.scene.IsValid() && original.scene.isLoaded == original.loaded &&
                        original.scene.isDirty == original.dirty && original.scene.path == original.path,
                        "Open scene and dirty state retained: " + (string.IsNullOrEmpty(original.path) ? "Untitled" : original.path));
                result.Check(!active.IsValid() || SceneManager.GetActiveScene().handle == active.handle,
                    "Original active scene retained");
                validating = false;
            }
            result.Note("RESULT: " + (result.errors == 0 ? "PASS" : "FAIL") + "; checks=" + result.checks + "; errors=" + result.errors);
            result.Note("This checks imported saved scenes and pure save fixtures. Play Mode, rendering, input, physics and a player build still require Unity testing.");
            report = result.text.ToString();
            return result.errors == 0;
        }

        private static void CheckBuildScenes(Report result)
        {
            string[] enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            result.Note("Enabled Build Settings scenes: " + string.Join(", ", enabled));
            result.Check(enabled.Length > 0 && enabled[0] == ScenePaths[0], "MainMenu is the first enabled build scene");
            result.Check(enabled.Distinct(StringComparer.Ordinal).Count() == enabled.Length, "No duplicate enabled build scenes");
            foreach (string path in enabled)
                result.Check(AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null, "Enabled build scene exists: " + path);
            foreach (string path in ScenePaths)
                result.Check(enabled.Count(value => value == path) == 1, "Required scene enabled exactly once: " + path);
        }

        private static int CheckSavedScene(string path, Dictionary<string, string> ids, Report result)
        {
            Scene preview = default;
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, path);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null || !File.Exists(absolute))
            { result.Check(false, "Saved scene is missing: " + path); return 0; }
            byte[] before = File.ReadAllBytes(absolute);
            try
            {
                preview = EditorSceneManager.OpenPreviewScene(path);
                bool loaded = preview.IsValid() && preview.isLoaded && EditorSceneManager.IsPreviewScene(preview);
                result.Check(loaded, "Opened isolated saved-scene copy: " + path);
                if (!loaded) return 0;
                return CheckHierarchy(preview, Path.GetFileNameWithoutExtension(path), ids, result);
            }
            catch (Exception error) { result.Check(false, path + ": " + error.Message); return 0; }
            finally
            {
                if (preview.IsValid() && EditorSceneManager.IsPreviewScene(preview))
                {
                    try { result.Check(EditorSceneManager.ClosePreviewScene(preview), "Closed owned preview: " + path); }
                    catch (Exception error) { result.Check(false, "Could not close owned preview: " + error.Message); }
                }
                result.Check(File.Exists(absolute) && before.SequenceEqual(File.ReadAllBytes(absolute)),
                    "Saved scene bytes unchanged: " + path);
            }
        }

        private static int CheckHierarchy(Scene scene, string sceneName, Dictionary<string, string> ids, Report result)
        {
            Transform[] all = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            MiniFarmClearable[] clearables = all.Select(item => item.GetComponent<MiniFarmClearable>()).Where(item => item != null).ToArray();
            int missing = 0, legacyNames = 0, duplicateIds = 0, emptyIds = 0;
            foreach (Transform item in all)
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject);
                if (count > 0) { missing += count; result.Note("Missing script: " + PathOf(item)); }
                if (Regex.IsMatch(item.name, @"GD\d", RegexOptions.IgnoreCase))
                { legacyNames++; result.Note("Stage label in hierarchy: " + PathOf(item)); }
            }
            foreach (MiniFarmClearable clearable in clearables)
            {
                string id = clearable.PersistentId, path = sceneName + "/" + PathOf(clearable.transform);
                if (string.IsNullOrWhiteSpace(id)) { emptyIds++; result.Note("Empty persistent ID: " + path); }
                else if (ids.TryGetValue(id, out string owner))
                { duplicateIds++; result.Note("Duplicate persistent ID: " + id + " | " + owner + " | " + path); }
                else ids.Add(id, path);
            }
            result.Note("\nSCENE " + sceneName + ": GameObjects=" + all.Length + "; clearables=" + clearables.Length);
            result.Check(missing == 0, sceneName + " has no missing scripts");
            result.Check(legacyNames == 0, sceneName + " hierarchy has no GD stage labels");
            result.Check(duplicateIds == 0 && emptyIds == 0, sceneName + " clearable IDs are present and globally unique");
            result.Check(clearables.Length <= MiniFarmExpansionSystem.MaximumClearedObstacles,
                sceneName + " clearable count fits the save-parser limit " + MiniFarmExpansionSystem.MaximumClearedObstacles);
            Camera[] mainCameras = all.SelectMany(item => item.GetComponents<Camera>())
                .Where(camera => camera.CompareTag("MainCamera") && camera.enabled && camera.gameObject.activeInHierarchy).ToArray();
            result.Check(mainCameras.Length == 1, sceneName + " has one active MainCamera");

            bool farm = sceneName == "MainFarm", house = sceneName == "FarmHouse";
            if (farm)
            {
                foreach (string path in new[] { "World", "World/Forest", "World/Buildings", "World/Lake", "World/Boundaries",
                    "World/Forest/Trees", "World/Forest/Rocks_Stumps", "World/Forest/Flowers_Mushrooms", "World/Forest/Grass_Bushes" })
                    RequirePath(all, path, result);
                int props = all.Count(item => PathOf(item) == "World/Forest/Props");
                result.Check(props <= 1, "Optional Forest/Props container is not duplicated");
                foreach (string name in new[] { "Ground", "Paths", "FarmPlot_Visual",
                    "House_Visual", "Shop_Visual", "Warehouse_Visual", "Well_Visual", "Dock_Visual", "Canopy_Visual", "Pond_Visual_VectoRaith" })
                {
                    Transform found = RequireName(all, name, result);
                    if (found != null && (name == "Ground" || name == "Paths" || name == "FarmPlot_Visual"))
                        result.Check(found.GetComponent<Tilemap>() != null, name + " retains its Tilemap");
                }
                // Water/Collision were empty placeholder layers. Runtime
                // placement checks support them when deliberately painted, but
                // the lake and forest already own their actual scene colliders.
                // Their absence is valid; never require recreating unused layers.
                foreach (string optionalName in new[] { "Water", "Collision" })
                {
                    Transform[] optional = all.Where(item => PathOf(item) == "Grid/" + optionalName).ToArray();
                    result.Check(optional.Length <= 1, "Optional Grid/" + optionalName + " is not duplicated");
                    foreach (Transform item in optional)
                        result.Check(item.GetComponent<Tilemap>() != null,
                            "Optional Grid/" + optionalName + " retains its Tilemap when present");
                }
                Transform grid = RequirePath(all, "Grid", result);
                if (grid != null)
                {
                    Grid component = grid.GetComponent<Grid>();
                    result.Check(component != null && grid.parent == null && grid.position.sqrMagnitude < .00000001f &&
                        (grid.lossyScale - Vector3.one).sqrMagnitude < .00000001f && Quaternion.Angle(grid.rotation, Quaternion.identity) < .001f,
                        "Root Grid has zero origin, unit scale and no rotation");
                    if (component != null) result.Check(Mathf.Approximately(component.cellSize.x, 1f) &&
                        Mathf.Approximately(component.cellSize.y, 1f), "Grid retains one-unit XY cells");
                }
            }
            Transform systems = farm || house ? RequirePath(all, "Systems", result) : null;
            if (farm || house)
            {
                result.Check(all.SelectMany(item => item.GetComponents<MiniFarmPlayerController>()).Count() == 1,
                    sceneName + " has one player controller");
                result.Check(all.SelectMany(item => item.GetComponents<MiniFarmCameraFollow>()).Count() == 1,
                    sceneName + " has one camera-follow controller");
            }
            foreach (Type type in ManagerTypes)
            {
                Component[] managers = all.SelectMany(item => item.GetComponents(type)).ToArray();
                bool persisted = type == typeof(MiniFarmGameClock) || type == typeof(MiniFarmEnergySystem) ||
                    type == typeof(MiniFarmFarmGameplay) || type == typeof(MiniFarmExpansionSystem);
                bool required = (farm || house) && persisted && (type != typeof(MiniFarmExpansionSystem) || farm);
                result.Check(required ? managers.Length == 1 : managers.Length <= 1,
                    sceneName + " " + type.Name + " count=" + managers.Length);
                if ((farm || house) && persisted)
                    foreach (Component manager in managers)
                        result.Check(systems != null && manager.transform.parent == systems && manager.gameObject.activeInHierarchy &&
                            (!(manager is Behaviour behaviour) || behaviour.enabled),
                            type.Name + " is an enabled child of Systems");
            }
            return clearables.Length;
        }

        private static Transform RequirePath(Transform[] all, string path, Report result)
        {
            Transform[] found = all.Where(item => PathOf(item) == path).ToArray();
            result.Check(found.Length == 1 && found[0].gameObject.activeInHierarchy, "Required active hierarchy path: " + path);
            return found.Length == 1 ? found[0] : null;
        }

        private static Transform RequireName(Transform[] all, string name, Report result)
        {
            Transform[] found = all.Where(item => item.name == name).ToArray();
            result.Check(found.Length == 1 && found[0].gameObject.activeInHierarchy, "Unique active runtime lookup: " + name);
            return found.Length == 1 ? found[0] : null;
        }

        private static void CheckClearanceParser(int actualCount, Report result)
        {
            int limit = MiniFarmExpansionSystem.MaximumClearedObstacles;
            int acceptedCount = Math.Max(actualCount, 525);
            var snapshot = new MiniFarmExpansionSystem.ExpansionSave();
            for (int i = 0; i < snapshot.extraCells.Length; i++) snapshot.extraCells[i] = new MiniFarmExpansionSystem.ExtraCell();
            for (int i = 0; i < acceptedCount; i++) snapshot.clearedIds.Add("scene_audit_" + i);
            snapshot.clearedCount = acceptedCount;
            result.Check(ParserAccepts(snapshot), "Pure save parser accepts " + acceptedCount + " unique cleared IDs and matching clearedCount");
            snapshot.clearedCount = limit + 1;
            result.Check(!ParserAccepts(snapshot), "Pure save parser rejects clearedCount above its limit independently");
            snapshot.clearedCount = 0;
            snapshot.clearedIds.Clear();
            for (int i = 0; i <= limit; i++) snapshot.clearedIds.Add("scene_audit_" + i);
            result.Check(!ParserAccepts(snapshot), "Pure save parser rejects a cleared-ID list above its limit independently");
        }

        private static bool ParserAccepts(MiniFarmExpansionSystem.ExpansionSave snapshot)
        {
            try { MiniFarmExpansionSystem.ValidateImportSnapshotJson(JsonUtility.ToJson(snapshot)); return true; }
            catch (ArgumentException) { return false; }
        }

        private static string PathOf(Transform item)
        {
            string path = item.name;
            while (item.parent != null) { item = item.parent; path = item.name + "/" + path; }
            return path;
        }
    }
}
#endif
