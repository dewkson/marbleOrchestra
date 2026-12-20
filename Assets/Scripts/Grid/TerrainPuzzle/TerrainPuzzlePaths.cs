using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The track facts of one cell in the ORIGINAL solution, worked out by
    /// AuthoredTerrainSlicer and baked into that cell's block by
    /// TerrainBlockGenerator.
    /// </summary>
    public sealed class TerrainTrackCell
    {
        public bool HasTrack;          // the card has openings (on the path or not)
        public bool OnPath;            // part of an original Start->Goal path
        public Direction EntrySide = Direction.None;
        public Direction ExitSide = Direction.None;
        public float Reference;        // absolute groove floor at the entry (or the flat groove level off the path)
        public int DropSteps;          // always 0 - the track system alone decides the track's heights (0085)
        public readonly float[] SideHeights = { float.NaN, float.NaN, float.NaN, float.NaN }; // relative to Reference, see TerrainBlockData.TrackSideHeight
    }

    /// The landscape plus the original solution's track facts, handed to
    /// TerrainBlockGenerator.Slice (see AuthoredTerrainSlicer).
    public sealed class TerrainGenerationResult
    {
        public bool Success;
        public string Error;
        public TerrainHeightfield Field;
        public TerrainTrackCell[] TrackCells;     // per cell index, null = no track facts (no card / no openings)
        public readonly List<IReadOnlyList<Vector2Int>> OriginalPaths = new List<IReadOnlyList<Vector2Int>>();
    }

    /// <summary>
    /// The terrain puzzle's view of the track: the same Start->Goal walk
    /// the game uses (GridPathTracer) over a plain pipe layer, and the
    /// cell-bound trigger falls - shared by the validator and the stars.
    /// </summary>
    public static class TerrainPuzzlePaths
    {
        /// Every Start cell, bottom row first - the order tracks are
        /// evaluated in, so it must never change.
        public static List<Vector2Int> FindStarts(TerrainPuzzleContext context, TerrainCellPipe[] pipes)
        {
            List<Vector2Int> starts = new List<Vector2Int>();
            for (int index = 0; index < context.CellCount; index++)
            {
                if (!context.Blocked[index] && pipes[index].HasCard && pipes[index].Role == PipeRole.Start) starts.Add(context.Cell(index));
            }
            return starts;
        }

        /// The game's own path walk (GridPathTracer) over a plain pipe layer.
        /// Goals are offered column by column like PathGrid.FindPipesByRole
        /// iterates its [x, y] array, so the preferred Goal matches the game.
        public static PathValidationResult TracePath(TerrainPuzzleContext context, TerrainCellPipe[] pipes, Vector2Int start)
        {
            List<Vector2Int> goals = new List<Vector2Int>();
            for (int x = 0; x < context.Width; x++)
            {
                for (int y = 0; y < context.Height; y++)
                {
                    int index = y * context.Width + x;
                    if (!context.Blocked[index] && pipes[index].HasCard && pipes[index].Role == PipeRole.Goal) goals.Add(new Vector2Int(x, y));
                }
            }

            return GridPathTracer.Trace(start, context.GetOwnArea(start), cell =>
            {
                if (!context.InBounds(cell)) return Direction.None;
                int index = context.Index(cell);
                return context.Blocked[index] || !pipes[index].HasCard ? Direction.None : pipes[index].Connections;
            }, goals);
        }

        /// Fall of the music trigger on this cell for path step i - like
        /// TrackBlockSpawner, Start and Goal never fall.
        public static float FallAt(TerrainPuzzleContext context, Vector2Int cell, int pathIndex, int pathCount)
        {
            if (pathIndex <= 0 || pathIndex >= pathCount - 1) return 0f;
            return Mathf.Max(0f, context.TriggerFall[context.Index(cell)]);
        }
    }
}
