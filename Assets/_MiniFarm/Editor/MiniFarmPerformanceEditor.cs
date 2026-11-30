#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MiniFarm.EditorTools
{
    public static class MiniFarmPerformanceEditor
    {
        private const string Menu = "Tools/MiniFarm/Performance/";

        [MenuItem(Menu + "Bat dau do hieu nang")]
        private static void StartCapture()
        {
            MiniFarmPerformanceMonitor.StartCapture();
            Debug.Log("MiniFarm: đang ghi hiệu năng. Chỉ cộng thời gian MainFarm/FarmHouse có focus và không pause; " +
                "tự dừng khi đủ 30 phút đã lấy mẫu. Shift+F12 dừng sớm, F12 chỉ ẩn/hiện thông số.");
        }

        [MenuItem(Menu + "Bat dau do hieu nang", true)]
        private static bool CanStart() { return Application.isPlaying && !MiniFarmPerformanceMonitor.IsRecording; }

        [MenuItem(Menu + "Dung va xuat bao cao")]
        private static void StopCapture() { MiniFarmPerformanceMonitor.StopCapture(); }

        [MenuItem(Menu + "Dung va xuat bao cao", true)]
        private static bool CanStop() { return Application.isPlaying && MiniFarmPerformanceMonitor.IsRecording; }

        [MenuItem(Menu + "Hien an thong so")]
        private static void ToggleOverlay() { MiniFarmPerformanceMonitor.ToggleOverlay(); }

        [MenuItem(Menu + "Hien an thong so", true)]
        private static bool CanToggle()
        {
            UnityEditor.Menu.SetChecked(Menu + "Hien an thong so", MiniFarmPerformanceMonitor.OverlayVisible);
            return Application.isPlaying;
        }

        [MenuItem(Menu + "Mo thu muc bao cao")]
        private static void ShowReports()
        {
            string latest = MiniFarmPerformanceMonitor.LastReportDirectory;
            string root = MiniFarmPerformanceMonitor.ReportsDirectory;
            if (!string.IsNullOrEmpty(latest) && Directory.Exists(latest)) EditorUtility.RevealInFinder(latest);
            else if (Directory.Exists(root)) EditorUtility.RevealInFinder(root);
            else Debug.Log("Chưa có báo cáo. Chạy Play rồi chọn Bắt đầu đo hiệu năng trong menu Performance hoặc Shift+F12; " +
                "khi dừng, báo cáo mới sẽ ở: " + root);
        }
    }
}
#endif
