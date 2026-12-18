using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Step 3-4 of the terrain puzzle pipeline: cuts the continuous
    /// landscape (TerrainHeightfield) into one TerrainBlockData per cell -
    /// never generating any block's terrain on its own, so every block's
    /// edge samples are the very samples its original neighbour has.
    ///
    /// Which cells get a block:
    /// - a cell with a pipe card -> Card (movable unless the pipe is locked)
    /// - an empty buildable cell -> EmptyCard in Card Swap (an empty card
    ///   swaps like any other), NO block in 15-Puzzle (it's the free slot)
    /// - a blocked cell -> Fixed (its terrain never moves)
    /// Block ids follow the cell order (row by row from the bottom), so the
    /// same level always gets the same ids.
    /// </summary>
    public static class TerrainBlockGenerator
    {
        public static List<TerrainBlockData> Slice(TerrainPuzzleContext context, TerrainCellPipe[] pipes, TerrainGenerationResult generation, out int[] placement)
        {
            TerrainHeightfield field = generation.Field;
            int resolution = field.Resolution;
            List<TerrainBlockData> blocks = new List<TerrainBlockData>();
            placement = new int[context.CellCount];

            for (int index = 0; index < context.CellCount; index++)
            {
                placement[index] = TerrainPuzzleData.NoBlock;
                Vector2Int cell = context.Cell(index);
                TerrainCellPipe pipe = pipes[index];

                TerrainBlockKind kind;
                if (context.Blocked[index]) kind = TerrainBlockKind.Fixed;
                else if (pipe.HasCard) kind = TerrainBlockKind.Card;
                else if (!context.FifteenPuzzle) kind = TerrainBlockKind.EmptyCard;
                else continue; // 15-Puzzle free slot

                bool isCard = kind == TerrainBlockKind.Card;
                TerrainBlockData block = new TerrainBlockData(blocks.Count, cell, kind,
                    isCard ? pipe.Definition : null,
                    isCard ? pipe.Connections : Direction.None,
                    isCard ? pipe.Role : PipeRole.Normal,
                    isCard && pipe.Locked,
                    resolution);

                TerrainTrackCell track = isCard ? generation.TrackCells[index] : null;
                float reference = track != null ? track.Reference : field.GetCellCenterHeight(cell);

                float[] heights = new float[resolution * resolution];
                TerrainFeature[] features = new TerrainFeature[resolution * resolution];
                int originX = cell.x * (resolution - 1);
                int originY = cell.y * (resolution - 1);
                for (int j = 0; j < resolution; j++)
                {
                    for (int i = 0; i < resolution; i++)
                    {
                        heights[j * resolution + i] = field.GetHeight(originX + i, originY + j) - reference;
                        features[j * resolution + i] = field.GetFeature(originX + i, originY + j);
                    }
                }
                block.SetTerrain(reference, heights, features);

                if (track != null)
                {
                    block.SetTrack((float[])track.SideHeights.Clone(), track.OnPath, track.EntrySide, track.ExitSide, track.DropSteps);
                }
                else
                {
                    block.SetTrack(new[] { float.NaN, float.NaN, float.NaN, float.NaN }, false, Direction.None, Direction.None, 0);
                }

                placement[index] = block.BlockId;
                blocks.Add(block);
            }

            return blocks;
        }
    }
}
