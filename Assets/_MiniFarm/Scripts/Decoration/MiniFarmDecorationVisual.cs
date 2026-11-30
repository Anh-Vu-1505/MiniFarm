using UnityEngine;
using UnityEngine.InputSystem;

namespace MiniFarm
{
    /// <summary>
    /// Decoration: one visual/collision contract for shop-bought decorations and
    /// static map decoration authored in the Unity Editor.
    /// Integer positions preserve legacy anchors; fractional offsets place free decor.
    /// </summary>
    public static class MiniFarmDecorationVisual
    {
        public static readonly string[] SpriteNames = {
            "FlowerWhite", "FlowerRed", "FlowerPink", "FlowerYellow", "MushroomRed",
            "MushroomBrown", "GrassShort", "GrassTall", "FlowerBush", "HayBale",
            "HayStack", "Crate", "WoodSign", "Scarecrow", "Wheelbarrow",
            "GardenArch", "FarmTruck", "Windmill", "ClockTower",
            null, null, "FlowerFenceHorizontal", "FlowerFenceVertical", "Tree_PineGreen",
            "Tree_PineOlive", "Tree_BroadGreen", "Tree_BroadPink", "Tree_BroadAutumn"
        };
        public static readonly string[] DisplayNames = {
            "Hoa trắng", "Hoa đỏ", "Hoa hồng", "Hoa vàng", "Nấm đỏ", "Nấm nâu",
            "Cỏ ngắn", "Cỏ cao", "Bụi hoa", "Kiện rơm", "Cuộn rơm", "Thùng gỗ",
            "Biển chỉ đường", "Bù nhìn", "Xe cút kít", "Giàn hoa gỗ", "Xe bán tải",
            "Cối xay gió", "Tháp đồng hồ", null, null,
            "Hàng rào hoa ngang", "Hàng rào hoa dọc", "Cây lá nhọn xanh",
            "Cây lá nhọn ôliu", "Cây tán xanh", "Cây tán hồng", "Cây tán vàng"
        };
        // Slots 19 (paving) and 20 (retired swamp) never create decoration objects.
        // Public IDs stay stable. Trees append at 23..27 after fences 21/22.
        public const int Count = 28;
        public const int DecorativeTreeFirstId = 23;
        public const int DecorativeTreeLastId = 27;
        // these two existing IDs form a separate, walkable ground layer.
        // Terrain -100 < grass -85 < Paths -80 / paving -79 < ordinary decor.
        public const int GrassShortId = 6;
        public const int GrassTallId = 7;
        public const int GroundCoverSortingOrder = -85;
        public const int FlowerFenceHorizontalId = 21;
        public const int FlowerFenceVerticalId = 22;
        private static Sprite shortGrassSprite, tallGrassSprite;
        private static bool grassSpritesLoaded;
        public static bool IsDecorativeTree(int kind) =>
            kind >= DecorativeTreeFirstId && kind <= DecorativeTreeLastId;
        public static bool IsGroundCover(int kind) => kind == GrassShortId || kind == GrassTallId;
        public static bool PlacementLayersConflict(int firstKind, int secondKind) =>
            IsGroundCover(firstKind) == IsGroundCover(secondKind);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetGroundCoverCache()
        {
            shortGrassSprite = tallGrassSprite = null;
            grassSpritesLoaded = false;
        }

        public static bool IsGroundCoverSprite(Sprite sprite)
        {
            if (sprite == null || (sprite.name != "GrassShort" && sprite.name != "GrassTall")) return false;
            if (!grassSpritesLoaded)
            {
                shortGrassSprite = Resources.Load<Sprite>("WorldDecor/GrassShort");
                tallGrassSprite = Resources.Load<Sprite>("WorldDecor/GrassTall");
                grassSpritesLoaded = true;
            }
            // Compare the actual catalog assets, not arbitrary similarly named art.
            // The cache is loaded at most once per session, never each LateUpdate.
            return sprite == shortGrassSprite || sprite == tallGrassSprite;
        }

