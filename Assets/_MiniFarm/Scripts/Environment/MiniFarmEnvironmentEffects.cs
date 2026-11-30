using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// A disposable visual layer over the authored MainFarm scene.
    /// Does not move trees, edit tiles/colliders, place decorations or write game saves.
    /// One owner updates fixed pools. Periodic scans rebind nearby tree sources
    /// after placement/move/load. Leafy orchard sprites share the leaf pool, with
    /// visible orchard canopies reserved before the dense forest fills the rest.
    /// There is no scene search every frame. Unknown lake artwork is skipped.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmEnvironmentEffects : MonoBehaviour
    {
        public const string PreferenceKey = "MiniFarm.GD12Beta3.EnvironmentEffects";
        public const string LakeObjectName = "Pond_Visual_VectoRaith";
        public const string RuntimeObjectName = "EnvironmentEffects";
        public const int MaximumWaterWaves = 24;
        public const int MaximumLeaves = 24;
        public const int MaximumTreeShadows = 48;
        // The existing orchard permits twelve cells. Reserve at most one leaf
        // per visible leafy orchard, without increasing the total leaf pool.
        public const int MaximumOrchardLeafReservations = 12;
        public const float TreeScanIntervalSeconds = 1.5f;

        private static MiniFarmEnvironmentEffects instance;
        private readonly List<WaterWave> water = new List<WaterWave>();
        private readonly List<TreeShadow> shadows = new List<TreeShadow>();
        private readonly List<Leaf> leaves = new List<Leaf>();
        private readonly List<Sprite> generatedSprites = new List<Sprite>();
        private readonly List<Texture2D> generatedTextures = new List<Texture2D>();
        private readonly List<GameObject> sceneRoots = new List<GameObject>(64);
        private readonly List<SpriteRenderer> scanBuffer = new List<SpriteRenderer>(1024);
        private readonly List<SpriteRenderer> nearbyTrees = new List<SpriteRenderer>(MaximumTreeShadows);
        private readonly List<float> treeDistances = new List<float>(MaximumTreeShadows);
        private readonly List<LeafCandidate> leafCandidates = new List<LeafCandidate>(MaximumLeaves);
        private readonly List<LeafCandidate> orchardCandidates = new List<LeafCandidate>(MaximumOrchardLeafReservations);
        private readonly List<SpriteRenderer> selectedLeafTrees = new List<SpriteRenderer>(MaximumLeaves);
        private readonly Plane[] viewPlanes = new Plane[6];
        private readonly List<Collider2D> colliderBuffer = new List<Collider2D>(4);
        private Transform visualRoot;
        private Camera view;
        private float visualTime, nextTreeScan;

        private sealed class WaterWave
        {
            public SpriteRenderer source, art;
            public Vector3 localOrigin;
            public float phase, duration, drift;
        }

        private sealed class TreeShadow
        {
            public SpriteRenderer source, art;
            public Collider2D contact;
        }

        private sealed class Leaf
        {
            public SpriteRenderer source, art;
            public Sprite observedSprite;
            public float phase, duration, side, birth;
            public Color color;
        }

        private struct LeafCandidate
        {
            public SpriteRenderer source;
            public float distance;
            public bool inView;
        }

        public static bool EffectsEnabled => PlayerPrefs.GetInt(PreferenceKey, 1) != 0;

        public static void SetEffectsEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(PreferenceKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            if (!Application.isPlaying) return;
            if (instance != null) instance.enabled = enabled;
            if (enabled) EnsureForScene(SceneManager.GetActiveScene());
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            SceneManager.sceneLoaded -= SceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallSceneHook()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneLoaded += SceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartForInitialScene()
        {
            EnsureForScene(SceneManager.GetActiveScene());
        }

        private static void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureForScene(scene);
        }

        private static void EnsureForScene(Scene scene)
        {
            if (!Application.isPlaying || !EffectsEnabled || !scene.IsValid() || !scene.isLoaded || scene.name != "MainFarm") return;
            if (instance != null && instance.gameObject.scene == scene)
            {
                instance.enabled = true;
                return;
            }
            // Scene search is performed only on load/toggle, never every frame.
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                MiniFarmEnvironmentEffects existing = root.GetComponentInChildren<MiniFarmEnvironmentEffects>(true);
                if (existing == null) continue;
                instance = existing;
                existing.enabled = true;
                return;
            }
            GameObject owner = new GameObject(RuntimeObjectName);
            MiniFarmRuntimeHierarchy.Attach(owner, scene);
            instance = owner.AddComponent<MiniFarmEnvironmentEffects>();
        }

        private void OnEnable()
        {
            if (!Application.isPlaying || gameObject.scene.name != "MainFarm") return;
            if (instance != null && instance != this && instance.gameObject.scene == gameObject.scene)
            {
                enabled = false;
                return;
            }
            instance = this;
            if (!EffectsEnabled) { enabled = false; return; }
            StartCoroutine(BuildAfterSceneReady());
        }

        private IEnumerator BuildAfterSceneReady()
        {
            // Existing farm systems restore their visuals on the first scene frame.
            yield return null;
            if (!isActiveAndEnabled || !EffectsEnabled) yield break;
            ClearVisuals();
            GameObject root = new GameObject("Water_Leaves_And_ContactShadows");
            root.transform.SetParent(transform, false);
            visualRoot = root.transform;
            visualTime = 0f;
            view = Camera.main;
            Sprite shortWave = MakeWaveSprite(8);
            Sprite longWave = MakeWaveSprite(12);
            Sprite leafSprite = MakeLeafSprite();
            Sprite shadowSprite = MakeShadowSprite();

            sceneRoots.Clear();
            gameObject.scene.GetRootGameObjects(sceneRoots);
            foreach (GameObject sceneRoot in sceneRoots)
            {
                if (sceneRoot == gameObject) continue;
                scanBuffer.Clear();
                sceneRoot.GetComponentsInChildren<SpriteRenderer>(true, scanBuffer);
                foreach (SpriteRenderer source in scanBuffer)
                    if (Visible(source) && source.gameObject.name == LakeObjectName && IsSupportedLake(source))
                        BuildWater(source, shortWave, longWave);
            }
            BuildTreePools(shadowSprite, leafSprite);
            DiscoverTreeSources(true);
            nextTreeScan = TreeScanIntervalSeconds;
            UpdateVisuals();
        }

        public static bool IsSupportedLake(SpriteRenderer source)
        {
            if (source == null || source.sprite == null || source.drawMode != SpriteDrawMode.Simple) return false;
            Sprite sprite = source.sprite;
            // This rect is verified against the supplied 192 x 576 lake. Do not
            // project glints onto unknown shapes, small ponds, shores or dirt paths.
            return sprite.name.StartsWith("LongLake_Shore_12x36", StringComparison.Ordinal) &&
                Mathf.Approximately(sprite.rect.width, 192f) &&
                Mathf.Approximately(sprite.rect.height, 576f);
        }

        public static bool IsAuthoredTree(SpriteRenderer source)
        {
            // Retain this public name for existing Editor audits. Purchased trees
            // IDs23..27 use these exact same map sprites through their catalog.
            if (source == null || source.sprite == null) return false;
            if (source.sprite.name.StartsWith("Tree_", StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < MiniFarmTreeSpriteCatalog.TreeCount; i++)
                if (source.sprite == MiniFarmTreeSpriteCatalog.Load(i)) return true;
            return false;
        }

        public static bool IsEligibleTreeSource(SpriteRenderer source)
        {
            if (!Visible(source) || source.drawMode != SpriteDrawMode.Simple ||
                !(IsGrownOrchardSprite(source.sprite) || IsAuthoredTree(source))) return false;
            // Previews can have a neutral child name beneath a ghost parent.
            // Test the hierarchy only during source binding/sprite changes.
            for (Transform node = source.transform; node != null; node = node.parent)
            {
                string name = node.name;
                if (name.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Ghost", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            }
            return true;
        }

        /// <summary>
        /// The four full-canopy sprites used by Expansion.DrawOrchard. Its green
        /// canopy begins at growth 1 and persists after harvest; fruit maturity
        /// does not change leaf eligibility. Pits, seedlings and stumps are absent.
        /// </summary>
        public static bool IsGrownOrchardSprite(Sprite sprite)
        {
            if (sprite == null) return false;
            string name = sprite.name;
            return name == "Orchard_AppleGreen_48x48" || name == "Orchard_AppleRipe_48x48" ||
                name == "Orchard_OrangeGreen_48x48" || name == "Orchard_OrangeRipe_48x48";
        }

        /// <summary>Visual palette only; independent of inventory and weather RNG.</summary>
        public static Color EvaluateLeafColor(string spriteName)
        {
            string name = spriteName ?? "";
            // Main canopy greens sampled from the existing artwork. Ripe fruit
            // changes neither leaf tint nor the number of falling leaves.
            if (name == "Orchard_AppleGreen_48x48" || name == "Orchard_AppleRipe_48x48")
                return new Color32(126, 182, 80, 255);
            if (name == "Orchard_OrangeGreen_48x48" || name == "Orchard_OrangeRipe_48x48")
                return new Color32(119, 152, 78, 255);
            if (name.IndexOf("Autumn", StringComparison.OrdinalIgnoreCase) >= 0) return new Color(.97f, .70f, .23f);
            if (name.IndexOf("Pink", StringComparison.OrdinalIgnoreCase) >= 0) return new Color(.96f, .63f, .73f);
            if (name.IndexOf("Olive", StringComparison.OrdinalIgnoreCase) >= 0) return new Color(.68f, .72f, .32f);
            if (name.IndexOf("Pine", StringComparison.OrdinalIgnoreCase) >= 0) return new Color(.45f, .67f, .30f);
            return new Color(.60f, .79f, .35f);
        }

        private void BuildWater(SpriteRenderer source, Sprite shortWave, Sprite longWave)
        {
            System.Random random = new System.Random(120301);
            Bounds b = source.sprite.bounds;
            // Conservative interior geometry mask, in sprite pixels: 28 px from
            // either side and 28 px from the top/bottom. Waves plus their maximum
            // horizontal travel remain inside this inset. No texture Read/Write needed.
            float inset = 28f / source.sprite.pixelsPerUnit;
            float halfWaveAndDrift = 0.75f;
            float minX = b.min.x + inset + halfWaveAndDrift;
            float maxX = b.max.x - inset - halfWaveAndDrift;
            float minY = b.min.y + inset;
            float maxY = b.max.y - inset;
            if (maxX <= minX || maxY <= minY) return;
            for (int i = 0; i < MaximumWaterWaves && water.Count < MaximumWaterWaves; i++)
            {
                SpriteRenderer art = CreateArt("WaterWave_" + i, i % 3 == 0 ? longWave : shortWave);
                art.sortingLayerID = source.sortingLayerID;
                art.sortingOrder = source.sortingOrder + 1;
                art.transform.rotation = source.transform.rotation;
                art.transform.localScale = source.transform.lossyScale;
                Vector3 origin = new Vector3(
                    Mathf.Lerp(minX, maxX, (float)random.NextDouble()),
                    Mathf.Lerp(minY, maxY, (i + (float)random.NextDouble()) / MaximumWaterWaves), 0f);
                if (source.flipX) origin.x = -origin.x;
                if (source.flipY) origin.y = -origin.y;
                water.Add(new WaterWave {
                    source = source, art = art, localOrigin = origin,
                    phase = (float)random.NextDouble(), duration = 4.4f + (float)random.NextDouble() * 3.2f,
                    drift = i % 2 == 0 ? .28f : -.28f
                });
            }
        }

        private void BuildTreePools(Sprite shadowSprite, Sprite leafSprite)
        {
            for (int i = 0; i < MaximumTreeShadows; i++)
            {
                SpriteRenderer art = CreateArt("TreeContactShadow_" + i, shadowSprite);
                art.sortingOrder = -9; // Above terrain (-100..-10), below all actors (1..95).
                art.enabled = false;
                shadows.Add(new TreeShadow { art = art });
            }
            for (int i = 0; i < MaximumLeaves; i++)
            {
                SpriteRenderer art = CreateArt("DriftingLeaf_" + i, leafSprite);
                art.enabled = false;
                leaves.Add(new Leaf { art = art, phase = (i * .618034f) % 1f,
                    duration = 7f + (i % 5) * .83f, side = i % 2 == 0 ? 1f : -1f });
            }
        }

        private void DiscoverTreeSources(bool initial)
        {
            if (visualRoot == null) return;
            if (view == null) view = Camera.main;
            nearbyTrees.Clear(); treeDistances.Clear(); sceneRoots.Clear();
            leafCandidates.Clear(); orchardCandidates.Clear(); selectedLeafTrees.Clear();
            Vector2 origin = view != null ? (Vector2)view.transform.position : Vector2.zero;
            if (view != null) GeometryUtility.CalculateFrustumPlanes(view, viewPlanes);
            gameObject.scene.GetRootGameObjects(sceneRoots);
            foreach (GameObject root in sceneRoots)
            {
                if (root == gameObject) continue;
                scanBuffer.Clear();
                root.GetComponentsInChildren<SpriteRenderer>(true, scanBuffer);
                foreach (SpriteRenderer source in scanBuffer)
                {
                    if (!IsEligibleTreeSource(source)) continue;
                    Bounds bounds = source.bounds;
                    float distance = ((Vector2)bounds.center - origin).sqrMagnitude;
                    bool orchard = IsGrownOrchardSprite(source.sprite);
                    bool inView = view != null && GeometryUtility.TestPlanesAABB(viewPlanes, bounds);
                    InsertLeafCandidate(leafCandidates, source, distance, inView, MaximumLeaves);
                    if (orchard && (inView || view == null))
                        InsertLeafCandidate(orchardCandidates, source, distance, inView, MaximumOrchardLeafReservations);
                    // Preserve existing forest contact-shadow sources.
                    // Orchard artwork already includes its own ground shading.
                    if (!orchard)
                    {
                        int slot = 0;
                        while (slot < treeDistances.Count && treeDistances[slot] <= distance) slot++;
                        if (slot >= MaximumTreeShadows) continue;
                        if (nearbyTrees.Count == MaximumTreeShadows)
                        { nearbyTrees.RemoveAt(MaximumTreeShadows - 1); treeDistances.RemoveAt(MaximumTreeShadows - 1); }
                        nearbyTrees.Insert(slot, source); treeDistances.Insert(slot, distance);
                    }
                }
            }
            for (int i = 0; i < shadows.Count; i++)
            {
                TreeShadow shadow = shadows[i];
                SpriteRenderer source = i < nearbyTrees.Count ? nearbyTrees[i] : null;
                if (shadow.source != source)
                {
                    shadow.source = source; shadow.contact = null;
                    if (source != null)
                    {
                        colliderBuffer.Clear(); source.GetComponents(colliderBuffer);
                        foreach (Collider2D collider in colliderBuffer)
                            if (collider.enabled && !collider.isTrigger) { shadow.contact = collider; break; }
                    }
                }
                shadow.art.enabled = false;
                if (source != null) shadow.art.sortingLayerID = source.sortingLayerID;
            }
            // Reserve the visible orchard first, then fill unused slots from
            // visible trees before offscreen trees, nearest first within each
            // group. Unused reservations cost nothing. This independent set lets
            // an orchard at the screen edge survive more than 48 closer forest
            // trees while preserving both fixed effect pools.
            foreach (LeafCandidate candidate in orchardCandidates)
                selectedLeafTrees.Add(candidate.source);
            foreach (LeafCandidate candidate in leafCandidates)
            {
                if (selectedLeafTrees.Count == MaximumLeaves) break;
                if (!selectedLeafTrees.Contains(candidate.source)) selectedLeafTrees.Add(candidate.source);
            }
            // Preserve existing falling phases if the source stays in the selected
            // set. Newly placed/rebuilt sources fade in from the canopy, never pop
            // from another tree halfway down an old leaf's trajectory.
            foreach (Leaf leaf in leaves)
            {
                if (leaf.source == null || !selectedLeafTrees.Contains(leaf.source))
                { leaf.source = null; leaf.observedSprite = null; leaf.art.enabled = false; }
            }
            foreach (SpriteRenderer source in selectedLeafTrees)
            {
                bool alreadyBound = false;
                foreach (Leaf leaf in leaves)
                    if (leaf.source == source) { alreadyBound = true; break; }
                if (alreadyBound) continue;
                foreach (Leaf leaf in leaves)
                {
                    if (leaf.source != null) continue;
                    leaf.source = source;
                    leaf.observedSprite = source.sprite;
                    leaf.color = EvaluateLeafColor(source.sprite.name);
                    leaf.birth = initial ? visualTime - leaf.duration * leaf.phase : visualTime;
                    leaf.art.sortingLayerID = source.sortingLayerID;
                    leaf.art.sortingOrder = source.sortingOrder + 1;
                    break;
                }
            }
        }

        private static void InsertLeafCandidate(List<LeafCandidate> candidates, SpriteRenderer source,
            float distance, bool inView, int maximum)
        {
            int slot = 0;
            while (slot < candidates.Count)
            {
                LeafCandidate current = candidates[slot];
                if (inView != current.inView)
                {
                    if (inView) break;
                }
                else if (distance < current.distance) break;
                slot++;
            }
            if (slot >= maximum) return;
            if (candidates.Count == maximum) candidates.RemoveAt(maximum - 1);
            candidates.Insert(slot, new LeafCandidate { source = source, distance = distance, inView = inView });
        }

        private static bool Visible(SpriteRenderer source)
        {
            return source != null && source.enabled && source.gameObject.activeInHierarchy &&
                source.sprite != null && source.color.a > .01f;
        }

        private void Update()
        {
            if (visualRoot == null || Time.timeScale <= 0f || MiniFarmGameMenu.IsPaused) return;
            visualTime += Time.deltaTime;
            if (visualTime >= nextTreeScan)
            {
                DiscoverTreeSources(false);
                nextTreeScan = visualTime + TreeScanIntervalSeconds;
            }
            UpdateVisuals();
        }

        private void UpdateVisuals()
        {
            foreach (WaterWave wave in water)
            {
                bool show = Visible(wave.source) && IsSupportedLake(wave.source);
                wave.art.enabled = show;
                if (!show) continue;
                float t = Mathf.Repeat(visualTime / wave.duration + wave.phase, 1f);
                float pulse = Mathf.Sin(t * Mathf.PI);
                Vector3 local = wave.localOrigin + Vector3.right * ((t - .5f) * wave.drift);
                local.x = Mathf.Round(local.x * 16f) / 16f;
                local.y = Mathf.Round(local.y * 16f) / 16f;
                wave.art.transform.position = wave.source.transform.TransformPoint(local);
                wave.art.color = new Color(.92f, 1f, .96f, .32f * pulse * pulse * wave.source.color.a);
            }
            foreach (TreeShadow shadow in shadows)
            {
                shadow.art.enabled = Visible(shadow.source);
                if (!shadow.art.enabled) continue;
                Bounds b = shadow.source.bounds;
                float x = b.center.x;
                float y = b.min.y + .12f;
                if (shadow.contact != null && shadow.contact.enabled)
                { x = shadow.contact.bounds.center.x; y = shadow.contact.bounds.center.y; }
                shadow.art.transform.position = new Vector3(x, y, shadow.source.transform.position.z);
                float width = Mathf.Clamp(b.size.x * .58f, .55f, 2.2f);
                shadow.art.transform.localScale = new Vector3(width / 1.5f, width * .24f / .625f, 1f);
                shadow.art.color = new Color(1f, 1f, 1f, .68f * shadow.source.color.a);
            }
            foreach (Leaf leaf in leaves)
            {
                leaf.art.enabled = Visible(leaf.source);
                if (!leaf.art.enabled) continue;
                // Expansion currently rebuilds orchard renderers, but also cope
                // with a renderer switching stages in place. A stump/seedling
                // stops immediately; green/ripe swaps keep their falling phase.
                if (leaf.observedSprite != leaf.source.sprite)
                {
                    if (!IsEligibleTreeSource(leaf.source))
                    {
                        leaf.source = null; leaf.observedSprite = null; leaf.art.enabled = false;
                        continue;
                    }
                    leaf.observedSprite = leaf.source.sprite;
                    leaf.color = EvaluateLeafColor(leaf.source.sprite.name);
                }
                Bounds b = leaf.source.bounds;
                float t = Mathf.Repeat((visualTime - leaf.birth) / leaf.duration, 1f);
                float x = b.center.x + leaf.side * (b.size.x * .16f + .38f * t) +
                    Mathf.Sin(t * 8f + leaf.phase * 6.28f) * .12f;
                float y = Mathf.Lerp(b.max.y - b.size.y * .24f, b.min.y + .12f, t);
                leaf.art.transform.position = new Vector3(Mathf.Round(x * 16f) / 16f,
                    Mathf.Round(y * 16f) / 16f, leaf.source.transform.position.z);
                leaf.art.flipX = Mathf.Sin(t * 12f) > 0f;
                Color color = leaf.color;
                color.a = Mathf.Sin(t * Mathf.PI) * .56f * leaf.source.color.a;
                leaf.art.color = color;
                leaf.art.sortingLayerID = leaf.source.sortingLayerID;
                leaf.art.sortingOrder = leaf.source.sortingOrder + 1;
            }
        }

        private SpriteRenderer CreateArt(string name, Sprite sprite)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(visualRoot, false);
            SpriteRenderer art = obj.AddComponent<SpriteRenderer>();
            art.sprite = sprite;
            return art;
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
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(.5f, .5f), 16f);
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            generatedTextures.Add(texture);
            generatedSprites.Add(sprite);
            return sprite;
        }

        private Sprite MakeWaveSprite(int width)
        {
            Color32[] pixels = new Color32[width * 3];
            for (int x = 1; x < width - 1; x++)
                pixels[width + x] = new Color32(220, 249, 242, 220);
            pixels[1] = new Color32(159, 218, 224, 160);
            pixels[2 * width - 2] = new Color32(159, 218, 224, 160);
            return MakeSprite(width, 3, pixels, "WaterWave_" + width);
        }

        private Sprite MakeLeafSprite()
        {
            Color32[] pixels = new Color32[12];
            pixels[1] = pixels[5] = pixels[6] = pixels[10] = new Color32(255, 255, 255, 255);
            pixels[2] = pixels[9] = new Color32(210, 218, 182, 225);
            return MakeSprite(4, 3, pixels, "Leaf");
        }

        private Sprite MakeShadowSprite()
        {
            Color32[] pixels = new Color32[24 * 10];
            for (int y = 0; y < 10; y++)
            for (int x = 0; x < 24; x++)
            {
                float px = (x - 11.5f) / 11.5f, py = (y - 4.5f) / 4.5f;
                float radius = px * px + py * py;
                byte alpha = radius < .50f ? (byte)73 : radius < .82f ? (byte)40 : radius < 1f ? (byte)18 : (byte)0;
                pixels[y * 24 + x] = new Color32(39, 52, 34, alpha);
            }
            return MakeSprite(24, 10, pixels, "TreeContactShadow");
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
            if (visualRoot != null)
            {
                visualRoot.gameObject.SetActive(false);
                ReleaseGeneratedObject(visualRoot.gameObject);
            }
            visualRoot = null;
            view = null;
            nextTreeScan = 0f;
            water.Clear(); shadows.Clear(); leaves.Clear();
            nearbyTrees.Clear(); treeDistances.Clear(); sceneRoots.Clear(); scanBuffer.Clear(); colliderBuffer.Clear();
            leafCandidates.Clear(); orchardCandidates.Clear(); selectedLeafTrees.Clear();
            foreach (Sprite sprite in generatedSprites) if (sprite != null) ReleaseGeneratedObject(sprite);
            foreach (Texture2D texture in generatedTextures) if (texture != null) ReleaseGeneratedObject(texture);
            generatedSprites.Clear(); generatedTextures.Clear();
        }

        private static void ReleaseGeneratedObject(UnityEngine.Object generated)
        {
            // Only objects created by this component reach this method; it also
            // handles Editor Play Mode exit after Application.isPlaying changes.
            if (Application.isPlaying) Destroy(generated);
            else DestroyImmediate(generated);
        }
    }
}
