#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MiniFarm.EditorTools
{
    /// <summary>Uses Unity's start-scene setting; never changes the authored map.</summary>
    [InitializeOnLoad]
    public static class MiniFarmStartScene
    {
        private const string MenuPath = "Tools/MiniFarm/Play bat dau tu MainMenu";
        private const string MainMenuPath = "Assets/_MiniFarm/Scenes/MainMenu.unity";
        private static string PreferenceKey => "MiniFarm.StartAtMenu." + Application.dataPath;

        static MiniFarmStartScene()
        {
            EditorApplication.delayCall += Apply;
        }

        private static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            bool enabled = EditorPrefs.GetBool(PreferenceKey, true);
            SceneAsset menu = AssetDatabase.LoadAssetAtPath<SceneAsset>(MainMenuPath);
            if (menu == null) return;
            EditorSceneManager.playModeStartScene = enabled ? menu : null;
        }

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            bool enabled = !EditorPrefs.GetBool(PreferenceKey, true);
            EditorPrefs.SetBool(PreferenceKey, enabled);
            Apply();
            Debug.Log(enabled ? "Play sẽ bắt đầu từ MainMenu; Scene đang chỉnh vẫn được giữ." :
                "Play sẽ chạy Scene đang mở. Bật lại tùy chọn này để thử luồng game từ MainMenu.");
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateToggle()
        {
            Menu.SetChecked(MenuPath, EditorPrefs.GetBool(PreferenceKey, true));
            return !EditorApplication.isPlayingOrWillChangePlaymode;
        }
    }
}
#endif

