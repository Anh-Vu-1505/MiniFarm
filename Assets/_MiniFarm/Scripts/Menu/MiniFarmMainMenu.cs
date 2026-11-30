using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// Runtime bootstrap: MainMenu scene currently contains only a camera.
    /// Attaches UI at runtime in both Editor and builds; never modifies existing Scenes.
    /// </summary>
    public static class MiniFarmBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            MiniFarmPreferences.Apply();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Camera camera = Camera.main;
            if (camera == null) camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (scene.name == "MainMenu")
            {
                // Returning to the title must not keep the previous farm session alive.
                CleanupOldSession();
                if (camera != null && camera.GetComponent<MiniFarmMainMenu>() == null)
                    camera.gameObject.AddComponent<MiniFarmMainMenu>();
            }
            else if (scene.name == "MainFarm" || scene.name == "FarmHouse")
            {
                if (camera != null && camera.GetComponent<MiniFarmGameMenu>() == null)
                    camera.gameObject.AddComponent<MiniFarmGameMenu>();
            }
        }

        private static void CleanupOldSession()
        {
            if (MiniFarmExpansionSystem.Instance != null)
                UnityEngine.Object.Destroy(MiniFarmExpansionSystem.Instance.gameObject);
            if (MiniFarmFarmGameplay.Instance != null)
                UnityEngine.Object.Destroy(MiniFarmFarmGameplay.Instance.gameObject);
            if (MiniFarmEnergySystem.Instance != null)
                UnityEngine.Object.Destroy(MiniFarmEnergySystem.Instance.gameObject);
            if (MiniFarmGameClock.Instance != null)
                UnityEngine.Object.Destroy(MiniFarmGameClock.Instance.gameObject);
        }
    }

    public static class MiniFarmLaunch
    {
        private static int requestedSlot;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { requestedSlot = 0; }
        public static void RequestSlot(int slot) { requestedSlot = slot; }
        public static int TakeRequestedSlot()
        {
            int slot = requestedSlot;
            requestedSlot = 0;
            return slot;
        }
    }

    internal static class MiniFarmPreferences
    {
        private const string VolumeKey = "MiniFarm_GD11_MasterVolume";
        private const string FullscreenKey = "MiniFarm_GD11_Fullscreen";
        private const string UiSoundKey = "MiniFarm_GD11_UISound";

        public static float Volume => Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 0.75f));
        public static bool Fullscreen => PlayerPrefs.GetInt(FullscreenKey, 0) == 1;
        public static bool UiSound => PlayerPrefs.GetInt(UiSoundKey, 1) == 1;

        public static void Apply()
        {
            AudioListener.volume = Volume;
            MiniFarmAudioSystem.RefreshSettings();
#if !UNITY_EDITOR
            Screen.fullScreen = Fullscreen;
#endif
        }

        public static void SetVolume(float volume)
        {
            PlayerPrefs.SetFloat(VolumeKey, Mathf.Clamp01(volume));
            MiniFarmAudioSystem.SaveSettingsSoon();
            AudioListener.volume = Mathf.Clamp01(volume);
        }

        public static void SetFullscreen(bool fullscreen)
        {
            PlayerPrefs.SetInt(FullscreenKey, fullscreen ? 1 : 0);
            MiniFarmAudioSystem.SaveSettingsSoon();
#if !UNITY_EDITOR
            Screen.fullScreen = fullscreen;
#endif
        }

        public static void SetUiSound(bool enabled)
        {
            PlayerPrefs.SetInt(UiSoundKey, enabled ? 1 : 0);
            MiniFarmAudioSystem.SaveSettingsSoon();
        }

        public static void Click()
        {
            if (!UiSound) return;
            MiniFarmAudioSystem.PlayUi();
        }
    }

    [DisallowMultipleComponent]
    public sealed class MiniFarmMainMenu : MonoBehaviour
    {
        private enum ScreenPage { Home, Saves, Settings, Help, DeleteConfirm }
        private ScreenPage page;
        private int pendingSlot;
        private int nextLoadSlot;
        private bool startNew;
        private bool quit;
        private string feedback = "";
        private float feedbackUntil;
        private GUIStyle titleStyle;
        private GUIStyle textStyle;
        private GUIStyle smallStyle;
        private GUIStyle buttonStyle;
        private GUIStyle centerStyle;
        private Texture2D meadow;
        private Vector2 helpScroll;
        private bool audioSettings = true;

        private void Awake()
        {
            Time.timeScale = 1f;
            MiniFarmPreferences.Apply();
            meadow = MakeMeadow();
        }

        private void OnDestroy()
        {
            if (meadow != null) Destroy(meadow);
        }

        private void Update()
        {
            if (quit)
            {
                quit = false;
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
                return;
            }
            if (startNew || nextLoadSlot > 0)
            {
                int slot = startNew ? 0 : nextLoadSlot;
                startNew = false;
                nextLoadSlot = 0;
                MiniFarmLaunch.RequestSlot(slot);
                SceneManager.LoadScene("MainFarm", LoadSceneMode.Single);
            }
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                GUI.depth = -1000;
                PrepareStyles();
                Color prevColor = GUI.color;
                if (meadow != null) GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height),
                    meadow, ScaleMode.ScaleAndCrop);
                Tint(new Rect(0, 0, Screen.width, Screen.height), new Color(.015f, .065f, .04f, .35f));

                // Keep every settings row and action inside the panel on a small
                // Game view; the background above remains in actual screen pixels.
                float uiScale = Mathf.Max(.1f, Mathf.Min(1f,
                    Mathf.Min(Screen.width / 600f, Screen.height / 550f)));
                GUI.matrix = Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f)) * GUI.matrix;
                const float width = 560f, height = 510f;
                Rect main = new Rect((Screen.width / uiScale - width) * .5f,
                    (Screen.height / uiScale - height) * .5f, width, height);
                MiniFarmUITheme.Panel(main);
                Tint(new Rect(main.x + 7f, main.y + 7f, main.width - 14f, 4f),
                    new Color(.72f, .82f, .52f));
                GUI.Label(new Rect(main.x + 18f, main.y + 17f, main.width - 36f, 41f),
                    "MINIFARM", titleStyle);
                GUI.Label(new Rect(main.x + 18f, main.y + 55f, main.width - 36f, 24f),
                    "Nông trại nhỏ • Những ngày bình yên", centerStyle);

                if (page == ScreenPage.Home) DrawHome(main);
                else if (page == ScreenPage.Saves || page == ScreenPage.DeleteConfirm) DrawSaves(main);
                else if (page == ScreenPage.Settings) DrawSettings(main);
                else DrawHelp(main);

                if (!string.IsNullOrEmpty(feedback) && Time.unscaledTime < feedbackUntil)
                {
                    Rect bar = new Rect(main.x + 15f, main.y + main.height - 41f,
                        main.width - 30f, 28f);
                    MiniFarmUITheme.Panel(bar);
                    GUI.Label(bar, feedback, centerStyle);
                }
                GUI.color = prevColor;
            
            }
        }

        private bool Button(Rect rect, string label)
        {
            bool result = GUI.Button(rect, label, buttonStyle);
            if (result) MiniFarmPreferences.Click();
            return result;
        }

        private void DrawHome(Rect main)
        {
            int latest = MiniFarmSaveSlots.LatestValidSlot();
            float y = main.y + 98f;
            float spacing = Mathf.Min(56f, (main.height - 151f) / 6f);
            float h = Mathf.Min(45f, spacing - 5f);
            float x = main.x + 60f;
            float w = main.width - 120f;
            if (Button(new Rect(x, y, w, h), "CHƠI MỚI"))
                startNew = true;
            y += spacing;
            GUI.enabled = latest > 0;
            if (Button(new Rect(x, y, w, h), latest > 0 ?
                "TIẾP TỤC  •  Ô " + latest : "TIẾP TỤC  •  CHƯA CÓ BẢN LƯU"))
                nextLoadSlot = latest;
            GUI.enabled = true;
            y += spacing;
            if (Button(new Rect(x, y, w, h), "TẢI GAME / XÓA Ô LƯU")) page = ScreenPage.Saves;
            y += spacing;
            if (Button(new Rect(x, y, w, h), "CÀI ĐẶT")) page = ScreenPage.Settings;
            y += spacing;
            if (Button(new Rect(x, y, w, h), "HƯỚNG DẪN")) page = ScreenPage.Help;
            y += spacing;
            if (Button(new Rect(x, y, w, h), "THOÁT GAME")) quit = true;
            GUI.Label(new Rect(main.x + 15f, main.y + main.height - 26f,
                main.width - 30f, 20f),
                "Chơi mới không xóa các bản lưu. Nhấn F5 trong game để lưu.", smallStyle);
        }

        private void DrawSaves(Rect main)
        {
            GUI.Label(new Rect(main.x + 22f, main.y + 91f, main.width - 44f, 27f),
                "NĂM Ô LƯU • Chọn ô để tải hoặc xóa", textStyle);
            float rowH = Mathf.Min(53f, (main.height - 188f) / 5f);
            for (int slot = 1; slot <= 5; slot++)
            {
                MiniFarmSaveSlots.SlotInfo info = MiniFarmSaveSlots.GetInfo(slot);
                float y = main.y + 125f + (slot - 1) * rowH;
                MiniFarmUITheme.Row(new Rect(main.x + 16f, y, main.width - 32f, rowH - 5f), slot);
                float buttonWidth = 72f;
                float labelWidth = main.width - 238f;
                GUI.Label(new Rect(main.x + 26f, y + 4f, labelWidth, rowH - 10f),
                    MiniFarmSaveSlots.Describe(slot), smallStyle);
                GUI.enabled = info.valid && page != ScreenPage.DeleteConfirm;
                if (Button(new Rect(main.x + main.width - 173f, y + 5f, buttonWidth, rowH - 16f),
                    "Tải")) nextLoadSlot = slot;
                GUI.enabled = info.exists && page != ScreenPage.DeleteConfirm;
                if (Button(new Rect(main.x + main.width - 94f, y + 5f, buttonWidth, rowH - 16f),
                    "Xóa"))
                {
                    pendingSlot = slot;
                    page = ScreenPage.DeleteConfirm;
                }
                GUI.enabled = true;
            }
            if (Button(new Rect(main.x + 20f, main.y + main.height - 55f, 145f, 32f),
                "← Trở lại"))
            {
                pendingSlot = 0;
                page = ScreenPage.Home;
            }
            if (page == ScreenPage.DeleteConfirm) DrawDeleteConfirm(main);
        }

        private void DrawDeleteConfirm(Rect main)
        {
            GUI.depth = -2000;
            Tint(main, new Color(.01f, .05f, .03f, .80f));
            float w = Mathf.Min(400f, main.width - 28f);
            Rect dialog = new Rect(main.center.x - w / 2f, main.center.y - 93f, w, 186f);
            MiniFarmUITheme.Panel(dialog);
            GUI.Label(new Rect(dialog.x + 14f, dialog.y + 20f, w - 28f, 60f),
                "XÓA VĨNH VIỄN Ô " + pendingSlot + "?\nKhông thể hoàn tác trong game.", centerStyle);
            if (Button(new Rect(dialog.x + 20f, dialog.y + 120f, (w - 50f) / 2f, 40f),
                "Hủy"))
            {
                page = ScreenPage.Saves;
                pendingSlot = 0;
            }
            if (pendingSlot > 0 && Button(new Rect(dialog.x + 30f + (w - 50f) / 2f,
                dialog.y + 120f, (w - 50f) / 2f, 40f), "Xóa ô này"))
            {
                string msg;
                MiniFarmSaveSlots.DeleteConfirmed(pendingSlot, out msg);
                Notify(msg);
                pendingSlot = 0;
                page = ScreenPage.Saves;
            }
        }

        private void DrawSettings(Rect main)
        {
            float left = main.x + 28f;
            float width = main.width - 56f;
            if (Button(new Rect(left, main.y + 95f, width * .5f - 5f, 31f),
                audioSettings ? "ÂM THANH ✓" : "ÂM THANH")) audioSettings = true;
            if (Button(new Rect(left + width * .5f + 5f, main.y + 95f, width * .5f - 5f, 31f),
                audioSettings ? "HÌNH ẢNH" : "HÌNH ẢNH ✓")) audioSettings = false;
            if (audioSettings)
            {
                MiniFarmGameMenu.DrawAudioControls(left + 6f, main.y + 139f, width - 12f);
            }
            else
            {
                bool fullscreen = MiniFarmPreferences.Fullscreen;
                bool nextFullscreen = MiniFarmUITheme.Toggle(new Rect(left, main.y + 145f,
                    width, 30f), fullscreen, "Toàn màn hình");
                if (fullscreen != nextFullscreen) MiniFarmPreferences.SetFullscreen(nextFullscreen);
                MiniFarmGameMenu.DrawEffectsToggles(left, main.y + 190f, width, 42f);
                GUI.Label(new Rect(left, main.y + 328f, width, 62f),
                    "Có thể giảm hiệu ứng để chơi nhẹ hơn.\nToàn màn hình áp dụng trong bản game độc lập.", smallStyle);
            }
            if (Button(new Rect(main.x + 20f, main.y + main.height - 55f, 145f, 32f),
                "← Trở lại")) page = ScreenPage.Home;
        }

        private void DrawHelp(Rect main)
        {
            GUI.Label(new Rect(main.x + 26f, main.y + 95f, main.width - 52f, 28f),
                "HƯỚNG DẪN CHƠI", textStyle);
            Rect viewport = new Rect(main.x + 25f, main.y + 130f, main.width - 50f,
                main.height - 204f);
            const string help =
                "DI CHUYỂN: WASD hoặc phím mũi tên.\n\n" +
                "TRỒNG RAU / CÂY: 1–4 chọn thao tác, F thực hiện, Q đổi giống.\n\n" +
                "KHAI HOANG: Tab chọn xẻng / rìu / TNT, G sử dụng.\n\n" +
                "ĐƯỜNG ĐI: V đổi chức năng xẻng, G kéo chọn vùng; có thể lấp về cỏ.\n\n" +
                "TƯƠNG TÁC: E mở và đóng Shop, Kho, Chuồng, Đình, hồ câu cá.\n\n" +
                "CÂU CÁ: E mở, E thả câu, nhấn E khi cá cắn.\n\n" +
                "TÚI ĐỒ: I.  TRANG TRÍ: K.  TRỢ GIÚP: H.\n\n" +
                "HÀNG RÀO HOA: Mua ngang / dọc ở Shop > Trang trí > Sân vườn; mở K để đặt.\n\n" +
                "ĐỒ MỚI: Shift+M di dời; Shift+Backspace thu hồi món đã mua gần nhất.\n\n" +
                "ĐẶT / DI DỜI: J, P, M và chuột (tùy hệ thống).\n\n" +
                "LƯU / TẢI: F5 có 5 ô lưu và nút xóa ô sau xác nhận.\n\n" +
                "VỀ MENU: F11 hoặc nút Menu trong game. Có thể chỉnh hiệu ứng khi tạm dừng.\n\n" +
                "THỜI TIẾT: Ánh sáng theo giờ; mưa hiện ngoài trời. Mưa có hình ảnh và âm thanh, không tự tưới cây.\n\n" +
                "NGỦ: Về giường sau 18:00 hoặc game tự chuyển ngày lúc 22:00.\n\n" +
                "CHƠI MỚI KHÔNG XÓA FILE LƯU CŨ.";
            float textHeight = textStyle.CalcHeight(new GUIContent(help), viewport.width - 35f);
            helpScroll = GUI.BeginScrollView(viewport, helpScroll,
                new Rect(0f, 0f, viewport.width - 20f, textHeight + 12f));
            GUI.Label(new Rect(10f, 2f, viewport.width - 35f, textHeight), help, textStyle);
            GUI.EndScrollView();
            if (Button(new Rect(main.x + 20f, main.y + main.height - 55f, 145f, 32f),
                "← Trở lại")) page = ScreenPage.Home;
        }

        private void Notify(string content)
        {
            feedback = content;
            feedbackUntil = Time.unscaledTime + 4f;
        }

        private void PrepareStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 33, fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            titleStyle.normal.textColor = MiniFarmUITheme.Leaf;
            centerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleCenter, wordWrap = true
            };
            centerStyle.normal.textColor = MiniFarmUITheme.Text;
            textStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15, wordWrap = true, alignment = TextAnchor.UpperLeft
            };
            textStyle.normal.textColor = MiniFarmUITheme.Text;
            smallStyle = new GUIStyle(textStyle) { fontSize = 12 };
            buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 15, fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter, wordWrap = true
            };
            buttonStyle.normal.textColor = MiniFarmUITheme.Text;
        }

        internal static void Tint(Rect r, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static Texture2D MakeMeadow()
        {
            const int w = 192, h = 108;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[w * h];
            System.Random random = new System.Random(1106);
            Color32 grass = new Color32(129, 179, 100, 255);
            Color32 path = new Color32(225, 195, 131, 255);
            Color32 water = new Color32(107, 177, 191, 255);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int noise = random.Next(8);
                Color32 c = new Color32((byte)(grass.r + noise),
                    (byte)(grass.g + noise), (byte)(grass.b + noise / 2), 255);
                if ((x > 100 && x < 115 && y > 3 && y < 98) ||
                    (y > 57 && y < 69 && x > 5 && x < 174)) c = path;
                if (x > 178) c = water;
                if (random.Next(140) == 0 && x < 177 && c.r < 160)
                    c = new Color32(63, 122, 61, 255);
                pixels[y * w + x] = c;
            }
            // Small tilled field on the left reinforces the farm theme.
            for (int y = 14; y < 40; y += 5)
            for (int x = 15; x < 60; x += 5)
            for (int yy = 0; yy < 4; yy++)
            for (int xx = 0; xx < 4; xx++)
                pixels[(y + yy) * w + x + xx] =
                    (yy == 0 || xx == 0) ? new Color32(119, 90, 58, 255) :
                    new Color32(101, 72, 45, 255);
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }
    }
}
