using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Where features must not go because the track lies there (ticket
    /// 0090, Phase 2): the rail corridor and preview-card blocks, as the
    /// per-sample mask of the authored lattice (TerrainRailFrame.Pinned -
    /// the same samples sculpting keeps fixed). Read-only; features never
    /// change the track.
    /// </summary>
    public sealed class TerrainFeatureCorridor
    {
        private readonly bool[] blocked;
        private readonly int samplesX;
        private readonly int samplesY;
        private readonly int steps;
        private readonly float cellSize;

        public TerrainFeatureCorridor(bool[] blockedSamples, int samplesX, int samplesY, int stepsPerCell, float cellSize)
        {
            blocked = blockedSamples;
            this.samplesX = samplesX;
            this.samplesY = samplesY;
            steps = stepsPerCell;
            this.cellSize = cellSize;
        }

        public bool IsValid => blocked != null && blocked.Length == samplesX * samplesY && steps > 0 && cellSize > 0f;

        /// Lattice sample k lies in the corridor.
        public bool IsBlockedSample(int k) => IsValid && k >= 0 && k < blocked.Length && blocked[k];

        /// The corridor of `layout`'s track on `data`'s lattice (the same
        /// samples sculpting keeps fixed), or null if they don't fit together.
        public static TerrainFeatureCorridor Build(TrackLayout layout, TerrainAuthoringData data)
        {
            if (data == null || !data.HasTerrain || layout == null || layout.Width != data.CellsX || layout.Height != data.CellsY) return null;
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, data.StepsPerCell, data.Settings.railShoulderWidth, data.CellSize);
            return new TerrainFeatureCorridor(frame.Pinned, frame.SamplesX, frame.SamplesY, data.StepsPerCell, data.CellSize);
        }

        /// True if any corridor sample lies within `radius` of `position`
        /// (spawner-local X/Z) - or the corridor sample cell under it, so a
        /// tiny radius still can't sit between two corridor samples.
        public bool Touches(Vector2 position, float radius)
        {
            if (!IsValid) return false;
            float spacing = cellSize / steps;
            float fx = (position.x / cellSize + 0.5f) * steps;
            float fy = (position.y / cellSize + 0.5f) * steps;
            float r = Mathf.Max(radius, 0f) / spacing;

            int x0 = Mathf.Max(0, Mathf.FloorToInt(fx - r));
            int x1 = Mathf.Min(samplesX - 1, Mathf.CeilToInt(fx + r));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(fy - r));
            int y1 = Mathf.Min(samplesY - 1, Mathf.CeilToInt(fy + r));
            int cx = Mathf.FloorToInt(fx), cy = Mathf.FloorToInt(fy);
            float limit = (r + 0.0001f) * (r + 0.0001f);

            for (int vy = y0; vy <= y1; vy++)
            {
                for (int vx = x0; vx <= x1; vx++)
                {
                    if (!blocked[vy * samplesX + vx]) continue;
                    bool surrounding = (vx == cx || vx == cx + 1) && (vy == cy || vy == cy + 1);
                    float dx = vx - fx, dy = vy - fy;
                    if (surrounding || dx * dx + dy * dy <= limit) return true;
                }
            }
            return false;
        }
    }
}
