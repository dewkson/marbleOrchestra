using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The continuous landscape of a whole level (see AuthoredTerrainSlicer),
    /// before it is cut into blocks: one height + feature per sample on a
    /// regular lattice over the grid. A cell spans (Resolution - 1) sample
    /// steps, and two neighbouring cells SHARE the samples on their common
    /// edge - which is what makes the original arrangement seamless by
    /// construction once TerrainBlockGenerator cuts it apart.
    /// Sample (sx, sy) sits at cell-space position (sx, sy) / (Resolution - 1),
    /// i.e. cell (x, y) covers sx in [x * (R-1), (x+1) * (R-1)].
    /// </summary>
    public sealed class TerrainHeightfield
    {
        public readonly int CellsX;
        public readonly int CellsY;
        public readonly int Resolution;
        public readonly int SamplesX;
        public readonly int SamplesY;
        public readonly float[] Heights;
        public readonly TerrainFeature[] Features;

        public TerrainHeightfield(int cellsX, int cellsY, int resolution)
        {
            CellsX = cellsX;
            CellsY = cellsY;
            Resolution = resolution;
            SamplesX = cellsX * (resolution - 1) + 1;
            SamplesY = cellsY * (resolution - 1) + 1;
            Heights = new float[SamplesX * SamplesY];
            Features = new TerrainFeature[SamplesX * SamplesY];
        }

        public int SampleIndex(int sx, int sy) => sy * SamplesX + sx;
        public float GetHeight(int sx, int sy) => Heights[SampleIndex(sx, sy)];
        public TerrainFeature GetFeature(int sx, int sy) => Features[SampleIndex(sx, sy)];

        public Vector2 SampleToCellSpace(int sx, int sy) => new Vector2(sx / (Resolution - 1f), sy / (Resolution - 1f));

        /// Height at the center sample of a cell (the exact center for an
        /// odd Resolution).
        public float GetCellCenterHeight(Vector2Int cell)
        {
            int half = (Resolution - 1) / 2;
            return GetHeight(cell.x * (Resolution - 1) + half, cell.y * (Resolution - 1) + half);
        }
    }
}
