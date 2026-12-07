using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Godmode solver (see 0072): finds an arrangement of the movable cards
    /// of one area (a SubLevel, or the whole grid) in which every Start
    /// reaches a Goal, every card with a pipe in the area is part of a
    /// track - no shortcuts that leave cards lying around unused - AND
    /// every instrument cell lies under a normal track card, so it plays.
    /// Levels
    /// store no solution (Randomize throws the authored one away), so this
    /// searches for one.
    ///
    /// Pure logic over PathGrid's live pipes - no rendering, nothing moved:
    /// the result is a target arrangement that PathGrid.ApplyArrangement
    /// carries out. Movable means every non-locked card plus, in 15-Puzzle,
    /// the free cells (a null "card"), all of them freely permutable inside
    /// the area - godmode teleports cards, it doesn't have to play legal
    /// swaps or slides. Locked cards must fit as they lie.
    ///
    /// Search: depth-first, one track after the other (Starts in order,
    /// locked ones first), placing a fitting unused card into each movable
    /// cell a track enters. On the last track, a flood fill prunes every
    /// branch from which the remaining cards and instrument cells can no
    /// longer all be reached. Only if no such arrangement exists (or the
    /// node budget runs out) does a second, relaxed pass accept the tracks
    /// that use the most cards and instrument cells.
    /// </summary>
    public static class LevelAutoSolver
    {
        private const int StrictNodeBudget = 1500000;
        private const int RelaxedNodeBudget = 300000;

        /// Fills `arrangement` with the target card (or null = free cell)
        /// for every movable cell in `area` - every movable cell is listed,
        /// changed or not. Returns true only if every Start reaches a Goal
        /// using every card with a pipe and every instrument cell; otherwise the best partial
        /// arrangement found (if any) is still filled in.
        public static bool TrySolve(PathGrid grid, RectInt area, Dictionary<Vector2Int, PathPipe> arrangement)
        {
            arrangement.Clear();
            Search search = new Search(grid, area);
            bool solved = search.Run();
            search.FillArrangement(arrangement);
            return solved;
        }

        private class Search
        {
            private readonly PathGrid grid;
            private readonly RectInt area;

            // Movable cells and the cards (or nulls) lying on them - same
            // index = the card's original cell.
            private readonly List<Vector2Int> poolCells = new List<Vector2Int>();
            private readonly List<PathPipe> poolPipes = new List<PathPipe>();
            private readonly Dictionary<Vector2Int, int> poolCellIndex = new Dictionary<Vector2Int, int>();
            private readonly bool[] used;

            private readonly List<PathPipe> starts = new List<PathPipe>();
            private readonly List<Vector2Int> fixedGoals = new List<Vector2Int>();
            private readonly int poolRequired;  // movable cards with a pipe (Starts excluded) - all must end up on a track
            private readonly int fixedRequired; // locked cards with a pipe (Starts excluded) - same
            private readonly HashSet<Vector2Int> triggerCells = new HashSet<Vector2Int>(); // instrument cells - each must lie under a normal track card

            private readonly Dictionary<Vector2Int, int> assigned = new Dictionary<Vector2Int, int>(); // movable cell -> pool index
            private readonly HashSet<Vector2Int> onPath = new HashSet<Vector2Int>(); // cells of every track built so far
            private int poolPlaced;   // required movable cards placed on a track
            private int fixedCovered; // locked cards on a track
            private int triggerCovered; // instrument cells under a normal track card

            private bool strict;
            private int budget;
            private int nodes;
            private Dictionary<Vector2Int, int> best;
            private int bestScore;

            // Flood fill scratch (see RemainingReachable).
            private readonly HashSet<Vector2Int> floodVisited = new HashSet<Vector2Int>();
            private readonly Queue<Vector2Int> floodQueue = new Queue<Vector2Int>();

            private int TotalRequired => poolRequired + fixedRequired + triggerCells.Count;

            public Search(PathGrid grid, RectInt area)
            {
                this.grid = grid;
                this.area = area;

                for (int y = Mathf.Max(0, area.yMin); y < Mathf.Min(grid.Height, area.yMax); y++)
                {
                    for (int x = Mathf.Max(0, area.xMin); x < Mathf.Min(grid.Width, area.xMax); x++)
                    {
                        Vector2Int cell = new Vector2Int(x, y);
                        if (grid.IsBlocked(cell)) continue;

                        PathPipe pipe = grid.GetPipe(cell);
                        bool hasPipe = pipe != null && pipe.Definition != null;

                        // Instrument cells (see 0072 follow-up): every one must be
                        // played, i.e. lie under a normal track card. One under a
                        // locked Start/Goal is silent anyway and can't change.
                        bool lockedStartOrGoal = pipe != null && pipe.IsLocked && pipe.Role != PipeRole.Normal;
                        if (grid.GetContent(cell) is ITriggerCellContent && !lockedStartOrGoal) triggerCells.Add(cell);
                        if (hasPipe && pipe.Role == PipeRole.Start) starts.Add(pipe);

                        if (pipe != null && pipe.IsLocked)
                        {
                            if (pipe.Role == PipeRole.Goal) fixedGoals.Add(cell);
                            if (pipe.Role != PipeRole.Start) fixedRequired++;
                            continue;
                        }

                        if (hasPipe && pipe.Role != PipeRole.Start) poolRequired++;
                        poolCellIndex[cell] = poolCells.Count;
                        poolCells.Add(cell);
                        poolPipes.Add(pipe);
                    }
                }

                used = new bool[poolPipes.Count];

                // Locked Starts first - their position is a given, a movable
                // Start then picks from whatever is left.
                starts.Sort((a, b) => b.IsLocked.CompareTo(a.IsLocked));
            }

            public bool Run()
            {
                if (starts.Count == 0) return false;

                RunPass(true, StrictNodeBudget);
                if (best != null) return true;

                RunPass(false, RelaxedNodeBudget);
                return false;
            }

            private void RunPass(bool strictPass, int nodeBudget)
            {
                strict = strictPass;
                budget = nodeBudget;
                nodes = 0;
                best = null;
                bestScore = -1;
                Track(0);
            }

            /// Builds track `t` (and, from its Goal, every later one).
            /// Returns true to stop the whole search.
            private bool Track(int t)
            {
                if (t == starts.Count)
                {
                    int score = poolPlaced + fixedCovered + triggerCovered;
                    if ((!strict || score == TotalRequired) && score > bestScore)
                    {
                        bestScore = score;
                        best = new Dictionary<Vector2Int, int>(assigned);
                    }
                    return bestScore == TotalRequired;
                }

                PathPipe start = starts[t];
                if (start.IsLocked) return Begin(t, start.Coord, -1);

                int startIndex = poolPipes.IndexOf(start);
                if (startIndex < 0) return false;

                // Its own cell first, then every other free movable cell.
                if (!assigned.ContainsKey(start.Coord) && Begin(t, start.Coord, startIndex)) return true;
                foreach (Vector2Int cell in poolCells)
                {
                    if (cell == start.Coord || assigned.ContainsKey(cell)) continue;
                    if (Begin(t, cell, startIndex)) return true;
                }
                return false;
            }

            private bool Begin(int t, Vector2Int cell, int startIndex)
            {
                if (startIndex >= 0) Place(cell, startIndex);
                onPath.Add(cell);

                bool stop = Step(t, cell, Direction.None);

                onPath.Remove(cell);
                if (startIndex >= 0) Unplace(cell, startIndex);
                return stop;
            }

            /// Returns true to stop the whole search (done or node budget
            /// used up).
            private bool Step(int t, Vector2Int cell, Direction entrySide)
            {
                if (++nodes > budget) return true;

                PathPipe pipe = PipeAt(cell);
                if (pipe.Role == PipeRole.Goal) return Track(t + 1);

                if (strict && t == starts.Count - 1 && !RemainingReachable(cell)) return false;

                Direction connections = pipe.Definition.Connections;
                foreach (Direction dir in OrderedDirections(cell))
                {
                    if (dir == entrySide || (connections & dir) == 0) continue;

                    Vector2Int next = cell + dir.ToGridOffset();
                    if (!area.Contains(next) || grid.IsBlocked(next) || onPath.Contains(next)) continue;

                    Direction need = dir.Opposite();
                    if (poolCellIndex.ContainsKey(next))
                    {
                        if (assigned.ContainsKey(next)) continue;

                        HashSet<PipeDefinition> tried = new HashSet<PipeDefinition>(); // equal cards are interchangeable
                        for (int i = 0; i < poolPipes.Count; i++)
                        {
                            PathPipe candidate = poolPipes[i];
                            if (used[i] || candidate == null || candidate.Definition == null) continue;
                            if (candidate.Role == PipeRole.Start || (candidate.Definition.Connections & need) == 0) continue;
                            if (!tried.Add(candidate.Definition)) continue;

                            Place(next, i);
                            poolPlaced++;
                            bool stop = Enter(t, next, need);
                            poolPlaced--;
                            Unplace(next, i);
                            if (stop) return true;
                        }
                    }
                    else
                    {
                        PathPipe fixedPipe = grid.GetPipe(next);
                        if (fixedPipe == null || fixedPipe.Definition == null || fixedPipe.Role == PipeRole.Start) continue;
                        if ((fixedPipe.Definition.Connections & need) == 0) continue;

                        fixedCovered++;
                        bool stop = Enter(t, next, need);
                        fixedCovered--;
                        if (stop) return true;
                    }
                }
                return false;
            }

            private bool Enter(int t, Vector2Int next, Direction entrySide)
            {
                bool plays = triggerCells.Contains(next) && PipeAt(next).Role == PipeRole.Normal;
                onPath.Add(next);
                if (plays) triggerCovered++;
                bool stop = Step(t, next, entrySide);
                if (plays) triggerCovered--;
                onPath.Remove(next);
                return stop;
            }

            /// Last-track pruning: from the track's current head, every
            /// locked card not yet on a track and every instrument cell not
            /// yet played must still be reachable, and enough empty movable
            /// cells for every unplaced card - through
            /// cells not used yet (pipe shapes ignored, so it's a necessary
            /// condition only).
            private bool RemainingReachable(Vector2Int head)
            {
                int fixedMissing = fixedRequired - fixedCovered;
                int poolMissing = poolRequired - poolPlaced;
                int triggerMissing = triggerCells.Count - triggerCovered;
                if (fixedMissing == 0 && poolMissing == 0 && triggerMissing == 0) return true;

                floodVisited.Clear();
                floodQueue.Clear();
                floodQueue.Enqueue(head);
                floodVisited.Add(head);
                int fixedFound = 0;
                int freeFound = 0;
                int triggerFound = 0;

                while (floodQueue.Count > 0)
                {
                    Vector2Int cell = floodQueue.Dequeue();
                    foreach (Direction dir in DirectionExtensions.All)
                    {
                        Vector2Int next = cell + dir.ToGridOffset();
                        if (floodVisited.Contains(next) || !area.Contains(next) || grid.IsBlocked(next) || onPath.Contains(next)) continue;

                        if (poolCellIndex.ContainsKey(next))
                        {
                            if (assigned.ContainsKey(next)) continue;
                            freeFound++;
                        }
                        else
                        {
                            PathPipe fixedPipe = grid.GetPipe(next);
                            if (fixedPipe == null || fixedPipe.Definition == null || fixedPipe.Role == PipeRole.Start) continue;
                            fixedFound++;
                        }

                        if (triggerCells.Contains(next)) triggerFound++;
                        floodVisited.Add(next);
                        floodQueue.Enqueue(next);
                    }
                }

                return fixedFound >= fixedMissing && freeFound >= poolMissing && triggerFound >= triggerMissing;
            }

            private void Place(Vector2Int cell, int poolIndex)
            {
                assigned[cell] = poolIndex;
                used[poolIndex] = true;
            }

            private void Unplace(Vector2Int cell, int poolIndex)
            {
                assigned.Remove(cell);
                used[poolIndex] = false;
            }

            private PathPipe PipeAt(Vector2Int cell)
            {
                if (poolCellIndex.ContainsKey(cell)) return assigned.TryGetValue(cell, out int index) ? poolPipes[index] : null;
                return grid.GetPipe(cell);
            }

            /// All four directions, the one leading closest to a fixed Goal
            /// first (a movable Goal gives no hint - plain order then).
            private Direction[] OrderedDirections(Vector2Int cell)
            {
                Direction[] dirs = new Direction[4];
                int[] distances = new int[4];
                for (int i = 0; i < 4; i++)
                {
                    dirs[i] = DirectionExtensions.All[i];
                    distances[i] = DistanceToGoal(cell + dirs[i].ToGridOffset());
                }

                // Insertion sort, stable for equal distances.
                for (int i = 1; i < 4; i++)
                {
                    Direction d = dirs[i];
                    int dist = distances[i];
                    int j = i - 1;
                    while (j >= 0 && distances[j] > dist)
                    {
                        dirs[j + 1] = dirs[j];
                        distances[j + 1] = distances[j];
                        j--;
                    }
                    dirs[j + 1] = d;
                    distances[j + 1] = dist;
                }
                return dirs;
            }

            private int DistanceToGoal(Vector2Int cell)
            {
                int bestDistance = 0;
                bool any = false;
                foreach (Vector2Int goal in fixedGoals)
                {
                    if (onPath.Contains(goal)) continue;
                    int distance = Mathf.Abs(goal.x - cell.x) + Mathf.Abs(goal.y - cell.y);
                    if (!any || distance < bestDistance) bestDistance = distance;
                    any = true;
                }
                return bestDistance;
            }

            /// Every movable cell gets a card (or null): the found tracks'
            /// placements, otherwise its own original card if still unused,
            /// otherwise any leftover - so cards off the track move as little
            /// as possible. Without any solution nothing moves.
            public void FillArrangement(Dictionary<Vector2Int, PathPipe> arrangement)
            {
                Dictionary<Vector2Int, int> placements = best ?? new Dictionary<Vector2Int, int>();
                bool[] taken = new bool[poolPipes.Count];
                foreach (int index in placements.Values) taken[index] = true;

                List<int> leftoverCells = new List<int>();
                for (int i = 0; i < poolCells.Count; i++)
                {
                    Vector2Int cell = poolCells[i];
                    if (placements.TryGetValue(cell, out int index))
                    {
                        arrangement[cell] = poolPipes[index];
                    }
                    else if (!taken[i])
                    {
                        taken[i] = true;
                        arrangement[cell] = poolPipes[i];
                    }
                    else
                    {
                        leftoverCells.Add(i);
                    }
                }

                int next = 0;
                foreach (int cellIndex in leftoverCells)
                {
                    while (next < taken.Length && taken[next]) next++;
                    if (next >= taken.Length) break;
                    taken[next] = true;
                    arrangement[poolCells[cellIndex]] = poolPipes[next];
                }
            }
        }
    }
}
