using System;
using System.Collections.Generic;
using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Local four-direction VectoRaith animation for barn residents.
    /// The expansion system remains the only owner of animal type, capacity, feeding and products.
    /// Positions are visual state and are deliberately not added to Save files.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class MiniFarmAnimalWander : MonoBehaviour
    {
        [SerializeField] private float chickenSpeed = .48f;
        [SerializeField] private float cowSpeed = .27f;
        [SerializeField] private float minimumIdle = 1.15f;
        [SerializeField] private float maximumIdle = 3.75f;

        // Original sheet order: front, left, right, back; three frames per row.
        private const int Front = 0, Left = 1, Right = 2, Back = 3;
        private const float Clearance = .035f;
        private static readonly int[] WalkSequence = { 0, 1, 2, 1 };
        private static readonly List<MiniFarmAnimalWander> residents =
            new List<MiniFarmAnimalWander>(80);
        private static Sprite[] chickenFrames, cowFrames;
        private static Sprite sharedShadowSprite;
        private static bool framesLoaded;

        private Rigidbody2D physicsBody;
        private BoxCollider2D contact;
        private SpriteRenderer art, groundShadow;
        private MiniFarmYSort2D ySort;
        private readonly RaycastHit2D[] hits = new RaycastHit2D[16];
        private readonly Collider2D[] overlaps = new Collider2D[16];
        private ContactFilter2D collisionFilter;
        private Vector2 min, max, destination, barnOrigin;
        private Vector2 previousHeading = Vector2.down;
        private int residentIndex = -1, animalKind, facing;
        private int disabledFrame = -1;
        private bool configured, walking, turnAfterBlock, waitingForSpace;
        private float idleRemaining, movingRemaining, animationTime, calmTime;
        private float individualPace = 1f;
        private float nextSpaceCheck;
        private float nextObstructionCheck;
        private Vector2 reservedStep;
        private float reservedStepTime = -1f;

        // Audio queries the existing resident registry every 8–17 seconds.
        // No scene scan, behavior change or saved animal state is introduced.
        public static bool TryFindNearbySoundSource(Vector2 listener, float radius,
            int preferredKind, out Vector2 position, out int kind)
        {
            position = listener; kind = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                float best = radius * radius;
                foreach (MiniFarmAnimalWander resident in residents)
                {
                    if (resident == null || !resident.isActiveAndEnabled || !resident.configured ||
                        resident.art == null || !resident.art.enabled ||
                        (pass == 0 && resident.animalKind != preferredKind)) continue;
                    Vector2 point = resident.transform.position;
                    float distance = (point - listener).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance; position = point; kind = resident.animalKind;
                }
                if (kind != 0) return true;
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // Also runs when Enter Play Mode has Domain Reload disabled.
            residents.Clear();
            chickenFrames = cowFrames = null;
            framesLoaded = false;
            if (sharedShadowSprite != null)
            {
                Destroy(sharedShadowSprite.texture);
                Destroy(sharedShadowSprite);
            }
            sharedShadowSprite = null;
        }

        private static Sprite[] LoadNamedFrames(string path, string prefix)
        {
            Sprite[] imported = Resources.LoadAll<Sprite>(path);
            Sprite[] result = new Sprite[12];
            foreach (Sprite sprite in imported)
            {
                if (sprite == null || !sprite.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                int index;
                if (int.TryParse(sprite.name.Substring(prefix.Length), out index) &&
                    index >= 0 && index < result.Length)
                    result[index] = sprite;
            }
            foreach (Sprite sprite in result) if (sprite == null) return null;
            return result;
        }

        private static void LoadFrames()
        {
            if (framesLoaded) return;
            framesLoaded = true;
            chickenFrames = LoadNamedFrames("AnimalSprites/Chicken4Dir", "$chicken_hen_");
            cowFrames = LoadNamedFrames("AnimalSprites/Cow4Dir", "$cow_brown_");
            if (chickenFrames == null || cowFrames == null)
                Debug.LogWarning("[MiniFarm Animals] Thieu frame vat nuoi. Giu hinh cu; kiem tra Resources/AnimalSprites.");
        }

        private void Awake() { EnsureComponents(); }

        private void EnsureComponents()
        {
            if (art == null) art = GetComponent<SpriteRenderer>();
            if (physicsBody == null)
            {
                physicsBody = GetComponent<Rigidbody2D>();
                if (physicsBody == null) physicsBody = gameObject.AddComponent<Rigidbody2D>();
                physicsBody.bodyType = RigidbodyType2D.Kinematic;
                physicsBody.gravityScale = 0f;
                physicsBody.freezeRotation = true;
                physicsBody.useFullKinematicContacts = true;
                physicsBody.interpolation = RigidbodyInterpolation2D.Interpolate;
            }
            if (contact == null)
            {
                contact = GetComponent<BoxCollider2D>();
                if (contact == null) contact = gameObject.AddComponent<BoxCollider2D>();
                contact.isTrigger = false;
            }
            if (ySort == null)
            {
                ySort = GetComponent<MiniFarmYSort2D>();
                if (ySort == null) ySort = gameObject.AddComponent<MiniFarmYSort2D>();
            }
            collisionFilter = ContactFilter2D.noFilter;
            collisionFilter.useTriggers = false;
            collisionFilter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
            if (!residents.Contains(this)) residents.Add(this);
            LoadFrames();
            EnsureGroundShadow();
        }

        private static Sprite MakeShadowSprite()
        {
            Texture2D texture = new Texture2D(16, 8, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.DontSave;
            Color32[] pixels = new Color32[128];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 16; x++)
            {
                float px = (x - 7.5f) / 7.3f, py = (y - 3.5f) / 3.15f;
                float distance = px * px + py * py;
                pixels[y * 16 + x] = new Color32(35, 44, 34,
                    distance < .42f ? (byte)61 : distance < .85f ? (byte)32 : (byte)0);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 16, 8),
                new Vector2(.5f, .5f), 16f);
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }

        private void EnsureGroundShadow()
        {
            if (sharedShadowSprite == null) sharedShadowSprite = MakeShadowSprite();
            if (groundShadow == null)
            {
                Transform child = transform.Find("AnimalShadow");
                if (child == null)
                {
                    child = new GameObject("AnimalShadow").transform;
                    child.SetParent(transform, false);
                }
                groundShadow = child.GetComponent<SpriteRenderer>();
                if (groundShadow == null) groundShadow = child.gameObject.AddComponent<SpriteRenderer>();
            }
            groundShadow.sprite = sharedShadowSprite;
            groundShadow.sortingLayerID = art.sortingLayerID;
        }

        /// <summary>Called on every animal redraw. Repeated calls retain location and walk state.</summary>
        public void Configure(int kind, int index, Vector2 origin)
        {
            EnsureComponents();
            bool newResident = !configured;
            bool movedPen = configured && barnOrigin != origin;
            bool differentBody = configured && animalKind != kind;
            animalKind = kind;
            residentIndex = index;
            barnOrigin = origin;
            Rect roam = MiniFarmPaddockLayout.RoamBounds(origin);
            min = roam.min;
            max = roam.max;
            if (newResident || movedPen)
            {
                facing = index % 2 == 0 ? Front : Left;
                previousHeading = index % 2 == 0 ? Vector2.down : Vector2.left;
                individualPace = .91f + (index * 7 % 19) * .01f;
                animationTime = index * .17f;
                calmTime = 0f;
                walking = false;
                idleRemaining = .7f + (index % 7) * .24f;
            }
            configured = true;
            RefreshVisual(); // Use the real bottom-pivot frame before grounding the body.
            float ground = art.sprite != null ? art.sprite.bounds.min.y : 0f;
            contact.size = kind == 2 ? new Vector2(.60f, .34f) : new Vector2(.31f, .23f);
            contact.offset = new Vector2(0f, ground + .03f + contact.size.y * .5f);
            groundShadow.transform.localPosition = new Vector3(0f, ground + .06f, 0f);
            groundShadow.transform.localScale = kind == 2
                ? new Vector3(.92f, .78f, 1f) : new Vector3(.52f, .50f, 1f);
            if (newResident || movedPen || differentBody)
            {
                contact.enabled = false;
                Vector2 initial;
                // The old eight-column layout clamped high-capacity rows onto one another.
                // This 12 x 8 search plus a finer fallback reserves separate body footprints.
                waitingForSpace = !TryFindFreePosition(out initial);
                if (!waitingForSpace) SetInitialPosition(initial);
                nextSpaceCheck = .5f;
                nextObstructionCheck = .15f + (index % 7) * .02f;
            }
            contact.enabled = !waitingForSpace && art.sprite != null;
            groundShadow.enabled = contact.enabled;
            art.enabled = art.sprite != null && !waitingForSpace;
            ySort.Configure(contact, true);
        }

        private Vector2 Clamp(Vector2 point)
        {
            return MiniFarmPaddockLayout.ClampRoam(point,barnOrigin);
        }

        private bool SpaceAt(Vector2 foot, float clearance = Clearance)
        {
            Vector2 center = foot + contact.offset;
            Vector2 size = contact.size + Vector2.one * clearance;
            int count = Physics2D.OverlapBox(center, size, 0f, collisionFilter, overlaps);
            if (count == overlaps.Length) return false;
            for (int i = 0; i < count; i++)
            {
                Collider2D other = overlaps[i];
                if (other != null && other.enabled && !other.isTrigger &&
                    other.attachedRigidbody != physicsBody) return false;
            }
            // Newly configured bodies need not have reached their first physics step yet.
            // Keep same-frame redraw reservations, but ignore retired hidden residents later.
            for (int i = residents.Count - 1; i >= 0; i--)
            {
                MiniFarmAnimalWander other = residents[i];
                if (other == null) { residents.RemoveAt(i); continue; }
                if (other == this || !other.configured || other.waitingForSpace ||
                    other.barnOrigin != barnOrigin || other.contact == null ||
                    (!other.isActiveAndEnabled && other.disabledFrame != Time.frameCount)) continue;
                // MovePosition is applied at simulation time. Reserve the next
                // body footprint now so two residents cannot plan through each other.
                Vector2 otherPosition = other.reservedStepTime == Time.fixedTime
                    ? other.reservedStep : other.physicsBody.position;
                Vector2 delta = center - (otherPosition + other.contact.offset);
                Vector2 spacing = (contact.size + other.contact.size) * .5f + Vector2.one * clearance;
                if (Mathf.Abs(delta.x) < spacing.x && Mathf.Abs(delta.y) < spacing.y) return false;
            }
            return true;
        }

        private bool NeedsPlacementRecovery()
        {
            Vector2 point = physicsBody.position;
            if ((Clamp(point) - point).sqrMagnitude > .000001f) return true;
            // A save load can construct the animals before its purchased props.
            // Repair a real static overlap once it appears; ordinary contact with
            // another animal/player uses avoidance, never a teleport or deletion.
            int count = Physics2D.OverlapBox(point + contact.offset, contact.size * .94f,
                0f, collisionFilter, overlaps);
            for (int i = 0; i < count; i++)
            {
                Collider2D other = overlaps[i];
                if (other == null || !other.enabled || other.isTrigger ||
                    other.attachedRigidbody == physicsBody) continue;
                if (other.GetComponentInParent<MiniFarmAnimalWander>() != null ||
                    other.GetComponentInParent<MiniFarmPlayerController>() != null) continue;
                return true;
            }
            return false;
        }

        private void RecoverPlacement()
        {
            if (TryFindFreePosition(out Vector2 point))
            { SetInitialPosition(point); Rest(true); return; }
            // Keep the existing resident record/products. Retry when space is
            // available instead of trapping a collider inside a loaded hay bale.
            waitingForSpace = true;
            walking = false;
            nextSpaceCheck = .6f;
            contact.enabled = art.enabled = groundShadow.enabled = false;
        }

        private bool TryFindFreePosition(out Vector2 result)
        {
            // Prefer the previous valid location when a cow/chicken body changes on redraw.
            result = Clamp(physicsBody.position);
            if (SpaceAt(result)) return true;
            for (int pass = 0; pass < 2; pass++)
            {
                int columns = pass == 0 ? 12 : 25;
                int rows = pass == 0 ? 8 : 17;
                int slots = columns * rows;
                int start = (residentIndex * 37) % slots;
                for (int step = 0; step < slots; step++)
                {
                    int slot = (start + step) % slots;
                    int column = slot % columns, row = slot / columns;
                    result = new Vector2(Mathf.Lerp(min.x, max.x, column / (float)(columns - 1)),
                        Mathf.Lerp(min.y, max.y, row / (float)(rows - 1)));
                    if (SpaceAt(result)) return true;
                }
            }
            result = min;
            return false;
        }

        private void SetInitialPosition(Vector2 point)
        {
            physicsBody.position = point;
            transform.position = new Vector3(point.x, point.y, transform.position.z);
            reservedStep = point;
            reservedStepTime = Time.fixedTime;
            destination = point;
            walking = false;
            movingRemaining = 0f;
        }

        private void OnDisable()
        {
            disabledFrame = Time.frameCount;
            if (contact != null) contact.enabled = false;
            if (groundShadow != null) groundShadow.enabled = false;
            // DrawExtraFarm toggles this component during ordinary UI/farm redraws.
            // Do not restart the animal's idle/walk cycle here.
        }

        private void OnEnable()
        {
            EnsureComponents();
            if (!configured) return;
            RefreshVisual();
            contact.enabled = !waitingForSpace && art.sprite != null;
            groundShadow.enabled = contact.enabled;
        }

        private void OnDestroy()
        {
            residents.Remove(this);
            if (residents.Count != 0 || sharedShadowSprite == null) return;
            Destroy(sharedShadowSprite.texture);
            Destroy(sharedShadowSprite);
            sharedShadowSprite = null;
        }

        private void Update()
        {
            if (!configured || waitingForSpace || Time.timeScale <= 0f || MiniFarmGameMenu.IsPaused) return;
            animationTime += Time.deltaTime;
            calmTime += Time.deltaTime;
            RefreshVisual();
        }

        private void RefreshVisual()
        {
            if (art == null) return;
            LoadFrames();
            Sprite[] frames = animalKind == 2 ? cowFrames : chickenFrames;
            if (frames == null) return; // Keep the original animal portrait as a fallback.
            int column = 1;
            if (walking)
            {
                float fps = (animalKind == 2 ? 4.2f : 6.2f) * individualPace;
                column = WalkSequence[Mathf.FloorToInt(animationTime * fps) % WalkSequence.Length];
            }
            else
            {
                float period = (animalKind == 2 ? 6.5f : 4.3f) + (residentIndex % 4) * .31f;
                if (calmTime > period)
                {
                    column = 0;
                    if (calmTime > period + .14f) calmTime = 0f;
                }
            }
            Sprite frame = frames[Mathf.Clamp(facing * 3 + column, 0, 11)];
            if (art.sprite != frame) art.sprite = frame;
            art.flipX = false;
        }

        private void LateUpdate()
        {
            if (!configured || waitingForSpace || art == null || groundShadow == null) return;
            ySort.ApplySorting();
            groundShadow.sortingLayerID = art.sortingLayerID;
            groundShadow.sortingOrder = art.sortingOrder - 1;
        }

        private void FixedUpdate()
        {
            if (!configured || physicsBody == null || Time.timeScale <= 0f || MiniFarmGameMenu.IsPaused) return;
            if (waitingForSpace)
            {
                // A player/decoration may cover a spawn position. Do not overlap or push it.
                nextSpaceCheck -= Time.fixedDeltaTime;
                if (nextSpaceCheck > 0f) return;
                nextSpaceCheck = .6f;
                Vector2 point;
                if (!TryFindFreePosition(out point)) return;
                SetInitialPosition(point);
                waitingForSpace = false;
                contact.enabled = art.sprite != null;
                art.enabled = contact.enabled;
                groundShadow.enabled = contact.enabled;
                return;
            }
            nextObstructionCheck -= Time.fixedDeltaTime;
            if (nextObstructionCheck <= 0f)
            {
                nextObstructionCheck = .65f + (residentIndex % 5) * .035f;
                if (NeedsPlacementRecovery()) { RecoverPlacement(); return; }
            }
            if (!walking)
            {
                idleRemaining -= Time.fixedDeltaTime;
                if (idleRemaining <= 0f) PickShortWalk();
                return;
            }
            Vector2 delta = destination - physicsBody.position;
            float distance = delta.magnitude;
            if (distance < .04f || movingRemaining <= 0f) { Rest(false); return; }
            Vector2 direction = delta / distance;
            float speed = (animalKind == 2 ? cowSpeed : chickenSpeed) * individualPace;
            float step = Mathf.Min(speed * Time.fixedDeltaTime, distance);
            Vector2 next = Clamp(physicsBody.position + direction * step);
            if ((next - physicsBody.position).sqrMagnitude < .0000001f ||
                BlockedAhead(direction, step + Clearance) || !SpaceAt(next,0f))
            { Rest(true); return; }
            reservedStep = next;
            reservedStepTime = Time.fixedTime;
            physicsBody.MovePosition(next);
            movingRemaining -= Time.fixedDeltaTime;
        }

        private bool BlockedAhead(Vector2 direction, float distance)
        {
            int count = physicsBody.Cast(direction, collisionFilter, hits, distance);
            if (count == hits.Length) return true;
            for (int i = 0; i < count; i++)
            {
                Collider2D other = hits[i].collider;
                if (other == null || !other.enabled || other.isTrigger ||
                    other.attachedRigidbody == physicsBody) continue;
                // Casts can report a zero-distance contact even when moving away.
                // Only release that contact if the prospective body is actually free.
                float probe = Mathf.Min(distance,.05f);
                if (hits[i].distance <= .0001f && probe > .0001f &&
                    SpaceAt(Clamp(physicsBody.position + direction * probe),0f)) continue;
                return true;
            }
            return false;
        }

        private void PickShortWalk()
        {
            Vector2 current = physicsBody.position;
            bool preferPrevious = !turnAfterBlock && UnityEngine.Random.value <= .58f;
            int firstDirection = UnityEngine.Random.Range(0,8);
            int turn = residentIndex % 2 == 0 ? 1 : -1;
            for (int attempt = 0; attempt < (preferPrevious ? 9 : 8); attempt++)
            {
                Vector2 direction = previousHeading;
                if (!preferPrevious || attempt > 0)
                {
                    // Examine all eight headings once. Repeated random picks used
                    // to miss the available escape direction at a hay/corner contact.
                    int candidate = (firstDirection + turn * (attempt - (preferPrevious ? 1 : 0)) + 8) % 8;
                    float angle = candidate * Mathf.PI / 4f;
                    direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                }
                float stride = UnityEngine.Random.Range(.50f, animalKind == 2 ? 1.20f : 1.75f);
                Vector2 target = Clamp(current + direction * stride);
                Vector2 travel = target - current;
                if (travel.sqrMagnitude < .12f) continue;
                direction = travel.normalized;
                if (BlockedAhead(direction,travel.magnitude + Clearance) || !SpaceAt(target)) continue;
                destination = target;
                previousHeading = direction;
                facing = Mathf.Abs(travel.x) > Mathf.Abs(travel.y) * 1.1f
                    ? (travel.x > 0f ? Right : Left) : (travel.y > 0f ? Back : Front);
                float speed = (animalKind == 2 ? cowSpeed : chickenSpeed) * individualPace;
                movingRemaining = travel.magnitude / Mathf.Max(.05f, speed) + .3f;
                animationTime = calmTime = 0f;
                walking = true;
                turnAfterBlock = false;
                RefreshVisual();
                return;
            }
            Rest(true);
        }

        private void Rest(bool blocked)
        {
            walking = false;
            movingRemaining = 0f;
            turnAfterBlock = blocked;
            idleRemaining = blocked ? UnityEngine.Random.Range(.45f, 1.05f)
                : UnityEngine.Random.Range(minimumIdle, maximumIdle) * (animalKind == 2 ? 1.18f : 1f);
            calmTime = 0f;
            RefreshVisual();
        }
    }
}
