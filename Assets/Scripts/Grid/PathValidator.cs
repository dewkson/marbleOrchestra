using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    public enum CellConnectivity
    {
        Disconnected,
        Connected,
        PathComplete
    }

    /// <summary>
    /// Pure logic: for every Start pipe, walks reciprocal pipe connections
    /// outward and checks whether any Goal pipe is reachable - one result
    /// per Start pipe, so a level can have several independent tracks.
    /// No rendering here.
    /// Every SubLevel reached so far (see PathGrid.IsInUnlockedSubLevel)
    /// is evaluated, not just the one currently being edited - once
    /// unlocked, a SubLevel's track keeps validating/looping forever
    /// alongside every later one (see 0046 follow-up: several concurrent
    /// tracks are the point, layered musical voices rather than one
    /// puzzle at a time). Each Start's own traversal still stays confined
    /// to its own SubLevel's Area (see PathGrid.GetOwnSubLevelArea), so
    /// two unlocked SubLevels can never bridge into one track.
    /// </summary>
    public static class PathValidator
    {
        public static IReadOnlyList<PathValidationResult> EvaluateAll(PathGrid grid)
        {
            List<PathValidationResult> results = new List<PathValidationResult>();
            foreach (PathPipe start in grid.FindPipesByRole(PipeRole.Start))
            {
                if (!grid.IsInUnlockedSubLevel(start.Coord)) continue;
                results.Add(EvaluateFrom(grid, start));
            }
            return results;
        }

        /// The walk itself lives in GridPathTracer (shared with the terrain
        /// puzzle, see TerrainCompatibilityValidator) - this only feeds it
        /// the live pipes of the grid.
        private static PathValidationResult EvaluateFrom(PathGrid grid, PathPipe start)
        {
            RectInt bounds = grid.GetOwnSubLevelArea(start.Coord);
            List<Vector2Int> goals = new List<Vector2Int>();
            foreach (PathPipe goal in grid.FindPipesByRole(PipeRole.Goal)) goals.Add(goal.Coord);

            return GridPathTracer.Trace(start.Coord, bounds, coord =>
            {
                PathPipe pipe = grid.IsInBounds(coord) ? grid.GetPipe(coord) : null;
                return pipe != null && pipe.Definition != null ? pipe.Definition.Connections : Direction.None;
            }, goals);
        }
    }
}
