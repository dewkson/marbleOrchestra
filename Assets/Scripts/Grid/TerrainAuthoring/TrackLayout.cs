using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The level's cell layers as TrackLayout needs them - a plain snapshot
    /// (see FromLevel), so the layout logic and its tests need no assets.
    /// </summary>
    public sealed class TrackLayoutInput
    {
        public readonly int Width;
        public readonly int Height;
        public readonly Direction[] Connections;     // the card's openings, None = no card
        public readonly PipeRole[] Roles;
        public readonly bool[] Blocked;
        public readonly ITriggerCellContent[] Triggers; // null = no trigger content
        public readonly float[] StartHeight;            // resolved like TrackBlockSpawner.ResolveStartHeight
        public readonly List<RectInt> SubLevelAreas = new List<RectInt>();

        public TrackLayoutInput(int width, int height)
        {
            Width = width;
            Height = height;
            int count = width * height;
            Connections = new Direction[count];
            Roles = new PipeRole[count];
            Blocked = new bool[count];
            Triggers = new ITriggerCellContent[count];
            StartHeight = new float[count];
        }

        public int Index(Vector2Int cell) => cell.y * Width + cell.x;
        public bool InBounds(Vector2Int cell) => cell.x >= 0 && cell.y >= 0 && cell.x < Width && cell.y < Height;
        public bool HasCard(int index) => !Blocked[index] && Connections[index] != Direction.None;

        /// Same rule as PathGrid.GetOwnSubLevelArea.
        public RectInt GetOwnArea(Vector2Int cell)
        {
            if (SubLevelAreas.Count == 0) return new RectInt(0, 0, Width, Height);
            foreach (RectInt area in SubLevelAreas)
                if (area.Contains(cell)) return area;
            return new RectInt(cell.x, cell.y, 1, 1);
        }

        /// The level as it is authored right now. fallbackStartHeight is the
        /// spawner's startHeight (cells in no SubLevel and without override).
        public static TrackLayoutInput FromLevel(LevelData level, float fallbackStartHeight)
        {
            TrackLayoutInput input = new TrackLayoutInput(level.Width, level.Height);
            foreach (SubLevelDefinition subLevel in level.SubLevels) input.SubLevelAreas.Add(subLevel.Area);

            for (int index = 0; index < input.Width * input.Height; index++)
            {
                Vector2Int cell = new Vector2Int(index % input.Width, index / input.Width);
                input.Blocked[index] = level.IsBlockedAt(index);
                PipeDefinition pipe = !input.Blocked[index] && index < level.Pipes.Count ? level.Pipes[index] : null;
                input.Connections[index] = pipe != null ? pipe.Connections : Direction.None;
                input.Roles[index] = pipe != null ? pipe.Role : PipeRole.Normal;
                input.Triggers[index] = !input.Blocked[index] && index < level.Contents.Count ? level.Contents[index] as ITriggerCellContent : null;

                float? cellOverride = level.GetHeightOverrideAt(index);
                float start = fallbackStartHeight;
                if (cellOverride.HasValue) start = cellOverride.Value;
                else
                {
                    foreach (SubLevelDefinition subLevel in level.SubLevels)
                    {
                        if (!subLevel.Area.Contains(cell)) continue;
                        start = subLevel.StartHeight;
                        break;
                    }
                }
                input.StartHeight[index] = start;
            }
            return input;
        }
    }

    /// <summary>
    /// One cell with a rail block as TrackBlockSpawner would build it in
    /// the authored (solved) layout: either a block of a complete
    /// Start->Goal track (Solution) or a decorative preview block of a
    /// card no complete track uses (flat, at PreviewHeight - see
    /// TrackBlockSpawner.SyncPreviewBlocks).
    /// </summary>
    public sealed class TrackLayoutCell
    {
        public Vector2Int Cell;
        public TrackBlockSolution Solution; // null for a preview block
        public float PreviewHeight;         // preview blocks: body height = shoulder level
        public bool ClosedEnd;              // Start/Goal profile (never curved)

        public bool IsPreview => Solution == null;
    }

    /// <summary>
    /// Where the track's rails are and how high their tops (shoulders) sit,
    /// worked out from the level alone - no Play mode, nothing spawned - with
    /// the track system's own rules (TrackConstraintSolver). This is the
    /// fixed frame the terrain authoring works inside (see
    /// BaseTerrainGenerator): the terrain adapts to it, never the other way.
    ///
    /// Complete tracks: every Start (column by column, like
    /// PathGrid.FindPipesByRole) traced with GridPathTracer inside its own
    /// SubLevel, solved by TrackConstraintSolver. Every other card with
    /// openings becomes a preview block, its height chained like
    /// TrackBlockSpawner.ResolvePreviewHeights (from the track block it
    /// branches off, minus trigger falls; first Start wins), else its own
    /// start height.
    /// </summary>
    public sealed class TrackLayout
    {
        public readonly int Width;
        public readonly int Height;
        public readonly TrackSolverSettings Settings;
        public readonly List<IReadOnlyList<TrackBlockSolution>> Tracks = new List<IReadOnlyList<TrackBlockSolution>>();
        private readonly Dictionary<Vector2Int, TrackLayoutCell> cells = new Dictionary<Vector2Int, TrackLayoutCell>();

        public IEnumerable<TrackLayoutCell> Cells => cells.Values;
        public int RailCellCount => cells.Count;
        public bool TryGetCell(Vector2Int cell, out TrackLayoutCell railCell) => cells.TryGetValue(cell, out railCell);

        private TrackLayout(int width, int height, TrackSolverSettings settings)
        {
            Width = width;
            Height = height;
            Settings = settings;
        }

        public static TrackLayout Build(TrackLayoutInput input, TrackSolverSettings settings)
        {
            TrackLayout layout = new TrackLayout(input.Width, input.Height, settings);

            List<Vector2Int> starts = new List<Vector2Int>();
            List<Vector2Int> goals = new List<Vector2Int>();
            for (int x = 0; x < input.Width; x++)
            {
                for (int y = 0; y < input.Height; y++)
                {
                    int index = y * input.Width + x;
                    if (!input.HasCard(index)) continue;
                    if (input.Roles[index] == PipeRole.Start) starts.Add(new Vector2Int(x, y));
                    else if (input.Roles[index] == PipeRole.Goal) goals.Add(new Vector2Int(x, y));
                }
            }

            List<PathValidationResult> results = new List<PathValidationResult>();
            foreach (Vector2Int start in starts)
            {
                results.Add(GridPathTracer.Trace(start, input.GetOwnArea(start), cell =>
                {
                    if (!input.InBounds(cell)) return Direction.None;
                    int index = input.Index(cell);
                    return input.HasCard(index) ? input.Connections[index] : Direction.None;
                }, goals));
            }

            // Complete tracks (TrackBlockSpawner.BuildTrack).
            Dictionary<Vector2Int, float> chained = new Dictionary<Vector2Int, float>();
            foreach (PathValidationResult result in results)
            {
                if (!result.GoalReached || result.OrderedPath.Count < 2) continue;
                if (layout.cells.ContainsKey(result.OrderedPath[0])) continue; // a second Start on the same track

                List<TrackBlockSolution> track = TrackConstraintSolver.SolvePath(result.OrderedPath,
                    input.StartHeight[input.Index(result.OrderedPath[0])],
                    cell => input.Triggers[input.Index(cell)], settings);
                layout.Tracks.Add(track);

                foreach (TrackBlockSolution block in track)
                {
                    layout.cells[block.Cell] = new TrackLayoutCell
                    {
                        Cell = block.Cell,
                        Solution = block,
                        ClosedEnd = block.Type == BlockType.Start || block.Type == BlockType.Goal
                    };
                    chained[block.Cell] = block.Height; // the spawner seeds the preview chain with the block's local Y
                }
            }

            // Preview chain (TrackBlockSpawner.ResolvePreviewHeights).
            foreach (PathValidationResult result in results)
            {
                if (result.ConnectedOrder == null || result.ConnectedOrder.Count == 0) continue;
                Vector2Int startCell = result.ConnectedOrder[0];
                foreach (Vector2Int cell in result.ConnectedOrder)
                {
                    if (chained.ContainsKey(cell)) continue;
                    if (cell == startCell)
                    {
                        chained[cell] = input.StartHeight[input.Index(cell)];
                        continue;
                    }
                    if (!result.CameFrom.TryGetValue(cell, out Vector2Int parent) || !chained.TryGetValue(parent, out float parentHeight)) continue;
                    chained[cell] = parentHeight - TrackConstraintSolver.ResolveTriggerFall(input.Triggers[input.Index(cell)], settings);
                }
            }

            // Every other card with openings (TrackBlockSpawner.SyncPreviewBlocks).
            for (int index = 0; index < input.Width * input.Height; index++)
            {
                Vector2Int cell = new Vector2Int(index % input.Width, index / input.Width);
                if (!input.HasCard(index) || layout.cells.ContainsKey(cell)) continue;

                float height = chained.TryGetValue(cell, out float value) ? value : input.StartHeight[index];
                PipeRole role = input.Roles[index];
                layout.cells[cell] = new TrackLayoutCell
                {
                    Cell = cell,
                    PreviewHeight = Mathf.Max(height, settings.MinBlockHeight),
                    ClosedEnd = role == PipeRole.Start || role == PipeRole.Goal
                };
            }

            return layout;
        }

        /// Spawner-local height of the rail block's top on `cell` at a point
        /// given relative to the cell center (world units) - only meaningful
        /// outside the groove. False if the cell has no rail.
        public bool TryGetShoulderHeight(Vector2Int cell, Vector2 offsetFromCellCenter, out float height)
        {
            height = 0f;
            if (!cells.TryGetValue(cell, out TrackLayoutCell rail)) return false;
            height = rail.IsPreview
                ? rail.PreviewHeight
                : TrackConstraintSolver.ShoulderHeightAt(rail.Solution, offsetFromCellCenter, Settings, rail.ClosedEnd);
            return true;
        }

        /// -1 closed at the entry (Start), +1 closed at the exit (Goal), 0
        /// through-running - see TrackConstraintSolver.CenterlineDistance.
        public static int ClosedSide(TrackLayoutCell rail) =>
            !rail.ClosedEnd || rail.IsPreview ? 0 : rail.Solution.Type == BlockType.Start ? -1 : 1;

        /// Distance (world units) of a point (relative to the cell center)
        /// from the groove centerline of the track block on `cell`. False
        /// for cells without a track block - preview cards have no solved
        /// direction and stay whole flat blocks.
        public bool TryGetCenterlineDistance(Vector2Int cell, Vector2 offsetFromCellCenter, out float distance)
        {
            distance = float.PositiveInfinity;
            if (!cells.TryGetValue(cell, out TrackLayoutCell rail) || rail.IsPreview) return false;
            TrackBlockSolution block = rail.Solution;
            Vector3 local = Quaternion.Inverse(block.Rotation) * new Vector3(offsetFromCellCenter.x, 0f, offsetFromCellCenter.y);
            int closedSide = ClosedSide(rail);
            distance = TrackConstraintSolver.CenterlineDistance(local, Settings.CellSize, block.IsTurn && closedSide == 0,
                block.InputDirection.ToLocalVector3(), block.OutputDirection.ToLocalVector3(), closedSide);
            return true;
        }

        /// What the rail fixes on the terrain at a point of `cell`: on a
        /// preview card the whole cell (its flat block top); on a track
        /// block only the corridor - the groove plus `shoulderWidth` of flat
        /// shoulder on either side, at the block's shoulder height. The
        /// rest of a track cell is free landscape (terrain-first workflow:
        /// the blocks become terrain, only the groove is set in).
        public bool TryGetRailPin(Vector2Int cell, Vector2 offsetFromCellCenter, float shoulderWidth, out float height)
        {
            height = 0f;
            if (!cells.TryGetValue(cell, out TrackLayoutCell rail)) return false;
            if (!rail.IsPreview)
            {
                TryGetCenterlineDistance(cell, offsetFromCellCenter, out float distance);
                if (distance > Settings.GrooveRadius + shoulderWidth) return false;
            }
            return TryGetShoulderHeight(cell, offsetFromCellCenter, out height);
        }

        /// Depth of the groove below the shoulder at a point of a track
        /// cell (half circle of GrooveRadius), 0 outside it or on a closed
        /// end's flat half. For the editor preview.
        public float GrooveDepth(Vector2Int cell, Vector2 offsetFromCellCenter)
        {
            if (!TryGetCenterlineDistance(cell, offsetFromCellCenter, out float distance)) return 0f;
            TrackLayoutCell rail = cells[cell];
            int closedSide = ClosedSide(rail);
            if (closedSide != 0)
            {
                Vector3 local = Quaternion.Inverse(rail.Solution.Rotation) * new Vector3(offsetFromCellCenter.x, 0f, offsetFromCellCenter.y);
                if (local.z * closedSide > 0f) return 0f;
            }
            float radius = Settings.GrooveRadius;
            return distance < radius ? Mathf.Sqrt(radius * radius - distance * distance) : 0f;
        }

        /// Signed groove function of a track cell: negative inside the
        /// groove (within GrooveRadius of the centerline, on a closed end
        /// only on its open half), positive outside. +Infinity for cells
        /// without a track block. For RailCellSurface.
        public float GrooveHole(Vector2Int cell, Vector2 offsetFromCellCenter, float inset = 0f)
        {
            if (!TryGetCenterlineDistance(cell, offsetFromCellCenter, out float distance)) return float.PositiveInfinity;
            float s = distance - (Settings.GrooveRadius - inset);
            TrackLayoutCell rail = cells[cell];
            int closedSide = ClosedSide(rail);
            if (closedSide != 0)
            {
                Vector3 local = Quaternion.Inverse(rail.Solution.Rotation) * new Vector3(offsetFromCellCenter.x, 0f, offsetFromCellCenter.y);
                s = Mathf.Max(s, closedSide * local.z + inset);
            }
            return s;
        }

        /// Every complete track's groove centerline as a polyline in
        /// spawner-local X/Z (cell (x, y) centered at (x, y) * cellSize) -
        /// a closed end's piece ends at the block center, a turn's quarter
        /// arc in `arcSegments` pieces. For distances to the track.
        public List<Vector2[]> CenterlinePolylines(int arcSegments = 8)
        {
            List<Vector2[]> result = new List<Vector2[]>();
            float cs = Settings.CellSize;
            foreach (IReadOnlyList<TrackBlockSolution> track in Tracks)
            {
                List<Vector2> points = new List<Vector2>();
                foreach (TrackBlockSolution block in track)
                {
                    Vector2 center = new Vector2(block.Cell.x * cs, block.Cell.y * cs);
                    Vector2 inDir = ToXZ(block.InputDirection.ToLocalVector3());
                    Vector2 outDir = ToXZ(block.OutputDirection.ToLocalVector3());
                    if (block.IsTurn)
                    {
                        // Quarter arc around the corner between the entry
                        // and exit edges (TrackBlock.BuildCurvedMesh).
                        float radius = cs * 0.5f;
                        Vector2 pivot = center + radius * (outDir - inDir);
                        for (int i = 0; i <= arcSegments; i++)
                        {
                            float angle = i / (float)arcSegments * Mathf.PI * 0.5f;
                            points.Add(pivot + radius * (Mathf.Cos(angle) * -outDir + Mathf.Sin(angle) * inDir));
                        }
                        continue;
                    }
                    float half = cs * 0.5f;
                    if (block.Type != BlockType.Start && block.InputDirection != Direction.None) points.Add(center - inDir * half);
                    points.Add(center); // a closed end's piece stops here
                    if (block.Type != BlockType.Goal && block.OutputDirection != Direction.None) points.Add(center + outDir * half);
                }
                result.Add(points.ToArray());
            }
            return result;
        }

        private static Vector2 ToXZ(Vector3 v) => new Vector2(v.x, v.z);

        /// Distance from a point to a set of polylines (world units).
        public static float DistanceToPolylines(Vector2 point, List<Vector2[]> polylines)
        {
            float best = float.PositiveInfinity;
            foreach (Vector2[] line in polylines)
            {
                if (line.Length == 1) best = Mathf.Min(best, (point - line[0]).sqrMagnitude);
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    Vector2 a = line[i], ab = line[i + 1] - a;
                    float t = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
                    best = Mathf.Min(best, (point - (a + t * ab)).sqrMagnitude);
                }
            }
            return Mathf.Sqrt(best);
        }

        /// A short hash of everything the terrain depends on (rail cells,
        /// their heights and slopes, the solver values). Stored with a
        /// generated terrain, so the editor can tell when the track changed
        /// since (see TerrainAuthoringData.TrackFingerprint).
        public string ComputeFingerprint()
        {
            StringBuilder text = new StringBuilder();
            text.Append(Width).Append('x').Append(Height).Append('|')
                .Append(Settings.CellSize.ToString("F4")).Append('|').Append(Settings.GrooveRadius.ToString("F4")).Append('|')
                .Append(Settings.NormalInclinationDegrees.ToString("F3")).Append('|');

            List<TrackLayoutCell> sorted = new List<TrackLayoutCell>(cells.Values);
            sorted.Sort((a, b) => a.Cell.y != b.Cell.y ? a.Cell.y.CompareTo(b.Cell.y) : a.Cell.x.CompareTo(b.Cell.x));
            foreach (TrackLayoutCell rail in sorted)
            {
                text.Append(rail.Cell.x).Append(',').Append(rail.Cell.y).Append(':');
                if (rail.IsPreview) text.Append('p').Append(rail.PreviewHeight.ToString("F4"));
                else
                {
                    TrackBlockSolution s = rail.Solution;
                    text.Append((int)s.InputDirection).Append('/').Append((int)s.OutputDirection).Append('/')
                        .Append(s.Height.ToString("F4")).Append('/').Append(s.Drop.ToString("F4"));
                }
                text.Append(';');
            }

            unchecked
            {
                ulong hash = 14695981039346656037UL; // FNV-1a
                foreach (char c in text.ToString())
                {
                    hash ^= c;
                    hash *= 1099511628211UL;
                }
                return hash.ToString("x16");
            }
        }
    }
}
