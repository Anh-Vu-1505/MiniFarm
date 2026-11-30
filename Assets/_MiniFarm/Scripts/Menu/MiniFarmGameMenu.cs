using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// In-game pause/title navigation. Runtime-only component on each scene camera.
    /// F11 or the small Menu button opens this UI; it never replaces gameplay E or Esc.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmGameMenu : MonoBehaviour
    {
        public static bool IsPaused { get; private set; }
        private bool paused;
        private bool askLeave;
        private bool requestedLeave;
        private bool showEffects;
        private bool audioSettings = true;
        private GUIStyle labelStyle;
        private GUIStyle headerStyle;
        private GUIStyle buttonStyle;
        private GUIStyle compactButtonStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPause() { IsPaused = false; }

        private void Update()
        {
            if (requestedLeave)
            {
                requestedLeave = false;
                Resume();
                // Persistent gameplay managers belong to the old play session.
                // Bootstrap destroys them on MainMenu sceneLoaded, before another game starts.
                SceneManager.LoadScene("MainMenu", LoadSceneMode.Single);
                return;
            }
            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (k.f11Key.wasPressedThisFrame)
            {
                if (paused) Resume();
                else if (!MiniFarmExpansionSystem.IsUIBlocking &&
                         (MiniFarmFarmGameplay.Instance == null ||
                          !MiniFarmFarmGameplay.Instance.IsModalOpen)) Pause();
            }
            if (paused && k.escapeKey.wasPressedThisFrame)
                Resume();
        }

        private void OnDestroy()
        {
            // Never leave the application frozen during a Scene change.
            if (paused) Time.timeScale = 1f;
            IsPaused = false;
        }

        private void Pause()
        {
            paused = true;
            IsPaused = true;
            askLeave = false;
            showEffects = false;
            Time.timeScale = 0f;
        }

        private void Resume()
        {
            paused = false;
            IsPaused = false;
            askLeave = false;
            Time.timeScale = 1f;
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                PrepareStyles();
                GUI.depth = -2100;
                if (!paused)
                {
                    if (MiniFarmExpansionSystem.IsUIBlocking ||
                        (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen))
                        return;
                    // Keep the shortcut on one line, including the small Game view.
                    if (Button(new Rect(Screen.width * .5f - 58f, 12f, 116f, 32f),
                        "MENU  ·  F11", compactButtonStyle)) Pause();
                    return;
                }

                MiniFarmMainMenu.Tint(new Rect(0, 0, Screen.width, Screen.height),
                    new Color(.015f, .045f, .025f, .72f));
                const float w = 440f;
                float h = showEffects && !askLeave ? 486f : 348f;
                float scale = Mathf.Max(.1f, Mathf.Min(1f,
                    Mathf.Min(Screen.width / 480f, Screen.height / (h + 32f))));
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * GUI.matrix;
                Rect panel = new Rect((Screen.width / scale - w) * .5f,
                    (Screen.height / scale - h) * .5f, w, h);
                MiniFarmUITheme.Panel(panel);
                GUI.Label(new Rect(panel.x + 16f, panel.y + 16f, w - 32f, 37f),
                    askLeave ? "VỀ MENU CHÍNH?" : showEffects ? "CÀI ĐẶT" : "TẠM DỪNG", headerStyle);
                if (askLeave)
                {
                    GUI.Label(new Rect(panel.x + 26f, panel.y + 87f, w - 52f, 66f),
                        "Tiến độ chưa lưu sẽ mất. Các ô lưu F5 vẫn được giữ.", labelStyle);
                    if (Button(new Rect(panel.x + 26f, panel.y + 210f,
                        (w - 66f) / 2f, 43f), "HỦY", buttonStyle)) askLeave = false;
                    if (Button(new Rect(panel.x + 40f + (w - 66f) / 2f,
                        panel.y + 210f, (w - 66f) / 2f, 43f),
                        "VỀ MENU", buttonStyle)) requestedLeave = true;
                }
                else if (showEffects)
                {
                    float x = panel.x + 27f, width = w - 54f;
                    if (Button(new Rect(x, panel.y + 64f, width * .5f - 4f, 31f),
                        audioSettings ? "ÂM THANH ✓" : "ÂM THANH", buttonStyle)) audioSettings = true;
                    if (Button(new Rect(x + width * .5f + 4f, panel.y + 64f, width * .5f - 4f, 31f),
                        audioSettings ? "HÌNH ẢNH" : "HÌNH ẢNH ✓", buttonStyle)) audioSettings = false;
                    if (audioSettings) DrawAudioControls(x + 3f, panel.y + 109f, width - 6f);
                    else
                    {
                        DrawEffectsToggles(x, panel.y + 118f, width, 42f);
                        bool fullscreen = MiniFarmPreferences.Fullscreen;
                        bool next = MiniFarmUITheme.Toggle(new Rect(x, panel.y + 250f, width, 30f),
                            fullscreen, "Toàn màn hình");
                        if (next != fullscreen) MiniFarmPreferences.SetFullscreen(next);
                        GUI.Label(new Rect(x, panel.y + 302f, width, 54f),
                            "Giảm mưa và chuyển động môi trường nếu cần.\nCác tùy chọn được giữ khi mở lại game.", labelStyle);
                    }
                    if (Button(new Rect(panel.x + 95f, panel.y + 417f, w - 190f, 35f),
                        "← TRỞ LẠI", buttonStyle)) showEffects = false;
                }
                else
                {
                    GUI.Label(new Rect(panel.x + 24f, panel.y + 65f, w - 48f, 40f),
                        "Nhấn F5 trong game để lưu trước khi rời đi.", labelStyle);
                    if (Button(new Rect(panel.x + 50f, panel.y + 117f, w - 100f, 43f),
                        "TIẾP TỤC", buttonStyle)) Resume();
                    if (Button(new Rect(panel.x + 50f, panel.y + 175f, w - 100f, 43f),
                        "ÂM THANH / HÌNH ẢNH", buttonStyle)) showEffects = true;
                    if (Button(new Rect(panel.x + 50f, panel.y + 233f, w - 100f, 43f),
                        "VỀ MENU CHÍNH", buttonStyle)) askLeave = true;
                }
                GUI.Label(new Rect(panel.x + 16f, panel.y + h - 31f, w - 32f, 21f),
                    "F11 hoặc Esc: tiếp tục", labelStyle);
            }
        }

        private bool Button(Rect rect, string label, GUIStyle style)
        {
            bool clicked = GUI.Button(rect, label, style);
            if (clicked) MiniFarmPreferences.Click();
            return clicked;
        }

        internal static void DrawAudioControls(float x, float y, float width)
        {
            float current = MiniFarmPreferences.Volume;
            float next = VolumeRow(x, y, width, "Âm lượng chung", current);
            if (Mathf.Abs(next - current) > .001f) MiniFarmPreferences.SetVolume(next);
            current = MiniFarmAudioSystem.MusicVolume;
            next = VolumeRow(x, y + 50f, width, "Nhạc nền", current);
            if (Mathf.Abs(next - current) > .001f) MiniFarmAudioSystem.SetMusicVolume(next);
            current = MiniFarmAudioSystem.AmbientVolume;
            next = VolumeRow(x, y + 100f, width, "Âm thanh môi trường", current);
            if (Mathf.Abs(next - current) > .001f) MiniFarmAudioSystem.SetAmbientVolume(next);
            current = MiniFarmAudioSystem.SfxVolume;
            next = VolumeRow(x, y + 150f, width, "Âm hiệu thao tác", current);
            if (Mathf.Abs(next - current) > .001f) MiniFarmAudioSystem.SetSfxVolume(next);
            bool ui = MiniFarmPreferences.UiSound;
            bool nextUi = MiniFarmUITheme.Toggle(new Rect(x, y + 205f, width, 28f), ui, "Âm thanh nút bấm");
            if (nextUi != ui) MiniFarmPreferences.SetUiSound(nextUi);
            if (GUI.Button(new Rect(x, y + 245f, width, 31f), "Khôi phục âm lượng mặc định"))
            {
                MiniFarmPreferences.SetVolume(.75f);
                MiniFarmPreferences.SetUiSound(true);
                MiniFarmAudioSystem.RestoreDefaults();
                MiniFarmPreferences.Click();
            }
        }

        private static float VolumeRow(float x, float y, float width, string title, float value)
        {
            GUI.Label(new Rect(x, y, width, 22f), title + ": " + Mathf.RoundToInt(value * 100f) + "%");
            return GUI.HorizontalSlider(new Rect(x, y + 25f, width, 18f), value, 0f, 1f);
        }

        internal static void DrawEffectsToggles(float x, float y, float width, float spacing)
        {
            bool light = MiniFarmAtmosphere.DayNightEnabled;
            bool nextLight = MiniFarmUITheme.Toggle(new Rect(x, y, width, 30f),
                light, "Ánh sáng theo giờ");
            if (light != nextLight) MiniFarmAtmosphere.SetDayNightEnabled(nextLight);
            bool rain = MiniFarmAtmosphere.RainEffectsEnabled;
            bool nextRain = MiniFarmUITheme.Toggle(new Rect(x, y + spacing, width, 30f),
                rain, "Hiệu ứng mưa");
            if (rain != nextRain) MiniFarmAtmosphere.SetRainEffectsEnabled(nextRain);
            bool nature = MiniFarmEnvironmentEffects.EffectsEnabled;
            bool nextNature = MiniFarmUITheme.Toggle(new Rect(x, y + spacing * 2f, width, 30f),
                nature, "Lá, nước và trang trí động");
            if (nature != nextNature) MiniFarmEnvironmentEffects.SetEffectsEnabled(nextNature);
        }

        private void PrepareStyles()
        {
            if (labelStyle != null) return;
            labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, wordWrap = true, alignment = TextAnchor.MiddleCenter
            };
            labelStyle.normal.textColor = MiniFarmUITheme.Text;
            headerStyle = new GUIStyle(labelStyle)
            {
                fontSize = 23, fontStyle = FontStyle.Bold
            };
            buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 16, fontStyle = FontStyle.Bold
            };
            buttonStyle.normal.textColor = MiniFarmUITheme.Text;
            compactButtonStyle = new GUIStyle(GUI.skin.button) {
                fontSize = 13, fontStyle = FontStyle.Bold, wordWrap = false,
                alignment = TextAnchor.MiddleCenter, padding = new RectOffset(5, 5, 3, 3)
            };
        }
    }
}