        public static bool IsGroundCoverObject(Component component)
        {
            if (component == null) return false;
            SpriteRenderer renderer = component.GetComponent<SpriteRenderer>();
            if (renderer == null) renderer = component.GetComponentInParent<SpriteRenderer>();
            return renderer != null && IsGroundCoverSprite(renderer.sprite);
        }
        public static bool IsPlaceable(int kind) => kind >= 0 && kind < 19 ||
            kind == FlowerFenceHorizontalId || kind == FlowerFenceVerticalId || IsDecorativeTree(kind);
        public static bool IsBlocking(int kind) => kind >= 9 && kind < 19 ||
            kind == FlowerFenceHorizontalId || kind == FlowerFenceVerticalId || IsDecorativeTree(kind);
        public static int Width(int kind) => kind == 16 || kind == 17 || kind == 18 ? 4 :
            kind == 15 ? 3 : kind == 14 || kind == 9 || kind == 10 ||
            kind == FlowerFenceHorizontalId || IsDecorativeTree(kind) ? 2 : 1;
        public static int Height(int kind) => kind == 16 || kind == 17 || kind == 18 ? 3 :
            kind == 15 ? 3 : kind == 14 || kind == 10 ||
            kind == FlowerFenceVerticalId ? 2 : 1;


        // optional offset fields in the existing save encode free positioning.
        // No texture import, resizing, or extra map object is needed.
        public const int FineUnits = 32;
        public const int FineLimit = FineUnits / 2;

        public static Vector2 BodySize(int kind)
        {
            float bodyWidth = 0.78f;
            float bodyDepth = 0.63f;
            if (kind == 9)  { bodyWidth = 1.20f; bodyDepth = .82f; } // bale
            if (kind == 10) { bodyWidth = 1.65f; bodyDepth = 1.23f; } // stack
            if (kind == 11) { bodyWidth = .95f; bodyDepth = .90f; } // crate
            if (kind == 12) { bodyWidth = .45f; bodyDepth = .42f; } // sign legs
            if (kind == 13) { bodyWidth = .45f; bodyDepth = .38f; } // scarecrow pole
            if (kind == 14) { bodyWidth = 1.65f; bodyDepth = 1.10f; } // wheelbarrow
            if (kind == 15) { bodyWidth = .55f; bodyDepth = 1.12f; } // arch pillar
            if (kind == 16) { bodyWidth = 3.47f; bodyDepth = 2.18f; } // truck
            if (kind == 17) { bodyWidth = 2.36f; bodyDepth = 2.20f; } // windmill base
            if (kind == 18) { bodyWidth = 2.78f; bodyDepth = 2.35f; } // tower base
            if (kind == FlowerFenceHorizontalId) { bodyWidth = 1.90f; bodyDepth = .40f; }
            if (kind == FlowerFenceVerticalId) { bodyWidth = .44f; bodyDepth = 1.84f; }
            if (IsDecorativeTree(kind))
            {
                // The three-unit canopy is visual only. Collision and
                // Y-sort use the trunk at the base of the 2x1 ground area.
                bodyWidth = kind <= DecorativeTreeFirstId + 1 ? .72f : .86f;
                bodyDepth = .55f;
            }
            return new Vector2(bodyWidth, bodyDepth);
        }

        private static int ClampAxis(int requested, float min, float max, float span)
        {
            // Do not expand any pre-existing tiny overhang (e.g. the crate).
            // Offset zero remains valid for every old save and every default prop.
            int lower = -Mathf.Min(FineLimit, Mathf.FloorToInt(Mathf.Max(0f,min)*FineUnits+.0001f));
            int upper = Mathf.Min(FineLimit, Mathf.FloorToInt(Mathf.Max(0f,span-max)*FineUnits+.0001f));
            return Mathf.Clamp(requested,lower,upper);
        }

        public static Vector2Int ClampContactOffset(int dx,int dy,Rect contact,int w,int h)
        {
            return new Vector2Int(ClampAxis(dx,contact.xMin,contact.xMax,w),
                ClampAxis(dy,contact.yMin,contact.yMax,h));
        }

        // a small ground contact, not the original integer cell rectangle,
        // governs decor-to-decor spacing. Hay and grass retain their special rules.
        public static bool IsFreeDecor(int kind) => IsPlaceable(kind) &&
            kind!=9 && kind!=10 && !IsGroundCover(kind);

        public static Rect LocalContact(int kind)
        {
            int w=Width(kind), h=Height(kind);
            if (!IsFreeDecor(kind)) return new Rect(0,0,w,h);
            if (!IsBlocking(kind)) return new Rect(w*.5f-.1875f,.125f,.375f,.375f);
            Vector2 size=BodySize(kind);
            float half=kind==15 ? .98f+size.x*.5f : size.x*.5f;
            return new Rect(w*.5f-half,.12f,half*2f,size.y);
        }

        public static Vector2Int FineOffset(int kind,int dx,int dy)
        {
            if(!IsPlaceable(kind) || kind==9 || kind==10) return Vector2Int.zero;
            if(IsFreeDecor(kind)) return new Vector2Int(
                Mathf.Clamp(dx,-FineLimit,FineLimit),Mathf.Clamp(dy,-FineLimit,FineLimit));
            return LegacyGridOffset(kind,dx,dy);
        }

