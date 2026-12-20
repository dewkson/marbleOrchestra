using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    public readonly struct PathValidationResult
    {
        public readonly HashSet<Vector2Int> ConnectedCells;
        public readonly bool GoalReached;
        public readonly IReadOnlyList<Vector2Int> OrderedPath;

        /// Every cell reachable from this Start (same cells as
        /// ConnectedCells), but as a LIST in BFS discovery order - the
        /// Start itself first, and every other cell strictly after
        /// whichever cell led to it (see CameFrom). Always populated,
        /// regardless of GoalReached - OrderedPath above only ever covers
        /// the single winning Start->Goal route, so a branch that never
        /// reaches a Goal (or a chain still under construction) has no
        /// entry there at all. TrackBlockSpawner walks this list to give
        /// those cells their own decorative groove/height preview (see
        /// 0053) without needing a second traversal of the grid.
        public readonly IReadOnlyList<Vector2Int> ConnectedOrder;

        /// Parent lookup for ConnectedOrder - CameFrom[cell] is the
        /// neighbour BFS reached it from (absent only for the Start
        /// itself). Same map the trace already builds to reconstruct
        /// OrderedPath; kept for every reachable cell instead of being
        /// discarded once the Goal walk-back is done.
        public readonly IReadOnlyDictionary<Vector2Int, Vector2Int> CameFrom;

        public PathValidationResult(HashSet<Vector2Int> connectedCells, bool goalReached, IReadOnlyList<Vector2Int> orderedPath,
            IReadOnlyList<Vector2Int> connectedOrder, IReadOnlyDictionary<Vector2Int, Vector2Int> cameFrom)
        {
            ConnectedCells = connectedCells;
            GoalReached = goalReached;
            OrderedPath = orderedPath;
            ConnectedOrder = connectedOrder;
            CameFrom = cameFrom;
        }
    }

    /// <summary>
    /// The one Start-to-Goal walk of the game, free of any runtime grid:
    /// a BFS over reciprocal pipe connections inside `bounds`, followed by
    /// a walk back from the first reached Goal. PathValidator runs it on
    /// the live PathGrid; the terrain puzzle (TerrainCompatibilityValidator,
    /// TerrainPuzzlePaths) runs it on plain cell arrays - so both always
    /// agree on which path the marble takes.
    /// </summary>
    public static class GridPathTracer
    {
        /// connectionsAt: the pipe openings at a cell (Direction.None for
        /// no pipe/empty card/out of bounds). goalCandidates: every Goal
        /// cell, in the order they should be preferred if several are
        /// reachable.
        public static PathValidationResult Trace(Vector2Int start, RectInt bounds, Func<Vector2Int, Direction> connectionsAt,
            IEnumerable<Vector2Int> goalCandidates)
        {
            HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
            List<Vector2Int> connectedOrder = new List<Vector2Int>();
            List<Vector2Int> orderedPath = new List<Vector2Int>();

            Dictionary<Vector2Int, Vector2Int> cameFrom = new Dictionary<Vector2Int, Vector2Int>();
            Queue<Vector2Int> frontier = new Queue<Vector2Int>();
            frontier.Enqueue(start);
            visited.Add(start);
            connectedOrder.Add(start);

            while (frontier.Count > 0)
            {
                Vector2Int coord = frontier.Dequeue();
                Direction connections = connectionsAt(coord);
                if (connections == Direction.None) continue;

                foreach (Direction dir in DirectionExtensions.All)
                {
                    if ((connections & dir) == 0) continue;

                    Vector2Int neighborCoord = coord + dir.ToGridOffset();
                    if (!bounds.Contains(neighborCoord) || visited.Contains(neighborCoord)) continue;

                    Direction neighborConnections = connectionsAt(neighborCoord);
                    if ((neighborConnections & dir.Opposite()) == 0) continue;

                    visited.Add(neighborCoord);
                    cameFrom[neighborCoord] = coord;
                    connectedOrder.Add(neighborCoord);
                    frontier.Enqueue(neighborCoord);
                }
            }

            bool goalReached = false;
            Vector2Int goal = default;
            foreach (Vector2Int candidate in goalCandidates)
            {
                if (!bounds.Contains(candidate) || !visited.Contains(candidate)) continue;
                goal = candidate;
                goalReached = true;
                break;
            }

            if (goalReached)
            {
                Vector2Int step = goal;
                orderedPath.Add(step);
                while (cameFrom.TryGetValue(step, out Vector2Int previous))
                {
                    orderedPath.Add(previous);
                    step = previous;
                }
                orderedPath.Reverse();
            }

            return new PathValidationResult(visited, goalReached, orderedPath, connectedOrder, cameFrom);
        }

        /// Travel direction of one grid step (a -> b), None if they aren't
        /// direct neighbours.
        public static Direction DirectionBetween(Vector2Int a, Vector2Int b)
        {
            Vector2Int delta = b - a;
            foreach (Direction dir in DirectionExtensions.All)
                if (dir.ToGridOffset() == delta) return dir;
            return Direction.None;
        }
    }
}
