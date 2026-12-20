using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of the terrain-first authoring (ticket 0085, Phase
    /// 2b): TrackLayout (the rails, from the track system's rules) and
    /// BaseTerrainGenerator (the starting landscape adapted to them).
    /// Test level (5 x 3):
    ///
    ///   y=2  .  .  |  .  .      (2,2) = unused card -> preview rail
    ///   y=1  S  =  T  =  G      T = trigger, fall 0.2
    ///   y=0  .  .  .  .  .
    /// </summary>
    public class BaseTerrainTests
    {
        private const int W = 5, H = 3;
        private const float Cell = 1.2f, Eps = 1e-5f;

        private sealed class Trigger : ITriggerCellContent
        {
            public float FallHeight { get; set; }
            public InstrumentType Instrument { get; set; } = InstrumentType.Xylophone;
        }

        private static TrackSolverSettings Solver => new TrackSolverSettings
        {
            CellSize = Cell,
            GrooveRadius = 0.115f,
            NormalInclinationDegrees = 3f,
            MinBlockHeight = 0.05f,
            ShowInstrumentPads = false
        };

        private static TrackLayoutInput BuildInput(float fall = 0.2f, bool withTrigger = true, bool withUnusedCard = true)
        {
            TrackLayoutInput input = new TrackLayoutInput(W, H);
            void Card(int x, int y, Direction connections, PipeRole role = PipeRole.Normal)
            {
                input.Connections[y * W + x] = connections;
                input.Roles[y * W + x] = role;
            }

            Card(0, 1, Direction.Right, PipeRole.Start);
            Card(1, 1, Direction.Left | Direction.Right);
            Card(2, 1, Direction.Left | Direction.Right);
            Card(3, 1, Direction.Left | Direction.Right);
            Card(4, 1, Direction.Left, PipeRole.Goal);
            if (withUnusedCard) Card(2, 2, Direction.Up | Direction.Down);
            if (withTrigger) input.Triggers[1 * W + 2] = new Trigger { FallHeight = fall };
            for (int i = 0; i < W * H; i++) input.StartHeight[i] = 1f;
            return input;
        }

        private static BaseTerrainSettings Settings(float offset = -0.1f, float noise = 0.15f) => new BaseTerrainSettings
        {
            stepsPerCell = 8,
            landscapeOffset = offset,
            noiseAmplitude = noise
        };

        [Test]
        public void Layout_TrackComesFromTheSolver()
        {
            TrackLayoutInput input = BuildInput();
            TrackLayout layout = TrackLayout.Build(input, Solver);

            Assert.AreEqual(1, layout.Tracks.Count);
            List<Vector2Int> path = new List<Vector2Int> { new Vector2Int(0, 1), new Vector2Int(1, 1), new Vector2Int(2, 1), new Vector2Int(3, 1), new Vector2Int(4, 1) };
            List<TrackBlockSolution> expected = TrackConstraintSolver.SolvePath(path, 1f, c => input.Triggers[input.Index(c)], Solver);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.AreEqual(expected[i].Cell, layout.Tracks[0][i].Cell);
                Assert.AreEqual(expected[i].Height, layout.Tracks[0][i].Height, Eps);
                Assert.AreEqual(expected[i].Drop, layout.Tracks[0][i].Drop, Eps);
            }
            Assert.AreEqual(0.2f, layout.Tracks[0][2].FallHeight, Eps, "the trigger drop stays part of the track");

            Assert.IsTrue(layout.TryGetCell(new Vector2Int(2, 2), out TrackLayoutCell preview));
            Assert.IsTrue(preview.IsPreview);
            Assert.AreEqual(1f, preview.PreviewHeight, Eps, "unconnected card: its own start height");
            Assert.AreEqual(6, layout.RailCellCount);
        }

        [Test]
        public void BaseTerrain_IsPinnedExactlyToTheRails()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            BaseTerrainSettings settings = Settings();
            float[] heights = BaseTerrainGenerator.Generate(layout, settings, Cell, 1f);
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, settings, Cell);

            Assert.AreEqual(frame.SamplesX * frame.SamplesY, heights.Length);
            int pinned = 0;
            for (int k = 0; k < heights.Length; k++)
            {
                Assert.IsFalse(float.IsNaN(heights[k]) || float.IsInfinity(heights[k]), $"sample {k}");
                if (!frame.Pinned[k]) continue;
                Assert.AreEqual(frame.PinValue[k], heights[k], Eps, $"sample {k} sits on the rail top");
                pinned++;
            }
            Assert.Greater(pinned, 0);

            // Spot check against the solver directly: on the shoulder beside
            // the groove, in the middle of the sloped straight (1,1).
            TrackBlockSolution straight = layout.Tracks[0][1];
            int vx = 1 * 8 + 4, vy = 1 * 8 + 5; // cell center + 0.15 sideways - inside the corridor (0.115 + 0.08)
            float expected = TrackConstraintSolver.ShoulderHeightAt(straight, new Vector2(0f, 0.125f * Cell), Solver, closedEnd: false);
            Assert.AreEqual(expected, heights[vy * frame.SamplesX + vx], Eps);
        }

        [Test]
        public void TrackCell_IsLandscapeOutsideTheCorridor()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            BaseTerrainSettings settings = Settings();
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, settings, Cell);
            int Index(int vx, int vy) => vy * frame.SamplesX + vx;

            // Straight (1,1): the groove and its shoulders are fixed ...
            Assert.IsTrue(frame.Pinned[Index(12, 12)], "groove centerline");
            Assert.IsTrue(frame.Pinned[Index(12, 13)], "shoulder, 0.15 from the centerline");
            // ... the rest of the cell is landscape (0.3 from the centerline).
            Assert.IsFalse(frame.Pinned[Index(12, 14)], "beyond the corridor");
            Assert.IsFalse(frame.Pinned[Index(12, 10)], "beyond the corridor, other side");
            // A preview card stays a whole flat block.
            Assert.IsTrue(frame.Pinned[Index(2 * 8 + 1, 2 * 8 + 7)], "preview card");
            // Start (0,1) is closed at its entry: around the cell center only.
            Assert.IsFalse(frame.Pinned[Index(1, 12)], "closed half of the Start, away from the groove end");
        }

        [Test]
        public void BaseTerrain_IsSmoothWithoutNoise()
        {
            // One continuous track only: where two rails of different height
            // touch (the unused card at (2,2) sits lower than the track beside
            // it), the lower one pins the shared edge and the higher one's side
            // wall closes the gap - a real step by design, not a fill artifact.
            TrackLayout layout = TrackLayout.Build(BuildInput(withTrigger: false, withUnusedCard: false), Solver);
            BaseTerrainSettings settings = Settings(offset: 0f, noise: 0f);
            float[] heights = BaseTerrainGenerator.Generate(layout, settings, Cell, 1f);
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, settings, Cell);

            float largest = 0f;
            for (int vy = 0; vy < frame.SamplesY; vy++)
            {
                for (int vx = 0; vx < frame.SamplesX; vx++)
                {
                    int k = vy * frame.SamplesX + vx;
                    if (vx + 1 < frame.SamplesX && !(frame.Pinned[k] && frame.Pinned[k + 1])) largest = Mathf.Max(largest, Mathf.Abs(heights[k] - heights[k + 1]));
                    if (vy + 1 < frame.SamplesY && !(frame.Pinned[k] && frame.Pinned[k + frame.SamplesX])) largest = Mathf.Max(largest, Mathf.Abs(heights[k] - heights[k + frame.SamplesX]));
                }
            }
            Assert.Less(largest, 0.02f, "no steps between neighbouring samples");
        }

        [Test]
        public void ProtectedCorridor_IgnoresLandscapeSettings()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            float[] plain = BaseTerrainGenerator.Generate(layout, Settings(offset: 0f, noise: 0f), Cell, 1f);
            float[] wild = BaseTerrainGenerator.Generate(layout, Settings(offset: -0.6f, noise: 0.5f), Cell, 1f);
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, Settings(), Cell);
            BaseTerrainSettings settings = Settings();

            bool anyOpen = false;
            for (int k = 0; k < plain.Length; k++)
            {
                if (frame.RailDistance[k] <= settings.protectionMargin) Assert.AreEqual(plain[k], wild[k], Eps, $"protected sample {k}");
                else if (Mathf.Abs(plain[k] - wild[k]) > 0.05f) anyOpen = true;
            }
            Assert.IsTrue(anyOpen, "the free landscape does follow the settings");
        }

        [Test]
        public void BaseTerrain_IsDeterministic()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            float[] a = BaseTerrainGenerator.Generate(layout, Settings(), Cell, 1f);
            float[] b = BaseTerrainGenerator.Generate(layout, Settings(), Cell, 1f);
            CollectionAssert.AreEqual(a, b);
        }

        [Test]
        public void Fingerprint_TracksTheTrack()
        {
            string original = TrackLayout.Build(BuildInput(), Solver).ComputeFingerprint();
            Assert.AreEqual(original, TrackLayout.Build(BuildInput(), Solver).ComputeFingerprint());
            Assert.AreNotEqual(original, TrackLayout.Build(BuildInput(fall: 0.3f), Solver).ComputeFingerprint(), "a different trigger fall moves the rails");
        }

        // --- Grid cut (Phase 4) ---

        private const int EdgeSamples = 8 * 3 + 1;

        private static TerrainAuthoringData Authored(TrackLayout layout)
        {
            BaseTerrainSettings settings = Settings();
            TerrainAuthoringData data = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            data.Settings.railShoulderWidth = settings.railShoulderWidth;
            data.Assign(W, H, settings.Steps, Cell, BaseTerrainGenerator.Generate(layout, settings, Cell, 1f), layout.ComputeFingerprint());
            return data;
        }

        [Test]
        public void Cut_OnlyTheTriggerFallIsAStep()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                TerrainCellInfo[] cells = TerrainCut.DescribeAll(data, layout, EdgeSamples);
                List<TerrainCutStep> steps = TerrainCut.FindSteps(cells, W, H);
                Assert.AreEqual(1, steps.Count, "every other shared edge is seamless");
                Assert.AreEqual(new Vector2Int(1, 1), steps[0].A);
                Assert.AreEqual(new Vector2Int(2, 1), steps[0].B);
                Assert.AreEqual(0.2f, steps[0].Height, 0.01f, "the step is the trigger fall");
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void Cut_WithoutTriggerIsSeamless()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(withTrigger: false), Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                TerrainCellInfo[] cells = TerrainCut.DescribeAll(data, layout, EdgeSamples);
                Assert.AreEqual(0, TerrainCut.FindSteps(cells, W, H).Count);
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void Cut_DescribesEveryBlock()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                TerrainCellInfo[] cells = TerrainCut.DescribeAll(data, layout, EdgeSamples);
                Assert.AreEqual(W * H, cells.Length);

                TerrainCellInfo trigger = cells[1 * W + 2];
                Assert.AreEqual(TerrainCellKind.Track, trigger.Kind);
                Assert.AreEqual("1-3", trigger.TrackBlockId, "track 1, third block");
                Assert.AreEqual(BlockType.Trigger, trigger.Block.Type);
                Assert.Less(trigger.MinHeight, trigger.MaxHeight, "the groove dips below the shoulder");

                Assert.AreEqual(TerrainCellKind.PreviewCard, cells[2 * W + 2].Kind);
                Assert.AreEqual(TerrainCellKind.Landscape, cells[0].Kind);
                Assert.IsNull(cells[0].TrackBlockId);
                foreach (TerrainCellInfo info in cells)
                    foreach (float[] profile in info.EdgeProfiles) Assert.AreEqual(EdgeSamples, profile.Length);
            }
            finally { Object.DestroyImmediate(data); }
        }

        // ---- Phase 5: cutting the authored terrain into puzzle blocks ----

        private static readonly RectInt All = new RectInt(0, 0, W, H);

        /// The puzzle view of BuildInput: same cards, trigger and start height.
        private static (TerrainPuzzleContext context, TerrainCellPipe[] pipes) PuzzleLevel(float fall = 0.2f)
        {
            TerrainPuzzleContext context = new TerrainPuzzleContext(W, H, false);
            TerrainCellPipe[] pipes = new TerrainCellPipe[W * H];
            TrackLayoutInput input = BuildInput(fall);
            for (int i = 0; i < W * H; i++)
            {
                context.StartHeight[i] = 1f;
                if (input.Connections[i] != Direction.None)
                    pipes[i] = new TerrainCellPipe(null, true, input.Connections[i], input.Roles[i], false);
            }
            context.TriggerFall[1 * W + 2] = fall;
            context.HasTrigger[1 * W + 2] = true;
            return (context, pipes);
        }

        private static TerrainPuzzleData Cut(TerrainAuthoringData data, TrackLayout layout, TerrainPuzzleContext context, TerrainCellPipe[] pipes)
        {
            AuthoredTerrainSlicer.Result result = AuthoredTerrainSlicer.Slice(data, layout, context, pipes);
            Assert.IsTrue(result.Success, result.Error);
            TerrainPuzzleData puzzle = new TerrainPuzzleData();
            puzzle.Assign(W, H, result.Blocks, result.Placement, Mathf.Min(new TerrainGenerationSettings().minTrackHeight, result.LowestTrackLevel));
            puzzle.SetAuthoredSource(data.ComputeHeightsHash(), Solver.NormalInclinationDegrees, Cell);
            return puzzle;
        }

        [Test]
        public void Blocks_RebuildTheAuthoredTerrainExactly()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
                TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);
                int steps = data.StepsPerCell;
                Assert.AreEqual(W * H, puzzle.Blocks.Count, "one block per cell");
                Assert.IsTrue(puzzle.FromAuthoredTerrain);

                for (int index = 0; index < W * H; index++)
                {
                    TerrainBlockData block = puzzle.GetBlock(puzzle.Placement[index]);
                    Vector2Int cell = new Vector2Int(index % W, index / W);
                    Assert.AreEqual(cell, block.OriginalCell);
                    Assert.AreEqual(steps + 1, block.Resolution);
                    for (int j = 0; j <= steps; j++)
                        for (int i = 0; i <= steps; i++)
                        {
                            float authored = data.Heights[(cell.y * steps + j) * data.SamplesX + cell.x * steps + i];
                            float rebuilt = block.ReferenceHeight + block.GetHeight(i, j) + Solver.GrooveRadius;
                            Assert.AreEqual(authored, rebuilt, 1e-4f, $"cell {cell}, sample ({i},{j})");
                        }
                }
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void Blocks_OriginalArrangementIsFunctionalAndSeamless()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
                TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

                TerrainArrangementEvaluation evaluation = TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement());
                Assert.AreEqual(1, evaluation.Tracks.Count);
                Assert.IsTrue(evaluation.IsFunctional(All), evaluation.Tracks[0].Problem);
                Assert.IsEmpty(evaluation.Seams, "the original arrangement rebuilds the terrain without seams");
                Assert.IsTrue(evaluation.IsPerfect(All));

                // The validator's chain (track system rules incl. the 3° slope
                // and the trigger fall) lands every block at its cut height.
                for (int index = 0; index < W * H; index++)
                {
                    TerrainBlockData block = puzzle.GetBlock(puzzle.Placement[index]);
                    Assert.AreEqual(block.ReferenceHeight, evaluation.PlacedReference[index], 1e-4f, $"cell {index}");
                }
                IReadOnlyList<TrackBlockSolution> track = layout.Tracks[0];
                for (int i = 0; i < track.Count; i++)
                    Assert.AreEqual(track[i].EntryY, evaluation.PlacedReference[context.Index(track[i].Cell)], 1e-4f, $"track block {i + 1}: groove floor at the entry");
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void Blocks_KeepTrackAndFeatureInfo()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
                TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);
                TerrainBlockData At(int x, int y) => puzzle.GetBlock(puzzle.Placement[y * W + x]);
                int steps = data.StepsPerCell;

                TerrainBlockData start = At(0, 1);
                Assert.IsTrue(start.OnOriginalPath);
                Assert.AreEqual(Direction.None, start.OriginalEntrySide);
                Assert.AreEqual(Direction.Right, start.OriginalExitSide);
                Assert.AreEqual(PipeRole.Start, start.Role);

                TerrainBlockData trigger = At(2, 1);
                Assert.IsTrue(trigger.OnOriginalPath);
                Assert.AreEqual(Direction.Left, trigger.OriginalEntrySide);
                Assert.AreEqual(Direction.Right, trigger.OriginalExitSide);
                Assert.AreEqual(0, trigger.DropSteps, "the block carries no drop of its own");
                Assert.AreEqual(0f, trigger.TrackSideHeight(Direction.Left), Eps);
                Assert.AreEqual(0f, trigger.TrackSideHeight(Direction.Right), Eps);

                TerrainBlockData unused = At(2, 2);
                Assert.IsTrue(unused.HasTrack);
                Assert.IsFalse(unused.OnOriginalPath);

                TerrainBlockData empty = At(0, 0);
                Assert.AreEqual(TerrainBlockKind.EmptyCard, empty.Kind);
                Assert.IsFalse(empty.HasTrack);

                // Features: the rail corridor is Track, the rest Ground.
                TerrainBlockData straight = At(1, 1);
                Assert.AreEqual(TerrainFeature.Track, straight.GetFeature(steps / 2, steps / 2), "groove centerline");
                Assert.AreEqual(TerrainFeature.Ground, straight.GetFeature(steps / 2, steps), "cell edge beyond the corridor");
                Assert.AreEqual(TerrainFeature.Ground, empty.GetFeature(steps / 2, steps / 2));

                // Edge profiles: one sample per lattice step along each side.
                foreach (Direction side in DirectionExtensions.All)
                    Assert.AreEqual(steps + 1, straight.GetEdgeProfile(side).Heights.Length, side.ToString());
            }
            finally { Object.DestroyImmediate(data); }
        }

        [Test]
        public void Blocks_NeedACompleteTrack()
        {
            TrackLayoutInput input = BuildInput();
            input.Connections[1 * W + 4] = Direction.None; // no Goal
            input.Roles[1 * W + 4] = PipeRole.Normal;
            TrackLayout layout = TrackLayout.Build(input, Solver);
            TerrainAuthoringData data = Authored(layout);
            try
            {
                (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
                pipes[1 * W + 4] = TerrainCellPipe.None;
                AuthoredTerrainSlicer.Result result = AuthoredTerrainSlicer.Slice(data, layout, context, pipes);
                Assert.IsFalse(result.Success);
                Assert.IsNotEmpty(result.Error);
            }
            finally { Object.DestroyImmediate(data); }
        }
    }
}
