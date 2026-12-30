using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The part of a path feature (a river) inside one cell (ticket 0090,
    /// Phase 3) - what a terrain block will carry of it (Phase 4), and what
    /// the validator (Phase 5) checks. Small on purpose: no geometry, only
    /// a reference into the one stored course (StartDistance..EndDistance
    /// along TerrainPathCourse), plus identity, order and the crossing
    /// points:
    /// - FeatureId: the river it belongs to (shared by all its segments).
    /// - Order: 0 at the source, counting downstream; a river entering the
    ///   same cell twice gets two segments with different Order.
    /// - Entry/Exit: the side it crosses (None = source/mouth inside the
    ///   cell), the crossing point relative to the cell's center, and the
    ///   water level there - neighbouring segments share these exactly.
    /// </summary>
    [System.Serializable]
    public struct TerrainFeatureSegment
    {
        public int featureId;
        public int order;
        public Vector2Int originalCell;
        public Direction entrySide;
        public Vector2 entryLocal;
        public float entryLevel;
        public Direction exitSide;
        public Vector2 exitLocal;
        public float exitLevel;
        public float startDistance;
        public float endDistance;

        public float Length => endDistance - startDistance;
    }

    /// <summary>
    /// Cuts a path feature's course at the cell borders (ticket 0090,
    /// Phase 3): walks the dense course (TerrainPathCourse) and splits every
    /// piece exactly where it crosses a cell edge, so consecutive segments
    /// meet in one point - the exit of segment n is the entry of n + 1, on
    /// the opposite side of the neighbouring cell. Parts outside the grid
    /// are skipped (the order still counts on). Pure; nothing is stored -
    /// the course is the one source.
    /// </summary>
    public static class TerrainPathSegmentation
    {
        public static List<TerrainFeatureSegment> Compute(TerrainPathFeature path, TerrainFeatureSpace space, TerrainPathCourse course, float[] levels)
        {
            List<TerrainFeatureSegment> result = new List<TerrainFeatureSegment>();
            if (path == null || course == null || course.Count < 2 || !space.IsValid) return result;

            int order = 0;
            Vector2Int cell = CellOf(space, course.Points[0]);
            TerrainFeatureSegment current = Begin(path.Id, cell, Direction.None, course.Points[0], levels[0], 0f, space);

            for (int i = 0; i < course.Count - 1; i++)
            {
                Vector2 a = course.Points[i], b = course.Points[i + 1];
                float da = course.Distances[i], db = course.Distances[i + 1];
                float la = levels[i], lb = levels[i + 1];
                float t = 0f;
                int guard = 0;
                while (guard++ < 64)
                {
                    // Where does a->b leave the current cell (after t)?
                    Vector2 center = space.CellCenter(cell);
                    float half = space.HalfCell;
                    float exitT = float.PositiveInfinity;
                    Direction exitSide = Direction.None;
                    Vector2 ab = b - a;
                    if (ab.x > 1e-9f) Consider((center.x + half - a.x) / ab.x, Direction.Right);
                    if (ab.x < -1e-9f) Consider((center.x - half - a.x) / ab.x, Direction.Left);
                    if (ab.y > 1e-9f) Consider((center.y + half - a.y) / ab.y, Direction.Up);
                    if (ab.y < -1e-9f) Consider((center.y - half - a.y) / ab.y, Direction.Down);

                    void Consider(float candidate, Direction side)
                    {
                        if (candidate >= t - 1e-6f && candidate < exitT) { exitT = candidate; exitSide = side; }
                    }

                    if (exitT > 1f) break; // b is still in this cell

                    Vector2 crossing = a + ab * exitT;
                    float distance = Mathf.Lerp(da, db, exitT);
                    float level = Mathf.Lerp(la, lb, exitT);
                    Finish(ref current, exitSide, crossing, level, distance, space);
                    if (space.InBounds(current.originalCell)) { current.order = order; result.Add(current); }
                    order++;

                    cell += Offset(exitSide);
                    current = Begin(path.Id, cell, exitSide.Opposite(), crossing, level, distance, space);
                    t = exitT;
                }
            }

            int last = course.Count - 1;
            Finish(ref current, Direction.None, course.Points[last], levels[last], course.Distances[last], space);
            if (space.InBounds(current.originalCell)) { current.order = order; result.Add(current); }
            return result;
        }

        private static TerrainFeatureSegment Begin(int id, Vector2Int cell, Direction side, Vector2 point, float level, float distance, TerrainFeatureSpace space) =>
            new TerrainFeatureSegment
            {
                featureId = id,
                originalCell = cell,
                entrySide = side,
                entryLocal = point - space.CellCenter(cell),
                entryLevel = level,
                startDistance = distance
            };

        private static void Finish(ref TerrainFeatureSegment segment, Direction side, Vector2 point, float level, float distance, TerrainFeatureSpace space)
        {
            segment.exitSide = side;
            segment.exitLocal = point - space.CellCenter(segment.originalCell);
            segment.exitLevel = level;
            segment.endDistance = distance;
        }

        /// Like TerrainFeatureSpace.TryLocate, but also outside the grid.
        private static Vector2Int CellOf(TerrainFeatureSpace space, Vector2 p) =>
            new Vector2Int(Mathf.FloorToInt(p.x / space.CellSize + 0.5f), Mathf.FloorToInt(p.y / space.CellSize + 0.5f));

        private static Vector2Int Offset(Direction side)
        {
            switch (side)
            {
                case Direction.Up: return Vector2Int.up;
                case Direction.Down: return Vector2Int.down;
                case Direction.Right: return Vector2Int.right;
                default: return Vector2Int.left;
            }
        }

        /// German name of a side, for the editor.
        public static string Describe(Direction side)
        {
            switch (side)
            {
                case Direction.Up: return "oben";
                case Direction.Down: return "unten";
                case Direction.Right: return "rechts";
                case Direction.Left: return "links";
                default: return "–";
            }
        }
    }
}
