using System;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    /// <summary>
    /// Saved orchard, expansion, decoration and road coordinates use one-world-unit
    /// XY cells. Authored tilemaps can have their own translation/axis scale; their
    /// local tile coordinates are queried through WorldToCell, never reused as
    /// placement coordinates. The main farm's own local crop cells stay separate.
    /// </summary>
    public static class MiniFarmPlacementGrid
    {
        // A malformed/tiny cell size must not turn one placement query into an
        // unbounded scan. The authored .9047 x 1 Ground uses at most 5 x 4 candidates,
        // including one guard cell on each side for floating-point boundaries.
        private const int MaximumCandidatesPerAxis = 16;

        public static Vector3Int CellFromWorld(Vector3 world) =>
            new Vector3Int(Mathf.FloorToInt(world.x), Mathf.FloorToInt(world.y), 0);

        public static Vector3 CellCenter(int x, int y) => new Vector3(x + .5f, y + .5f, 0f);

        /// <summary>The tilemap-local cell under the canonical cell's world centre.</summary>
        public static Vector3Int TileCellAtCenter(Tilemap map, int x, int y)
        {
            if (map == null) return new Vector3Int(x, y, 0);
            Vector3 point = CellCenter(x, y);
            point.z = map.CellToWorld(Vector3Int.zero).z;
            Vector3Int local = map.WorldToCell(point);
            local.z = 0;
            return local;
        }

        public static Sprite GetSpriteAtCell(Tilemap map, int x, int y) =>
            map != null ? map.GetSprite(TileCellAtCenter(map, x, y)) : null;

        /// <summary>
        /// True only if tiles cover the complete 1 x 1 world placement cell.
        /// Every map cell with a positive-area intersection must be occupied.
        /// Touching an adjacent empty tile at an exact edge does not reject land.
        /// </summary>
        public static bool HasGroundForCell(Tilemap map, int x, int y)
        {
            if (!TryGetLocalRange(map, x, y, out Vector3Int first, out Vector3Int last)) return false;
            bool covered = false;
            for (int ty = first.y; ty <= last.y; ty++)
            for (int tx = first.x; tx <= last.x; tx++)
            {
                Vector3Int cell = new Vector3Int(tx, ty, 0);
                if (!PositiveAreaOverlap(map, cell, x, y)) continue;
                covered = true;
                if (!map.HasTile(cell)) return false;
            }
            return covered;
        }

        /// <summary>
        /// True if any occupied map cell overlaps the world placement cell by a
        /// positive area. This catches partial farm/water/collision overlap even
        /// when the placement's centre lies outside that tile. Unsupported
        /// nonempty map layouts conservatively block placement.
        /// </summary>
        public static bool OverlapsCell(Tilemap map, int x, int y)
        {
            if (map == null) return false;
            if (!TryGetLocalRange(map, x, y, out Vector3Int first, out Vector3Int last))
                return map.GetUsedTilesCount() > 0;
            for (int ty = first.y; ty <= last.y; ty++)
            for (int tx = first.x; tx <= last.x; tx++)
            {
                Vector3Int cell = new Vector3Int(tx, ty, 0);
                if (map.HasTile(cell) && PositiveAreaOverlap(map, cell, x, y)) return true;
            }
            return false;
        }

        private static bool TryGetLocalRange(Tilemap map, int x, int y,
            out Vector3Int first, out Vector3Int last)
        {
            first = last = Vector3Int.zero;
            if (map == null) return false;
            Grid grid = map.layoutGrid;
            if (grid == null || grid.cellLayout != GridLayout.CellLayout.Rectangle ||
                grid.cellGap.x != 0f || grid.cellGap.y != 0f) return false;
            Vector3 origin = map.CellToWorld(Vector3Int.zero);
            Vector3 right = map.CellToWorld(Vector3Int.right) - origin;
            Vector3 up = map.CellToWorld(Vector3Int.up) - origin;
            // The supplied map is axis aligned, with positive scales. Rotation,
            // reflection, cell gaps and extremely small cells are unsupported;
            // reject them explicitly instead of silently testing the wrong area.
            if (!Finite(origin.x) || !Finite(origin.y) || !Finite(origin.z) ||
                !Finite(right.x) || !Finite(up.y) || right.x <= 0f || up.y <= 0f ||
                right.y != 0f || right.z != 0f || up.x != 0f || up.z != 0f) return false;
            Vector3Int a = map.WorldToCell(new Vector3(x, y, origin.z));
            Vector3Int b = map.WorldToCell(new Vector3(x + 1f, y + 1f, origin.z));
            long minX = (long)Math.Min(a.x, b.x) - 1L;
            long minY = (long)Math.Min(a.y, b.y) - 1L;
            long maxX = (long)Math.Max(a.x, b.x) + 1L;
            long maxY = (long)Math.Max(a.y, b.y) + 1L;
            if (minX <= int.MinValue || minY <= int.MinValue || maxX >= int.MaxValue || maxY >= int.MaxValue ||
                maxX - minX + 1L > MaximumCandidatesPerAxis ||
                maxY - minY + 1L > MaximumCandidatesPerAxis) return false;
            first = new Vector3Int((int)minX, (int)minY, 0);
            last = new Vector3Int((int)maxX, (int)maxY, 0);
            return true;
        }

        private static bool PositiveAreaOverlap(Tilemap map, Vector3Int cell, int x, int y)
        {
            Vector3 min = map.CellToWorld(cell);
            Vector3 max = map.CellToWorld(cell + new Vector3Int(1, 1, 0));
            // Strict comparisons preserve exact edge contact. No epsilon/inset
            // can hide a thin positive overlap beside a translated farm tile.
            return Math.Max((double)min.x, x) < Math.Min((double)max.x, (double)x + 1d) &&
                Math.Max((double)min.y, y) < Math.Min((double)max.y, (double)y + 1d);
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
