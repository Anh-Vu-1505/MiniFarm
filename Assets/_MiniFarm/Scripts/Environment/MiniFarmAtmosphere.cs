using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    /// <summary>
    /// A disposable outdoor visual layer. Reads the existing saved clock; it never
    /// changes time, crops, currency, scenes, colliders or the gameplay save schema.
    /// Weather is derived from the saved day, so loading that day restores it.
    /// Sprite rendering keeps the IMGUI HUD/menus outside the colour treatment.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    public sealed class MiniFarmAtmosphere : MonoBehaviour
    {
        public const string RuntimeObjectName = "Atmosphere";
        public const string DayNightPreferenceKey = "MiniFarm.GD12Final.DayNight";
        public const string RainPreferenceKey = "MiniFarm.GD12Final.RainEffects";
        public const int MaximumRainStreaks = 72;
        public const int MaximumRainRings = 16;
        public const int MaximumLights = 16;
        // Keep local pane/halo emission and strengthen only the soft
        // ground pool so it stays readable against the earlier blue-violet dusk.
        public const float WarmLightBrightnessGain = 1.22f;
        public const float GroundGlowBrightnessGain = 1.25f;
        public const string PavilionTextureResource = "Pavilion/Pavilion";
        public const float PavilionGroundLocalY = -1.95f;
        private const int TintOrder = 30000;

        private static MiniFarmAtmosphere instance;
        private static bool preferencesLoaded, dayNightEnabled = true, rainEffectsEnabled = true;
#if UNITY_EDITOR
        private static bool previewActive, previewRain;
        private static float previewHour = 12f;
#endif
        private readonly List<Texture2D> textures = new List<Texture2D>();
        private readonly List<Sprite> sprites = new List<Sprite>();
        private readonly List<GameObject> sceneRoots = new List<GameObject>(64);
        private readonly List<SpriteRenderer> scanBuffer = new List<SpriteRenderer>(512);
        private readonly List<SpriteRenderer> sources = new List<SpriteRenderer>(1024);
        private readonly RainStreak[] rain = new RainStreak[MaximumRainStreaks];
        private readonly RainRing[] rings = new RainRing[MaximumRainRings];
        private readonly WarmLight[] lights = new WarmLight[MaximumLights];
        private readonly SpriteRenderer[] sunRays = new SpriteRenderer[3];
        private Camera view;
        private Tilemap ground;
        private Transform visualRoot;
        private SpriteRenderer tint;
        private Sprite windowMask, lampMask, pavilionLanternMask, knownLampSprite;
        private Texture2D knownPavilionTexture;
        private Material warmMaterial;
        private System.Random random;
        private float visualTime, nextLightScan, rainAmount;
        private Color displayedTint;
        private bool built;
        private int lightCount, priorityLightCount;

        private sealed class RainStreak
        {
            public SpriteRenderer art;
            public float x, y, speed, opacity;
        }
        private sealed class RainRing
        {
            public SpriteRenderer art;
            public float birth, duration;
            public bool onGround;
        }
        private sealed class WarmLight
        {
            public SpriteRenderer source, pane, halo, groundGlow;
            public Vector2 pixelCentre;
            public bool lamp, pavilion;
        }

        public static bool DayNightEnabled { get { ReadPreferences(); return dayNightEnabled; } }
        public static bool RainEffectsEnabled { get { ReadPreferences(); return rainEffectsEnabled; } }
        public static bool IsPreviewActive
        {
            get
            {
#if UNITY_EDITOR
                return previewActive;
#else
                return false;
#endif
            }
        }
        public static bool IsRainy
        {
            get
            {
#if UNITY_EDITOR
                if (previewActive) return previewRain;
#endif
                return IsRainyDay(MiniFarmGameClock.Instance != null ? MiniFarmGameClock.Instance.Day : 1);
            }
        }
        public static string WeatherLabel => IsRainy ? "Có mưa" : "Trời nắng";
        public static string TimeOfDayLabel
        {
            get
            {
                return EvaluateTimeLabel(VisualHour);
            }
        }

        public static string EvaluateTimeLabel(float hour)
        {
            return hour < 11f ? "Buổi sáng" : hour < 14f ? "Buổi trưa" :
                hour < 17f ? "Buổi chiều" : hour < 18f ? "Chiều muộn" :
                hour < 19f ? "Chạng vạng" : "Buổi tối";
        }
        private static float VisualHour
        {
            get
            {
#if UNITY_EDITOR
                if (previewActive) return previewHour;
#endif
                MiniFarmGameClock clock = MiniFarmGameClock.Instance;
                return clock != null ? clock.Hour + clock.Minute / 60f : 6f;
            }
        }

        /// <summary>Stable arithmetic only: never consumes UnityEngine.Random state.</summary>
        public static bool IsRainyDay(int day)
        {
            if (day <= 1) return false;
            if (day == 2) return true;
            unchecked
            {
                // This seed is part of the weather schedule. Keep it stable
                // across later art updates so existing days do not change weather.
                uint value = (uint)day * 747796405u + 120401u;
                uint word = ((value >> (int)((value >> 28) + 4)) ^ value) * 277803737u;
                word = (word >> 22) ^ word;
                return word % 100u < 30u;
            }
        }

        public static void SetDayNightEnabled(bool enabled)
        {
            ReadPreferences();
            dayNightEnabled = enabled;
            PlayerPrefs.SetInt(DayNightPreferenceKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            RefreshPreferenceState();
        }
        public static void SetRainEffectsEnabled(bool enabled)
        {
            ReadPreferences();
            rainEffectsEnabled = enabled;
            PlayerPrefs.SetInt(RainPreferenceKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            RefreshPreferenceState();
        }
        private static void ReadPreferences()
        {
            if (preferencesLoaded) return;
            dayNightEnabled = PlayerPrefs.GetInt(DayNightPreferenceKey, 1) != 0;
            rainEffectsEnabled = PlayerPrefs.GetInt(RainPreferenceKey, 1) != 0;
            preferencesLoaded = true;
        }
        private static void RefreshPreferenceState()
        {
            if (!Application.isPlaying) return;
            if (instance != null) instance.enabled = DayNightEnabled || RainEffectsEnabled;
            EnsureForScene(SceneManager.GetActiveScene());
            if (instance != null && instance.built) instance.ApplyFrame(0f, true);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            preferencesLoaded = false;
            SceneManager.sceneLoaded -= SceneLoaded;
#if UNITY_EDITOR
            previewActive = false;
            previewRain = false;
            previewHour = 12f;
#endif
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallSceneHook()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneLoaded += SceneLoaded;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartForInitialScene() { EnsureForScene(SceneManager.GetActiveScene()); }
        private static void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
#if UNITY_EDITOR
            if (scene.name != "MainFarm") previewActive = false;
#endif
            EnsureForScene(scene);
        }
        private static void EnsureForScene(Scene scene)
        {
            if (!Application.isPlaying || (!DayNightEnabled && !RainEffectsEnabled) ||
                !scene.IsValid() || !scene.isLoaded || scene.name != "MainFarm") return;
            if (instance != null && instance.gameObject.scene == scene)
            {
                instance.enabled = true;
                return;
            }
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                MiniFarmAtmosphere existing = root.GetComponentInChildren<MiniFarmAtmosphere>(true);
                if (existing == null) continue;
                instance = existing;
                existing.enabled = true;
                return;
            }
            GameObject owner = new GameObject(RuntimeObjectName);
            MiniFarmRuntimeHierarchy.Attach(owner, scene);
            instance = owner.AddComponent<MiniFarmAtmosphere>();
        }

        private void OnEnable()
        {
            if (!Application.isPlaying || gameObject.scene.name != "MainFarm") return;
            if (instance != null && instance != this && instance.gameObject.scene == gameObject.scene)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            if (!DayNightEnabled && !RainEffectsEnabled) { enabled = false; return; }
            StartCoroutine(BuildAfterSceneReady());
        }
        private IEnumerator BuildAfterSceneReady()
        {
            yield return null;
            if (!isActiveAndEnabled) yield break;
            ClearVisuals();
            view = Camera.main;
            if (view == null || !view.orthographic) yield break;
            GameObject groundObject = GameObject.Find("Ground");
            ground = groundObject != null ? groundObject.GetComponent<Tilemap>() : null;
            GameObject root = new GameObject("Daylight_Rain_And_WarmLights");
            root.transform.SetParent(transform, false);
            visualRoot = root.transform;
            random = new System.Random(120401);
            visualTime = 0f;
            Sprite white = MakeSprite(1, 1, new[] { new Color32(255, 255, 255, 255) }, "AtmosphereWhite");
            tint = CreateArt("WorldTimeTint", white, TintOrder);
            Sprite streak = MakeRainSprite();
            Sprite ring = MakeRingSprite();
            Sprite halo = MakeHaloSprite();
            Sprite ray = MakeSunRaySprite();
            windowMask = MakeWindowMask();
            lampMask = MakeLampMask();
            pavilionLanternMask = MakePavilionLanternMask();
            knownLampSprite = Resources.Load<Sprite>("GardenDecor/GardenLamp");
            knownPavilionTexture = Resources.Load<Texture2D>(PavilionTextureResource);
            Shader warmShader = Resources.Load<Shader>("TerrainAndLighting/WarmSpriteGlow");
            if (warmShader != null && warmShader.isSupported)
            {
                warmMaterial = new Material(warmShader) { name = "SharedWarmEmission",
                    hideFlags = HideFlags.DontSave };
            }
            else Debug.LogWarning("MiniFarm: không tải được shader ánh đèn; đang dùng màu sáng dự phòng. Mở kiểm tra ánh sáng trong Tools/MiniFarm/Environment.");
            for (int i = 0; i < rain.Length; i++)
            {
                SpriteRenderer art = CreateArt("Rain_" + i, streak, TintOrder + 10);
                art.transform.rotation = Quaternion.Euler(0f, 0f, -12f);
                float scale = .65f + (float)random.NextDouble() * .55f;
                art.transform.localScale = new Vector3(1f, scale, 1f);
                rain[i] = new RainStreak { art = art, x = (float)random.NextDouble(), y = (float)random.NextDouble(),
                    speed = .48f + (float)random.NextDouble() * .35f, opacity = .24f + (float)random.NextDouble() * .18f };
            }
            for (int i = 0; i < rings.Length; i++)
            {
                rings[i] = new RainRing { art = CreateArt("RainRing_" + i, ring, -8),
                    birth = -1f, duration = .48f + (float)random.NextDouble() * .50f };
            }
            for (int i = 0; i < lights.Length; i++)
            {
                lights[i] = new WarmLight { pane = CreateArt("WarmWindow_" + i, windowMask, 1),
                    halo = CreateArt("WarmGlow_" + i, halo, 1),
                    groundGlow = CreateArt("WarmGround_" + i, halo, -7) };
                if (warmMaterial != null)
                {
                    lights[i].pane.sharedMaterial = warmMaterial;
                    lights[i].halo.sharedMaterial = warmMaterial;
                    lights[i].groundGlow.sharedMaterial = warmMaterial;
                }
                lights[i].pane.enabled = lights[i].halo.enabled = lights[i].groundGlow.enabled = false;
            }
            for (int i = 0; i < sunRays.Length; i++)
            {
                sunRays[i] = CreateArt("SoftSunray_" + i, ray, TintOrder + 1);
                sunRays[i].transform.rotation = Quaternion.Euler(0f, 0f, -28f);
            }
            DiscoverLights();
            nextLightScan = 2.5f;
            built = true;
            ApplyFrame(0f, true);
        }

        private void LateUpdate()
        {
            if (!built || view == null) return;
            float dt = Time.timeScale > 0f && !MiniFarmGameMenu.IsPaused ? Time.deltaTime : 0f;
            visualTime += dt;
            if (visualTime >= nextLightScan)
            {
                // Purchased lamps may appear/disappear after loading or placement.
                // Reuse lists and a fixed light pool; no per-frame scene search.
                DiscoverLights();
                nextLightScan = visualTime + 2.5f;
            }
            ApplyFrame(dt, false);
        }

        private void ApplyFrame(float dt, bool snap)
        {
            if (view == null || tint == null) return;
            float hour = VisualHour;
            float wantedRain = RainEffectsEnabled && IsRainy ? 1f : 0f;
            rainAmount = snap ? wantedRain : Mathf.MoveTowards(rainAmount, wantedRain, dt * .45f);
            Color desired = EvaluateWorldTint(hour, rainAmount, DayNightEnabled);
            displayedTint = snap ? desired : Color.Lerp(displayedTint, desired, 1f - Mathf.Exp(-dt * 3f));
            float depth = Mathf.Abs(view.transform.position.z);
            Vector3 centre = view.ViewportToWorldPoint(new Vector3(.5f, .5f, depth));
            centre.z = 0f;
            tint.transform.SetPositionAndRotation(centre, view.transform.rotation);
            tint.transform.localScale = new Vector3(view.orthographicSize * view.aspect * 32.04f,
                view.orthographicSize * 32.04f, 1f);
            tint.color = displayedTint;
            tint.enabled = displayedTint.a > .001f;

            float sunlight = DayNightEnabled && !IsRainy ? Mathf.Clamp01((hour - 6f) / 2f) *
                (1f - Mathf.Clamp01((hour - 15f) / 2.5f)) : 0f;
            for (int i = 0; i < sunRays.Length; i++)
            {
                SpriteRenderer ray = sunRays[i];
                ray.enabled = sunlight > .001f;
                if (!ray.enabled) continue;
                ray.transform.position = view.ViewportToWorldPoint(new Vector3(.08f + i * .16f + Mathf.Sin(visualTime * .09f) * .012f, .63f, depth));
                ray.transform.localScale = new Vector3((.68f + i * .11f) * view.orthographicSize,
                    view.orthographicSize * 2.2f, 1f);
                ray.color = new Color(1f, .92f, .62f, .045f * sunlight);
            }
            foreach (RainStreak drop in rain)
            {
                drop.art.enabled = rainAmount > .001f;
                if (!drop.art.enabled) continue;
                float x = Mathf.Repeat(drop.x - visualTime * drop.speed * .12f, 1.1f) - .05f;
                float y = Mathf.Repeat(drop.y - visualTime * drop.speed, 1.2f) - .1f;
                drop.art.transform.position = view.ViewportToWorldPoint(new Vector3(x, y, depth));
                drop.art.color = new Color(.80f, .91f, 1f, drop.opacity * rainAmount);
            }
            foreach (RainRing ring in rings)
            {
                if (rainAmount > .001f && (ring.birth < 0f || snap || (dt > 0f && visualTime - ring.birth > ring.duration)))
                    PlaceRainRing(ring, depth);
                float age = Mathf.Clamp01((visualTime - ring.birth) / ring.duration);
                ring.art.enabled = rainAmount > .001f && ring.onGround && age < 1f;
                if (!ring.art.enabled) continue;
                float size = Mathf.Lerp(.25f, .85f, age);
                ring.art.transform.localScale = new Vector3(size, size, 1f);
                ring.art.color = new Color(.71f, .86f, .94f, .32f * (1f - age) * rainAmount);
            }
            UpdateLights(hour);
        }

        private void PlaceRainRing(RainRing ring, float depth)
        {
            Vector3 point = view.ViewportToWorldPoint(new Vector3(.02f + (float)random.NextDouble() * .96f,
                .02f + (float)random.NextDouble() * .96f, depth));
            point.x = Mathf.Round(point.x * 16f) / 16f;
            point.y = Mathf.Round(point.y * 16f) / 16f;
            point.z = 0f;
            ring.art.transform.position = point;
            ring.birth = visualTime;
            // Rings are below every actor/building; never painted over roofs.
            ring.onGround = ground != null && ground.HasTile(ground.WorldToCell(point));
        }

        /// <summary>Bounded readable tint, including the entire playable 06:00–21:59 range.</summary>
        public static Color EvaluateTimeTint(float hour)
        {
            hour = Mathf.Clamp(hour, 6f, 22f);
            if (hour < 8f) return Color.Lerp(new Color(.96f, .63f, .34f, .10f),
                new Color(.98f, .83f, .55f, .035f), Mathf.SmoothStep(0f, 1f, (hour - 6f) / 2f));
            if (hour < 12f) return Color.Lerp(new Color(.98f, .83f, .55f, .035f),
                new Color(.98f, .95f, .79f, .015f), Mathf.SmoothStep(0f, 1f, (hour - 8f) / 4f));
            if (hour < 16f) return Color.Lerp(new Color(.98f, .95f, .79f, .015f),
                new Color(1f, .70f, .35f, .07f), Mathf.SmoothStep(0f, 1f, (hour - 12f) / 4f));
            if (hour < 17f) return Color.Lerp(new Color(1f, .70f, .35f, .07f),
                new Color(.68f, .34f, .36f, .18f), Mathf.SmoothStep(0f, 1f, hour - 16f));
            if (hour < 18f) return Color.Lerp(new Color(.68f, .34f, .36f, .18f),
                new Color(.22f, .20f, .40f, .38f), Mathf.SmoothStep(0f, 1f, hour - 17f));
            if (hour < 19f) return Color.Lerp(new Color(.22f, .20f, .40f, .38f),
                new Color(.09f, .12f, .30f, .54f), Mathf.SmoothStep(0f, 1f, hour - 18f));
            return Color.Lerp(new Color(.09f, .12f, .30f, .54f),
                new Color(.07f, .10f, .26f, .58f), Mathf.SmoothStep(0f, 1f, (hour - 19f) / 3f));
        }

        /// <summary>Pure visual composition. Rain clouds dim earlier in the
        /// afternoon; the maximum combined alpha stays below .66, including night.</summary>
        public static Color EvaluateWorldTint(float hour, float rainStrength, bool applyDayNight)
        {
            Color result = applyDayNight ? EvaluateTimeTint(hour) : Color.clear;
            float amount = Mathf.Clamp01(rainStrength);
            if (amount <= .001f) return result;
            float cloudAlpha = applyDayNight ? Mathf.Lerp(.14f, .18f,
                Mathf.SmoothStep(0f, 1f, (hour - 15f) / 2f)) : .14f;
            return CompositeTint(result, new Color(.10f, .16f, .28f, cloudAlpha * amount));
        }
        private static Color CompositeTint(Color below, Color above)
        {
            float alpha = above.a + below.a * (1f - above.a);
            if (alpha < .0001f) return Color.clear;
            Vector3 rgb = (new Vector3(above.r, above.g, above.b) * above.a +
                new Vector3(below.r, below.g, below.b) * (below.a * (1f - above.a))) / alpha;
            return new Color(rgb.x, rgb.y, rgb.z, alpha);
        }

        private void DiscoverLights()
        {
            sources.Clear();
            sceneRoots.Clear();
            gameObject.scene.GetRootGameObjects(sceneRoots);
            foreach (GameObject sceneRoot in sceneRoots)
            {
                if (sceneRoot == gameObject) continue;
                scanBuffer.Clear();
                sceneRoot.GetComponentsInChildren<SpriteRenderer>(true, scanBuffer);
                foreach (SpriteRenderer source in scanBuffer)
                    if (Visible(source) && source.drawMode == SpriteDrawMode.Simple) sources.Add(source);
            }
            lightCount = 0;
            // Fixed building panes and the two pavilion lanterns
            // get priority over remaining purchased lamps, within the same pool.
            foreach (SpriteRenderer source in sources)
            {
                if (Matches(source, "House_Wood", 80, 92))
                {
                    AddLight(source, new Vector2(46f, 12.5f), false);
                    AddLight(source, new Vector2(62f, 12.5f), false);
                }
                else if (Matches(source, "Shop_Wood", 64, 76)) AddLight(source, new Vector2(46f, 16.5f), false);
                else if (IsSupportedPavilionSprite(source.sprite, knownPavilionTexture))
                {
                    for (int lantern = 0; lantern < 2; lantern++)
                    {
                        Vector2 local = PavilionLanternLocalCentre(lantern);
                        Vector2 pixel = source.sprite.pivot + local * source.sprite.pixelsPerUnit;
                        AddLight(source, pixel, true, true);
                    }
                }
            }
            priorityLightCount = lightCount;
            foreach (SpriteRenderer source in sources)
                if (IsKnownLamp(source) && !source.gameObject.name.StartsWith("DecorGhost", StringComparison.Ordinal))
                    AddLight(source, new Vector2(8f, 24f), true);
            for (int i = lightCount; i < lights.Length; i++)
            {
                lights[i].source = null;
                lights[i].pane.enabled = lights[i].halo.enabled = lights[i].groundGlow.enabled = false;
            }
        }
        private static bool Matches(SpriteRenderer source, string prefix, int width, int height)
        {
            Sprite sprite = source.sprite;
            // Runtime Sprite.Create callers can give a sprite a different name.
            // Texture identity/name and the verified canvas still locate the
            // same glass. Unknown artwork is never given a guessed rectangle.
            return (sprite.name.StartsWith(prefix, StringComparison.Ordinal) ||
                    (sprite.texture != null && sprite.texture.name.StartsWith(prefix, StringComparison.Ordinal))) &&
                Mathf.Approximately(sprite.rect.width, width) && Mathf.Approximately(sprite.rect.height, height);
        }
        private bool IsKnownLamp(SpriteRenderer source)
        {
            Sprite sprite = source.sprite;
            if (knownLampSprite != null && sprite.texture == knownLampSprite.texture &&
                sprite.rect == knownLampSprite.rect &&
                Mathf.Approximately(sprite.pixelsPerUnit, knownLampSprite.pixelsPerUnit)) return true;
            return Matches(source, "GardenLamp", 16, 32);
        }

        public static Vector2 PavilionLanternLocalCentre(int index)
        {
            if (index < 0 || index > 1) throw new ArgumentOutOfRangeException(nameof(index));
            return new Vector2(index == 0 ? -1.25f : 1.25f, -.735f);
        }

        public static bool IsSupportedPavilionSprite(Sprite sprite, Texture2D expectedTexture)
        {
            if (sprite == null || expectedTexture == null || sprite.texture != expectedTexture ||
                sprite.name != "Pavilion_Runtime_Body") return false;
            // The pavilion helper splits a five-world-unit square at its midpoint.
            // Body pivot is TOP-centre; anchors above are local to that split.
            return Mathf.Approximately(sprite.rect.x, 0f) && Mathf.Approximately(sprite.rect.y, 0f) &&
                Mathf.Approximately(sprite.rect.width, expectedTexture.width) &&
                Mathf.Approximately(sprite.rect.height, expectedTexture.height * .5f) &&
                Mathf.Approximately(sprite.pivot.x, sprite.rect.width * .5f) &&
                Mathf.Approximately(sprite.pivot.y, sprite.rect.height) &&
                Mathf.Approximately(sprite.pixelsPerUnit, expectedTexture.width / 5f);
        }

        private void AddLight(SpriteRenderer source, Vector2 centre, bool lamp, bool pavilion = false)
        {
            int index = lightCount;
            if (index >= lights.Length)
            {
                // Keep the fixed 16-source pool, but prefer nearby purchased
                // lamps over far-away ones so a large decorated farm stays lit
                // around the player. Main building windows retain their slots.
                if (!lamp || priorityLightCount >= lights.Length) return;
                index = -1;
                float furthest = DistanceFromView(source);
                for (int i = priorityLightCount; i < lights.Length; i++)
                {
                    float distance = DistanceFromView(lights[i].source);
                    if (distance <= furthest) continue;
                    furthest = distance;
                    index = i;
                }
                if (index < 0) return;
            }
            else lightCount++;
            WarmLight light = lights[index];
            light.source = source;
            light.pixelCentre = centre;
            light.lamp = lamp;
            light.pavilion = pavilion;
            light.pane.sprite = pavilion ? pavilionLanternMask : lamp ? lampMask : windowMask;
        }
        private float DistanceFromView(SpriteRenderer source)
        {
            if (source == null || view == null) return float.MaxValue;
            Vector2 offset = (Vector2)source.bounds.center - (Vector2)view.transform.position;
            return offset.sqrMagnitude;
        }

        /// <summary>Visual-only lamp curve. Never changes the gameplay clock.</summary>
        public static float EvaluateLightStrength(float hour, bool rainy)
        {
            // The dusk profile: clear-day light is visible at
            // 17:00 and full before 18:00; overcast afternoons switch on earlier.
            float duskStart = rainy ? 15f : 16f;
            float duskEnd = rainy ? 16.5f : 17.75f;
            float dawnEnd = rainy ? 8f : 7.25f;
            float dusk = Mathf.SmoothStep(0f, 1f, (hour - duskStart) / (duskEnd - duskStart));
            float dawn = 1f - Mathf.SmoothStep(0f, 1f, (hour - 6f) / (dawnEnd - 6f));
            return Mathf.Max(dusk, dawn);
        }
        private void UpdateLights(float hour)
        {
            float strength = DayNightEnabled ? EvaluateLightStrength(hour, IsRainy) : 0f;
            for (int i = 0; i < lightCount; i++)
            {
                WarmLight light = lights[i];
                bool show = strength > .001f && Visible(light.source);
                light.pane.enabled = light.halo.enabled = light.groundGlow.enabled = show;
                if (!show) continue;
                Sprite sprite = light.source.sprite;
                // Use the rect's pixel pivot, not tight-mesh bounds: transparent
                // padding must never shift the pane mask away from its window.
                Vector3 local = new Vector3((light.pixelCentre.x - sprite.pivot.x) / sprite.pixelsPerUnit,
                    (light.pixelCentre.y - sprite.pivot.y) / sprite.pixelsPerUnit, 0f);
                if (light.source.flipX) local.x = -local.x;
                if (light.source.flipY) local.y = -local.y;
                Vector3 world = light.source.transform.TransformPoint(local);
                // Pavilion glass is authored in world units against the split
                // body; do not shrink its halo to the texture's import PPU.
                Vector3 scale = light.source.transform.lossyScale * (light.pavilion ? .4f : 16f / sprite.pixelsPerUnit);
                scale.z = 1f;
                Vector3 glowScale = light.pavilion ? light.source.transform.lossyScale : scale;
                // Keep the source's exact sortingOrder. Raising it by one or two
                // would let a pane cover an actor one Y-sort step in front.
                // A tiny camera-facing depth offset orders the overlay only within
                // its source's order; every foreground actor still sorts above it.
                Vector3 towardCamera = view != null ? -view.transform.forward : Vector3.back;
                light.pane.transform.SetPositionAndRotation(world + towardCamera * .004f, light.source.transform.rotation);
                light.pane.transform.localScale = scale;
                light.pane.flipX = light.source.flipX;
                light.pane.flipY = light.source.flipY;
                light.halo.transform.position = world + towardCamera * .002f;
                light.halo.transform.localScale = new Vector3(Mathf.Abs(glowScale.x) *
                    (light.pavilion ? .85f : light.lamp ? 1.35f : 1.05f),
                    Mathf.Abs(glowScale.y) * (light.pavilion ? .80f : light.lamp ? 1.2f : .85f), 1f);
                light.pane.sortingLayerID = light.halo.sortingLayerID = light.source.sortingLayerID;
                light.pane.sortingOrder = light.halo.sortingOrder = light.source.sortingOrder;
                // Ground illumination is a soft ellipse under every actor and
                // building (Y-sorted 1..95), over the terrain/shadows (-100..-9).
                // It is not an opaque screen-space rectangle above the player.
                Vector3 foot = light.source.transform.TransformPoint(new Vector3(local.x,
                    light.pavilion ? PavilionGroundLocalY : (2f - sprite.pivot.y) / sprite.pixelsPerUnit, 0f));
                light.groundGlow.transform.position = new Vector3(foot.x, foot.y - .20f, world.z);
                light.groundGlow.transform.localScale = new Vector3(Mathf.Abs(glowScale.x) * 1.55f,
                    Mathf.Abs(glowScale.y) * .72f, 1f);
                light.groundGlow.sortingLayerID = light.source.sortingLayerID;
                float pulse = light.lamp ? .97f + Mathf.Sin(visualTime * 1.7f + i) * .03f : 1f;
                float alpha = strength * light.source.color.a * WarmLightBrightnessGain;
                // Additive emission remains visible through the global night
                // tint while retaining the source's normal occlusion/sorting.
                // The full-strength pane stays below alpha1 (.72 * 1.22), so
                // this gain also remains bounded with the fallback material.
                light.pane.color = new Color(1f, .74f, .30f, .72f * alpha);
                light.halo.color = new Color(1f, .64f, .22f, .44f * alpha * pulse);
                light.groundGlow.color = new Color(1f, .67f, .24f,
                    (light.lamp ? .38f : .24f) * alpha * GroundGlowBrightnessGain);
            }
        }
        private static bool Visible(SpriteRenderer source)
        {
            return source != null && source.enabled && source.gameObject.activeInHierarchy &&
                source.sprite != null && source.color.a > .01f;
        }

        private SpriteRenderer CreateArt(string name, Sprite sprite, int order)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(visualRoot, false);
            SpriteRenderer renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingOrder = order;
            return renderer;
        }
        private Sprite MakeSprite(int width, int height, Color32[] pixels, string name)
        {
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.name = name;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.DontSave;
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(.5f, .5f),
                16f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            textures.Add(texture);
            sprites.Add(sprite);
            return sprite;
        }
        private Sprite MakeRainSprite()
        {
            Color32[] pixels = new Color32[7];
            for (int y = 0; y < 7; y++) pixels[y] = new Color32(255, 255, 255, (byte)(255 - y * 25));
            return MakeSprite(1, 7, pixels, "RainStreak");
        }
        private Sprite MakeRingSprite()
        {
            Color32[] pixels = new Color32[12 * 6];
            for (int y = 0; y < 6; y++)
            for (int x = 0; x < 12; x++)
            {
                float dx = (x - 5.5f) / 5.5f, dy = (y - 2.5f) / 2.5f;
                float d = dx * dx + dy * dy;
                if (d > .52f && d < 1.16f) pixels[y * 12 + x] = new Color32(255, 255, 255, 190);
            }
            return MakeSprite(12, 6, pixels, "RainRing");
        }
        private Sprite MakeHaloSprite()
        {
            Color32[] pixels = new Color32[32 * 32];
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                float dx = (x - 15.5f) / 15.5f, dy = (y - 15.5f) / 15.5f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * 32 + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
            }
            return MakeSprite(32, 32, pixels, "WarmHalo");
        }
        private Sprite MakeWindowMask()
        {
            Color32[] pixels = new Color32[10 * 7];
            for (int y = 0; y < 7; y++)
            for (int x = 0; x < 10; x++)
                if (y != 3 && (x < 4 || x >= 6)) pixels[y * 10 + x] = new Color32(255, 255, 255, 255);
            return MakeSprite(10, 7, pixels, "WindowPanes");
        }
        private Sprite MakeLampMask()
        {
            Color32[] pixels = new Color32[6 * 6];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
            return MakeSprite(6, 6, pixels, "LampPane");
        }
        private Sprite MakePavilionLanternMask()
        {
            // 8x12 at PPU16, scaled .4 => .20x.30 world units. The transparent
            // perimeter keeps warm emission within the verified lantern glass.
            Color32[] pixels = new Color32[8 * 12];
            for (int y = 2; y < 10; y++)
            for (int x = 1; x < 7; x++)
            {
                float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(x, 7 - x), Mathf.Min(y - 1, 10 - y)) * .65f);
                pixels[y * 8 + x] = new Color32(255, 255, 255, (byte)(edge * 255f));
            }
            return MakeSprite(8, 12, pixels, "PavilionGlass");
        }
        private Sprite MakeSunRaySprite()
        {
            Color32[] pixels = new Color32[16 * 32];
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 16; x++)
            {
                float edge = Mathf.Clamp01(1f - Mathf.Abs(x - 7.5f) / 7.5f);
                float fade = Mathf.Sin((y + .5f) / 32f * Mathf.PI);
                pixels[y * 16 + x] = new Color32(255, 255, 255, (byte)(edge * edge * fade * 255f));
            }
            return MakeSprite(16, 32, pixels, "SoftSunray");
        }

