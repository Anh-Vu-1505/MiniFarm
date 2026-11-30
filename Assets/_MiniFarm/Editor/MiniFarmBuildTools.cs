#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MiniFarm.EditorTools
{
    /// <summary>Local release actions. Nothing runs automatically on import.</summary>
    public static class MiniFarmBuildTools
    {
        private const string ProductName = "MiniFarm";
        private const string ReleaseVersion = "0.13.0";
        private const string AudioFolder = "Assets/_MiniFarm/Resources/Audio";
        // Validate the active cues by name; obsolete footsteps are no longer shipped.
        private static readonly string[] RequiredAudioCues = {
            "ambient_birds", "ambient_crickets", "ambient_rain", "ambient_water",
            "chicken", "chop", "collect_egg", "collect_milk", "cow", "dig", "feed", "fill",
            "fish_bite", "fish_cast", "fish_catch", "fish_fail", "harvest",
            "music_day", "music_menu", "music_night", "pave", "place", "purchase", "remove",
            "rock", "save", "scene", "seed", "sell", "sleep", "ui_click", "ui_close",
            "ui_confirm", "ui_error", "ui_open", "unlock", "upgrade", "water"
        };
        private static readonly string[] Scenes = {
            "Assets/_MiniFarm/Scenes/MainMenu.unity",
            "Assets/_MiniFarm/Scenes/MainFarm.unity",
            "Assets/_MiniFarm/Scenes/FarmHouse.unity"
        };

        [MenuItem("Tools/MiniFarm/Checks/Kiem tra am thanh")]
        public static void AuditAudio()
        {
            string issue = ValidateAudioInputs();
            if (issue != null) { Debug.LogError("MiniFarm: " + issue); return; }
            Debug.Log("MiniFarm — đủ " + RequiredAudioCues.Length + " cue âm thanh đang dùng.\n" +
                MiniFarmAudioSystem.DiagnosticSummary() +
                "\nCần nghe thử trong Play Mode; báo cáo này không chứng minh loa đã phát đúng.");
        }

        [MenuItem("Tools/MiniFarm/Build/Kiem tra source truoc khi build")]
        public static void AuditReleaseInputs()
        {
            string issue = ValidateInputs(out string sceneReport);
            if (issue != null) { Debug.LogError("MiniFarm: " + issue + "\n" + sceneReport); return; }
            Debug.Log(sceneReport);
            Debug.Log("MiniFarm: đủ Scene, Sprite (gồm 5 cây map và đình nghỉ), shader đèn, " +
                RequiredAudioCues.Length + " cue âm thanh và vùng lưu dữ liệu. " +
                "Đây là kiểm tra đầu vào; chưa chứng minh Play Mode hoặc build đã PASS. " +
                "Unity: " + Application.unityVersion + "; save: " + Application.persistentDataPath);
        }

        [MenuItem("Tools/MiniFarm/Build/Build macOS app")]
        public static void BuildMacOS()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                BuildPipeline.isBuildingPlayer)
            {
                Debug.LogWarning("Thoát Play Mode và chờ Unity compile xong trước khi build.");
                return;
            }
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                Debug.LogError("Chưa có macOS Build Support cho Unity đang dùng. Cài module trong Unity Hub.");
                return;
            }
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneOSX)
            {
                Debug.LogError("Mở File > Build Profiles, chọn macOS và Switch Platform, " +
                    "rồi chạy lại lệnh Build macOS app. Chọn kiến trúc phù hợp máy trình diễn.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            // Check the disk version after the existing explicit save prompt.
            string issue = ValidateInputs(out string sceneReport);
            if (issue != null) { Debug.LogError("Không build: " + issue + "\n" + sceneReport); return; }
            Debug.Log(sceneReport);

            string project = Directory.GetParent(Application.dataPath).FullName;
            string folder = Path.Combine(project, "Builds", "macOS_" +
                DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "SCENE_PREFLIGHT.txt"), sceneReport);
            string app = Path.Combine(folder, "MiniFarm.app");
            var options = new BuildPlayerOptions {
                scenes = Scenes,
                locationPathName = app,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None
            };
            try
            {
                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary result = report.summary;
                string note = "MiniFarm\n" +
                    "Unity: " + Application.unityVersion + "\n" +
                    "Thời gian máy: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" +
                    "Kết quả Unity: " + result.result + "\n" +
                    "Lỗi: " + result.totalErrors + "\nCảnh báo: " + result.totalWarnings + "\n" +
                    "Kích thước: " + result.totalSize + " bytes\n" +
                    "Ứng dụng: " + app + "\n" +
                    "Chạy thử ngoài Editor và ghi kết quả riêng. Build thành công không thay cho kiểm thử gameplay.\n";
                File.WriteAllText(Path.Combine(folder, "BUILD_RESULT.txt"), note);
                if (result.result == BuildResult.Succeeded)
                {
                    Debug.Log("Build macOS thành công: " + app + ". Hãy mở app để kiểm thử độc lập.");
                    EditorUtility.RevealInFinder(app);
                }
                else Debug.LogError("Build chưa thành công: " + result.result + ". Xem Console và BUILD_RESULT.txt.");
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "BUILD_EXCEPTION.txt"), error.ToString());
                Debug.LogException(error);
            }
        }

        [MenuItem("Tools/MiniFarm/Save/Mo thu muc save")]
        private static void ShowSaveFolder()
        {
            string path = Application.persistentDataPath;
            Debug.Log("Save: " + path);
            if (Directory.Exists(path)) EditorUtility.RevealInFinder(path);
            else Debug.Log("Chưa có thư mục save. Tạo một ô lưu trong game để Unity tạo thư mục này.");
        }

        private static string ValidateInputs(out string sceneReport)
        {
            sceneReport = "";
            if (PlayerSettings.productName != ProductName)
                return "Product Name phải là " + ProductName + " để giữ vùng lưu của bản phát hành riêng.";
            if (PlayerSettings.bundleVersion != ReleaseVersion)
                return "Version phải là " + ReleaseVersion + ".";
            foreach (string scene in Scenes)
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null) return "Thiếu Scene: " + scene;
            foreach (string name in new[] { "FlowerFenceHorizontal", "FlowerFenceVertical" })
            {
                string path = "Assets/_MiniFarm/Resources/FlowerFences/" + name + ".png";
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sprite == null) return "Thiếu Sprite: " + path;
                if (!Mathf.Approximately(sprite.pixelsPerUnit, 32f)) return "PPU hàng rào hoa phải bằng 32: " + path;
            }
            foreach (string name in new[] { "WindmillBody", "WindmillRotor", "ClockTowerBody" })
            {
                string path = "Assets/_MiniFarm/Resources/AnimatedDecor/" + name + ".png";
                if (AssetDatabase.LoadAssetAtPath<Sprite>(path) == null) return "Thiếu Sprite: " + path;
            }
            string treeIssue = MiniFarmTreeAssetAudit.ValidateAssetInputs();
            if (treeIssue != null) return "Tài nguyên cây cảnh chưa hợp lệ: " + treeIssue;
            const string pavilionPath = "Assets/_MiniFarm/Resources/Pavilion/Pavilion.png";
            const string pavilionHelperPath = "Assets/_MiniFarm/Scripts/World/MiniFarmPavilionArt.cs";
            Sprite pavilion = AssetDatabase.LoadAssetAtPath<Sprite>(pavilionPath);
            TextureImporter pavilionImporter = AssetImporter.GetAtPath(pavilionPath) as TextureImporter;
            if (pavilion == null || pavilion.texture == null || pavilionImporter == null)
                return "Thiếu Sprite đình nghỉ hoặc Unity chưa import: " + pavilionPath;
            if (AssetDatabase.LoadAssetAtPath<MonoScript>(pavilionHelperPath) == null)
                return "Thiếu mã ghép thân/mái đình nghỉ: " + pavilionHelperPath;
            string pavilionIssue = ValidatePavilionImport(pavilionImporter, pavilion);
            if (pavilionIssue != null) return pavilionIssue;
            if (AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/_MiniFarm/Resources/TerrainAndLighting/WarmSpriteGlow.shader") == null)
                return "Thiếu shader ánh đèn hoặc shader chưa import.";
            string audioIssue = ValidateAudioInputs();
            if (audioIssue != null) return audioIssue;
            return MiniFarmSceneAudit.Validate(out sceneReport) ? null :
                "Kiểm tra Scene/Hierarchy/ID chưa đạt. Xem báo cáo chi tiết bên dưới.";
        }

        private static string ValidatePavilionImport(TextureImporter importer, Sprite sprite)
        {
            // Check the configured importer PPU, not the read-only metric on the
            // resulting Sprite. Runtime body/roof sprites independently derive
            // their scale from the imported texture width / WorldWidth.
            var issues = new List<string>();
            if (importer.textureType != TextureImporterType.Sprite)
                issues.Add("Texture Type: " + importer.textureType + " → cần Sprite (2D and UI).");
            if (importer.spriteImportMode != SpriteImportMode.Single)
                issues.Add("Sprite Mode: " + importer.spriteImportMode + " → cần Single.");
            if (importer.maxTextureSize != 256)
                issues.Add("Max Size: " + importer.maxTextureSize + " → cần 256.");
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, 51.2f))
                issues.Add("Pixels Per Unit trong Import Settings: " + importer.spritePixelsPerUnit + " → cần 51.2.");
            if (importer.mipmapEnabled)
                issues.Add("Generate Mip Maps đang bật → cần tắt.");
            if (importer.filterMode != FilterMode.Point)
                issues.Add("Filter Mode: " + importer.filterMode + " → cần Point (no filter).");
            if (importer.textureCompression != TextureImporterCompression.Uncompressed)
                issues.Add("Compression: " + importer.textureCompression + " → cần None (Uncompressed).");
            if (issues.Count == 0) return null;
            return "Import đình nghỉ chưa đúng tại Assets/_MiniFarm/Resources/Pavilion/Pavilion.png:\n" +
                string.Join("\n", issues.ToArray()) +
                "\nPPU của Sprite sau import = " + sprite.pixelsPerUnit +
                " (chỉ tham khảo, không dùng để kiểm tra PPU cấu hình)." +
                "\nTexture đã import: " + sprite.texture.width + " × " + sprite.texture.height +
                ". Chọn đúng asset, sửa các mục được liệt kê rồi nhấn Apply và kiểm tra lại.";
        }

        private static string ValidateAudioInputs()
        {
            foreach (string cue in RequiredAudioCues)
            {
                string path = AudioFolder + "/" + cue + ".wav";
                if (AssetDatabase.LoadAssetAtPath<AudioClip>(path) == null)
                    return "Thiếu cue âm thanh hoặc Unity chưa import: " + path;
            }
            return null;
        }
    }
}
#endif

