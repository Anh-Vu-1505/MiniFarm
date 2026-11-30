#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>Read-only checks and a reversible runtime FX preference. Never edits a scene.</summary>
    public static class MiniFarmEnvironmentTools
    {
        private const string Menu = "Tools/MiniFarm/Environment/";

        [MenuItem(Menu + "01 Bat hieu ung moi truong")]
        private static void EnableEffects()
        {
            MiniFarmEnvironmentEffects.SetEffectsEnabled(true);
            EditorUtility.DisplayDialog("MiniFarm", "Đã bật hiệu ứng môi trường.\n\nMở MainFarm và bấm Play để xem gợn nước, lá rơi nhẹ và bóng tiếp đất của cây. Không cần lưu lại Scene.", "OK");
        }

        [MenuItem(Menu + "02 Tat hieu ung moi truong")]
        private static void DisableEffects()
        {
            MiniFarmEnvironmentEffects.SetEffectsEnabled(false);
            EditorUtility.DisplayDialog("MiniFarm", "Đã tắt lớp hiệu ứng môi trường. Trạng thái này được giữ cho những lần chạy tiếp theo.\n\nĐồ trang trí và map của bạn vẫn giữ nguyên.", "OK");
        }

        [MenuItem(Menu + "01 Bat hieu ung moi truong", true)]
        private static bool ValidateEnableEffects()
        {
            UnityEditor.Menu.SetChecked(Menu + "01 Bat hieu ung moi truong", MiniFarmEnvironmentEffects.EffectsEnabled);
            return true;
        }

        [MenuItem(Menu + "02 Tat hieu ung moi truong", true)]
        private static bool ValidateDisableEffects()
        {
            UnityEditor.Menu.SetChecked(Menu + "02 Tat hieu ung moi truong", !MiniFarmEnvironmentEffects.EffectsEnabled);
            return true;
        }

        [MenuItem(Menu + "03 Kiem tra tai nguyen va canh")]
        private static void Audit()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("MINIFARM — KIỂM TRA CHỈ ĐỌC");
            report.AppendLine("Hiệu ứng môi trường: " + (MiniFarmEnvironmentEffects.EffectsEnabled ? "BẬT" : "TẮT"));
            report.AppendLine("Không thay đổi scene, Collider, vị trí trang trí hoặc dữ liệu Save.");
            report.AppendLine();
            CheckFrames(report, "Chicken4Dir", "$chicken_hen_");
            CheckFrames(report, "Cow4Dir", "$cow_brown_");
            string[] decor = { "HayBale", "HayStack", "Crate", "WoodSign", "Scarecrow", "Wheelbarrow", "GardenArch", "FarmTruck", "Windmill", "ClockTower" };
            int found = 0;
            foreach (string name in decor)
            {
                string path = "Assets/_MiniFarm/Resources/WorldDecor/" + name + ".png";
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null) found++;
                else report.AppendLine("Thiếu hình trang trí: " + path);
            }
            report.AppendLine("Ảnh trang trí lớn/vật dụng: " + found + "/" + decor.Length);
            Scene scene = SceneManager.GetActiveScene();
            report.AppendLine("Scene đang mở: " + scene.name);
            if (scene.name == "MainFarm")
            {
                int trees = 0, missingSprites = 0, effects = 0;
                SpriteRenderer lake = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.GetComponent<MiniFarmEnvironmentEffects>() != null) effects++;
                    foreach (SpriteRenderer renderer in root.GetComponentsInChildren<SpriteRenderer>(true))
                    {
                        if (!renderer.gameObject.activeInHierarchy || !renderer.enabled) continue;
                        if (renderer.sprite == null) { missingSprites++; continue; }
                        if (MiniFarmEnvironmentEffects.IsAuthoredTree(renderer)) trees++;
                        if (renderer.gameObject.name == MiniFarmEnvironmentEffects.LakeObjectName) lake = renderer;
                    }
                }
                report.AppendLine("Cây rừng hiện có được nhận diện: " + trees);
                report.AppendLine("SpriteRenderer đang bật nhưng trống hình: " + missingSprites + " (cần xem từng đối tượng, có thể là placeholder runtime)");
                report.AppendLine("Bộ quản lý hiệu ứng đang có: " + effects + " (ngoài Play Mode thường là 0)");
                report.AppendLine(lake == null ? "Không tìm thấy Pond_Visual_VectoRaith." :
                    "Hồ: " + AssetDatabase.GetAssetPath(lake.sprite) + "\nVùng nước đã biết: " +
                    (MiniFarmEnvironmentEffects.IsSupportedLake(lake) ? "ĐÚNG" : "KHÔNG KHỚP — hiệu ứng nước được bỏ qua để tránh vẽ lên đất"));
            }
            else report.AppendLine("Mở MainFarm để kiểm tra hồ và cây trong cảnh.");
            report.AppendLine();
            report.AppendLine("Giới hạn hiệu ứng: " + MiniFarmEnvironmentEffects.MaximumWaterWaves +
                " gợn nước, " + MiniFarmEnvironmentEffects.MaximumLeaves + " lá rơi, " +
                MiniFarmEnvironmentEffects.MaximumTreeShadows + " bóng cây. Chỉ dùng hồ và cây hiện có.");
            report.AppendLine("Bản kiểm tra này không thay thế việc chạy Play Mode, kiểm thử Save/Load hoặc đo FPS trên máy thật.");
            Debug.Log(report.ToString());
            EditorUtility.DisplayDialog("MiniFarm — Kiểm tra", report.ToString(), "OK");
        }

        private static void CheckFrames(StringBuilder report, string filename, string prefix)
        {
            string path = "Assets/_MiniFarm/Resources/AnimalSprites/" + filename + ".png";
            bool[] seen = new bool[12];
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                Sprite sprite = asset as Sprite;
                if (sprite == null || !sprite.name.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
                int index;
                if (int.TryParse(sprite.name.Substring(prefix.Length), out index) && index >= 0 && index < 12)
                    seen[index] = true;
            }
            int count = 0;
            foreach (bool value in seen) if (value) count++;
            report.AppendLine(filename + ": " + count + "/12 frame theo tên");
        }
    }
}
#endif
