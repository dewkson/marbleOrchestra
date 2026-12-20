using System;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// What the terrain is at one heightmap sample of the terrain puzzle
    /// (see AuthoredTerrainSlicer). Stored per sample, so a feature crossing a
    /// block boundary (a river, a ridge) can be checked sample by sample
    /// along the edge (see TerrainEdgeProfile) - that's what the visual
    /// half of compatibility ("does the river continue?") is built on.
    /// </summary>
    public enum TerrainFeature : byte
    {
        Ground = 0,
        River = 1,
        Lake = 2,
        Mountain = 3,
        Track = 4 // the flattened corridor around a groove
    }

    /// <summary>
    /// Which features occur anywhere on one block - a quick summary for UI
    /// and debug output, derived from the per-sample features.
    /// </summary>
    [Flags]
    public enum TerrainFeatureFlags
    {
        None = 0,
        River = 1 << 0,
        Lake = 1 << 1,
        Mountain = 1 << 2,
        Track = 1 << 3
    }

    public static class TerrainFeatureExtensions
    {
        public static TerrainFeatureFlags ToFlag(this TerrainFeature feature)
        {
            switch (feature)
            {
                case TerrainFeature.River: return TerrainFeatureFlags.River;
                case TerrainFeature.Lake: return TerrainFeatureFlags.Lake;
                case TerrainFeature.Mountain: return TerrainFeatureFlags.Mountain;
                case TerrainFeature.Track: return TerrainFeatureFlags.Track;
                default: return TerrainFeatureFlags.None;
            }
        }

        public static bool IsWater(this TerrainFeature feature) =>
            feature == TerrainFeature.River || feature == TerrainFeature.Lake;
    }
}
