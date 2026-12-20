using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// One Start's track in an arrangement of terrain blocks (see
    /// TerrainCompatibilityValidator.Evaluate).
    /// </summary>
    public sealed class TerrainTrackEvaluation
    {
        public Vector2Int Start;
        public RectInt Area;
        public PathValidationResult Trace;
        public bool HeightsValid;
        public string Problem;        // first reason the track doesn't work, null if it does
        public Vector2Int ProblemCell;

        public bool GoalReached => Trace.GoalReached;
        public IReadOnlyList<Vector2Int> Path => Trace.OrderedPath;

        /// Functional: Start connects to a Goal AND the marble can actually
        /// roll it - never uphill, never below the floor.
        public bool IsFunctional => GoalReached && HeightsValid;
    }

    /// <summary>
    /// A visible break between two neighbouring blocks: their terrain edges
    /// don't meet at the same height, or a feature (river, lake, ...) stops.
    /// </summary>
    public readonly struct TerrainSeam
    {
        public readonly Vector2Int CellA;
        public readonly Vector2Int CellB;
        public readonly Direction SideOfA;
        public readonly float MaxHeightGap;
        public readonly int FeatureMismatches;

        public TerrainSeam(Vector2Int cellA, Vector2Int cellB, Direction sideOfA, float maxHeightGap, int featureMismatches)
        {
            CellA = cellA;
            CellB = cellB;
            SideOfA = sideOfA;
            MaxHeightGap = maxHeightGap;
            FeatureMismatches = featureMismatches;
        }

        public override string ToString() =>
            $"{CellA}|{CellB}: Höhensprung {MaxHeightGap:0.###}, {FeatureMismatches} unpassende Kantenpunkt(e)";
    }

    /// <summary>
    /// A whole arrangement of terrain blocks, evaluated: every track, the
    /// absolute height each placed block ends up at, and every seam.
    /// </summary>
    public sealed class TerrainArrangementEvaluation
    {
        public int[] Placement;
        public float[] PlacedReference;   // absolute reference height of the block on each cell, NaN = no block
        public readonly List<TerrainTrackEvaluation> Tracks = new List<TerrainTrackEvaluation>();
        public readonly List<TerrainSeam> Seams = new List<TerrainSeam>();

        private TerrainPuzzleData data;
        private TerrainPuzzleContext context;

        internal void Bind(TerrainPuzzleData puzzle, TerrainPuzzleContext ctx)
        {
            data = puzzle;
            context = ctx;
        }

        /// Every track starting in `area` works (and there is at least one).
        public bool IsFunctional(RectInt area)
        {
            bool any = false;
            foreach (TerrainTrackEvaluation track in Tracks)
            {
                if (!area.Contains(track.Start)) continue;
                if (!track.IsFunctional) return false;
                any = true;
            }
            return any;
        }

        /// Every block in `area` lies on the cell it was cut from - and no
        /// block lies where the original had none (15-Puzzle free slot).
        public bool IsOriginalPlacement(RectInt area)
        {
            int[] original = data.GetOriginalPlacement();
            for (int y = area.yMin; y < area.yMax; y++)
            {
                for (int x = area.xMin; x < area.xMax; x++)
                {
                    Vector2Int cell = new Vector2Int(x, y);
                    if (!context.InBounds(cell)) continue;
                    TerrainBlockData block = data.GetBlock(Placement[context.Index(cell)]);
                    if (block == null)
                    {
                        if (original[context.Index(cell)] != TerrainPuzzleData.NoBlock) return false;
                        continue;
                    }
                    if (block.OriginalCell != cell) return false;
                }
            }
            return true;
        }

        /// No seam touches `area`.
        public bool IsSeamless(RectInt area)
        {
            foreach (TerrainSeam seam in Seams)
                if (area.Contains(seam.CellA) || area.Contains(seam.CellB)) return false;
            return true;
        }

        /// The exact intended landscape: original placement, every edge
        /// continuous, every track working.
        public bool IsPerfect(RectInt area) => IsOriginalPlacement(area) && IsSeamless(area) && IsFunctional(area);
    }

    /// <summary>
    /// Phase 3 of the terrain puzzle: decides whether terrain blocks fit
    /// together - kept as two separate questions on purpose:
    ///
    /// FUNCTIONAL - can the marble roll it? Pipe openings must meet (the
    /// game's own path walk, GridPathTracer), and along the path the
    /// track must never go uphill or below the floor. A block's absolute
    /// height is NOT fixed: it hangs off the previous block's exit (minus a
    /// music trigger's fall on that cell), so any block with the same
    /// openings and the same relative drop can take the same place, no
    /// matter what its terrain looks like (AreFunctionallyEquivalent).
    ///
    /// VISUAL - does the landscape continue? Two neighbours' edge profiles
    /// must meet at the same absolute height and carry the same features
    /// (CompareEdges). Only the original arrangement guarantees this
    /// everywhere; it's what the third star is about.
    ///
    /// Pure logic over plain data - works on the editor's LevelData
    /// snapshot and on the runtime grid alike.
    /// </summary>
    public static class TerrainCompatibilityValidator
    {
        public const float HeightTolerance = 1e-3f;

        /// Pipe openings meet: `a` opens towards `b` and `b` opens back.
        public static bool CanConnect(TerrainBlockData a, Direction sideOfA, TerrainBlockData b)
        {
            if (a == null || b == null) return false;
            return (a.Connections & sideOfA) != 0 && (b.Connections & sideOfA.Opposite()) != 0;
        }

        /// The marble may enter through entrySide and leave through
        /// exitSide: both are openings and the groove doesn't rise.
        public static bool IsTraversable(TerrainBlockData block, Direction entrySide, Direction exitSide, out float delta)
        {
            if (block == null || !block.TryGetTrackDelta(entrySide, exitSide, out delta))
            {
                delta = 0f;
                return false;
            }
            return delta <= HeightTolerance;
        }

        /// Same functional role: same openings, same role, same relative
        /// groove height at every opening - the blocks are interchangeable
        /// for the first star even if their terrain differs completely.
        public static bool AreFunctionallyEquivalent(TerrainBlockData a, TerrainBlockData b)
        {
            if (a == null || b == null) return false;
            if (a.Connections != b.Connections || a.Role != b.Role) return false;
            foreach (Direction side in DirectionExtensions.All)
            {
                if ((a.Connections & side) == 0) continue;
                if (Mathf.Abs(a.TrackSideHeight(side) - b.TrackSideHeight(side)) > HeightTolerance) return false;
            }
            return true;
        }

        /// How well `a`'s edge on sideOfA meets `b`'s opposite edge, given
        /// the absolute reference height each is placed at. True if the
        /// terrain continues seamlessly (no height gap, same features).
        public static bool CompareEdges(TerrainBlockData a, float referenceA, TerrainBlockData b, float referenceB, Direction sideOfA,
            out float maxHeightGap, out int featureMismatches)
        {
            TerrainEdgeProfile edgeA = a.GetEdgeProfile(sideOfA);
            TerrainEdgeProfile edgeB = b.GetEdgeProfile(sideOfA.Opposite());
            maxHeightGap = 0f;
            featureMismatches = 0;

            int count = Mathf.Min(edgeA.Heights.Length, edgeB.Heights.Length);
            if (edgeA.Heights.Length != edgeB.Heights.Length) featureMismatches += Mathf.Abs(edgeA.Heights.Length - edgeB.Heights.Length);

            for (int k = 0; k < count; k++)
            {
                float gap = Mathf.Abs(referenceA + edgeA.Heights[k] - (referenceB + edgeB.Heights[k]));
                if (gap > maxHeightGap) maxHeightGap = gap;
                if (edgeA.Features[k] != edgeB.Features[k]) featureMismatches++;
            }
            return maxHeightGap <= HeightTolerance && featureMismatches == 0;
        }

        /// Evaluates one arrangement (block id per cell, see
        /// TerrainPuzzleData.Placement): every Start's track - path walk
        /// plus the height chain - then the absolute height of every
        /// placed block and every seam between neighbours.
        public static TerrainArrangementEvaluation Evaluate(TerrainPuzzleData data, TerrainPuzzleContext context, int[] placement)
        {
            TerrainArrangementEvaluation evaluation = new TerrainArrangementEvaluation { Placement = placement, PlacedReference = new float[context.CellCount] };
            evaluation.Bind(data, context);

            // Blocks off every track keep their original height.
            for (int index = 0; index < context.CellCount; index++)
            {
                TerrainBlockData block = data.GetBlock(placement[index]);
                evaluation.PlacedReference[index] = block != null ? block.ReferenceHeight : float.NaN;
            }

            TerrainCellPipe[] pipes = PipesOf(data, context, placement);
            foreach (Vector2Int start in TerrainPuzzlePaths.FindStarts(context, pipes))
            {
                TerrainTrackEvaluation track = new TerrainTrackEvaluation
                {
                    Start = start,
                    Area = context.GetOwnArea(start),
                    Trace = TerrainPuzzlePaths.TracePath(context, pipes, start)
                };

                if (!track.GoalReached)
                {
                    track.Problem = "Der Start ist mit keinem Ziel verbunden.";
                    track.ProblemCell = start;
                }
                else
                {
                    track.HeightsValid = ChainHeights(data, context, placement, track, evaluation.PlacedReference);
                }
                evaluation.Tracks.Add(track);
            }

            CollectSeams(data, context, placement, evaluation);
            return evaluation;
        }

        /// The marble's walk down one path: every block hangs off the
        /// previous one's exit (minus the cell's trigger fall), must not
        /// rise between its entry and exit side and must stay above the
        /// floor. Writes each path block's resulting absolute reference.
        private static bool ChainHeights(TerrainPuzzleData data, TerrainPuzzleContext context, int[] placement,
            TerrainTrackEvaluation track, float[] placedReference)
        {
            IReadOnlyList<Vector2Int> path = track.Path;
            float floor = data.MinTrackHeight - HeightTolerance;
            float previousExit = context.StartHeight[context.Index(path[0])];
            bool valid = true;

            for (int i = 0; i < path.Count; i++)
            {
                Vector2Int cell = path[i];
                int index = context.Index(cell);
                TerrainBlockData block = data.GetBlock(placement[index]);
                Direction entrySide = i > 0 ? GridPathTracer.DirectionBetween(path[i - 1], cell).Opposite() : Direction.None;
                Direction exitSide = i < path.Count - 1 ? GridPathTracer.DirectionBetween(cell, path[i + 1]) : Direction.None;

                float entryLevel = previousExit - TerrainPuzzlePaths.FallAt(context, cell, i, path.Count);
                float entryRelative = entrySide != Direction.None ? block.TrackSideHeight(entrySide) : 0f;
                float reference = entryLevel - entryRelative;
                placedReference[index] = reference;

                if (entryLevel < floor && valid)
                {
                    valid = false;
                    track.Problem = $"Die Rille auf {cell} läge unter dem Boden ({entryLevel:0.###}).";
                    track.ProblemCell = cell;
                }

                if (exitSide == Direction.None) continue;

                if (entrySide != Direction.None && !IsTraversable(block, entrySide, exitSide, out float delta) && valid)
                {
                    valid = false;
                    track.Problem = $"Block {block.BlockId} auf {cell} müsste bergauf rollen (+{delta:0.###}).";
                    track.ProblemCell = cell;
                }

                // The track system's own slope (straight Normal blocks only,
                // see TrackConstraintSolver.SurfaceInclination): part of the
                // track, not of the block - it follows the travel direction.
                bool straightNormal = i > 0 && !context.HasTrigger[index] && entrySide == exitSide.Opposite();
                float slope = straightNormal ? data.StraightTrackDrop : 0f;

                previousExit = reference + block.TrackSideHeight(exitSide) - slope;
                if (previousExit < floor && valid)
                {
                    valid = false;
                    track.Problem = $"Die Rille auf {cell} läge unter dem Boden ({previousExit:0.###}).";
                    track.ProblemCell = cell;
                }
            }

            return valid;
        }

        private static void CollectSeams(TerrainPuzzleData data, TerrainPuzzleContext context, int[] placement, TerrainArrangementEvaluation evaluation)
        {
            for (int y = 0; y < context.Height; y++)
            {
                for (int x = 0; x < context.Width; x++)
                {
                    Vector2Int cell = new Vector2Int(x, y);
                    TerrainBlockData a = data.GetBlock(placement[context.Index(cell)]);
                    if (a == null) continue;

                    foreach (Direction side in new[] { Direction.Right, Direction.Up })
                    {
                        Vector2Int neighbour = cell + side.ToGridOffset();
                        if (!context.InBounds(neighbour)) continue;
                        TerrainBlockData b = data.GetBlock(placement[context.Index(neighbour)]);
                        if (b == null) continue;

                        if (CompareEdges(a, evaluation.PlacedReference[context.Index(cell)], b, evaluation.PlacedReference[context.Index(neighbour)], side,
                                out float gap, out int mismatches)) continue;
                        evaluation.Seams.Add(new TerrainSeam(cell, neighbour, side, gap, mismatches));
                    }
                }
            }
        }

        /// The pipe layer an arrangement amounts to - each cell carries the
        /// card of the block lying on it.
        public static TerrainCellPipe[] PipesOf(TerrainPuzzleData data, TerrainPuzzleContext context, int[] placement)
        {
            TerrainCellPipe[] pipes = new TerrainCellPipe[context.CellCount];
            for (int index = 0; index < context.CellCount; index++)
            {
                TerrainBlockData block = data.GetBlock(placement[index]);
                pipes[index] = block != null && block.Kind == TerrainBlockKind.Card
                    ? new TerrainCellPipe(block.Pipe, true, block.Connections, block.Role, block.IsFixed)
                    : TerrainCellPipe.None;
            }
            return pipes;
        }

        /// Groups of movable blocks that are functionally interchangeable
        /// (see AreFunctionallyEquivalent) - only groups of 2+ are returned.
        public static List<List<TerrainBlockData>> FindEquivalentGroups(TerrainPuzzleData data)
        {
            List<List<TerrainBlockData>> groups = new List<List<TerrainBlockData>>();
            foreach (TerrainBlockData block in data.Blocks)
            {
                if (block.IsFixed || block.Kind != TerrainBlockKind.Card) continue;
                List<TerrainBlockData> group = groups.Find(g => AreFunctionallyEquivalent(g[0], block));
                if (group != null) group.Add(block);
                else groups.Add(new List<TerrainBlockData> { block });
            }
            groups.RemoveAll(g => g.Count < 2);
            return groups;
        }

        public readonly struct AlternativeArrangement
        {
            public readonly int BlockA;
            public readonly int BlockB;
            public readonly TerrainArrangementEvaluation Evaluation;

            public AlternativeArrangement(int blockA, int blockB, TerrainArrangementEvaluation evaluation)
            {
                BlockA = blockA;
                BlockB = blockB;
                Evaluation = evaluation;
            }
        }

        /// Arrangements one swap away from the original that still work
        /// functionally in `area` but aren't the original - proof that a
        /// level has more than one functional solution. Only swaps two
        /// movable blocks of the same area, both off/on the track alike.
        public static List<AlternativeArrangement> FindAlternativeArrangements(TerrainPuzzleData data, TerrainPuzzleContext context, RectInt area, int maxResults)
        {
            List<AlternativeArrangement> results = new List<AlternativeArrangement>();
            int[] original = data.GetOriginalPlacement();
            List<int> movableCells = new List<int>();
            for (int index = 0; index < context.CellCount; index++)
            {
                TerrainBlockData block = data.GetBlock(original[index]);
                if (block != null && !block.IsFixed && area.Contains(context.Cell(index))) movableCells.Add(index);
            }

            for (int a = 0; a < movableCells.Count && results.Count < maxResults; a++)
            {
                for (int b = a + 1; b < movableCells.Count && results.Count < maxResults; b++)
                {
                    int[] candidate = (int[])original.Clone();
                    (candidate[movableCells[a]], candidate[movableCells[b]]) = (candidate[movableCells[b]], candidate[movableCells[a]]);
                    TerrainArrangementEvaluation evaluation = Evaluate(data, context, candidate);
                    if (!evaluation.IsFunctional(area) || evaluation.IsOriginalPlacement(area)) continue;
                    results.Add(new AlternativeArrangement(original[movableCells[a]], original[movableCells[b]], evaluation));
                }
            }
            return results;
        }
    }
}
