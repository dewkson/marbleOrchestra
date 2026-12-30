using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The terrain puzzle of one level (see AuthoredTerrainSlicer), stored on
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

        [Tooltip("Schaltet das Terrain-Puzzle für dieses Level ein: Karten tragen ihre Terrain-Blöcke mit sich.")]
        [SerializeField] private bool enabled;
        [SerializeField] private TerrainGenerationSettings settings = new TerrainGenerationSettings();
        [SerializeField] private int generatedWidth;
        [SerializeField] private int generatedHeight;
        [SerializeField] private List<TerrainBlockData> blocks = new List<TerrainBlockData>();
        [SerializeField] private List<int> placement = new List<int>();
        [SerializeField] private float minTrackHeight; // lowest groove a valid arrangement may reach - settings.minTrackHeight, or lower if the original solution itself goes lower (trigger falls)
        [SerializeField] private string authoredSource;     // hash of the authored terrain (TerrainAuthoringData) the blocks were cut from - empty: blocks of the old random generator (ticket 0085, Phase 5)
        [SerializeField] private float trackInclineDegrees; // the track system's slope of straight Normal blocks at cutting time - 0 for blocks of the old random generator
        [SerializeField] private float trackCellSize;
        [SerializeField] private List<TerrainSlotFeatures> slotFeatures = new List<TerrainSlotFeatures>(); // features of cells cut without a block (15-Puzzle free slots), see TerrainSlotFeatures
        [SerializeField] private string featureSource;      // hash of the authored terrain's feature layer the blocks' feature snapshots were cut from (ticket 0090, Phase 4) - empty: cut without features

        public bool Enabled => enabled;
        public void SetEnabled(bool value) => enabled = value;
        public TerrainGenerationSettings Settings => settings ?? (settings = new TerrainGenerationSettings());
        public IReadOnlyList<TerrainBlockData> Blocks => blocks;
        public IReadOnlyList<int> Placement => placement;
        public int GeneratedWidth => generatedWidth;
        public int GeneratedHeight => generatedHeight;
        public float MinTrackHeight => minTrackHeight;

        /// The blocks were cut from the level's authored terrain (see
        /// AuthoredTerrainSlicer), not made by the old random generator.
        public bool FromAuthoredTerrain => !string.IsNullOrEmpty(authoredSource);
        public string AuthoredSource => authoredSource;

        /// Height a straight Normal block's own slope takes off the groove
        /// (TrackConstraintSolver.SurfaceInclination) - the validator's
        /// height chain includes it, so it matches the game's track. 0 for
        /// blocks of the old random generator (their chain never had slopes).
        public float StraightTrackDrop => trackCellSize * Mathf.Tan(trackInclineDegrees * Mathf.Deg2Rad);

        /// After Assign: the blocks come from an authored terrain.
        public void SetAuthoredSource(string sourceHash, float inclineDegrees, float cellSize)
        {
            authoredSource = sourceHash;
            trackInclineDegrees = inclineDegrees;
            trackCellSize = cellSize;
        }

        /// After cutting: the blocks carry the features of a layer with this
        /// hash (TerrainFeatureLayer.ComputeHash, see TerrainBlockFeatures).
        public void SetFeatureSource(string sourceHash) => featureSource = sourceHash;

        /// The features of the cells that got no block when cutting (a
        /// 15-Puzzle's free slots) - shown on their cell while it is empty,
        /// like the authored landscape there (see TerrainSlotFeatures).
        public IReadOnlyList<TerrainSlotFeatures> SlotFeatures => slotFeatures ?? (slotFeatures = new List<TerrainSlotFeatures>());
        public void SetSlotFeatures(List<TerrainSlotFeatures> slots) => slotFeatures = slots ?? new List<TerrainSlotFeatures>();
        public string FeatureSource => featureSource;

        /// The blocks' feature snapshots are what `layer` holds now - false
        /// once trees or rivers were changed since cutting. Blocks cut before
        /// features existed match an empty layer.
        public bool FeaturesMatch(TerrainFeatureLayer layer)
        {
            if (string.IsNullOrEmpty(featureSource)) return layer == null || layer.IsEmpty;
            return layer != null && featureSource == layer.ComputeHash();
        }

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
            authoredSource = null;
            featureSource = null;
            slotFeatures = new List<TerrainSlotFeatures>();
            trackInclineDegrees = 0f;
            trackCellSize = 0f;
            generatedWidth = width;
            generatedHeight = height;
            blocks = newBlocks;
            placement = new List<int>(newPlacement);
        }

        public void Clear()
        {
            generatedWidth = 0;
            generatedHeight = 0;
            authoredSource = null;
            featureSource = null;
            SetSlotFeatures(null);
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

        /// The cells that have no block even in the reference solution - a
        /// 15-Puzzle's true gaps (and blocked cells). Their authored terrain
        /// belongs to no card, so showing it gives nothing away (see 0084);
        /// any other cell without a block is only empty for now.
        public HashSet<Vector2Int> GetCellsWithoutOriginalBlock()
        {
            HashSet<Vector2Int> cells = new HashSet<Vector2Int>();
            int[] original = GetOriginalPlacement();
            for (int i = 0; i < original.Length; i++)
                if (original[i] == NoBlock) cells.Add(new Vector2Int(i % generatedWidth, i / generatedWidth));
            return cells;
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
            if (blocks.Count == 0) return "Noch keine Terrain-Blöcke erzeugt.";
            if (!HasTerrainFor(width, height)) return $"Die Blöcke wurden für ein {generatedWidth}×{generatedHeight}-Raster erzeugt, das Level ist jetzt {width}×{height}.";

            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < placement.Count; i++)
            {
                Vector2Int cell = new Vector2Int(i % width, i / width);
                TerrainBlockData block = GetBlock(placement[i]);
                PipeDefinition pipe = pipeAt(i);
                bool blocked = blockedAt(i);

                if (placement[i] != NoBlock && !seen.Add(placement[i])) return $"Block {placement[i]} liegt doppelt (z. B. auf {cell}).";

                if (blocked)
                {
                    if (block == null || block.Kind != TerrainBlockKind.Fixed) return $"Zelle {cell} ist blockiert, hat aber keinen festen Terrain-Block.";
                    continue;
                }

                if (block == null)
                {
                    if (pipe != null) return $"Zelle {cell} hat eine Karte ohne Terrain-Block.";
                    if (!fifteenPuzzle) return $"Leere Zelle {cell} hat keinen Terrain-Block.";
                    continue;
                }

                if (block.Kind == TerrainBlockKind.Fixed) return $"Fester Block {block.BlockId} liegt auf der nicht blockierten Zelle {cell}.";
                if (block.Pipe != pipe) return $"Zelle {cell}: Karte '{(pipe != null ? pipe.PipeId : "-")}' passt nicht zu Block {block.BlockId} ('{(block.Pipe != null ? block.Pipe.PipeId : "-")}').";
            }
            return null;
        }
    }
}