        // The legacy offset limits are kept solely for old-save compatibility. Some
        // old integer-adjacent props (e.g. crate above hay) had tiny body overhangs.
        public static Vector2Int LegacyGridOffset(int kind,int dx,int dy)
        {
            if(!IsPlaceable(kind) || kind==9 || kind==10)return Vector2Int.zero;
            Rect local=IsBlocking(kind)?LocalContact(kind):
                new Rect(Width(kind)*.5f-.125f,.125f,.25f,.25f);
            return ClampContactOffset(dx,dy,local,Width(kind),Height(kind));
        }

        public static bool WasDisjointGridPair(int ak,int ax,int ay,int adx,int ady,
            int bk,int bx,int by,int bdx,int bdy)
        {
            return LegacyGridOffset(ak,adx,ady)==new Vector2Int(adx,ady) &&
                LegacyGridOffset(bk,bdx,bdy)==new Vector2Int(bdx,bdy) &&
                !ContactsOverlap(new Rect(ax,ay,Width(ak),Height(ak)),
                    new Rect(bx,by,Width(bk),Height(bk)));
        }

        public static Rect Contact(int kind,int x,int y,int dx=0,int dy=0)
        {
            Rect r=LocalContact(kind);
            Vector3 offset=IsFreeDecor(kind)?OffsetWorld(FineOffset(kind,dx,dy)):Vector3.zero;
            r.position += new Vector2(x+offset.x,y+offset.y);
            return r;
        }

        public static bool ContactsOverlap(Rect a,Rect b)
        {
            const float e=.0001f; // tolerate only floating-point error at an exact seam
            return a.xMin < b.xMax-e && a.xMax > b.xMin+e &&
                a.yMin < b.yMax-e && a.yMax > b.yMin+e;
        }

        // Every pointer position is available at 1/32 tile, without a discontinuity
        // at integer boundaries. The cursor controls the center of the ground contact.
        public static void CursorContact(Vector3 world,Rect local,out int x,out int y,out Vector2Int fine)
        {
            Vector2 origin=(Vector2)world-local.center;
            int fx=Mathf.RoundToInt(origin.x*FineUnits), fy=Mathf.RoundToInt(origin.y*FineUnits);
            x=Mathf.FloorToInt((float)(fx+FineLimit)/FineUnits);
            y=Mathf.FloorToInt((float)(fy+FineLimit)/FineUnits);
            fine=new Vector2Int(fx-x*FineUnits,fy-y*FineUnits);
        }

        public static bool ContactInMap(Rect r) => r.xMin>=-15f && r.yMin>=-14f &&
            r.xMax<=33f && r.yMax<=16f;

        public static Vector3 OffsetWorld(Vector2Int offset) =>
            new Vector3((float)offset.x/FineUnits,(float)offset.y/FineUnits,0f);

        public static bool FineModeHeld()
        {
            Keyboard keyboard=Keyboard.current;
            return keyboard!=null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);
        }

        public static Vector2Int FineRequest(Vector3 mouseWorld,int x,int y) => new Vector2Int(
            Mathf.RoundToInt((mouseWorld.x-x-.5f)*FineUnits),
            Mathf.RoundToInt((mouseWorld.y-y-.5f)*FineUnits));

        // MiniFarm: measured non-transparent pixels in the existing, unchanged PNGs
        // (bottom-left pixel coordinates). Both canvases contain padding; using
        // their full canvas at PPU32 left a 0.5625-unit gap between a mixed pair.
        public static Rect HayOpaquePixels(int kind) => kind == 9 ? new Rect(4f,4f,40f,26f) :
            kind == 10 ? new Rect(6f,6f,52f,46f) : Rect.zero;

        /// <summary>
        /// One transform for preview and placed artwork. Hay's opaque width fills
        /// its existing two-cell footprint, preserving the original aspect ratio.
        /// This changes presentation only; collider world dimensions stay fixed.
        /// </summary>
        public static void ApplyPlacementTransform(Transform target, Sprite sprite,
            int kind, int x, int y, int fineX=0, int fineY=0)
        {
            float artHeight = sprite != null ? sprite.rect.height / sprite.pixelsPerUnit : Height(kind);
            Vector3 position = new Vector3(x + Width(kind) * .5f, y + artHeight * .5f, 0f);
            float scale = 1f;
            Rect opaque = HayOpaquePixels(kind);
            if (sprite != null && opaque.width > 0f)
            {
                scale = Width(kind) * sprite.pixelsPerUnit / opaque.width;
                position.x -= (opaque.center.x - sprite.pivot.x) / sprite.pixelsPerUnit * scale;
                position.y = y + .12f - (opaque.yMin - sprite.pivot.y) / sprite.pixelsPerUnit * scale;
            }
            target.localScale = new Vector3(scale, scale, 1f);
            target.position = position + OffsetWorld(FineOffset(kind,fineX,fineY));
        }

