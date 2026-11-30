using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// Visual animation for placed windmills and clock towers. One scene
    /// owner; bounded discovery, shared assets, no physics, purchases or save writes.
    /// Shop/placement previews retain their approved, complete static sprites.
    /// </summary>
    [DefaultExecutionOrder(700)]
    [DisallowMultipleComponent]
    public sealed class MiniFarmDecorationMotion : MonoBehaviour
    {
        public const string RuntimeObjectName = "DecorMotion";
        public const int MaximumAnimatedDecorations = 64;
        private static MiniFarmDecorationMotion instance;
        private readonly List<AnimatedDecor> items = new List<AnimatedDecor>(64);
        private readonly List<GameObject> roots = new List<GameObject>(64);
        private readonly List<SpriteRenderer> candidates = new List<SpriteRenderer>(256);
        private Sprite windmillOriginal, clockOriginal, windmillBody, rotorSprite, clockBody;
        private Sprite handSprite;
        private Texture2D handTexture;
        private float nextScan;

        private sealed class AnimatedDecor
        {
            public SpriteRenderer source, rotor, minute, hour, hub;
            public Sprite original, body;
            public Transform root;
            public float angle;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InitialScene() { Ensure(SceneManager.GetActiveScene()); }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) { Ensure(scene); }

        private static void Ensure(Scene scene)
        {
            if (!Application.isPlaying || !scene.IsValid() || !scene.isLoaded || scene.name != "MainFarm") return;
            if (instance != null && instance.gameObject.scene == scene) return;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                MiniFarmDecorationMotion existing = root.GetComponentInChildren<MiniFarmDecorationMotion>(true);
                if (existing == null) continue;
                instance = existing;
                existing.enabled = true;
                return;
            }
            GameObject owner = new GameObject(RuntimeObjectName);
            MiniFarmRuntimeHierarchy.Attach(owner, scene);
            owner.AddComponent<MiniFarmDecorationMotion>();
        }

        private void OnEnable()
        {
            if (!Application.isPlaying || gameObject.scene.name != "MainFarm") { enabled = false; return; }
            if (instance != null && instance != this && instance.gameObject.scene == gameObject.scene)
            { enabled = false; return; }
            instance = this;
            windmillOriginal = Resources.Load<Sprite>("WorldDecor/Windmill");
            clockOriginal = Resources.Load<Sprite>("WorldDecor/ClockTower");
            windmillBody = Resources.Load<Sprite>("AnimatedDecor/WindmillBody");
            rotorSprite = Resources.Load<Sprite>("AnimatedDecor/WindmillRotor");
            clockBody = Resources.Load<Sprite>("AnimatedDecor/ClockTowerBody");
            nextScan = 0f;
        }

        private void LateUpdate()
        {
            bool effects = MiniFarmEnvironmentEffects.EffectsEnabled;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                AnimatedDecor item = items[i];
                if (item.source == null || item.root == null ||
                    (item.source.sprite != item.body && item.source.sprite != item.original))
                { Release(item); items.RemoveAt(i); }
            }
            if (effects && Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 2.5f;
                Discover();
            }
            MiniFarmGameClock clock = MiniFarmGameClock.Instance;
            float minute = clock == null ? 0f : clock.Minute;
            float hour = clock == null ? 6f : clock.Hour % 12 + minute / 60f;
            float delta = MiniFarmGameMenu.IsPaused ? 0f : Time.deltaTime;
            foreach (AnimatedDecor item in items)
            {
                item.source.sprite = effects ? item.body : item.original;
                bool visible = effects && item.source.enabled && item.source.gameObject.activeInHierarchy;
                if (item.root.gameObject.activeSelf != visible) item.root.gameObject.SetActive(visible);
                if (!visible) continue;
                item.root.localScale = new Vector3(item.source.flipX ? -1f : 1f,
                    item.source.flipY ? -1f : 1f, 1f);
                if (item.rotor != null)
                {
                    item.angle = Mathf.Repeat(item.angle + 12f * delta, 360f);
                    item.rotor.transform.localRotation = Quaternion.Euler(0f, 0f, -item.angle);
                    Match(item.rotor, item.source);
                }
                else
                {
                    item.minute.transform.localRotation = Quaternion.Euler(0f, 0f, -6f * minute);
                    item.hour.transform.localRotation = Quaternion.Euler(0f, 0f, -30f * hour);
                    Match(item.minute, item.source); Match(item.hour, item.source); Match(item.hub, item.source);
                }
            }
        }

        private void Discover()
        {
            if (items.Count >= MaximumAnimatedDecorations) return;
            roots.Clear();
            gameObject.scene.GetRootGameObjects(roots);
            foreach (GameObject root in roots)
            {
                candidates.Clear();
                root.GetComponentsInChildren<SpriteRenderer>(true, candidates);
                foreach (SpriteRenderer source in candidates)
                {
                    if (source == null || source.sprite == null || !source.enabled ||
                        !source.gameObject.activeInHierarchy || source.drawMode != SpriteDrawMode.Simple ||
                        source.GetComponent<MiniFarmYSort2D>() == null) continue;
                    // Ghosts have no YSort; exact sprite identity excludes unrelated art.
                    bool windmill = source.sprite == windmillOriginal;
                    bool tower = source.sprite == clockOriginal;
                    if (!windmill && !tower) continue;
                    bool known = false;
                    foreach (AnimatedDecor current in items)
                        if (current.source == source) { known = true; break; }
                    if (known || (windmill && (windmillBody == null || rotorSprite == null)) ||
                        (tower && clockBody == null)) continue;
                    Create(source, windmill);
                    if (items.Count >= MaximumAnimatedDecorations) return;
                }
            }
        }

        private void Create(SpriteRenderer source, bool windmill)
        {
            GameObject root = new GameObject("AnimatedParts");
            root.transform.SetParent(source.transform, false);
            // A small depth offset resolves ties against the body; its Y-sort
            // value stays identical so foreground actors still occlude the parts.
            root.transform.localPosition = new Vector3(0f, 0f, -.002f);
            AnimatedDecor item = new AnimatedDecor {
                source = source, original = source.sprite,
                body = windmill ? windmillBody : clockBody, root = root.transform,
                angle = 0f
            };
            if (windmill)
            {
                item.rotor = Part("Sails", rotorSprite, item.root);
                item.rotor.transform.localPosition = new Vector3(0f, 12f / 32f, 0f);
            }
            else
            {
                EnsureHandSprite();
                // Measured face centre on the exported 128x192 texture: (65,81)
                // from the top. Original pivot (64,96), PPU32, unchanged canvas.
                Vector3 centre = new Vector3(1f / 32f, 15f / 32f, 0f);
                item.minute = Part("MinuteHand", handSprite, item.root);
                item.hour = Part("HourHand", handSprite, item.root);
                item.hub = Part("ClockHub", handSprite, item.root);
                item.minute.transform.localPosition = centre;
                item.hour.transform.localPosition = centre + new Vector3(0f, 0f, -.0002f);
                item.hub.transform.localPosition = centre + new Vector3(0f, -1.5f / 32f, -.0004f);
                item.minute.transform.localScale = new Vector3(1.7f, 14f, 1f);
                item.hour.transform.localScale = new Vector3(2.5f, 10f, 1f);
                item.hub.transform.localScale = new Vector3(3f, 3f, 1f);
            }
            items.Add(item);
        }

        private static SpriteRenderer Part(string name, Sprite sprite, Transform parent)
        {
            GameObject part = new GameObject(name);
            part.transform.SetParent(parent, false);
            SpriteRenderer renderer = part.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            return renderer;
        }

        private static void Match(SpriteRenderer part, SpriteRenderer source)
        {
            part.sortingLayerID = source.sortingLayerID;
            part.sortingOrder = source.sortingOrder;
            part.color = source.color;
            part.maskInteraction = source.maskInteraction;
        }

        private void EnsureHandSprite()
        {
            if (handSprite != null) return;
            // A geometric clock indicator, shared by every tower, not new art.
            handTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            handTexture.name = "ClockIndicator";
            handTexture.hideFlags = HideFlags.DontSave;
            handTexture.filterMode = FilterMode.Point;
            handTexture.wrapMode = TextureWrapMode.Clamp;
            handTexture.SetPixel(0, 0, new Color(.25f, .12f, .055f, 1f));
            handTexture.Apply(false, true);
            handSprite = Sprite.Create(handTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, 0f), 32f);
            handSprite.name = "ClockIndicator";
            handSprite.hideFlags = HideFlags.DontSave;
        }

        private static void Release(AnimatedDecor item)
        {
            if (item.source != null && item.source.sprite == item.body) item.source.sprite = item.original;
            if (item.root != null)
            {
                item.root.gameObject.SetActive(false);
                ReleaseOwnedObject(item.root.gameObject);
            }
        }

        private static void ReleaseOwnedObject(Object owned)
        {
            if (Application.isPlaying) Destroy(owned);
            else DestroyImmediate(owned);
        }

        private void OnDisable()
        {
            foreach (AnimatedDecor item in items) Release(item);
            items.Clear(); roots.Clear(); candidates.Clear();
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            if (handSprite != null) ReleaseOwnedObject(handSprite);
            if (handTexture != null) ReleaseOwnedObject(handTexture);
            handSprite = null;
            handTexture = null;
        }
    }
}
