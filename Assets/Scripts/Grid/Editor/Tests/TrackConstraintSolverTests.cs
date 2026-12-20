using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of TrackConstraintSolver - the track system's height
    /// and slope rules that TrackBlockSpawner.BuildTrack builds from. The
    /// expected values are worked out by hand from the rules as they stood
    /// in the spawner before the extraction (ticket 0085, Phase 2a):
    ///
    ///   y=1           G
    ///   y=0  S  =  T  ┘      T = trigger, fall 0.2
    /// </summary>
    public class TrackConstraintSolverTests
    {
        private const float Eps = 1e-5f;
        private const float Cell = 1.2f, Groove = 0.1f, Incline = 3f, MinBody = 0.05f;

        private sealed class Trigger : ITriggerCellContent
        {
            public float FallHeight { get; set; }
            public InstrumentType Instrument { get; set; } = InstrumentType.Xylophone;
        }

        private static TrackSolverSettings Settings(bool pads = false) => new TrackSolverSettings
        {
            CellSize = Cell,
            GrooveRadius = Groove,
            NormalInclinationDegrees = Incline,
            MinBlockHeight = MinBody,
            ShowInstrumentPads = pads
        };

        private static readonly Vector2Int[] Path =
        {
            new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(2, 0), new Vector2Int(3, 0), new Vector2Int(3, 1)
        };

        private static List<TrackBlockSolution> Solve(float startHeight, float fall, bool pads = false)
        {
            Trigger trigger = new Trigger { FallHeight = fall };
            return TrackConstraintSolver.SolvePath(Path, startHeight, c => c == new Vector2Int(2, 0) ? trigger : null, Settings(pads));
        }

        [Test]
        public void Chain_MatchesSpawnerRules()
        {
            List<TrackBlockSolution> s = Solve(1f, 0.2f);
            float drop = Cell * Mathf.Tan(Incline * Mathf.Deg2Rad);

            // Start: flat, groove floor at the start height.
            Assert.AreEqual(BlockType.Start, s[0].Type);
            Assert.AreEqual(0f, s[0].InclinationDegrees);
            Assert.AreEqual(1f + Groove, s[0].Height, Eps);
            Assert.AreEqual(1f, s[0].EntryY, Eps);
            Assert.AreEqual(1f, s[0].ExitY, Eps);
            Assert.AreEqual(90f, s[0].YawDegrees, 1e-3f, "faces +x");

            // Straight Normal: sloped by the inclination, entry lifted by half the drop.
            Assert.AreEqual(BlockType.Normal, s[1].Type);
            Assert.IsFalse(s[1].IsTurn);
            Assert.AreEqual(Incline, s[1].InclinationDegrees);
            Assert.AreEqual(drop, s[1].Drop, Eps);
            Assert.AreEqual(1f + Groove - drop * 0.5f, s[1].Height, Eps);
            Assert.AreEqual(1f, s[1].EntryY, Eps);
            Assert.AreEqual(1f - drop, s[1].ExitY, Eps);

            // Trigger: flat, the marble falls by its FallHeight.
            float triggerEntry = 1f - drop - 0.2f;
            Assert.AreEqual(BlockType.Trigger, s[2].Type);
            Assert.AreEqual(0f, s[2].InclinationDegrees);
            Assert.AreEqual(0.2f, s[2].FallHeight, Eps);
            Assert.AreEqual(0.2f, s[2].EffectiveFallHeight, Eps);
            Assert.AreEqual(triggerEntry, s[2].EntryY, Eps);
            Assert.AreEqual(triggerEntry + Groove, s[2].Height, Eps);

            // Turning Normal: flat, built with yaw 0.
            Assert.IsTrue(s[3].IsTurn);
            Assert.AreEqual(Direction.Right, s[3].InputDirection);
            Assert.AreEqual(Direction.Up, s[3].OutputDirection);
            Assert.AreEqual(0f, s[3].InclinationDegrees);
            Assert.AreEqual(0f, s[3].YawDegrees);
            Assert.AreEqual(triggerEntry, s[3].EntryY, Eps);

            // Goal: flat, faces its incoming segment (+y = local +z).
            Assert.AreEqual(BlockType.Goal, s[4].Type);
            Assert.AreEqual(Direction.None, s[4].OutputDirection);
            Assert.AreEqual(0f, s[4].YawDegrees, 1e-3f);
            Assert.AreEqual(triggerEntry, s[4].EntryY, Eps);

            foreach (TrackBlockSolution block in s)
            {
                Assert.IsFalse(block.HeightClamped);
                Assert.IsFalse(block.FallRaisedToMinimum);
            }
        }

        [Test]
        public void MinBlockHeight_ClampsAndChainContinuesFromBuiltHeight()
        {
            List<TrackBlockSolution> s = Solve(0.1f, 0.5f);
            float drop = Cell * Mathf.Tan(Incline * Mathf.Deg2Rad);
            float exitBefore = 0.1f - drop;

            Assert.IsTrue(s[2].HeightClamped);
            Assert.AreEqual(MinBody, s[2].Height, Eps);
            Assert.AreEqual(MinBody - Groove, s[2].EntryY, Eps);
            Assert.AreEqual(exitBefore - (MinBody - Groove), s[2].EffectiveFallHeight, Eps, "the marble falls only as far as was built");
            Assert.AreEqual(s[2].ExitY, s[3].EntryY, Eps, "downstream chains off the clamped height");
        }

        [Test]
        public void Pads_RaiseFallToInstrumentMinimum()
        {
            List<TrackBlockSolution> s = Solve(1f, 0f, pads: true);
            float minimum = Groove + InstrumentBlockDecoration.PadTopY(InstrumentType.Xylophone, Groove);

            Assert.IsTrue(s[2].FallRaisedToMinimum);
            Assert.AreEqual(minimum, s[2].FallHeight, Eps);
            Assert.AreEqual(minimum, TrackConstraintSolver.ResolveTriggerFall(new Trigger { FallHeight = 0f }, Settings(true)), Eps);
            Assert.AreEqual(0f, TrackConstraintSolver.ResolveTriggerFall(null, Settings(true)));
        }

        [Test]
        public void Shoulder_MeetsGrooveFloorPlusRadiusAtTheEdges()
        {
            List<TrackBlockSolution> s = Solve(1f, 0.2f);
            TrackSolverSettings settings = Settings();
            TrackBlockSolution straight = s[1]; // travels +x
            float half = Cell * 0.5f;

            // Beside the groove, at the entry edge (-x) and the exit edge (+x).
            float atEntry = TrackConstraintSolver.ShoulderHeightAt(straight, new Vector2(-half, 0.4f), settings, closedEnd: false);
            float atExit = TrackConstraintSolver.ShoulderHeightAt(straight, new Vector2(half, 0.4f), settings, closedEnd: false);
            Assert.AreEqual(straight.EntryY + Groove, atEntry, Eps);
            Assert.AreEqual(straight.ExitY + Groove, atExit, Eps);

            // A flat curve: shoulder level everywhere.
            TrackBlockSolution turn = s[3];
            Assert.AreEqual(turn.EntryY + Groove, TrackConstraintSolver.ShoulderHeightAt(turn, new Vector2(0.5f, -0.5f), settings, closedEnd: false), Eps);
        }

        [Test]
        public void ShoulderOffset_StraightAndCurved()
        {
            float drop = 0.2f;
            Assert.AreEqual(0.1f, TrackConstraintSolver.ShoulderOffsetY(new Vector3(0.4f, 0f, -0.6f), 1.2f, drop, false, Vector3.forward, Vector3.forward, out float d), Eps);
            Assert.AreEqual(0.4f, d, Eps);
            Assert.AreEqual(-0.1f, TrackConstraintSolver.ShoulderOffsetY(new Vector3(0f, 0f, 0.6f), 1.2f, drop, false, Vector3.forward, Vector3.forward, out _), Eps);

            // Curve entering +z (from the -z edge), leaving +x (through the +x edge):
            // the entry edge midpoint is t = 0, the exit edge midpoint t = 1.
            Assert.AreEqual(0.1f, TrackConstraintSolver.ShoulderOffsetY(new Vector3(0f, 0f, -0.6f), 1.2f, drop, true, Vector3.forward, Vector3.right, out float onArc), Eps);
            Assert.AreEqual(0f, onArc, Eps, "edge midpoint lies on the centerline arc");
            Assert.AreEqual(-0.1f, TrackConstraintSolver.ShoulderOffsetY(new Vector3(0.6f, 0f, 0f), 1.2f, drop, true, Vector3.forward, Vector3.right, out _), Eps);
        }
    }
}
