using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    public enum TerrainCellKind
    {
        Landscape,   // no rail: pure heightmap
        Track,       // block of a complete track: landscape with the groove set in
        PreviewCard  // card no complete track uses: stays a whole flat block
    }

    /// <summary>
    /// The top surface of one cell of an authored terrain, as a function of
    /// spawner-local X/Z - exactly what the game shows there (SeamlessTerrain
    /// + TrackBlock.GrooveInsert), worked out from the terrain asset and the
    /// TrackLayout alone. Shared by the editor preview (Phase 2/4) and the
    /// terrain block extraction (Phase 5), so the cut matches the terrain.
    ///
    /// Track cell: inside the groove (Hole &lt; 0) the groove surface; in
    /// the rail corridor the block's exact shoulder; elsewhere the
    /// heightmap. On edges towards anything but another track cell always
    /// the heightmap - so the neighbour, which reads the same samples, meets
    /// it exactly. Landscape: the heightmap. Preview card: its flat top.
    /// </summary>
    public sealed class AuthoredCellSurface
    {
        public readonly Vector2Int Cell;
        public readonly TerrainCellKind Kind;
        public readonly Vector2 Min;      // spawner-local X/Z of the cell's lower-left corner
        public readonly float Size;

        private readonly TerrainAuthoringData data;
        private readonly TrackLayout layout;
        private readonly Vector2 center;
        private readonly float corridor;
        private readonly float eps;

        public AuthoredCellSurface(TerrainAuthoringData data, TrackLayout layout, Vector2Int cell)
        {
            this.data = data;
            this.layout = layout;
            Cell = cell;
            Size = data.CellSize;
            center = new Vector2(cell.x * Size, cell.y * Size);
            Min = center - new Vector2(Size * 0.5f, Size * 0.5f);
            eps = Size * 1e-4f;
            corridor = layout.Settings.GrooveRadius + data.Settings.railShoulderWidth;
            Kind = KindOf(layout, cell);
        }

        public static TerrainCellKind KindOf(TrackLayout layout, Vector2Int cell) =>
            !layout.TryGetCell(cell, out TrackLayoutCell rail) ? TerrainCellKind.Landscape
            : rail.IsPreview ? TerrainCellKind.PreviewCard : TerrainCellKind.Track;

        /// Negative inside the groove (track cells only).
        public float Hole(Vector2 p) => Kind == TerrainCellKind.Track ? layout.GrooveHole(Cell, p - center) : float.PositiveInfinity;

        /// The surface outside the groove.
        public float Outside(Vector2 p)
        {
            switch (Kind)
            {
                case TerrainCellKind.PreviewCard:
                    layout.TryGetShoulderHeight(Cell, p - center, out float top);
                    return top;
                case TerrainCellKind.Landscape:
                    return TerrainCut.SampleHeights(data, p);
            }

            Vector2 offset = p - center;
            bool onLeft = p.x - Min.x < eps, onRight = Min.x + Size - p.x < eps;
            bool onBottom = p.y - Min.y < eps, onTop = Min.y + Size - p.y < eps;
            bool towardsOther = (onLeft && !IsTrack(Cell + Vector2Int.left)) || (onRight && !IsTrack(Cell + Vector2Int.right))
                || (onBottom && !IsTrack(Cell + Vector2Int.down)) || (onTop && !IsTrack(Cell + Vector2Int.up));
            if (!towardsOther && layout.TryGetCenterlineDistance(Cell, offset, out float distance) && distance <= corridor
                && layout.TryGetShoulderHeight(Cell, offset, out float shoulder)) return shoulder;
            return TerrainCut.SampleHeights(data, p);
        }

        /// The groove's surface (track cells; elsewhere = Outside).
        public float Inside(Vector2 p)
        {
            if (Kind != TerrainCellKind.Track) return Outside(p);
            Vector2 offset = p - center;
            layout.TryGetShoulderHeight(Cell, offset, out float shoulder);
            return shoulder - layout.GrooveDepth(Cell, offset);
        }

        /// The visible top at a point - groove or not.
        public float Top(Vector2 p) => Hole(p) < 0f ? Inside(p) : Outside(p);

        public bool IsTrack(Vector2Int other) => KindOf(layout, other) == TerrainCellKind.Track;
    }

    /// <summary>
    /// One cell as the grid cut will extract it (Phase 4 preview, Phase 5
    /// extraction): what it is, which track block it carries, its height
    /// range and its four edge profiles - the top surface sampled along each
    /// edge. Two neighbours fit seamlessly exactly when their profiles on
    /// the shared edge agree.
    /// </summary>
    public sealed class TerrainCellInfo
    {
        public Vector2Int Cell;
        public TerrainCellKind Kind;
        public int TrackIndex = -1;          // which complete track (layout.Tracks), -1 = none
        public TrackBlockSolution Block;     // the track block on this cell, null = none
        public float MinHeight;
        public float MaxHeight;

        /// Per side (TerrainCut.Down/Right/Up/Left): the top surface at
        /// evenly spaced points along the edge, from the lower X (down/up)
        /// or lower Y (left/right) end - so a shared edge has the same
        /// point order in both cells.
        public float[][] EdgeProfiles = new float[4][];

        /// "Spur 1 · Block 3" style id of the carried track block, or null.
        public string TrackBlockId => Block == null ? null : $"{TrackIndex + 1}-{Block.PathIndex + 1}";
    }

    /// <summary>A shared edge whose two sides don't meet: a step (wall).</summary>
    public struct TerrainCutStep
    {
        public Vector2Int A;     // lower-left cell
        public Vector2Int B;     // its right or upper neighbour
        public float Height;     // largest height difference along the edge
    }

    /// <summary>
    /// The grid cut of an authored terrain (ticket 0085, Phase 4): every
    /// cell described as the block it will become (TerrainCellInfo), plus
    /// the edges where neighbours don't meet. Because all cells read the
    /// same shared heightmap, landscape edges always match; the only steps
    /// are real ones - trigger drops between track blocks, or a preview
    /// card standing above the terrain.
    /// </summary>
    public static class TerrainCut
    {
        public const int Down = 0, Right = 1, Up = 2, Left = 3;
        public const float StepTolerance = 1e-4f;

        /// The authored heightmap, bilinear between its samples.
        public static float SampleHeights(TerrainAuthoringData data, Vector2 p)
        {
            int sx = data.SamplesX, sy = data.SamplesY, steps = data.StepsPerCell;
            float fx = Mathf.Clamp((p.x / data.CellSize + 0.5f) * steps, 0f, sx - 1);
            float fy = Mathf.Clamp((p.y / data.CellSize + 0.5f) * steps, 0f, sy - 1);
            int x0 = Mathf.Min(Mathf.FloorToInt(fx), sx - 2), y0 = Mathf.Min(Mathf.FloorToInt(fy), sy - 2);
            float tx = fx - x0, ty = fy - y0;
            int k = y0 * sx + x0;
            float[] h = data.Heights;
            return Mathf.Lerp(Mathf.Lerp(h[k], h[k + 1], tx), Mathf.Lerp(h[k + sx], h[k + sx + 1], tx), ty);
        }

        /// The point `i` of `count` along a side of the cell.
        public static Vector2 EdgePoint(AuthoredCellSurface surface, int side, int i, int count)
        {
            float t = count <= 1 ? 0f : i / (float)(count - 1) * surface.Size;
            Vector2 min = surface.Min;
            float max = surface.Size;
            switch (side)
            {
                case Down: return new Vector2(min.x + t, min.y);
                case Up: return new Vector2(min.x + t, min.y + max);
                case Left: return new Vector2(min.x, min.y + t);
                default: return new Vector2(min.x + max, min.y + t);
            }
        }

        public static TerrainCellInfo Describe(TerrainAuthoringData data, TrackLayout layout, Vector2Int cell, int edgeSamples)
        {
            AuthoredCellSurface surface = new AuthoredCellSurface(data, layout, cell);
            TerrainCellInfo info = new TerrainCellInfo { Cell = cell, Kind = surface.Kind };

            if (surface.Kind == TerrainCellKind.Track)
            {
                for (int t = 0; t < layout.Tracks.Count && info.Block == null; t++)
                {
                    foreach (TrackBlockSolution block in layout.Tracks[t])
                    {
                        if (block.Cell != cell) continue;
                        info.Block = block;
                        info.TrackIndex = t;
                        break;
                    }
                }
            }

            info.MinHeight = float.MaxValue;
            info.MaxHeight = float.MinValue;
            int n = Mathf.Max(2, edgeSamples);
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    Vector2 p = surface.Min + new Vector2(i / (float)(n - 1), j / (float)(n - 1)) * surface.Size;
                    float h = surface.Top(p);
                    info.MinHeight = Mathf.Min(info.MinHeight, h);
                    info.MaxHeight = Mathf.Max(info.MaxHeight, h);
                }
            }

            for (int side = 0; side < 4; side++)
            {
                float[] profile = new float[n];
                for (int i = 0; i < n; i++) profile[i] = surface.Top(EdgePoint(surface, side, i, n));
                info.EdgeProfiles[side] = profile;
            }
            return info;
        }

        /// Every cell of the grid, row by row from the bottom.
        public static TerrainCellInfo[] DescribeAll(TerrainAuthoringData data, TrackLayout layout, int edgeSamples)
        {
            TerrainCellInfo[] cells = new TerrainCellInfo[data.CellsX * data.CellsY];
            for (int y = 0; y < data.CellsY; y++)
            {
                for (int x = 0; x < data.CellsX; x++)
                    cells[y * data.CellsX + x] = Describe(data, layout, new Vector2Int(x, y), edgeSamples);
            }
            return cells;
        }

        /// Shared edges whose profiles differ (see StepTolerance).
        public static List<TerrainCutStep> FindSteps(TerrainCellInfo[] cells, int width, int height)
        {
            List<TerrainCutStep> steps = new List<TerrainCutStep>();
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    TerrainCellInfo a = cells[y * width + x];
                    if (x + 1 < width) Compare(a, cells[y * width + x + 1], Right, Left);
                    if (y + 1 < height) Compare(a, cells[(y + 1) * width + x], Up, Down);
                }
            }
            return steps;

            void Compare(TerrainCellInfo a, TerrainCellInfo b, int sideA, int sideB)
            {
                float[] pa = a.EdgeProfiles[sideA], pb = b.EdgeProfiles[sideB];
                float largest = 0f;
                for (int i = 0; i < pa.Length && i < pb.Length; i++) largest = Mathf.Max(largest, Mathf.Abs(pa[i] - pb[i]));
                if (largest > StepTolerance) steps.Add(new TerrainCutStep { A = a.Cell, B = b.Cell, Height = largest });
            }
        }
    }
}
