using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// What the Terrain tab needs from the open scene to see the track the
    /// way the game builds it: the TrackBlockSpawner's solver values and
    /// start height (TrackBlockSpawner.ResolveSolverSettings), and its
    /// transform - the space the 3D blocks and SeamlessTerrain live in, so
    /// the preview lines up with them. Falls back to the spawner's defaults
    /// without a spawner in the scene.
    /// </summary>
    public sealed class TerrainAuthoringContext
    {
        public TrackSolverSettings Solver;
        public float FallbackStartHeight;
        public Transform Space; // null = world origin
        public bool FromScene;

        public static TerrainAuthoringContext Resolve()
        {
            TrackBlockSpawner spawner = Object.FindAnyObjectByType<TrackBlockSpawner>();
            if (spawner != null)
            {
                return new TerrainAuthoringContext
                {
                    Solver = spawner.ResolveSolverSettings(),
                    FallbackStartHeight = spawner.DefaultStartHeight,
                    Space = spawner.transform,
                    FromScene = true
                };
            }

            const float cellSize = 1.2f; // PathGrid's default
            return new TerrainAuthoringContext
            {
                Solver = TrackConstraintSolver.DefaultSettings(cellSize, TrackBlockSpawner.ResolveGrooveRadius(0f, 0.1f, cellSize)),
                FallbackStartHeight = 1f,
                Space = null,
                FromScene = false
            };
        }

        public TrackLayout BuildLayout(LevelData level) =>
            TrackLayout.Build(TrackLayoutInput.FromLevel(level, FallbackStartHeight), Solver);
    }
}
