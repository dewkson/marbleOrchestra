using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The terrain puzzle of one level (see TerrainGenerator), stored on
    /// LevelData: the generation settings, every terrain block cut from
    /// the generated landscape, and which block lies on which cell right
    /// now (Placement - the layout the player starts from, shuffled by the
    /// Level Grid Editor's Randomize together with the pipe layer).
    ///
    /// The reference solution is never lost: every block keeps the cell it
    /// was cut from (TerrainBlockData.OriginalCell), so the original
    /// arrangement - the only one that reproduces the landscape and the
    /// intended music exactly - can always be rebuilt (GetOriginalPlacement).
    ///
    /// Placement must stay in step with LevelData's pipe layer: the block
    /// on a cell carries the pipe card lying there. Every editor tool that
    /// moves pipes (Randomize, drag swap) moves the blocks along; any other
    /// pipe edit makes the terrain stale (FindInconsistency) until it is
    /// generated again.
    /// </summary>
    [Serializable]
    public class TerrainPuzzleData
    {
        public const int NoBlock = -1;

        [Tooltip("Enables the terrain puzzle for this level (see TerrainGenerator).")]
        [SerializeField] private bool enabled;
        [SerializeField] private TerrainGenerationSettings settings = new TerrainGenerationSettings();
        [SerializeField] private int generatedWidth;
        [SerializeField] private int generatedHeight;
        [SerializeField] private List<TerrainBlockData> blocks = new List<TerrainBlockData>();
        [SerializeField] private List<int> placement = new List<int>();
        [SerializeField] private float minTrackHeight; // lowest groove a valid arrangement may reach - settings.minTrackHeight, or lower if the original solution itself goes lower (trigger falls)

        public bool Enabled => enabled;
        public void SetEnabled(bool value) => enabled = value;
        public TerrainGenerationSettings Settings => settings ?? (settings = new TerrainGenerationSettings());
        public IReadOnlyList<TerrainBlockData> Blocks => blocks;
        public IReadOnlyList<int> Placement => placement;
        public int GeneratedWidth => generatedWidth;
        public int GeneratedHeight => generatedHeight;
        public float MinTrackHeight => minTrackHeight;

        /// Generated terrain exists and matches this grid size.
        public bool HasTerrainFor(int width, int height) =>
            blocks.Count > 0 && generatedWidth == width && generatedHeight == height && placement.Count == width * height;

        public TerrainBlockData GetBlock(int blockId) =>
            blockId >= 0 && blockId < blocks.Count ? blocks[blockId] : null;

        public int GetBlockIdAt(int cellIndex) =>
            cellIndex >= 0 && cellIndex < placement.Count ? placement[cellIndex] : NoBlock;

        public void Assign(int width, int height, List<TerrainBlockData> newBlocks, int[] newPlacement, float newMinTrackHeight)
        {
            minTrackHeight = newMinTrackHeight;
            generatedWidth = width;
            generatedHeight = height;
            blocks = newBlocks;
            placement = new List<int>(newPlacement);
        }

        public void Clear()
        {
            generatedWidth = 0;
            generatedHeight = 0;
            blocks.Clear();
            placement.Clear();
        }

        public int[] GetPlacementArray() => placement.ToArray();

        public void SetPlacement(int[] newPlacement)
        {
            if (newPlacement == null || newPlacement.Length != placement.Count) return;
            for (int i = 0; i < newPlacement.Length; i++) placement[i] = newPlacement[i];
        }

        public void SwapPlacement(int cellA, int cellB)
        {
            if (cellA < 0 || cellB < 0 || cellA >= placement.Count || cellB >= placement.Count) return;
            (placement[cellA], placement[cellB]) = (placement[cellB], placement[cellA]);
        }

        /// The reference solution: every block on the cell it was cut from.
        public int[] GetOriginalPlacement()
        {
            int[] original = new int[generatedWidth * generatedHeight];
            for (int i = 0; i < original.Length; i++) original[i] = NoBlock;
            foreach (TerrainBlockData block in blocks)
            {
                int index = block.OriginalCell.y * generatedWidth + block.OriginalCell.x;
                if (index >= 0 && index < original.Length) original[index] = block.BlockId;
            }
            return original;
        }

        /// The first reason Placement no longer matches the level's pipe
        /// layer (a pipe edited/added/removed after generating, a cell
        /// (un)blocked, a resize), or null if everything matches.
        /// pipeAt/blockedAt read LevelData by cell index; freeCellsHaveNoBlock
        /// is true in 15-Puzzle, where a card-less cell is the empty slot.
        public string FindInconsistency(int width, int height, Func<int, PipeDefinition> pipeAt, Func<int, bool> blockedAt, bool fifteenPuzzle)
        {
            if (blocks.Count == 0) return "No terrain generated yet.";
            if (!HasTerrainFor(width, height)) return $"Terrain was generated for a {generatedWidth}x{generatedHeight} grid, the level is now {width}x{height}.";

            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < placement.Count; i++)
            {
                Vector2Int cell = new Vector2Int(i % width, i / width);
                TerrainBlockData block = GetBlock(placement[i]);
                PipeDefinition pipe = pipeAt(i);
                bool blocked = blockedAt(i);

                if (placement[i] != NoBlock && !seen.Add(placement[i])) return $"Block {placement[i]} is placed twice (e.g. on {cell}).";

                if (blocked)
                {
                    if (block == null || block.Kind != TerrainBlockKind.Fixed) return $"Cell {cell} is blocked but has no fixed terrain block.";
                    continue;
                }

                if (block == null)
                {
                    if (pipe != null) return $"Cell {cell} holds a pipe without a terrain block.";
                    if (!fifteenPuzzle) return $"Empty cell {cell} has no terrain block.";
                    continue;
                }

                if (block.Kind == TerrainBlockKind.Fixed) return $"Fixed block {block.BlockId} lies on the unblocked cell {cell}.";
                if (block.Pipe != pipe) return $"Cell {cell}: pipe '{(pipe != null ? pipe.PipeId : "-")}' does not match block {block.BlockId} ('{(block.Pipe != null ? block.Pipe.PipeId : "-")}').";
            }
            return null;
        }
    }
}