        /// <summary>
        /// Broad-phase physics can return an object touching only the footprint's
        /// exterior edge. Allow that contact, but retain every interior overlap;
        /// no clearance epsilon or footprint shrink hides a real obstruction.
        /// </summary>
        public static bool HasInteriorOverlap(Rect footprint, Bounds obstacleBounds) =>
            footprint.xMin < obstacleBounds.max.x && footprint.xMax > obstacleBounds.min.x &&
            footprint.yMin < obstacleBounds.max.y && footprint.yMax > obstacleBounds.min.y;

        /// <summary>
        /// Authored catalog props reserve the same ground rectangle as purchased
        /// props, even though a tall sprite pivot is above that rectangle. This
        /// replaces the old extra .35-unit clearance around that visual pivot.
        /// Unknown/rotated objects keep the conservative clearable fallback.
        /// </summary>
        public static bool TryGetAuthoredFootprint(MiniFarmClearable item, out Rect footprint)
        {
            footprint=Rect.zero;
            if(item==null || item.Kind!=MiniFarmClearable.ObstacleKind.Decor) return false;
            SpriteRenderer renderer=item.GetComponent<SpriteRenderer>();
            if(renderer==null || renderer.sprite==null ||
                Quaternion.Angle(renderer.transform.rotation,Quaternion.identity)>.001f) return false;
            Sprite sprite=renderer.sprite;
            int kind=-1;
            for(int i=0;i<SpriteNames.Length;i++)
                if(IsPlaceable(i) && sprite.name==SpriteNames[i]) {kind=i;break;}
            if(kind<0 || IsGroundCover(kind)) return false;
            Rect opaque=HayOpaquePixels(kind);
            float factoryScale=opaque.width>0f ? Width(kind)*sprite.pixelsPerUnit/opaque.width : 1f;
            Vector3 scale=renderer.transform.lossyScale;
            if(scale.x<=0f || scale.y<=0f) return false;
            float sx=scale.x/factoryScale, sy=scale.y/factoryScale;
            float centerX=renderer.transform.position.x;
            if(opaque.width>0f)
                centerX=renderer.transform.TransformPoint((opaque.center-sprite.pivot)/sprite.pixelsPerUnit).x;
            float bottom=renderer.transform.position.y-sprite.rect.height/sprite.pixelsPerUnit*.5f*sy;
            bool hasBody=false;
            foreach(BoxCollider2D body in item.GetComponents<BoxCollider2D>())
            {
                if(!body.enabled || body.isTrigger) continue;
                float bodyBottom=body.transform.TransformPoint(
                    body.offset-new Vector2(0f,body.size.y*.5f)).y-.12f*sy;
                bottom=hasBody ? Mathf.Min(bottom,bodyBottom) : bodyBottom;
                hasBody=true;
            }
            if(IsBlocking(kind) && !hasBody) return false;
            // Factory coordinates are integral; recover exact boundaries after
            // float transform arithmetic, without widening either footprint.
            float left=centerX-Width(kind)*sx*.5f;
            if(Mathf.Abs(left-Mathf.Round(left))<.0001f) left=Mathf.Round(left);
            if(Mathf.Abs(bottom-Mathf.Round(bottom))<.0001f) bottom=Mathf.Round(bottom);
            footprint=new Rect(left,bottom,Width(kind)*sx,Height(kind)*sy);
            return true;
        }

