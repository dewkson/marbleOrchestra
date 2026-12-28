using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The grid features are placed on (ticket 0090), in the spawner's
    /// local space with the same layout as PathGrid.CellToLocalPosition and
    /// TerrainAuthoringData: cell (x, y) is centered at (x, y) * CellSize on
    /// X/Z, so the grid spans [-CellSize / 2, (Cells - 0.5) * CellSize).
    ///
    /// Converts between a position and (cell, position relative to the
    /// cell's center). A point exactly on the border between two cells
    /// belongs to the upper/right one; the outer border of the grid still
    /// belongs to the last cell, so every point of the terrain has exactly
    /// one cell.
    /// </summary>
    public readonly struct TerrainFeatureSpace
    {
        public readonly int CellsX;
        public readonly int CellsY;
        public readonly float CellSize;

        public TerrainFeatureSpace(int cellsX, int cellsY, float cellSize)
        {
            CellsX = cellsX;
            CellsY = cellsY;
            CellSize = cellSize;
        }

        public static TerrainFeatureSpace From(TerrainAuthoringData data) =>
            new TerrainFeatureSpace(data.CellsX, data.CellsY, data.CellSize);

        public bool IsValid => CellsX > 0 && CellsY > 0 && CellSize > 0f;
        public float HalfCell => 0.5f * CellSize;

        public bool InBounds(Vector2Int cell) => cell.x >= 0 && cell.y >= 0 && cell.x < CellsX && cell.y < CellsY;

        public Vector2 CellCenter(Vector2Int cell) => new Vector2(cell.x * CellSize, cell.y * CellSize);

        /// Spawner-local X/Z of a point given by its cell and its position
        /// relative to that cell's center.
        public Vector2 ToPosition(Vector2Int cell, Vector2 local) => CellCenter(cell) + local;

        /// The cell containing `position` (spawner-local X/Z) and the
        /// position relative to its center. False outside the grid.
        public bool TryLocate(Vector2 position, out Vector2Int cell, out Vector2 local)
        {
            cell = default;
            local = default;
            if (!IsValid) return false;

            float fx = position.x / CellSize + 0.5f;
            float fy = position.y / CellSize + 0.5f;
            const float edge = 1e-4f; // tolerance on the grid's outer border
            if (fx < -edge || fy < -edge || fx > CellsX + edge || fy > CellsY + edge) return false;

            cell = new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(fx), 0, CellsX - 1), Mathf.Clamp(Mathf.FloorToInt(fy), 0, CellsY - 1));
            local = position - CellCenter(cell);
            return true;
        }

        /// The local position kept inside its cell (a hair inside the
        /// border), e.g. after rounding.
        public Vector2 ClampLocal(Vector2 local)
        {
            float half = HalfCell;
            return new Vector2(Mathf.Clamp(local.x, -half, half), Mathf.Clamp(local.y, -half, half));
        }
    }
}
