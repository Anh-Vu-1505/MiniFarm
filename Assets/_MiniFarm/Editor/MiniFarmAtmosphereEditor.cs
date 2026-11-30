#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    /// <summary>Editor-only visual preview. Never advances or restores the game clock.</summary>
    public sealed class MiniFarmAtmosphereEditor : EditorWindow
    {
        private const string Menu = "Tools/MiniFarm/Environment/Thoi tiet va anh sang/";
        private bool rainy;
        private float hour = 12f;

        [MenuItem(Menu + "01 Xem thu thoi tiet va anh sang")]
        private static void OpenPreview()
        {
            MiniFarmAtmosphereEditor window = GetWindow<MiniFarmAtmosphereEditor>("MiniFarm — Thời tiết");
            window.minSize = new Vector2(430f, 500f);
            window.Show();
        }

        [MenuItem(Menu + "02 Kiem tra anh sang va thoi tiet")]
        private static void Audit()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("MINIFARM FINAL — KIỂM TRA CHỈ ĐỌC");
            report.AppendLine(MiniFarmAtmosphere.DiagnosticSummary());
            report.AppendLine();
            report.AppendLine("Scene: " + SceneManager.GetActiveScene().name);
            report.AppendLine("Unity: " + Application.unityVersion);
            report.AppendLine("Ngày 1 nắng, ngày 2 mưa; các ngày sau được tính cố định từ số ngày đã lưu.");
            report.AppendLine("Ánh sáng dùng giờ hiện có; nghỉ lúc 22:00 và thức lúc 06:00 vẫn giữ nguyên.");
            report.AppendLine("Mưa là hiệu ứng hình ảnh, không tự tưới cây hoặc đổi luật gameplay.");
            report.AppendLine("Trong FarmHouse không tạo mưa, tia nắng hoặc lớp màu ngoài trời.");
            report.AppendLine("Giới hạn: 72 vệt mưa, 16 gợn mưa, 16 nguồn sáng × 3 sprite và 3 tia nắng mềm; dùng chung 1 material đèn.");
            report.AppendLine("Đèn: kính phát sáng + quầng sáng + vùng sáng trên đất; cửa sổ giữ đúng Y-sort, actor phía trước vẫn che kính.");
            report.AppendLine("17:00 chiều muộn, 18:00 chạng vạng xanh tím, 19:00 vào đêm. Chỉ đổi màu cảnh; đồng hồ và luật nghỉ giữ nguyên.");
            report.AppendLine("Đèn rọi xuống mặt đất để tương phản với cảnh đêm. Đình nghỉ có hai đèn treo.");
            report.AppendLine("17:30 trời nắng: " + (MiniFarmAtmosphere.EvaluateLightStrength(17.5f, false) * 100f).ToString("0") +
                "%; trời mưa: " + (MiniFarmAtmosphere.EvaluateLightStrength(17.5f, true) * 100f).ToString("0") + "%.");
            Camera camera = Camera.main;
            MiniFarmCameraFollow follow = camera != null ? camera.GetComponent<MiniFarmCameraFollow>() : null;
            report.AppendLine(follow != null ? follow.DiagnosticSummary() : "Camera follow: CHƯA CÓ TRONG SCENE NÀY");
            report.AppendLine("MSAA quality toàn dự án: " + QualitySettings.antiAliasing + "; camera pixel tắt riêng khi vào game.");
            AppendTileAudit(report, "Grass", "vectoraith_tileset_farmingsims_terrains_1.asset");
            AppendTileAudit(report, "Path", "Path_Dirt_Center.asset");
            report.AppendLine();
            report.AppendLine("Hàng rào hoa ngang: " + (MiniFarmDecorationVisual.LoadSprite(
                MiniFarmDecorationVisual.FlowerFenceHorizontalId) != null ? "CÓ" : "THIẾU / CHƯA IMPORT"));
            report.AppendLine("Hàng rào hoa dọc: " + (MiniFarmDecorationVisual.LoadSprite(
                MiniFarmDecorationVisual.FlowerFenceVerticalId) != null ? "CÓ" : "THIẾU / CHƯA IMPORT"));
            report.AppendLine();
            report.AppendLine("Kiểm tra này không thay thế Compile, Play Mode, Save/Load hoặc đo FPS trên máy thật.");
            Debug.Log(report.ToString());
            EditorUtility.DisplayDialog("MiniFarm — Kiểm tra", report.ToString(), "OK");
        }

        private static void AppendTileAudit(StringBuilder report, string label, string asset)
        {
            Tile tile = AssetDatabase.LoadAssetAtPath<Tile>("Assets/_MiniFarm/Tiles/TileAssets/" + asset);
            if (tile == null || tile.sprite == null) { report.AppendLine(label + ": THIẾU TILE / SPRITE"); return; }
            Sprite sprite = tile.sprite;
            Texture2D texture = sprite.texture;
            bool isolated = texture != null && texture.width == 16 && texture.height == 16 &&
                sprite.rect == new Rect(0f, 0f, 16f, 16f) && Mathf.Approximately(sprite.pixelsPerUnit, 16f) &&
                texture.filterMode == FilterMode.Point && texture.wrapMode == TextureWrapMode.Clamp &&
                texture.mipmapCount == 1;
            report.AppendLine(label + ": " + (isolated ? "CÓ texture riêng 16×16, Point/Clamp, không mipmap" : "CẦN KIỂM TRA IMPORT / ATLAS") +
                "; sprite=" + sprite.name);
        }

        [MenuItem(Menu + "03 Ket thuc xem thu - theo gio game")]
        private static void StopPreview() { MiniFarmAtmosphere.EndPreview(); }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("XEM THỬ NẮNG, MƯA VÀ BUỔI TRONG NGÀY", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Bấm Play, vào nông trại qua menu rồi dùng các nút dưới. Chúng chỉ đổi hình ảnh xem thử, không ghi save hoặc sửa Scene. Đồng hồ game vẫn chạy nếu bạn chưa tạm dừng.", MessageType.Info);
            bool ready = Application.isPlaying && SceneManager.GetActiveScene().name == "MainFarm";
            using (new EditorGUI.DisabledScope(!ready))
            {
                EditorGUILayout.Space(5f);
                rainy = GUILayout.Toolbar(rainy ? 1 : 0, new[] { "NẮNG", "MƯA" }) == 1;
                EditorGUILayout.Space(5f);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Sáng 06:30", GUILayout.Height(32f))) Preview(6.5f);
                if (GUILayout.Button("Trưa 12:00", GUILayout.Height(32f))) Preview(12f);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Chiều 17:30", GUILayout.Height(32f))) Preview(17.5f);
                if (GUILayout.Button("Tối 21:00", GUILayout.Height(32f))) Preview(21f);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Chạng vạng 18:00", GUILayout.Height(32f))) Preview(18f);
                if (GUILayout.Button("Vào đêm 19:00", GUILayout.Height(32f))) Preview(19f);
                EditorGUILayout.EndHorizontal();
                hour = EditorGUILayout.Slider("Giờ xem thử", hour, 6f, 21.95f);
                if (GUILayout.Button("Áp dụng giờ và thời tiết đã chọn", GUILayout.Height(28f))) Preview(hour);
                EditorGUILayout.Space(8f);
                if (GUILayout.Button("KẾT THÚC XEM THỬ — THEO GIỜ GAME", GUILayout.Height(32f)))
                    MiniFarmAtmosphere.EndPreview();
            }
            EditorGUILayout.Space(8f);
            bool daylight = EditorGUILayout.ToggleLeft("Bật ánh sáng sáng / trưa / chiều / tối", MiniFarmAtmosphere.DayNightEnabled);
            if (daylight != MiniFarmAtmosphere.DayNightEnabled) MiniFarmAtmosphere.SetDayNightEnabled(daylight);
            bool rain = EditorGUILayout.ToggleLeft("Bật hiệu ứng mưa", MiniFarmAtmosphere.RainEffectsEnabled);
            if (rain != MiniFarmAtmosphere.RainEffectsEnabled) MiniFarmAtmosphere.SetRainEffectsEnabled(rain);
            EditorGUILayout.HelpBox(MiniFarmAtmosphere.IsPreviewActive ?
                "Đang xem thử. Đóng cửa sổ này hoặc chọn KẾT THÚC để trở về giờ thật trong game." :
                "Đang dùng giờ và thời tiết của ngày trong game. Hai tùy chọn hiệu ứng được lưu riêng trên máy này.", MessageType.None);
        }
        private void Preview(float value)
        {
            hour = value;
            MiniFarmAtmosphere.PreviewAtmosphere(hour, rainy);
        }
        private void OnDisable() { MiniFarmAtmosphere.EndPreview(); }
    }
}
#endif