        // Scene-authored decor has no save record. Use its actual colliders for
        // solids and the same small anchor for walkable catalog objects.
        public static bool TryGetAuthoredContact(MiniFarmClearable item,out Rect area)
        {
            area=Rect.zero;
            if(item==null || item.Kind!=MiniFarmClearable.ObstacleKind.Decor) return false;
            SpriteRenderer sr=item.GetComponent<SpriteRenderer>();
            int kind=-1;
            if(sr!=null && sr.sprite!=null)
                for(int i=0;i<SpriteNames.Length;i++)
                    if(IsPlaceable(i) && sr.sprite.name==SpriteNames[i]) {kind=i;break;}
            if(kind==9 || kind==10 || IsGroundCover(kind))
                return TryGetAuthoredFootprint(item,out area);
            bool found=false;
            foreach(Collider2D col in item.GetComponentsInChildren<Collider2D>())
            {
                if(!col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy)continue;
                Bounds bounds=col.bounds;
                Rect body=Rect.MinMaxRect(bounds.min.x,bounds.min.y,bounds.max.x,bounds.max.y);
                if(!found) {area=body;found=true;}
                else area=Rect.MinMaxRect(Mathf.Min(area.xMin,body.xMin),Mathf.Min(area.yMin,body.yMin),
                    Mathf.Max(area.xMax,body.xMax),Mathf.Max(area.yMax,body.yMax));
            }
            if(found)return true;
            if(kind>=0 && TryGetAuthoredFootprint(item,out Rect reserved))
            {
                Rect local=LocalContact(kind);
                float sx=reserved.width/Width(kind),sy=reserved.height/Height(kind);
                area=new Rect(reserved.x+local.x*sx,reserved.y+local.y*sy,local.width*sx,local.height*sy);
                return true;
            }
            return false;
        }

        public static Sprite LoadSprite(int kind)
        {
            if (!IsPlaceable(kind)) return null;
            // Serialized references keep the exact original map sprites. No
            // duplicate textures, recoloring, resizing or runtime tree generation.
            if (IsDecorativeTree(kind))
                return MiniFarmTreeSpriteCatalog.Load(kind - DecorativeTreeFirstId);
            string folder = kind == FlowerFenceHorizontalId || kind == FlowerFenceVerticalId
                ? "FlowerFences/" : "WorldDecor/";
            return Resources.Load<Sprite>(folder + SpriteNames[kind]);
        }

        public static GameObject Create(int kind, int x, int y, Transform parent,
            string gameObjectName = null, int fineX=0, int fineY=0)
        {
            // No decorative swamp exists in the shop or Editor palette.
            if (!IsPlaceable(kind)) return null;
            Sprite sprite = LoadSprite(kind);
            if (sprite == null)
            {
                Debug.LogWarning("Decoration: Không tìm thấy Sprite " + SpriteNames[kind]);
                return null;
            }
            GameObject obj = new GameObject(string.IsNullOrEmpty(gameObjectName) ?
                "PurchasedDecor_" + SpriteNames[kind] + "_" + x + "_" + y : gameObjectName);
            if (parent != null) obj.transform.SetParent(parent, false);

            ApplyPlacementTransform(obj.transform, sprite, kind, x, y);
            float visualScale = obj.transform.localScale.x;
            SpriteRenderer renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingLayerID = SortingLayer.NameToID("Default");
            // Render correctly in the Scene editor too, before MonoBehaviours Awake.
            renderer.sortingOrder = IsGroundCover(kind) ? GroundCoverSortingOrder : Mathf.Clamp(
                Mathf.RoundToInt(48f - (y + .10f) * 3f), 1, 95);

            BoxCollider2D contact = null;
            if (IsBlocking(kind))
            {
                // body/ground hitbox, not a single thin line at the feet.
                // Do not block a whole tall roof: Y-sorting is measured at the
                // lowest blocking point, so players behind are covered correctly.
                Vector2 body = BodySize(kind);
                float bodyWidth = body.x;
                float bodyDepth = body.y;
                contact = obj.AddComponent<BoxCollider2D>();
                contact.isTrigger = false;
                // Hay artwork is larger because its transparent padding no longer
                // consumes reserved space. Inverse scaling retains the exact original
                // WORLD hitbox: bale 1.20x.82; round hay 1.65x1.23; bottom y+.12.
                contact.size = new Vector2(bodyWidth, bodyDepth) / visualScale;
                float localCenterX = 0f;
                if (kind == 15) localCenterX = -.98f;
                contact.offset = new Vector2(localCenterX,
                    (y + .12f + bodyDepth * .5f) - obj.transform.position.y) / visualScale;
                if (kind == 15)
                {
                    // Garden arch is passable through the middle, but solid at the pillars.
                    BoxCollider2D right = obj.AddComponent<BoxCollider2D>();
                    right.isTrigger = false;
                    right.size = contact.size;
                    right.offset = new Vector2(.98f, contact.offset.y);
                }
            }
            // Move the complete object after constructing the local colliders;
            // their size and contact offset must move with the artwork.
            obj.transform.position += OffsetWorld(FineOffset(kind,fineX,fineY));
            MiniFarmYSort2D sort = obj.AddComponent<MiniFarmYSort2D>();
            sort.Configure(contact, false);
            return obj;
        }
    }
}
