using System;
using System.Collections.Generic;
using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Presentation only. A shared, scoped IMGUI skin keeps the existing
    /// input, inventory and save handlers intact. All textures are tiny cached UI
    /// surfaces; world art and player data are never modified by this class.
    /// </summary>
    public static class MiniFarmUITheme
    {
        // Runtime IMGUI in this Linear project writes these numerical colours to
        // the framebuffer without an sRGB read. Linearise this UI palette once;
        // otherwise dark brown (59,49,36) appears washed-out (132,121,105).
        // Scene sprites, imported artwork and the project's colour space stay intact.
        public static Color Text => DisplayColor(new Color32(59, 49, 36, 255));
        public static Color Muted => DisplayColor(new Color32(100, 85, 62, 255));
        public static Color Leaf => DisplayColor(new Color32(60, 92, 60, 255));
        public static Color Cream => DisplayColor(new Color32(255, 245, 219, 255));
        public static Color DisplayColor(Color srgb) =>
            QualitySettings.activeColorSpace == ColorSpace.Linear ? srgb.linear : srgb;
        private static GUISkin skin;
        private static GUIStyle panel, inset, alternate, selectedTab, catalog;
        private static GUIStyle compactTab, selectedCompactTab;
        private static GUIStyle itemName, itemDetail;
        private static readonly List<Texture2D> textures = new List<Texture2D>();
        private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
        private static readonly string[] oldDecor = {
            "FenceHorizontal", "FenceVertical", "GardenLamp", "GardenBench", "FlowerPot"
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCaches()
        {
            // Re-entering Play with Domain Reload disabled must not duplicate hooks.
            Application.quitting -= ReleaseCaches;
            ReleaseCaches();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallRuntimeCleanup()
        {
            Application.quitting -= ReleaseCaches;
            Application.quitting += ReleaseCaches;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void InstallEditorCleanup()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= BeforeAssemblyReload;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += BeforeAssemblyReload;
            UnityEditor.EditorApplication.playModeStateChanged -= EditorPlayModeChanged;
            UnityEditor.EditorApplication.playModeStateChanged += EditorPlayModeChanged;
            UnityEditor.EditorApplication.quitting -= ReleaseCaches;
            UnityEditor.EditorApplication.quitting += ReleaseCaches;
        }

        private static void BeforeAssemblyReload()
        {
            // Dispose while the old domain still owns its HideAndDontSave objects.
            Application.quitting -= ReleaseCaches;
            ReleaseCaches();
        }

        private static void EditorPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            // Wait until the game view has left Play; never clear an active OnGUI
            // scope merely because the user has requested the transition.
            if (state != UnityEditor.PlayModeStateChange.EnteredEditMode) return;
            Application.quitting -= ReleaseCaches;
            ReleaseCaches();
        }
#endif

        private static void ReleaseCaches()
        {
            if (skin != null) ReleaseOwnedObject(skin);
            foreach (Texture2D texture in textures)
                if (texture != null) ReleaseOwnedObject(texture);
            textures.Clear();
            icons.Clear();
            skin = null;
            panel = inset = alternate = selectedTab = catalog = null;
            compactTab = selectedCompactTab = null;
            itemName = itemDetail = null;
        }

        private static void ReleaseOwnedObject(UnityEngine.Object owned)
        {
            // Only the cloned skin and textures allocated by Surface reach here.
            if (Application.isPlaying) UnityEngine.Object.Destroy(owned);
            else UnityEngine.Object.DestroyImmediate(owned);
        }

        public struct Scope : IDisposable
        {
            private readonly GUISkin originalSkin;
            private readonly Color originalColor, originalContent, originalBackground;
            private readonly Matrix4x4 originalMatrix;
            private readonly bool originalEnabled;

            internal Scope(bool unused)
            {
                originalSkin = GUI.skin;
                originalColor = GUI.color;
                originalContent = GUI.contentColor;
                originalBackground = GUI.backgroundColor;
                originalMatrix = GUI.matrix;
                originalEnabled = GUI.enabled;
                EnsureSkin();
                GUI.skin = skin;
                GUI.color = GUI.contentColor = GUI.backgroundColor = Color.white;
                GUI.enabled = true;
            }

            public void Dispose()
            {
                GUI.skin = originalSkin;
                GUI.color = originalColor;
                GUI.contentColor = originalContent;
                GUI.backgroundColor = originalBackground;
                GUI.matrix = originalMatrix;
                // GUI.depth belongs to the executing GUI behaviour. Its caller
                // retains control of menu/overlay priority after this scope ends.
                GUI.enabled = originalEnabled;
            }
        }

        public static Scope Begin() => new Scope(true);

        private static void EnsureSkin()
        {
            if (skin != null) return;
            // Keep the already-working Unity runtime font, including Vietnamese.
            skin = UnityEngine.Object.Instantiate(GUI.skin);
            skin.name = "MiniFarm Wood and Parchment";
            skin.hideFlags = HideFlags.HideAndDontSave;
            Texture2D frame = Surface(new Color32(245, 231, 194, 255), 0);
            Texture2D card = Surface(new Color32(250, 240, 212, 255), 1);
            Texture2D stripe = Surface(new Color32(232, 220, 184, 255), 1);
            Texture2D button = Surface(new Color32(222, 193, 137, 255), 2);
            Texture2D hover = Surface(new Color32(244, 215, 159, 255), 2);
            Texture2D press = Surface(new Color32(194, 163, 108, 255), 3);
            Texture2D active = Surface(new Color32(78, 113, 68, 255), 2);
            Texture2D activeHover = Surface(new Color32(99, 137, 80, 255), 2);

            skin.label = new GUIStyle(skin.label) { fontSize = 14, richText = false };
            SetTextColors(skin.label, Text);
            skin.button = new GUIStyle(skin.button) {
                fontSize = 14, fontStyle = FontStyle.Bold, wordWrap = true,
                alignment = TextAnchor.MiddleCenter,
                border = new RectOffset(6, 6, 6, 6),
                padding = new RectOffset(9, 9, 4, 4),
                overflow = new RectOffset(0, 0, 0, 0)
            };
            SetStates(skin.button, button, hover, press, Text);
            selectedTab = new GUIStyle(skin.button);
            SetStates(selectedTab, active, activeHover, active, Cream);
            // The six decoration categories share a compact row in both Shop
            // and K. Cache its two styles while keeping other tabs unchanged.
            compactTab = new GUIStyle(skin.button) {
                fontSize = 13, padding = new RectOffset(5, 5, 4, 4)
            };
            selectedCompactTab = new GUIStyle(selectedTab) {
                fontSize = 13, padding = new RectOffset(5, 5, 4, 4)
            };
            panel = new GUIStyle(skin.box) {
                border = new RectOffset(9, 9, 9, 9),
                padding = new RectOffset(12, 12, 12, 12)
            };
            SetStates(panel, frame, frame, frame, Text);
            skin.box = new GUIStyle(panel);
            inset = new GUIStyle(panel) { border = new RectOffset(3, 3, 3, 3) };
            SetStates(inset, card, card, card, Text);
            alternate = new GUIStyle(inset);
            SetStates(alternate, stripe, stripe, stripe, Text);
            catalog = new GUIStyle(skin.button) { padding = new RectOffset(3, 3, 3, 3) };
            SetStates(catalog, card, hover, press, Text);
            itemName = new GUIStyle(skin.label) {
                fontSize = 14, fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft, wordWrap = true
            };
            itemDetail = new GUIStyle(skin.label) {
                fontSize = 12, alignment = TextAnchor.MiddleLeft, wordWrap = true
            };
            SetTextColors(itemDetail, Muted);
            StyleTrack(skin.horizontalScrollbar, stripe);
            StyleTrack(skin.verticalScrollbar, stripe);
            StyleTrack(skin.horizontalSlider, stripe);
            StyleTrack(skin.horizontalScrollbarThumb, button);
            StyleTrack(skin.verticalScrollbarThumb, button);
            StyleTrack(skin.horizontalSliderThumb, button);
            skin.settings.selectionColor = new Color(.58f, .72f, .42f, .85f);
        }

        private static void StyleTrack(GUIStyle style, Texture2D texture)
        {
            SetStates(style, texture, texture, texture, Text);
            style.border = new RectOffset(3, 3, 3, 3);
        }

        private static void SetStates(GUIStyle style, Texture2D normal, Texture2D hover,
            Texture2D pressed, Color text)
        {
            SetState(style.normal, normal, text); SetState(style.hover, hover, text);
            SetState(style.active, pressed, text); SetState(style.focused, hover, text);
            SetState(style.onNormal, pressed, text); SetState(style.onHover, hover, text);
            SetState(style.onActive, pressed, text); SetState(style.onFocused, hover, text);
        }

        private static void SetState(GUIStyleState state, Texture2D texture, Color text)
        {
            state.background = texture;
#if UNITY_EDITOR
            // Prevent a default Retina background from masking our point-filtered one.
            state.scaledBackgrounds = new Texture2D[0];
#endif
            state.textColor = text;
        }

        private static void SetTextColors(GUIStyle style, Color color)
        {
            style.normal.textColor = style.hover.textColor = style.active.textColor = color;
            style.focused.textColor = style.onNormal.textColor = style.onHover.textColor = color;
            style.onActive.textColor = style.onFocused.textColor = color;
        }

        private static Texture2D Surface(Color32 fill, int kind)
        {
            const int size = 32;
            Color32[] pixels = new Color32[size * size];
            Color32 outline = new Color32(80, 57, 37, 255);
            Color32 timber = new Color32(156, 113, 65, 255);
            Color32 light = new Color32(230, 190, 121, 255);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int edge = Mathf.Min(Mathf.Min(x, size - 1 - x), Mathf.Min(y, size - 1 - y));
                Color32 c = fill;
                if (kind == 0)
                {
                    if (edge == 0) c = outline;
                    else if (edge == 1 || edge == 5) c = light;
                    else if (edge < 5) c = ((x + 2 * y) % 11 == 0) ? outline : timber;
                    else if (edge == 6) c = new Color32(184, 150, 96, 255);
                    else if (y == 24 && x > 7 && x < 24) c = new Color32(233, 214, 173, 255);
                }
                else if (kind == 1)
                {
                    if (edge == 0) c = new Color32(200, 179, 134, 255);
                    else if (edge == 1 && (y > 15 || x < 2)) c = new Color32(255, 245, 219, 255);
                }
                else
                {
                    if (edge == 0) c = outline;
                    else if (edge == 1 && y > 15) c = kind == 3 ? timber : light;
                    else if (edge < 3 && y < 3) c = kind == 3 ? fill : timber;
                }
                pixels[y * size + x] = DisplayColor(c);
            }
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            texture.name = "UI Surface " + textures.Count;
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            textures.Add(texture);
            return texture;
        }

        public static void Panel(Rect rect)
        {
            EnsureSkin();
            GUI.Box(rect, GUIContent.none, rect.height < 80f ? inset : panel);
        }

        public static void Row(Rect rect, int index)
        {
            EnsureSkin();
            GUI.Box(rect, GUIContent.none, (index & 1) == 0 ? inset : alternate);
        }

        public static bool TabButton(Rect rect, string title, bool selected, bool compact = false)
        {
            EnsureSkin();
            if (compact) return GUI.Button(rect, title, selected ? selectedCompactTab : compactTab);
            return GUI.Button(rect, title, selected ? selectedTab : skin.button);
        }

        public static bool Toggle(Rect rect, bool value, string title)
        {
            EnsureSkin();
            return GUI.Toggle(rect, value, (value ? "BẬT   •   " : "TẮT   •   ") + title,
                value ? selectedTab : skin.button);
        }

        public static Sprite DecorIcon(int id)
        {
            string path;
            if (id < 0)
            {
                int old = -id - 1;
                if (old < 0 || old >= oldDecor.Length) return null;
                path = "GardenDecor/" + oldDecor[old];
            }
            else
            {
                // The catalog owns resource paths, including retired ID 20 and
                // new flower fences; use exactly the sprite placed in the world.
                return MiniFarmDecorationSystem.ItemSprite(id);
            }
            Sprite sprite;
            if (!icons.TryGetValue(path, out sprite))
            {
                sprite = Resources.Load<Sprite>(path);
                icons[path] = sprite;
            }
            return sprite;
        }

        public static bool CatalogButton(Rect rect, string title, string detail, Sprite sprite)
        {
            EnsureSkin();
            bool pressed = GUI.Button(rect, GUIContent.none, catalog);
            Rect imageBox = new Rect(rect.x + 7f, rect.y + 6f, 40f, rect.height - 12f);
            DrawSprite(imageBox, sprite);
            GUI.Label(new Rect(rect.x + 55f, rect.y + 4f, rect.width - 64f, 24f), title, itemName);
            GUI.Label(new Rect(rect.x + 55f, rect.y + 27f, rect.width - 64f, rect.height - 30f), detail, itemDetail);
            return pressed;
        }

        public static void DrawSprite(Rect rect, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return;
            Rect source = sprite.textureRect;
            // Fence canvases keep transparent clearance for ground-footprint
            // placement. Crop only their catalog UVs so both icons sit centred.
            // No pixel read, Sprite.Create or modification of the placed sprite.
            if (sprite.name == "FlowerFenceHorizontal" && source.width == 64f && source.height == 48f)
                source = new Rect(source.x + 1f, source.y + 4f, 62f, 20f);
            else if (sprite.name == "FlowerFenceVertical" && source.width == 32f && source.height == 80f)
                source = new Rect(source.x + 6f, source.y + 4f, 20f, 74f);
            if (source.width <= 0f || source.height <= 0f) return;
            float ratio = Mathf.Min(rect.width / source.width, rect.height / source.height);
            Rect fitted = new Rect(rect.center.x - source.width * ratio * .5f,
                rect.center.y - source.height * ratio * .5f, source.width * ratio, source.height * ratio);
            Texture2D texture = sprite.texture;
            GUI.DrawTextureWithTexCoords(fitted, texture, new Rect(source.x / texture.width,
                source.y / texture.height, source.width / texture.width, source.height / texture.height));
        }
    }
}
