using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The spawner values the track's geometry depends on (see
    /// TrackConstraintSolver) - copied from TrackBlockSpawner at runtime,
    /// or read off the scene's spawner by an editor tool.
    /// </summary>
    [Serializable]
    public struct TrackSolverSettings
    {
        public float CellSize;
        public float GrooveRadius;             // already resolved and clamped (see TrackBlockSpawner.Awake)
        public float NormalInclinationDegrees; // slope of a straight Normal block
        public float MinBlockHeight;           // safety floor for a block's body thickness
        public bool ShowInstrumentPads;        // pads raise the minimum trigger fall (see MinTriggerFallHeight)
    }

    /// <summary>
    /// Everything TrackConstraintSolver works out for one block of a path:
    /// what it is, where it faces, how far a trigger drops the marble onto
    /// it, its slope and its final height. All Y values are spawner-local
    /// and final (not wherever a grow transition has the block right now).
    /// </summary>
    public sealed class TrackBlockSolution
    {
        public Vector2Int Cell;
        public int PathIndex;
        public BlockType Type;
        public Direction InputDirection;   // travel direction arriving - None at Start
        public Direction OutputDirection;  // travel direction leaving - None at Goal
        public bool IsTurn;                // a curved Normal/Trigger block (built with Yaw 0, see TrackBlock.SetCurve)
        public float YawDegrees;           // straight blocks only; 0 for a turn
        public InstrumentType Instrument;  // a Trigger's instrument, else Xylophone
        public float RequestedFallHeight;  // the trigger content's own FallHeight (0 for non-triggers)
        public float FallHeight;           // raised to the instrument's minimum (see TrackConstraintSolver.MinTriggerFallHeight)
        public float EffectiveFallHeight;  // what the marble really falls, after a minBlockHeight clamp
        public float InclinationDegrees;   // the block's own Tilt
        public float Drop;                 // height lost from entry edge to exit edge by the Tilt
        public float Height;               // body thickness = the block's local Y (its bottom stays on the shared floor)
        public float RequestedEntryY;      // groove floor the chain asked for at the entry
        public float EntryY;               // groove floor actually built at the entry
        public float ExitY;                // groove floor at the exit = the next block's baseline

        public bool FallRaisedToMinimum => FallHeight > RequestedFallHeight + 1e-4f;
        public bool HeightClamped => EntryY > RequestedEntryY + 1e-4f;

        /// The block's yaw as TrackBlock applies it to its transform.
        public Quaternion Rotation => Quaternion.Euler(0f, YawDegrees, 0f);
    }

    /// <summary>
    /// The track system's height and slope rules as pure logic - the one
    /// source of truth for where a track's blocks end up (see
    /// TrackBlockSpawner.BuildTrack, which builds exactly what this
    /// returns). Pure so that editor tools (the terrain authoring, see
    /// tickets 0085/0088) can ask where a rail sits without Play mode and
    /// without spawning anything.
    ///
    /// The chain, per block of a Start->Goal path:
    /// - Start/Goal by position, Trigger for a cell with ITriggerCellContent,
    ///   Normal otherwise.
    /// - A Trigger drops the marble by its FallHeight (raised to the
    ///   instrument's minimum, so it lands ON the pad); every other block
    ///   continues exactly at the previous block's exit height.
    /// - A straight Normal block slopes down by NormalInclinationDegrees,
    ///   everything else is flat.
    /// - Body thickness is solved so the groove's entry lands at the
    ///   chained height while the bottom stays at the floor (y 0) - clamped
    ///   to MinBlockHeight, and the chain continues from what was built.
    /// </summary>
    public static class TrackConstraintSolver
    {
        public static TrackSolverSettings DefaultSettings(float cellSize, float grooveRadius) => new TrackSolverSettings
        {
            CellSize = cellSize,
            GrooveRadius = grooveRadius,
            NormalInclinationDegrees = 3f,
            MinBlockHeight = 0.05f,
            ShowInstrumentPads = false // TrackBlockSpawner's default
        };

        /// The smallest fall a Trigger block may have: with pads, the
        /// previous groove floor must lie above the pad's top, or the marble
        /// would start inside solid geometry instead of landing on it.
        public static float MinTriggerFallHeight(InstrumentType instrument, in TrackSolverSettings settings) =>
            settings.ShowInstrumentPads ? settings.GrooveRadius + InstrumentBlockDecoration.PadTopY(instrument, settings.GrooveRadius) : 0f;

        /// A trigger content's fall, raised to the instrument's minimum -
        /// 0 for null (no trigger).
        public static float ResolveTriggerFall(ITriggerCellContent trigger, in TrackSolverSettings settings) =>
            trigger != null ? Mathf.Max(trigger.FallHeight, MinTriggerFallHeight(trigger.Instrument, settings)) : 0f;

        /// A straight Normal block keeps a gentle downhill slope (see 0039
        /// follow-up); a curve, Start/Goal and a Trigger (its fall is a
        /// real fall in the trace, see 0041) stay flat.
        public static float SurfaceInclination(BlockType type, bool isTurn, in TrackSolverSettings settings) =>
            type == BlockType.Normal && !isTurn ? settings.NormalInclinationDegrees : 0f;

        /// Solves every block of one Start->Goal path. triggerAt returns a
        /// cell's trigger content, or null.
        public static List<TrackBlockSolution> SolvePath(IReadOnlyList<Vector2Int> path, float startHeight,
            Func<Vector2Int, ITriggerCellContent> triggerAt, in TrackSolverSettings settings)
        {
            List<TrackBlockSolution> result = new List<TrackBlockSolution>(path.Count);
            float blockLength = settings.CellSize; // square footprint
            float runningExitY = startHeight;      // groove floor the next block's entry must match, unless it's a Trigger

            for (int i = 0; i < path.Count; i++)
            {
                Vector2Int cell = path[i];
                bool isStart = i == 0;
                bool isGoal = i == path.Count - 1;
                ITriggerCellContent trigger = triggerAt?.Invoke(cell);

                TrackBlockSolution block = new TrackBlockSolution
                {
                    Cell = cell,
                    PathIndex = i,
                    Type = ComputeBlockType(isStart, isGoal, trigger),
                    InputDirection = ComputeInputDirection(path, i),
                    OutputDirection = ComputeOutputDirection(path, i)
                };

                // A curve only for a plain through-rolling groove (Normal,
                // Trigger) - Start/Goal are capped on one half (see
                // TrackBlock.SetCurve). Straight-through means In == Out.
                block.IsTurn = (block.Type == BlockType.Normal || block.Type == BlockType.Trigger)
                    && block.InputDirection != Direction.None && block.OutputDirection != Direction.None
                    && block.InputDirection != block.OutputDirection;
                block.YawDegrees = block.IsTurn ? 0f : ComputeYawDegrees(path, i);

                bool isTrigger = block.Type == BlockType.Trigger;
                block.Instrument = isTrigger ? trigger.Instrument : InstrumentType.Xylophone;
                block.RequestedFallHeight = isTrigger ? trigger.FallHeight : 0f;
                block.FallHeight = isTrigger ? ResolveTriggerFall(trigger, settings) : 0f;

                block.InclinationDegrees = SurfaceInclination(block.Type, block.IsTurn, settings);
                block.Drop = blockLength * Mathf.Tan(block.InclinationDegrees * Mathf.Deg2Rad);

                // Every groove profile has its floor GrooveRadius below the
                // shoulder plane (local y 0); the Tilt lifts the entry by
                // half the drop (TrackBlock.EntryPointLocal). Local Y and
                // body thickness are the same value on purpose: that keeps
                // the bottom (local -Height) at the shared floor.
                block.RequestedEntryY = runningExitY - block.FallHeight;
                float localEntryY = -settings.GrooveRadius + block.Drop * 0.5f;
                block.Height = Mathf.Max(block.RequestedEntryY - localEntryY, settings.MinBlockHeight);

                // Downstream chains off what was really built, so a clamp
                // can't tear the marble's path open.
                block.EntryY = block.Height + localEntryY;
                block.EffectiveFallHeight = Mathf.Max(runningExitY - block.EntryY, 0f);
                block.ExitY = block.EntryY - block.Drop;

                result.Add(block);
                runningExitY = block.ExitY;
            }

            return result;
        }

        /// Spawner-local height of a block's top (shoulder plane, with its
        /// Tilt ramp) above a point given relative to the block's cell
        /// center - only meaningful outside the groove. Same as
        /// TrackBlock.ShoulderSurfaceY on the spawned block, plus its Height.
        public static float ShoulderHeightAt(TrackBlockSolution block, Vector2 offsetFromCellCenter, in TrackSolverSettings settings, bool closedEnd)
        {
            Vector3 local = Quaternion.Inverse(block.Rotation) * new Vector3(offsetFromCellCenter.x, 0f, offsetFromCellCenter.y);
            bool curvedSweep = block.IsTurn && !closedEnd;
            return block.Height + ShoulderOffsetY(local, settings.CellSize, block.Drop, curvedSweep,
                block.InputDirection.ToLocalVector3(), block.OutputDirection.ToLocalVector3(), out _);
        }

        /// Distance (world units) of a horizontal block-local point from the
        /// block's groove centerline. closedSide: 0 = groove runs through,
        /// -1 = closed at the entry (Start: no groove on the z < 0 half),
        /// +1 = closed at the exit (Goal: none on z > 0) - there the
        /// distance is measured to the centerline's end at the block center.
        /// The rail corridor (terrain-first workflow, ticket 0085) is
        /// everything within GrooveRadius + shoulder width of it - identical
        /// for the authoring (TrackLayout) and the game (TrackBlock).
        public static float CenterlineDistance(Vector3 localPoint, float length, bool curvedSweep,
            Vector3 curveIn, Vector3 curveOut, int closedSide)
        {
            ShoulderOffsetY(localPoint, length, 0f, curvedSweep, curveIn, curveOut, out float distance);
            if (closedSide != 0 && !curvedSweep && localPoint.z * closedSide > 0f)
                distance = new Vector2(localPoint.x, localPoint.z).magnitude;
            return distance;
        }

        /// The shoulder plane's local Y above a horizontal block-local point
        /// (the Tilt's Drop ramped along the sweep, exactly like the mesh),
        /// plus the point's lateral distance from the groove centerline -
        /// |x| for a straight sweep, the radial distance from the quarter
        /// arc for a curved one (same center as TrackBlock.BuildCurvedMesh).
        /// Shared by TrackBlock.ShoulderSurfaceY and ShoulderHeightAt.
        public static float ShoulderOffsetY(Vector3 localPoint, float length, float drop, bool curvedSweep,
            Vector3 curveIn, Vector3 curveOut, out float distanceFromCenterline)
        {
            float halfLength = length * 0.5f;
            float t;
            if (curvedSweep)
            {
                float radius = halfLength;
                Vector3 fromCenter = localPoint - radius * (curveOut - curveIn);
                fromCenter.y = 0f;
                distanceFromCenterline = Mathf.Abs(fromCenter.magnitude - radius);

                // Inverse of BuildCurvedMesh's radial(angle): both dot
                // products are non-negative anywhere inside the square
                // footprint, so this stays within [0, 90] degrees.
                float angle = Mathf.Atan2(Vector3.Dot(fromCenter, curveIn), Vector3.Dot(fromCenter, -curveOut));
                t = Mathf.Clamp01(angle / (Mathf.PI * 0.5f));
            }
            else
            {
                distanceFromCenterline = Mathf.Abs(localPoint.x);
                t = Mathf.Clamp01((localPoint.z + halfLength) / length);
            }

            return drop * (0.5f - t);
        }

        // --- Path helpers (formerly private to TrackBlockSpawner). ---

        /// Start/Goal by position in the path, Trigger for any cell whose
        /// content opts in via ITriggerCellContent, Normal otherwise.
        public static BlockType ComputeBlockType(bool isStart, bool isGoal, ITriggerCellContent triggerContent)
        {
            if (isStart) return BlockType.Start;
            if (isGoal) return BlockType.Goal;
            if (triggerContent != null) return BlockType.Trigger;
            return BlockType.Normal;
        }

        /// Travel direction of the incoming segment - None at Start.
        public static Direction ComputeInputDirection(IReadOnlyList<Vector2Int> path, int index)
        {
            if (index == 0) return Direction.None;
            return DirectionFromDelta(path[index] - path[index - 1]);
        }

        /// Travel direction of the outgoing segment - None at Goal.
        public static Direction ComputeOutputDirection(IReadOnlyList<Vector2Int> path, int index)
        {
            if (index == path.Count - 1) return Direction.None;
            return DirectionFromDelta(path[index + 1] - path[index]);
        }

        /// Yaw facing the block's outgoing segment (incoming for the Goal) -
        /// always a multiple of 90°.
        public static float ComputeYawDegrees(IReadOnlyList<Vector2Int> path, int index)
        {
            Vector2Int from = index < path.Count - 1 ? path[index] : path[index - 1];
            Vector2Int to = index < path.Count - 1 ? path[index + 1] : path[index];
            Vector3 forward = new Vector3(to.x - from.x, 0f, to.y - from.y);
            return Quaternion.LookRotation(forward, Vector3.up).eulerAngles.y;
        }

        private static Direction DirectionFromDelta(Vector2Int delta)
        {
            foreach (Direction dir in DirectionExtensions.All)
                if (dir.ToGridOffset() == delta) return dir;
            return Direction.None;
        }
    }
}