#if UNITY_EDITOR
        public static void PreviewAtmosphere(float hour, bool rainy)
        {
            if (!Application.isPlaying || SceneManager.GetActiveScene().name != "MainFarm") return;
            previewActive = true;
            previewHour = Mathf.Clamp(hour, 6f, 21.9833f);
            previewRain = rainy;
            EnsureForScene(SceneManager.GetActiveScene());
            if (instance != null && instance.built) instance.ApplyFrame(0f, true);
        }
        public static void EndPreview()
        {
            previewActive = false;
            if (instance != null && instance.built) instance.ApplyFrame(0f, true);
        }
#endif
        public static string DiagnosticSummary()
        {
            return "Ánh sáng theo giờ: " + (DayNightEnabled ? "BẬT" : "TẮT") +
                "\nHiệu ứng mưa: " + (RainEffectsEnabled ? "BẬT" : "TẮT") +
                "\nThời tiết: " + WeatherLabel + " — " + TimeOfDayLabel +
                "\nRuntime ngoài trời: " + (instance != null && instance.built ? "ĐANG CHẠY" : "CHƯA CÓ / ĐÃ TẮT") +
                "\nNguồn sáng đã nhận diện: " + (instance != null ? instance.lightCount : 0) + "/" + MaximumLights +
                "\nĐộ sáng đèn theo giờ: " + (DayNightEnabled ? EvaluateLightStrength(VisualHour, IsRainy) * 100f : 0f).ToString("0") + "%" +
                "\nCường độ kính/quầng/sáng đất: ×" + WarmLightBrightnessGain.ToString("0.00") + " so với mức cơ sở" +
                "\nÁnh sáng rọi đất: ×" + GroundGlowBrightnessGain.ToString("0.00") + " so với mức cơ sở; đêm từ 19:00" +
                "\nShader ánh đèn: " + (instance != null && instance.warmMaterial != null ? "CÓ — cộng sáng, giữ Y-sort" : "CHƯA CÓ / CHƯA VÀO MAIN FARM") +
                "\nXem thử trong Editor: " + (IsPreviewActive ? "BẬT (không đổi đồng hồ/save)" : "TẮT");
        }
        private void OnDisable()
        {
            StopAllCoroutines();
            ClearVisuals();
        }
        private void OnDestroy()
        {
            ClearVisuals();
            if (instance == this) instance = null;
        }
        private void ClearVisuals()
        {
            built = false;
            if (visualRoot != null)
            {
                visualRoot.gameObject.SetActive(false);
                Release(visualRoot.gameObject);
            }
            visualRoot = null;
            tint = null;
            view = null;
            ground = null;
            lightCount = priorityLightCount = 0;
            sources.Clear(); scanBuffer.Clear(); sceneRoots.Clear();
            Array.Clear(rain, 0, rain.Length);
            Array.Clear(rings, 0, rings.Length);
            Array.Clear(lights, 0, lights.Length);
            Array.Clear(sunRays, 0, sunRays.Length);
            foreach (Sprite sprite in sprites) if (sprite != null) Release(sprite);
            foreach (Texture2D texture in textures) if (texture != null) Release(texture);
            sprites.Clear(); textures.Clear();
            if (warmMaterial != null) Release(warmMaterial);
            warmMaterial = null;
            windowMask = lampMask = pavilionLanternMask = knownLampSprite = null;
            knownPavilionTexture = null;
        }
        private static void Release(UnityEngine.Object owned)
        {
            if (Application.isPlaying) Destroy(owned);
            else DestroyImmediate(owned);
        }
    }
}
