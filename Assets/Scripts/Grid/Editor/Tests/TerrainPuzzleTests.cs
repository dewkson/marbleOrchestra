using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of the terrain puzzle's pure logic (Phase 2/3):
    /// generation, cutting, reconstruction and functional/visual
    /// compatibility. Test level (5 x 4, Card Swap):
    ///
    ///   y=3  .  .  .  .  X      X = blocked
    ///   y=2  G  =  =  ┘  .      G = Goal, S = Start
    ///   y=1  .  |  .  |T .      T = music trigger on the cell
    ///   y=0  S  =  =T ┐  .      (1,1) is an unused card
    /// </summary>
    public class TerrainPuzzleTests
    {
        private const int W = 5, H = 4;
        private static readonly RectInt All = new RectInt(0, 0, W, H);

        private static (TerrainPuzzleContext context, TerrainCellPipe[] pipes) BuildLevel(bool fifteenPuzzle = false)
        {
            TerrainPuzzleContext context = new TerrainPuzzleContext(W, H, fifteenPuzzle);
            TerrainCellPipe[] pipes = new TerrainCellPipe[W * H];
            void Pipe(int x, int y, Direction connections, PipeRole role = PipeRole.Normal) =>
                pipes[y * W + x] = new TerrainCellPipe(null, true, connections, role, false);

            Pipe(0, 0, Direction.Right, PipeRole.Start);
            Pipe(1, 0, Direction.Left | Direction.Right);
            Pipe(2, 0, Direction.Left | Direction.Right);
            Pipe(3, 0, Direction.Left | Direction.Up);
            Pipe(3, 1, Direction.Up | Direction.Down);
            Pipe(3, 2, Direction.Down | Direction.Left);
            Pipe(2, 2, Direction.Left | Direction.Right);
            Pipe(1, 2, Direction.Left | Direction.Right);
            Pipe(0, 2, Direction.Right, PipeRole.Goal);
            Pipe(1, 1, Direction.Up | Direction.Down);

            context.Blocked[3 * W + 4] = true;
            context.TriggerFall[0 * W + 2] = 0.2f;
            context.HasTrigger[0 * W + 2] = true;
            context.TriggerFall[1 * W + 3] = 0.1f;
            context.HasTrigger[1 * W + 3] = true;
            for (int i = 0; i < W * H; i++) context.StartHeight[i] = 1f;
            return (context, pipes);
        }

        private static TerrainPuzzleData Generate(TerrainPuzzleContext context, TerrainCellPipe[] pipes, TerrainGenerationSettings settings)
        {
            TerrainGenerationResult generation = TerrainGenerator.Generate(context, pipes, settings);
            Assert.IsTrue(generation.Success, generation.Error);
            List<TerrainBlockData> blocks = TerrainBlockGenerator.Slice(context, pipes, generation, out int[] placement);
            TerrainPuzzleData data = new TerrainPuzzleData();
            data.Assign(context.Width, context.Height, blocks, placement, Mathf.Min(settings.minTrackHeight, generation.LowestTrackLevel));
            return data;
        }

        private static TerrainGenerationSettings AllDrops => new TerrainGenerationSettings { seed = 7, dropChance = 1f, maxDropSteps = 1 };

        [Test]
        public void OriginalArrangement_IsFunctionalOriginalAndSeamless()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel();
            TerrainPuzzleData data = Generate(context, pipes, AllDrops);

            Assert.AreEqual(W * H, data.Blocks.Count, "Card Swap: one block per cell");
            TerrainArrangementEvaluation evaluation = TerrainCompatibilityValidator.Evaluate(data, context, data.GetOriginalPlacement());
            Assert.IsTrue(evaluation.IsFunctional(All), evaluation.Tracks[0].Problem);
            Assert.IsTrue(evaluation.IsOriginalPlacement(All));
            Assert.IsEmpty(evaluation.Seams);
            Assert.IsTrue(evaluation.IsPerfect(All));

            for (int i = 0; i < W * H; i++)
            {
                TerrainBlockData block = data.GetBlock(data.Placement[i]);
                Assert.AreEqual(block.ReferenceHeight, evaluation.PlacedReference[i], 1e-5f, $"cell {i} rebuilt at its generated height");
            }
        }

        [Test]
        public void Generation_IsDeterministic()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel();
            TerrainPuzzleData a = Generate(context, pipes, AllDrops);
            TerrainPuzzleData b = Generate(context, pipes, AllDrops);

            for (int id = 0; id < a.Blocks.Count; id++)
            {
                Assert.AreEqual(a.Blocks[id].ReferenceHeight, b.Blocks[id].ReferenceHeight);
                Assert.AreEqual(a.Blocks[id].DropSteps, b.Blocks[id].DropSteps);
                for (int j = 0; j < a.Blocks[id].Resolution; j++)
                    for (int i = 0; i < a.Blocks[id].Resolution; i++)
                    {
                        Assert.AreEqual(a.Blocks[id].GetHeight(i, j), b.Blocks[id].GetHeight(i, j));
                        Assert.AreEqual(a.Blocks[id].GetFeature(i, j), b.Blocks[id].GetFeature(i, j));
                    }
            }
        }

        [Test]
        public void ReversedDropBlock_IsRejectedAsUphill()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel();
            TerrainPuzzleData data = Generate(context, pipes, AllDrops);

            // Bottom row runs right, top row runs left: swapping two sloped
            // straights makes the marble roll both of them uphill.
            int[] placement = data.GetOriginalPlacement();
            int bottom = 0 * W + 1, top = 2 * W + 1;
            Assume.That(data.GetBlock(placement[bottom]).DropSteps > 0 && data.GetBlock(placement[top]).DropSteps > 0);
            (placement[bottom], placement[top]) = (placement[top], placement[bottom]);

            TerrainArrangementEvaluation evaluation = TerrainCompatibilityValidator.Evaluate(data, context, placement);
            Assert.IsTrue(evaluation.Tracks[0].GoalReached, "pipes still connect");
            Assert.IsFalse(evaluation.IsFunctional(All), "but the heights don't work");
        }

        [Test]
        public void AlternativeArrangements_AreFunctionalButNotPerfect()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel();
            TerrainPuzzleData data = Generate(context, pipes, new TerrainGenerationSettings { seed = 3, dropChance = 0.5f });

            List<TerrainCompatibilityValidator.AlternativeArrangement> alternatives = TerrainCompatibilityValidator.FindAlternativeArrangements(data, context, All, 20);
            Assert.IsNotEmpty(alternatives);
            foreach (TerrainCompatibilityValidator.AlternativeArrangement alternative in alternatives)
            {
                Assert.IsTrue(alternative.Evaluation.IsFunctional(All));
                Assert.IsFalse(alternative.Evaluation.IsPerfect(All));
            }
            Assert.IsTrue(alternatives.Exists(a => a.Evaluation.Seams.Count > 0), "a wrong arrangement shows seams");
            Assert.IsNotEmpty(TerrainCompatibilityValidator.FindEquivalentGroups(data), "different blocks share a functional role");
        }

        [Test]
        public void FifteenPuzzle_FreeCellsGetNoBlock()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel(fifteenPuzzle: true);
            TerrainPuzzleData data = Generate(context, pipes, AllDrops);

            Assert.AreEqual(11, data.Blocks.Count, "10 cards + 1 blocked cell");
            Assert.IsTrue(TerrainCompatibilityValidator.Evaluate(data, context, data.GetOriginalPlacement()).IsPerfect(All));
        }

        [Test]
        public void UnsolvedLevel_IsRefused()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel();
            pipes[0 * W + 2] = TerrainCellPipe.None;
            Assert.IsFalse(TerrainGenerator.Generate(context, pipes, AllDrops).Success);
        }

        [Test]
        public void Stars_DistinguishFunctionalMusicalAndPerfect()
        {
            (TerrainPuzzleContext context, TerrainCellPipe[] pipes) = BuildLevel();
            int kick = context.AddSound("kick"), snare = context.AddSound("snare");
            context.SoundKey[0 * W + 2] = kick;
            context.SoundKey[1 * W + 3] = snare;
            context.LevelLoopSteps = 16;
            TerrainPuzzleData data = Generate(context, pipes, new TerrainGenerationSettings { seed = 3, dropChance = 0.5f });
            PuzzleReference reference = new PuzzleReference(data, context);

            List<MusicSequence> expected = reference.ExpectedMusic(All);
            Assert.AreEqual(1, expected.Count);
            Assert.AreEqual(16, expected[0].LapBeats);
            Assert.AreEqual(2, expected[0].Events.Count);
            Assert.AreEqual(1, expected[0].Events[0].Beat, "kick on beat 1");
            Assert.AreEqual(3, expected[0].Events[1].Beat, "snare on beat 3");

            Assert.AreEqual(3, reference.Rate(reference.Original, All).Stars, "original = 3 stars");

            // Two equivalent straights swapped: same path, same music, wrong landscape.
            int[] equivalentSwap = data.GetOriginalPlacement();
            (equivalentSwap[1], equivalentSwap[2]) = (equivalentSwap[2], equivalentSwap[1]);
            PuzzleRating swapped = reference.Rate(TerrainCompatibilityValidator.Evaluate(data, context, equivalentSwap), All);
            Assert.IsTrue(swapped.Playable && swapped.MusicCorrect && !swapped.PerfectLandscape, swapped.Hint);

            // Start moved one cell along: every note a beat early, but both
            // triggers still fire - timing doesn't matter for Star 2.
            int[] shorter = data.GetOriginalPlacement();
            (shorter[0], shorter[1]) = (shorter[1], shorter[0]);
            PuzzleRating shortRating = reference.Rate(TerrainCompatibilityValidator.Evaluate(data, context, shorter), All);
            Assert.IsTrue(shortRating.Playable && shortRating.MusicCorrect && !shortRating.PerfectLandscape, shortRating.Hint);

            // Start moved onto the kick cell: the kick no longer fires (Start is silent).
            int[] skipKick = data.GetOriginalPlacement();
            (skipKick[0], skipKick[2]) = (skipKick[2], skipKick[0]);
            PuzzleRating skipRating = reference.Rate(TerrainCompatibilityValidator.Evaluate(data, context, skipKick), All);
            Assert.IsTrue(skipRating.Playable && !skipRating.MusicCorrect && !skipRating.PerfectLandscape, skipRating.Hint);
            StringAssert.Contains("1 of 2", skipRating.Hint);
        }

        [Test]
        public void MusicStar_IgnoresTiming()
        {
            HashSet<Vector2Int> expected = new HashSet<Vector2Int> { new Vector2Int(2, 0), new Vector2Int(3, 1) };
            Assert.IsTrue(MusicSequenceValidator.AllTriggersFired(expected, new HashSet<Vector2Int> { new Vector2Int(3, 1), new Vector2Int(2, 0), new Vector2Int(4, 4) }, out _), "order and extra triggers don't matter");
            Assert.IsFalse(MusicSequenceValidator.AllTriggersFired(expected, new HashSet<Vector2Int> { new Vector2Int(2, 0) }, out string missing));
            StringAssert.Contains("1 of 2", missing);
        }

        [Test]
        public void LapLength_MatchesMarbleController()
        {
            Assert.AreEqual(16, MusicSequenceValidator.LapLengthInSteps(18, 16));
            Assert.AreEqual(32, MusicSequenceValidator.LapLengthInSteps(19, 16));
            Assert.AreEqual(3, MusicSequenceValidator.LapLengthInSteps(5, 0));
        }
    }
}
