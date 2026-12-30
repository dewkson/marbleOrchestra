using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of features in terrain blocks (ticket 0090, Phase 4):
    /// the cut copies every feature into the block of its cell, rivers carve
    /// the blocks and become pieces that join at the block borders, placed
    /// features travel with their block and are back in place in the
    /// original arrangement, changed features make the cut stale, the
    /// snapshot survives saving. Phase 5: the TerrainFeatureValidator (cut
    /// and arrangement), the Star 3 hint, the river bed band and the effect
    /// extension points.
    /// Level (5 x 3, like BaseTerrainTests):
    ///
    ///   y=2  .  .  |  .  .      (2,2) = unused card -> preview rail
    ///   y=1  S  =  T  =  G      T = trigger, fall 0.2
    ///   y=0  .  .  .  .  .      the river runs along this row
    /// </summary>
    public class TerrainBlockFeatureTests
    {
        private const int W = 5, H = 3;
        private const float Cell = 1.2f;

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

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

        private static TrackLayoutInput BuildInput()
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
            Card(2, 2, Direction.Up | Direction.Down);
            input.Triggers[1 * W + 2] = new Trigger { FallHeight = 0.2f };
            for (int i = 0; i < W * H; i++) input.StartHeight[i] = 1f;
            return input;
        }

        private TerrainAuthoringData Authored(TrackLayout layout)
        {
            BaseTerrainSettings settings = new BaseTerrainSettings { stepsPerCell = 8, landscapeOffset = -0.1f, noiseAmplitude = 0.15f };
            TerrainAuthoringData data = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            created.Add(data);
            data.Settings.railShoulderWidth = settings.railShoulderWidth;
            data.Assign(W, H, settings.Steps, Cell, BaseTerrainGenerator.Generate(layout, settings, Cell, 1f), layout.ComputeFingerprint());
            return data;
        }

        private static (TerrainPuzzleContext context, TerrainCellPipe[] pipes) PuzzleLevel(bool fifteenPuzzle = false)
        {
            TerrainPuzzleContext context = new TerrainPuzzleContext(W, H, fifteenPuzzle);
            TerrainCellPipe[] pipes = new TerrainCellPipe[W * H];
            TrackLayoutInput input = BuildInput();
            for (int i = 0; i < W * H; i++)
            {
                context.StartHeight[i] = 1f;
                if (input.Connections[i] != Direction.None)
                    pipes[i] = new TerrainCellPipe(null, true, input.Connections[i], input.Roles[i], false);
            }
            context.TriggerFall[1 * W + 2] = 0.2f;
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
            puzzle.SetFeatureSource(data.Features.ComputeHash());
            return puzzle;
        }

        private TerrainFeatureDefinition Definition(string typeId, TerrainFeatureKind kind)
        {
            TerrainFeatureDefinition d = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
            d.Configure(typeId, typeId, kind, TerrainFeaturePlaceholderShape.Tree, Color.green);
            created.Add(d);
            return d;
        }

        /// A river along row y = 0, from the left border of cell 0 to the right border of cell 4.
        private TerrainPathFeature RowRiver(TerrainAuthoringData data)
        {
            TerrainPathFeature river = data.Features.AddPath(Definition("river", TerrainFeatureKind.Path));
            river.AddPoint(new Vector2(-0.3f, 0f));
            river.AddPoint(new Vector2(2.4f, 0.1f));
            river.AddPoint(new Vector2(5.1f, 0f));
            return river;
        }

        private static TerrainBlockData BlockFrom(TerrainPuzzleData puzzle, Vector2Int originalCell)
        {
            foreach (TerrainBlockData block in puzzle.Blocks)
                if (block.OriginalCell == originalCell) return block;
            return null;
        }

        private static int[] Swapped(TerrainPuzzleData puzzle, int a, int b)
        {
            int[] placement = puzzle.GetOriginalPlacement();
            (placement[a], placement[b]) = (placement[b], placement[a]);
            return placement;
        }

        [Test]
        public void Cut_CopiesEveryFeatureIntoTheBlockOfItsCell()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            TerrainFeatureDefinition tree = Definition("tree", TerrainFeatureKind.Local);
            TerrainFeatureInstance a = data.Features.AddAt(tree, new Vector2Int(0, 0), new Vector2(0.1f, 0.2f));
            TerrainFeatureInstance b = data.Features.AddAt(tree, new Vector2Int(3, 2), new Vector2(-0.2f, 0.05f));
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();

            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

            int total = 0;
            foreach (TerrainBlockData block in puzzle.Blocks) total += block.FeatureSnapshot.Instances.Count;
            Assert.AreEqual(2, total, "every feature in exactly one block");

            TerrainFeatureInstance copy = BlockFrom(puzzle, new Vector2Int(0, 0)).FeatureSnapshot.Instances[0];
            Assert.AreEqual(a.Id, copy.Id, "the copy keeps its id");
            Assert.AreEqual(new Vector2Int(0, 0), copy.OriginalCell);
            Assert.AreEqual(a.LocalPosition, copy.LocalPosition);
            Assert.AreSame(tree, copy.Definition, "the definition stays a direct asset reference");
            Assert.AreEqual(b.Id, BlockFrom(puzzle, new Vector2Int(3, 2)).FeatureSnapshot.Instances[0].Id);
            Assert.AreEqual(Cell, BlockFrom(puzzle, new Vector2Int(0, 0)).FeatureSnapshot.CellSize);

            Assert.IsTrue(data.Features.Move(a.Id, TerrainFeatureSpace.From(data), new Vector2(1.2f, 0f)));
            Assert.AreEqual(new Vector2Int(0, 0), copy.OriginalCell, "a snapshot: later edits don't reach the block");
            Assert.AreNotSame(a, copy);
        }

        [Test]
        public void Cut_RiverCarvesTheBlocks_HeightmapStaysUntouched()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            RowRiver(data);
            string heightsBefore = data.ComputeHeightsHash();
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();

            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

            Assert.AreEqual(heightsBefore, data.ComputeHeightsHash(), "the authored heightmap is not changed");
            TerrainBlockData middle = BlockFrom(puzzle, new Vector2Int(2, 0));
            int steps = data.StepsPerCell, c = steps / 2;
            float authored = data.Heights[data.SampleIndex(2 * steps + c, c)];
            float cut = middle.ReferenceHeight + middle.GetHeight(c, c) + Solver.GrooveRadius;
            Assert.Less(cut, authored - 0.05f, "the block carries the river bed");

            bool river = false;
            for (int j = 0; j <= steps; j++)
                for (int i = 0; i <= steps; i++) river |= middle.GetFeature(i, j) == TerrainFeature.River;
            Assert.IsTrue(river, "river samples are marked");
            Assert.IsTrue((middle.FeatureFlags & TerrainFeature.River.ToFlag()) != 0);

            TerrainBlockData track = BlockFrom(puzzle, new Vector2Int(2, 1));
            for (int j = 0; j <= steps; j++)
                for (int i = 0; i <= steps; i++)
                    if (track.GetFeature(i, j) == TerrainFeature.Track)
                    {
                        float a = data.Heights[data.SampleIndex(2 * steps + i, steps + j)];
                        Assert.AreEqual(a, track.ReferenceHeight + track.GetHeight(i, j) + Solver.GrooveRadius, 1e-4f, "never in the rail corridor");
                    }
        }

        [Test]
        public void Cut_RiverPiecesJoinAtTheBlockBorders()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            TerrainPathFeature river = RowRiver(data);
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();

            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

            TerrainBlockRiverPiece previous = null;
            TerrainBlockData previousBlock = null;
            for (int x = 0; x < W; x++)
            {
                TerrainBlockData block = BlockFrom(puzzle, new Vector2Int(x, 0));
                Assert.AreEqual(1, block.FeatureSnapshot.Rivers.Count, $"cell {x}: one piece");
                TerrainBlockRiverPiece piece = block.FeatureSnapshot.Rivers[0];
                Assert.AreEqual(river.Id, piece.FeatureId);
                Assert.AreEqual(x, piece.Order, "order counts downstream");
                Assert.AreEqual(x == 0 ? Direction.None : Direction.Left, piece.EntrySide);
                Assert.AreEqual(x == W - 1 ? Direction.None : Direction.Right, piece.ExitSide);
                for (int i = 0; i < piece.PointCount; i++)
                    Assert.LessOrEqual(Mathf.Abs(piece.Points[i].x), 0.5f * Cell + 1e-4f, "points stay inside their cell");

                if (previous != null)
                {
                    Vector2 exit = new Vector2((x - 1) * Cell, 0f) + previous.Points[previous.PointCount - 1];
                    Vector2 entry = new Vector2(x * Cell, 0f) + piece.Points[0];
                    Assert.Less(Vector2.Distance(exit, entry), 1e-4f, $"cells {x - 1}|{x}: same crossing point");
                    float exitLevel = previousBlock.ReferenceHeight + previous.Levels[previous.PointCount - 1];
                    float entryLevel = block.ReferenceHeight + piece.Levels[0];
                    Assert.AreEqual(exitLevel, entryLevel, 1e-4f, $"cells {x - 1}|{x}: same water level");
                    Assert.AreEqual(previous.Distances[previous.PointCount - 1], piece.Distances[0], 1e-4f, "continuous along the river");
                }
                previous = piece;
                previousBlock = block;
            }
            Assert.AreEqual(0, BlockFrom(puzzle, new Vector2Int(2, 2)).FeatureSnapshot.Rivers.Count);
        }

        [Test]
        public void Placed_FeaturesTravelWithTheirBlock()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            TerrainFeatureInstance tree = data.Features.AddAt(Definition("tree", TerrainFeatureKind.Local), new Vector2Int(0, 0), new Vector2(0.1f, 0.2f));
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);
            TerrainFeatureInstance copy = BlockFrom(puzzle, new Vector2Int(0, 0)).FeatureSnapshot.Instances[0];

            int[] swapped = Swapped(puzzle, 0, 3); // cells (0,0) and (3,0)
            PlacedFeatureSurface surface = new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, swapped), W, Cell, 0f, Solver.GrooveRadius);

            Assert.IsTrue(surface.TryGetCurrentCell(new Vector2Int(0, 0), out Vector2Int now));
            Assert.AreEqual(new Vector2Int(3, 0), now);
            // The position sits surfaceOffset along the surface normal - on a slope that moves x/z a little too.
            float offset = copy.Definition.Placement.surfaceOffset;
            Assert.IsTrue(surface.TryResolve(copy, out Vector3 position, out Vector3 normal));
            Assert.AreEqual(3 * Cell + 0.1f + normal.x * offset, position.x, 1e-4f, "drawn on the cell its block lies on");
            Assert.AreEqual(0.2f + normal.z * offset, position.z, 1e-4f);
            Assert.AreEqual(new Vector2Int(0, 0), copy.OriginalCell, "the data does not change");

            PlacedFeatureSurface original = new PlacedFeatureSurface(puzzle,
                TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W, Cell, 0f, Solver.GrooveRadius);
            Assert.IsTrue(original.TryResolve(copy, out position, out normal));
            Assert.AreEqual(0.1f + normal.x * offset, position.x, 1e-4f, "back in place in the original arrangement");
            Assert.AreEqual(tree.LocalPosition, copy.LocalPosition);
        }

        [Test]
        public void Placed_OriginalArrangement_StandsOnTheAuthoredSurface()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            RowRiver(data);
            data.Features.AddAt(Definition("tree", TerrainFeatureKind.Local), new Vector2Int(4, 2), new Vector2(0.3f, -0.25f));
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

            PlacedFeatureSurface surface = new PlacedFeatureSurface(puzzle,
                TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W, Cell, 0f, Solver.GrooveRadius);
            TerrainAuthoringData view = data.CreateSurfaceView(TerrainFeatureCorridor.Build(layout, data));
            created.Add(view);

            TerrainFeatureInstance copy = BlockFrom(puzzle, new Vector2Int(4, 2)).FeatureSnapshot.Instances[0];
            Assert.IsTrue(surface.TryResolve(copy, out Vector3 position, out _));
            Vector2 xz = new Vector2(4 * Cell + 0.3f, 2 * Cell - 0.25f);
            Assert.AreEqual(view.SampleHeight(xz), position.y - copy.Definition.Placement.surfaceOffset * 1f, 0.02f,
                "the same height as on the authored surface");

            foreach (Vector2 p in new[] { new Vector2(1.3f, 0.05f), new Vector2(2.4f, 0.1f), new Vector2(4.4f, -0.3f) })
                Assert.AreEqual(view.SampleHeight(p), surface.HeightAt(p), 1e-3f, $"block surface = authored surface (with bed) at {p}");
        }

        [Test]
        public void FeatureSource_ChangedFeaturesMakeTheCutStale()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();

            TerrainPuzzleData old = new TerrainPuzzleData();
            Assert.IsTrue(old.FeaturesMatch(data.Features), "cut before features existed: matches an empty layer");

            TerrainFeatureInstance tree = data.Features.AddAt(Definition("tree", TerrainFeatureKind.Local), new Vector2Int(1, 0), Vector2.zero);
            Assert.IsFalse(old.FeaturesMatch(data.Features));

            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);
            Assert.IsTrue(puzzle.FeaturesMatch(data.Features));

            tree.Rotation = Quaternion.Euler(0f, 40f, 0f);
            Assert.IsFalse(puzzle.FeaturesMatch(data.Features), "a turned tree");
            tree.Rotation = Quaternion.identity;
            Assert.IsTrue(puzzle.FeaturesMatch(data.Features));

            TerrainPathFeature river = RowRiver(data);
            Assert.IsFalse(puzzle.FeaturesMatch(data.Features), "a new river");
            puzzle = Cut(data, layout, context, pipes);
            river.SetPoint(1, new Vector2(2.4f, 0.2f));
            Assert.IsFalse(puzzle.FeaturesMatch(data.Features), "a moved river point");
        }

        [Test]
        public void Snapshot_SurvivesSaving()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            RowRiver(data);
            TerrainFeatureInstance tree = data.Features.AddAt(Definition("tree", TerrainFeatureKind.Local), new Vector2Int(1, 2), new Vector2(0.15f, -0.1f));
            tree.HeightOffset = 0.02f;
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

            TerrainPuzzleData loaded = new TerrainPuzzleData();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(puzzle), loaded);

            Assert.AreEqual(puzzle.FeatureSource, loaded.FeatureSource);
            TerrainFeatureInstance copy = BlockFrom(loaded, new Vector2Int(1, 2)).FeatureSnapshot.Instances[0];
            Assert.AreEqual(tree.Id, copy.Id);
            Assert.AreEqual(tree.LocalPosition, copy.LocalPosition);
            Assert.AreEqual(0.02f, copy.HeightOffset, 1e-6f);

            TerrainBlockRiverPiece before = BlockFrom(puzzle, new Vector2Int(2, 0)).FeatureSnapshot.Rivers[0];
            TerrainBlockRiverPiece after = BlockFrom(loaded, new Vector2Int(2, 0)).FeatureSnapshot.Rivers[0];
            Assert.AreEqual(before.FeatureId, after.FeatureId);
            Assert.AreEqual(before.Order, after.Order);
            Assert.AreEqual(before.PointCount, after.PointCount);
            Assert.AreEqual(before.Levels[3], after.Levels[3], 1e-6f);
            Assert.AreEqual(before.Points[3], after.Points[3]);
            Assert.AreEqual(before.EntrySide, after.EntrySide);
        }

        [Test]
        public void Renderer_DrawsThePlacedFeatures_AndFollowsASwap()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            RowRiver(data);
            TerrainFeatureDefinition definition = Definition("tree", TerrainFeatureKind.Local);
            definition.Placement.surfaceOffset = 0f; // exact x/z (the offset follows the surface normal)
            TerrainFeatureInstance tree = data.Features.AddAt(definition, new Vector2Int(0, 0), new Vector2(0f, 0.4f));
            data.Features.AddAt(definition, new Vector2Int(4, 2), Vector2.zero);
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel();
            TerrainPuzzleData puzzle = Cut(data, layout, context, pipes);

            GameObject root = new GameObject("FeatureTestRoot");
            created.Add(root);
            TerrainFeatureRenderer renderer = TerrainFeatureRenderer.Create(root.transform);
            try
            {
                renderer.RebuildPlaced(new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W, Cell));
                Assert.AreEqual(2, renderer.ViewCount);
                Assert.AreEqual(W, renderer.PieceViewCount, "one water piece per block in the row");
                Assert.IsTrue(renderer.TryGetView(tree.Id, out GameObject view));
                Assert.AreEqual(0f, view.transform.localPosition.x, 1e-4f);

                renderer.RebuildPlaced(new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, Swapped(puzzle, 0, 14)), W, Cell));
                Assert.IsTrue(renderer.TryGetView(tree.Id, out view));
                Assert.AreEqual(4 * Cell, view.transform.localPosition.x, 1e-4f, "moved with its block to (4,2)");
                Assert.AreEqual(2 * Cell + 0.4f, view.transform.localPosition.z, 1e-4f);
                Assert.AreEqual(W, renderer.PieceViewCount, "the river piece moved along, none lost");
            }
            finally { renderer.Clear(); }
        }

        [Test]
        public void FifteenPuzzle_FreeSlotsKeepTheirFeatures_WhileEmpty()
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            RowRiver(data); // row 0 has no cards: all free slots in a 15-Puzzle
            TerrainFeatureDefinition definition = Definition("tree", TerrainFeatureKind.Local);
            definition.Placement.surfaceOffset = 0f;
            TerrainFeatureInstance tree = data.Features.AddAt(definition, new Vector2Int(0, 0), new Vector2(0.1f, 0.3f));
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel(fifteenPuzzle: true);

            AuthoredTerrainSlicer.Result result = AuthoredTerrainSlicer.Slice(data, layout, context, pipes);
            Assert.IsTrue(result.Success, result.Error);
            TerrainPuzzleData puzzle = new TerrainPuzzleData();
            puzzle.Assign(W, H, result.Blocks, result.Placement, 0f);
            puzzle.SetSlotFeatures(result.SlotFeatures);
            Assert.IsNull(BlockFrom(puzzle, new Vector2Int(0, 0)), "a free slot gets no block");

            int pieces = 0, trees = 0;
            foreach (TerrainSlotFeatures slot in puzzle.SlotFeatures) { pieces += slot.Features.Rivers.Count; trees += slot.Features.Instances.Count; }
            Assert.AreEqual(W, pieces, "one river piece per free cell of the row");
            Assert.AreEqual(1, trees);
            Assert.AreEqual(W + 1, result.RiverPieceCount + result.FeatureCount);

            System.Func<Vector2, float> ground = p => 1f;
            PlacedFeatureSurface empty = new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()),
                W, Cell, 0f, Solver.GrooveRadius, ground, includeFreeSlots: true);
            Assert.IsTrue(empty.TryResolve(tree, out Vector3 position, out _), "drawn while its cell is empty");
            Assert.AreEqual(0.1f, position.x, 1e-4f);

            GameObject root = new GameObject("FeatureTestRoot");
            created.Add(root);
            TerrainFeatureRenderer renderer = TerrainFeatureRenderer.Create(root.transform);
            try
            {
                renderer.RebuildPlaced(empty);
                Assert.AreEqual(1, renderer.ViewCount);
                Assert.AreEqual(W, renderer.PieceViewCount);

                // The Start card slides from (0,1) down into the free slot (0,0).
                int[] slid = puzzle.GetOriginalPlacement();
                slid[0] = slid[W];
                slid[W] = TerrainPuzzleData.NoBlock;
                PlacedFeatureSurface filled = new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, slid),
                    W, Cell, 0f, Solver.GrooveRadius, ground, includeFreeSlots: true);
                Assert.IsFalse(filled.TryResolve(tree, out _, out _), "a card lies on the slot now - its block's features show there");
                renderer.RebuildPlaced(filled);
                Assert.AreEqual(W - 1, renderer.PieceViewCount, "the covered slot's water is gone");

                PlacedFeatureSurface preview = new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W, Cell);
                Assert.IsFalse(preview.TryResolve(tree, out _, out _), "without free slots (block preview): not drawn");
            }
            finally { renderer.Clear(); }
        }

        // ---- Phase 5: validator, bed band, effects ----

        private (TerrainPuzzleData puzzle, TerrainPuzzleContext context, TerrainAuthoringData data) RiverPuzzle(bool fifteenPuzzle = false)
        {
            TrackLayout layout = TrackLayout.Build(BuildInput(), Solver);
            TerrainAuthoringData data = Authored(layout);
            RowRiver(data);
            data.Features.AddAt(Definition("tree", TerrainFeatureKind.Local), new Vector2Int(0, 2), new Vector2(0.1f, 0.1f));
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = PuzzleLevel(fifteenPuzzle);
            AuthoredTerrainSlicer.Result result = AuthoredTerrainSlicer.Slice(data, layout, context, pipes);
            Assert.IsTrue(result.Success, result.Error);
            TerrainPuzzleData puzzle = new TerrainPuzzleData();
            puzzle.Assign(W, H, result.Blocks, result.Placement, Mathf.Min(new TerrainGenerationSettings().minTrackHeight, result.LowestTrackLevel));
            puzzle.SetAuthoredSource(data.ComputeHeightsHash(), Solver.NormalInclinationDegrees, Cell);
            puzzle.SetSlotFeatures(result.SlotFeatures);
            return (puzzle, context, data);
        }

        private static readonly RectInt All = new RectInt(0, 0, W, H);

        [Test]
        public void Validator_OriginalCut_HasNoIssues()
        {
            (TerrainPuzzleData puzzle, TerrainPuzzleContext context, _) = RiverPuzzle();

            TerrainFeatureReport cut = TerrainFeatureValidator.ValidateCut(puzzle, W, H);
            Assert.IsTrue(cut.IsValid, string.Join("\n", cut.Issues));
            Assert.AreEqual(1, cut.InstanceCount);
            Assert.AreEqual(1, cut.RiverCount);
            Assert.AreEqual(W, cut.PieceCount);

            TerrainFeatureReport arranged = TerrainFeatureValidator.ValidateArrangement(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W);
            Assert.IsTrue(arranged.IsValid, string.Join("\n", arranged.Issues));
            Assert.AreEqual(0, arranged.Displaced);
        }

        [Test]
        public void Validator_SwappedRiverBlocks_BreakTheRiver_AndGiveTheStarHint()
        {
            (TerrainPuzzleData puzzle, TerrainPuzzleContext context, _) = RiverPuzzle();
            TerrainArrangementEvaluation swapped = TerrainCompatibilityValidator.Evaluate(puzzle, context, Swapped(puzzle, 1, 3)); // (1,0) <-> (3,0)

            TerrainFeatureReport report = TerrainFeatureValidator.ValidateArrangement(puzzle, swapped, W);
            Assert.IsFalse(report.IsValid);
            Assert.AreEqual(TerrainFeatureIssueKind.Edge, report.Issues[0].Kind);
            StringAssert.Contains("unterbrochen", report.Issues[0].Message);
            Assert.AreEqual(0, report.Displaced, "the tree's block did not move");

            PuzzleRating rating = new PuzzleReference(puzzle, context).Rate(swapped, All);
            Assert.IsFalse(rating.PerfectLandscape);
            StringAssert.Contains("Fluss", rating.Hint, "the hint names the broken river");
        }

        [Test]
        public void Validator_SwapAwayFromTheRiver_KeepsItWhole()
        {
            (TerrainPuzzleData puzzle, TerrainPuzzleContext context, _) = RiverPuzzle();
            TerrainArrangementEvaluation swapped = TerrainCompatibilityValidator.Evaluate(puzzle, context, Swapped(puzzle, 2 * W, 2 * W + 1)); // (0,2) <-> (1,2)

            TerrainFeatureReport report = TerrainFeatureValidator.ValidateArrangement(puzzle, swapped, W);
            Assert.IsTrue(report.IsValid, string.Join("\n", report.Issues));
            Assert.AreEqual(1, report.Displaced, "the tree travelled with its block");
            Assert.IsNull(TerrainFeatureValidator.FirstArrangementProblem(puzzle, swapped, W, All));
        }

        [Test]
        public void Validator_FifteenPuzzle_CoveredFreeSlotHidesARiverPiece()
        {
            (TerrainPuzzleData puzzle, TerrainPuzzleContext context, _) = RiverPuzzle(fifteenPuzzle: true);
            Assert.IsTrue(TerrainFeatureValidator.ValidateCut(puzzle, W, H).IsValid);

            int[] slid = puzzle.GetOriginalPlacement();
            slid[0] = slid[W]; // the Start card slides down into the free slot (0,0)
            slid[W] = TerrainPuzzleData.NoBlock;
            TerrainFeatureReport report = TerrainFeatureValidator.ValidateArrangement(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, slid), W);
            Assert.IsFalse(report.IsValid);
            StringAssert.Contains("verdeckt", report.Issues[0].Message);
        }

        [Test]
        public void Bed_BandLiesOnTheTerrain_AndCanBeSwitchedOff()
        {
            (TerrainPuzzleData puzzle, TerrainPuzzleContext context, _) = RiverPuzzle();
            PlacedFeatureSurface surface = new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W, Cell, 0f, Solver.GrooveRadius);
            TerrainBlockRiverPiece piece = BlockFrom(puzzle, new Vector2Int(2, 0)).FeatureSnapshot.Rivers[0];

            Mesh bed = surface.BuildBedMesh(piece, 2);
            created.Add(bed);
            Assert.IsNotNull(bed);
            foreach (Vector3 v in bed.vertices)
                Assert.AreEqual(surface.HeightAt(new Vector2(v.x, v.z)) + TerrainRiverGeometry.BedLift, v.y, 1e-4f, "draped on the terrain");
            Assert.Greater(bed.bounds.size.z, piece.Width, "wider than the water: the banks are marked too");

            SerializedDefinitionShowBed(piece.Definition, false);
            Assert.IsNull(surface.BuildBedMesh(piece, 2), "switched off on the definition");
        }

        private static void SerializedDefinitionShowBed(TerrainFeatureDefinition definition, bool show)
        {
            UnityEditor.SerializedObject so = new UnityEditor.SerializedObject(definition);
            so.FindProperty("showBed").boolValue = show;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [Test]
        public void Effects_AreAttachedToTheirParts_AndReact()
        {
            (TerrainPuzzleData puzzle, TerrainPuzzleContext context, _) = RiverPuzzle();
            TerrainBlockData riverBlock = BlockFrom(puzzle, new Vector2Int(2, 0));
            TerrainBlockData treeBlock = BlockFrom(puzzle, new Vector2Int(0, 2));
            TerrainWaterFlowEffect flow = ScriptableObject.CreateInstance<TerrainWaterFlowEffect>();
            TerrainNoteSwayEffect sway = ScriptableObject.CreateInstance<TerrainNoteSwayEffect>();
            created.Add(flow);
            created.Add(sway);
            riverBlock.FeatureSnapshot.Rivers[0].Definition.AddEffect(flow);
            treeBlock.FeatureSnapshot.Instances[0].Definition.AddEffect(sway);

            GameObject root = new GameObject("FeatureTestRoot");
            created.Add(root);
            TerrainFeatureRenderer renderer = TerrainFeatureRenderer.Create(root.transform);
            try
            {
                renderer.RebuildPlaced(new PlacedFeatureSurface(puzzle, TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement()), W, Cell));
                Assert.AreEqual(W, renderer.BedViewCount, "one bed band per river piece");
                Assert.AreEqual(W, root.GetComponentsInChildren<TerrainWaterFlow>().Length, "flow on every water piece, not on the beds");
                TerrainNoteSway[] sways = root.GetComponentsInChildren<TerrainNoteSway>();
                Assert.AreEqual(1, sways.Length, "sway on the tree");

                TerrainNoteSway tree = sways[0];
                Quaternion restRotation = tree.transform.localRotation;
                Vector3 restScale = tree.transform.localScale;
                tree.React(tree.transform.position + new Vector3(10f, 0f, 0f));
                Assert.IsFalse(tree.IsSwaying, "a note far away: nothing");
                tree.React(tree.transform.position + new Vector3(0.5f, 0f, 0f));
                Assert.IsTrue(tree.IsSwaying);
                tree.Step(0.05f);
                Assert.Greater(Mathf.Abs(tree.CurrentAngle), 5f, "a clear swing right after the note");
                Assert.Greater(tree.CurrentFlash, 0f, "the plant flashes");
                Assert.AreNotEqual(restScale, tree.transform.localScale, "and hops");
                tree.Step(5f);
                Assert.IsFalse(tree.IsSwaying, "settles again");
                Assert.AreEqual(0f, tree.CurrentFlash);
                Assert.AreEqual(restScale, tree.transform.localScale, "scale restored");
                Assert.AreEqual(0f, Quaternion.Angle(restRotation, tree.transform.localRotation), 1e-3f, "rotation restored");

                TerrainWaterFlow water = root.GetComponentInChildren<TerrainWaterFlow>();
                float before = water.Offset;
                water.Step(0.5f);
                Assert.AreNotEqual(before, water.Offset, "the water flows");
            }
            finally { renderer.Clear(); }
        }
    }
}
