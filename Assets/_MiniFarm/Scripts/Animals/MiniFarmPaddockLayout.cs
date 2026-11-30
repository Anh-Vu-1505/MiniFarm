using System.Collections.Generic;
using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Shares the existing 12x9 pen geometry between placement, save validation,
    /// fence rendering and animal containment. The entrance is on the north side;
    /// the barn artwork and animal roam rectangle keep their original orientation.
    /// Coordinates below are relative to the bottom-left cell of the purchased barn.
    /// </summary>
    public static class MiniFarmPaddockLayout
    {
        public const int Width = 12;
        public const int Height = 9;
        public const int NorthGateLayoutVersion = 1;
        public const float GateLeft = 6f;
        public const float GateRight = 8f;
        public const float GateY = Height - .5f;
        public static Vector2 GateCenter => new Vector2((GateLeft + GateRight) * .5f, GateY);
        public const float FenceThickness = .32f;
        // Existing Fence_Post_16: ten opaque columns at 32 pixels per world unit.
        public const float PostHalfWidth = 5f / 32f;

        public struct Rail
        {
            public Vector2 from, to;
            public bool horizontal;
            public Rail(Vector2 start, Vector2 end)
            { from = start; to = end; horizontal = Mathf.Approximately(start.y, end.y); }
        }

        public static bool IsHay(int kind) => kind == 9 || kind == 10;
        public static Rect Bounds(Vector2 origin) => new Rect(origin.x, origin.y, Width, Height);
        public static Rect UsableYard => new Rect(1f, 1f, 10f, 7f);
        // The body is centered at (3.1,6.2), scale 1.32. This rectangle also
        // protects the doorway/roof footprint, not merely its three solid walls.
        public static Rect BarnKeepClear => new Rect(.75f, 3f, 4.7f, 5.5f);
        public static Rect GateKeepClear => new Rect(GateLeft, Height - 2f, GateRight - GateLeft, 2f);
        private static Rect LegacyGateKeepClear => new Rect(5f, 0f, 2f, 2f);
        public static Rect RoamBounds(Vector2 origin) => new Rect(
            origin.x + 1.85f, origin.y + 1.90f, 10.10f - 1.85f, 4.42f - 1.90f);

        public static Vector2 ClampRoam(Vector2 point, Vector2 origin)
        {
            Rect bounds = RoamBounds(origin);
            return new Vector2(Mathf.Clamp(point.x, bounds.xMin, bounds.xMax),
                Mathf.Clamp(point.y, bounds.yMin, bounds.yMax));
        }

        public static bool OverlapsPen(int x, int y, int width, int height, int penX, int penY)
            => new Rect(x, y, width, height).Overlaps(Bounds(new Vector2(penX, penY)));

        public static bool HayOverlapsArea(IList<MiniFarmDecorationSystem.Placement> placements,
            int x, int y, int width, int height)
        {
            if (placements == null) return false;
            Rect area = new Rect(x,y,width,height);
            foreach (MiniFarmDecorationSystem.Placement item in placements)
                if (item != null && IsHay(item.kind) && area.Overlaps(new Rect(item.x,item.y,
                    MiniFarmDecorationVisual.Width(item.kind),MiniFarmDecorationVisual.Height(item.kind))))
                    return true;
            return false;
        }

        public static bool CanPlaceHay(int kind, int x, int y, int penX, int penY)
            => FitsHayYard(kind, x, y, penX, penY, GateKeepClear);

        // Read-only compatibility for older saves; new placements never
        // use the old southern gate rule. Items remain recoverable by the player.
        public static bool CanPlaceLegacyHay(int kind, int x, int y, int penX, int penY)
            => FitsHayYard(kind, x, y, penX, penY, LegacyGateKeepClear);

        private static bool FitsHayYard(int kind, int x, int y, int penX, int penY, Rect gate)
        {
            if (!IsHay(kind)) return false;
            Rect footprint = new Rect(x - penX, y - penY,
                MiniFarmDecorationVisual.Width(kind), MiniFarmDecorationVisual.Height(kind));
            Rect yard = UsableYard;
            return footprint.xMin >= yard.xMin && footprint.xMax <= yard.xMax &&
                footprint.yMin >= yard.yMin && footprint.yMax <= yard.yMax &&
                !footprint.Overlaps(BarnKeepClear) && !footprint.Overlaps(gate);
        }

        /// <summary>Five continuous walls, with an exact two-unit northern aperture.</summary>
        public static Rect[] FenceColliders()
        {
            float half = FenceThickness * .5f;
            float west = .5f - half, east = Width - .5f + half;
            float south = .5f - half, north = Height - .5f + half;
            return new[] {
                new Rect(west, south, east - west, FenceThickness),
                new Rect(west, south, FenceThickness, north - south),
                new Rect(Width - .5f - half, south, FenceThickness, north - south),
                new Rect(west, GateY - half, GateLeft - west, FenceThickness),
                new Rect(GateRight, GateY - half, east - GateRight, FenceThickness)
            };
        }

        /// <summary>Each joint/corner/gate end is emitted once. Rails contain no end posts.</summary>
        public static void FenceGeometry(out Vector2[] posts, out Rail[] rails)
        {
            var nodes = new List<Vector2>(36);
            var spans = new List<Rail>(35);
            AddLine(nodes, spans, new Vector2(.5f, .5f), new Vector2(11.5f, .5f), 11);
            AddLine(nodes, spans, new Vector2(.5f, .5f), new Vector2(.5f, 8.5f), 8);
            AddLine(nodes, spans, new Vector2(11.5f, .5f), new Vector2(11.5f, 8.5f), 8);
            AddLine(nodes, spans, new Vector2(.5f, GateY),
                new Vector2(GateLeft - PostHalfWidth, GateY), 5);
            AddLine(nodes, spans, new Vector2(GateRight + PostHalfWidth, GateY),
                new Vector2(11.5f, GateY), 3);
            posts = nodes.ToArray();
            rails = spans.ToArray();
        }

        private static void AddLine(List<Vector2> nodes, List<Rail> spans,
            Vector2 from, Vector2 to, int count)
        {
            Vector2 previous = from;
            AddNode(nodes, previous);
            for (int i = 1; i <= count; i++)
            {
                Vector2 next = Vector2.Lerp(from, to, i / (float)count);
                AddNode(nodes, next);
                spans.Add(new Rail(previous, next));
                previous = next;
            }
        }

        private static void AddNode(List<Vector2> nodes, Vector2 point)
        {
            foreach (Vector2 node in nodes)
                if ((node - point).sqrMagnitude < .000001f) return;
            nodes.Add(point);
        }

        /// <summary>
        /// Rect slices reuse the imported texture. No pixel reads, texture copies,
        /// atlas edits or new image files. The caller owns only the returned Sprite.
        /// </summary>
        public static Sprite CreateRailSlice(Sprite source, bool horizontal)
        {
            if (source == null) return null;
            Rect rect = source.rect;
            if (horizontal)
            { rect.x += rect.width * (5f / 32f); rect.width *= 22f / 32f; }
            else
            { rect.y += rect.height * (5f / 32f); rect.height *= 21f / 32f; }
            Sprite sprite = Sprite.Create(source.texture, rect, new Vector2(.5f, .5f),
                source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = horizontal ? "FenceRailHorizontal" : "FenceRailVertical";
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }
    }
}
