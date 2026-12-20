using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// One cell's pipe card as the terrain puzzle sees it - a plain copy of
    /// the PipeDefinition fields that matter (see AuthoredTerrainSlicer).
    /// </summary>
    public readonly struct TerrainCellPipe
    {
        public readonly PipeDefinition Definition; // may be null even with HasCard (tests)
        public readonly bool HasCard;
        public readonly Direction Connections;
        public readonly PipeRole Role;
        public readonly bool Locked;

        public TerrainCellPipe(PipeDefinition definition, bool hasCard, Direction connections, PipeRole role, bool locked)
        {
            Definition = definition;
            HasCard = hasCard;
            Connections = connections;
            Role = role;
            Locked = locked;
        }

        public static TerrainCellPipe None => default;
    }

    /// <summary>
    /// Everything of a level that stays bound to the CELL while terrain
    /// blocks move around (see LevelData's content layer): blocked cells,
    /// the music triggers' fall heights, Start heights and SubLevel areas.
    /// A plain snapshot (built from LevelData by TerrainPuzzleLevelBridge),
    /// so generator and validator stay pure logic without any Unity object.
    /// </summary>
    public sealed class TerrainPuzzleContext
    {
        public readonly int Width;
        public readonly int Height;
        public readonly bool FifteenPuzzle;
        public readonly bool[] Blocked;
        public readonly float[] TriggerFall;  // cell-bound fall of a music trigger (see ITriggerCellContent.FallHeight), 0 = none
        public readonly bool[] HasTrigger;
        public readonly float[] StartHeight;  // resolved like TrackBlockSpawner.ResolveStartHeight
        public readonly List<RectInt> SubLevelAreas;
        public readonly List<int> SubLevelLoopSteps;   // resolved Takt per SubLevel (LevelData.ResolveLoopLengthSteps), aligned with SubLevelAreas
        public int LevelLoopSteps;                     // Takt of a level without SubLevels / a cell in none; 0 = each track loops with its own length
        public readonly int[] SoundKey;               // which sound a cell's music trigger plays (same key = same sound asset), 0 = silent
        public readonly List<string> SoundNames = new List<string> { "-" }; // display name per sound key

        public TerrainPuzzleContext(int width, int height, bool fifteenPuzzle)
        {
            Width = width;
            Height = height;
            FifteenPuzzle = fifteenPuzzle;
            Blocked = new bool[width * height];
            TriggerFall = new float[width * height];
            HasTrigger = new bool[width * height];
            StartHeight = new float[width * height];
            SubLevelAreas = new List<RectInt>();
            SubLevelLoopSteps = new List<int>();
            SoundKey = new int[width * height];
        }

        /// Registers a sound and returns its key (1, 2, ...) - call once per
        /// distinct sound asset.
        public int AddSound(string name)
        {
            SoundNames.Add(name);
            return SoundNames.Count - 1;
        }

        /// The Takt a track starting at this cell loops on (see
        /// MarbleController.ResolveStepsPerLoop).
        public int ResolveLoopSteps(Vector2Int cell)
        {
            for (int i = 0; i < SubLevelAreas.Count; i++)
                if (SubLevelAreas[i].Contains(cell)) return i < SubLevelLoopSteps.Count ? SubLevelLoopSteps[i] : LevelLoopSteps;
            return LevelLoopSteps;
        }

        public int CellCount => Width * Height;
        public int Index(Vector2Int cell) => cell.y * Width + cell.x;
        public Vector2Int Cell(int index) => new Vector2Int(index % Width, index / Width);
        public bool InBounds(Vector2Int cell) => cell.x >= 0 && cell.x < Width && cell.y >= 0 && cell.y < Height;

        /// Same rule as PathGrid.GetOwnSubLevelArea: the owning SubLevel's
        /// area, the whole grid without SubLevels, or just the cell itself
        /// for a cell in no SubLevel.
        public RectInt GetOwnArea(Vector2Int cell)
        {
            if (SubLevelAreas.Count == 0) return new RectInt(0, 0, Width, Height);
            foreach (RectInt area in SubLevelAreas)
                if (area.Contains(cell)) return area;
            return new RectInt(cell.x, cell.y, 1, 1);
        }

        /// Every puzzle area: one per SubLevel, or the whole grid.
        public IEnumerable<RectInt> Areas()
        {
            if (SubLevelAreas.Count == 0) yield return new RectInt(0, 0, Width, Height);
            else foreach (RectInt area in SubLevelAreas) yield return area;
        }
    }
}
