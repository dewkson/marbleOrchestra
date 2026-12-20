using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// A card picture with a frame (see 0030) - used for blocked cells,
    /// whose look can't live on a PipeDefinition since they hold no pipe.
    /// A null Image means "no picture".
    /// </summary>
    [System.Serializable]
    public class CardLook
    {
        [SerializeField] private Sprite image;

        public Sprite Image => image;

        public CardLook(Sprite image)
        {
            this.image = image;
        }
    }

    /// <summary>
    /// A single per-cell color override (see 0050) - a thin wrapper rather
    /// than a raw Color so a List&lt;ColorOverride&gt; can use null to mean
    /// "not set", the same convention CardLook already uses for
    /// blockedLooks (a raw Color has no such sentinel value).
    /// </summary>
    [System.Serializable]
    public class ColorOverride
    {
        [SerializeField] private Color color;

        public Color Color => color;

        public ColorOverride(Color color)
        {
            this.color = color;
        }
    }

    /// <summary>
    /// Names and bounds one SubLevel (see 0046): a rectangular area of the
    /// parent LevelData's big grid, e.g. "Xylophon" or "Percussion". Order
    /// in LevelData.SubLevels IS the progression order - there's no
    /// separate index field. A plain serializable class rather than its
    /// own ScriptableObject, since a SubLevel has no identity outside the
    /// LevelData it's carved out of.
    /// </summary>
    [System.Serializable]
    public class SubLevelDefinition
    {
        [SerializeField] private string subLevelName = "SubLevel";
        [SerializeField] private RectInt area = new RectInt(0, 0, 1, 1);
        [SerializeField] private float startHeight = 1f; // world/spawner-local Y of THIS SubLevel's own Start block - see TrackBlockSpawner.ResolveStartHeight (0047 follow-up). Now only a FALLBACK (0050): a per-cell height override set directly on the Start pipe or a blocked cell (LevelData.SetHeightOverrideAt) takes priority; this only applies when no such override exists, and this spawner's own global startHeight field is the next fallback when no SubLevel owns a given cell at all

        [Tooltip("This SubLevel's own Takt in steps - e.g. a short kick loop next to a longer melody. 0 = use the level's Takt (LevelData.LoopLengthSteps). Every track starts on the same beat 0, so SubLevels whose Takte are multiples of each other always share a downbeat.")]
        [SerializeField] private int loopLengthSteps;

        [Tooltip("Default color of every TrackBlock in this SubLevel (2D planning and 3D play, see 0068) - an instrument cell's color and a per-cell Custom Block Color win over it.")]
        [SerializeField] private BlockColorSettings blockColors = new BlockColorSettings();

        [Tooltip("Optional icon of this SubLevel (e.g. its instrument, see 0073) - shown in the in-game progress bar (SubLevelProgressUI): grayscale while unsolved, in full color once solved.")]
        [SerializeField] private Sprite icon;

        public string Name => subLevelName;
        public Sprite Icon => icon;
        public void SetIcon(Sprite newIcon) => icon = newIcon;
        public BlockColorSettings BlockColors => blockColors ?? (blockColors = new BlockColorSettings());
        public RectInt Area => area;
        public float StartHeight => startHeight;
        public int LoopLengthSteps => Mathf.Max(0, loopLengthSteps);
        public void SetLoopLengthSteps(int steps) => loopLengthSteps = Mathf.Max(0, steps);

        public SubLevelDefinition(string subLevelName, RectInt area, float startHeight = 1f)
        {
            this.subLevelName = subLevelName;
            this.area = area;
            this.startHeight = startHeight;
        }

        public void SetName(string newName) => subLevelName = newName;
        public void SetArea(RectInt newArea) => area = newArea;
        public void SetStartHeight(float newStartHeight) => startHeight = newStartHeight;
    }

    /// <summary>
    /// Describes a level's grid size and its two independent layers:
    /// pipes (swappable) and contents (fixed to the cell, e.g. sound triggers).
    /// Both are stored row-major (index = y * width + x), y = 0 at the bottom row.
    /// </summary>
    [CreateAssetMenu(fileName = "Level_", menuName = "MarbleOrchestra/Level Data")]
    public class LevelData : ScriptableObject
    {
        [SerializeField] private int width = 4;
        [SerializeField] private int height = 3;
        [Tooltip("How the player rearranges cards (see 0063): Card Swap trades any two unlocked cards, 15-Puzzle slides cards into free (empty, non-blocked) cells.")]
        [SerializeField] private GameMode gameMode = GameMode.CardSwap;
        [Tooltip("Loop length in steps (one beat each). Only the blocks between Start and Goal count - Start/Goal are silent and overlap the neighbouring laps, so a 16-step loop is an 18-block track. Every track's lap is rounded up to whole loops, so all tracks restart on a shared downbeat. 0 = each track loops with its own step count.")]
        [SerializeField] private int loopLengthSteps = 16;
        [FormerlySerializedAs("cards")]
        [SerializeField] private List<PipeDefinition> pipes = new List<PipeDefinition>();
        [SerializeField] private List<CellContentDefinition> contents = new List<CellContentDefinition>();
        [Tooltip("Cells marked here can't hold a pipe or content and are impassable - lets a level use only part of a larger rectangular grid.")]
        [SerializeField] private List<bool> blocked = new List<bool>();
        [Tooltip("Per-cell height override for a Start pipe or a blocked cell (see 0050) - editable per-cell in the Level Grid Editor's Selected Cell panel. NaN means \"not set\": TrackBlockSpawner.ResolveStartHeight then falls back to the owning SubLevel's own Start Height (or this spawner's global startHeight with no SubLevels at all).")]
        [SerializeField] private List<float> heightOverrides = new List<float>();
        [Tooltip("Frame width of every card picture in this level, as a fraction of the card's edge length (see 0030).")]
        [Range(0f, 0.3f)]
        [SerializeField] private float cardBorderThickness = 0.07f;
        [Tooltip("Card frame color (see 0030) - the default state.")]
        [SerializeField] private Color cardBorderColor = Color.white;
        [Tooltip("Card frame color of locked (fixed) cards.")]
        [SerializeField] private Color lockedBorderColor = new Color(1f, 0.45f, 0f);
        [Tooltip("Card frame color of a blocked cell.")]
        [SerializeField] private Color blockedBorderColor = new Color(1f, 0.2f, 0.2f);
        [Tooltip("Card frame color of every pipe on a valid route (Start connected to Goal).")]
        [SerializeField] private Color pathCompleteBorderColor = new Color(0.35f, 0.9f, 0.45f);
        [Tooltip("Draw the white pipe arms/hub on top of card pictures (see 0030). Turn off when the pictures already show the pipes themselves. Cards without a picture always show them.")]
        [SerializeField] private bool showPipesOnImageCards = true;
        [Tooltip("Optional picture + frame per blocked cell (see 0030), shown in the 2D planning view. Entries for non-blocked cells are ignored.")]
        [SerializeField] private List<CardLook> blockedLooks = new List<CardLook>();
        [Tooltip("Optional per-cell TrackBlock color (see 0050) - bound to the cell, not to the card lying on it; wins over the instrument color and the SubLevel's default color (see ResolveCellBlockColor). Null = not set.")]
        [SerializeField] private List<ColorOverride> blockColorOverrides = new List<ColorOverride>();
        [Tooltip("Optional per-cell visual effect (see 0068), fired when the marble triggers this cell's block - authored in the Level Grid Editor's Visuals tab, independent of the cell's content. Type None = no effect.")]
        [SerializeField] private List<CellVisualEffect> visualEffects = new List<CellVisualEffect>();
        [Tooltip("Base block color for cells outside every SubLevel, or the whole grid when the level has no SubLevels (see 0068).")]
        [SerializeField] private BlockColorSettings defaultBlockColors = new BlockColorSettings();
        [Tooltip("Whether a Trigger block's instrument element (Xylophone bar, drum, external model) still flashes, scales up and plays its hit clip when hit. Off = visuals only come from the Visuals tab's effects (see 0068).")]
        [SerializeField] private bool instrumentHitAnimation = true;
        [Tooltip("Radius of the rounded top edges of every 3D TrackBlock (see 0074). 0 = sharp box edges. Clamped per block so it never reaches into the groove.")]
        [SerializeField, Min(0f)] private float blockEdgeRadius = 0.05f;
        [Tooltip("How the 3D view is built (see 0088). Blocks = separate track and filler blocks with edges (the classic look). Seamless Terrain = the rail blocks are embedded in one continuous terrain without edges or steps.")]
        [SerializeField] private SurfaceStyle surfaceStyle = SurfaceStyle.Blocks;
        [Tooltip("SubLevels (see 0046) carve this grid into named, ordered puzzle areas the player progresses through one at a time. Empty = the whole grid is a single implicit SubLevel.")]
        [SerializeField] private List<SubLevelDefinition> subLevels = new List<SubLevelDefinition>();
        [Tooltip("Terrain-Puzzle: das modellierte Terrain, in einen Block pro Feld geschnitten; die Blöcke wandern mit ihren Karten. Wird im Level Grid Editor, Reiter Terrain, bearbeitet.")]
        [SerializeField] private TerrainPuzzleData terrainPuzzle = new TerrainPuzzleData();
        [Tooltip("Authored landscape of this level (see TerrainAuthoringData, ticket 0085): generated from the track, then sculpted by hand. A separate asset; edited in the Level Grid Editor's Terrain tab. Used by Seamless Terrain.")]
        [SerializeField] private TerrainAuthoringData terrainAuthoring;

        public int Width => width;
        public int Height => height;
        public GameMode GameMode => gameMode;
        public void SetGameMode(GameMode mode) => gameMode = mode;
        public Color CardBorderColor => cardBorderColor;
        public Color LockedBorderColor => lockedBorderColor;
        public Color BlockedBorderColor => blockedBorderColor;
        public Color PathCompleteBorderColor => pathCompleteBorderColor;

        public void SetCardBorderColors(Color normal, Color locked, Color blocked, Color pathComplete)
        {
            cardBorderColor = normal;
            lockedBorderColor = locked;
            blockedBorderColor = blocked;
            pathCompleteBorderColor = pathComplete;
        }

        public bool ShowPipesOnImageCards => showPipesOnImageCards;
        public void SetShowPipesOnImageCards(bool show) => showPipesOnImageCards = show;
        public float CardBorderThickness => Mathf.Clamp(cardBorderThickness, 0f, 0.3f);
        public void SetCardBorderThickness(float thickness) => cardBorderThickness = Mathf.Clamp(thickness, 0f, 0.3f);
        public int LoopLengthSteps => Mathf.Max(0, loopLengthSteps);

        public void SetLoopLengthSteps(int steps) => loopLengthSteps = Mathf.Max(0, steps);
        public IReadOnlyList<PipeDefinition> Pipes => pipes;
        public IReadOnlyList<CellContentDefinition> Contents => contents;
        public IReadOnlyList<bool> Blocked => blocked;
        public IReadOnlyList<float> HeightOverrides => heightOverrides;
        public IReadOnlyList<CardLook> BlockedLooks => blockedLooks;
        public IReadOnlyList<ColorOverride> BlockColorOverrides => blockColorOverrides;
        public IReadOnlyList<SubLevelDefinition> SubLevels => subLevels;
        public TerrainPuzzleData TerrainPuzzle => terrainPuzzle ?? (terrainPuzzle = new TerrainPuzzleData());
        public TerrainAuthoringData TerrainAuthoring => terrainAuthoring;
        public void SetTerrainAuthoring(TerrainAuthoringData data) => terrainAuthoring = data;
        public IReadOnlyList<CellVisualEffect> VisualEffects => visualEffects;
        public BlockColorSettings DefaultBlockColors => defaultBlockColors ?? (defaultBlockColors = new BlockColorSettings());
        public bool InstrumentHitAnimation => instrumentHitAnimation;
        public void SetInstrumentHitAnimation(bool enabled) => instrumentHitAnimation = enabled;
        public float BlockEdgeRadius => Mathf.Max(0f, blockEdgeRadius);
        public void SetBlockEdgeRadius(float radius) => blockEdgeRadius = Mathf.Max(0f, radius);
        public SurfaceStyle SurfaceStyle => surfaceStyle;
        public void SetSurfaceStyle(SurfaceStyle style) => surfaceStyle = style;

        public void SetPipeAt(int index, PipeDefinition pipe)
        {
            if (index < 0 || index >= pipes.Count) return;
            pipes[index] = pipe;
        }

        public void SetContentAt(int index, CellContentDefinition content)
        {
            if (index < 0 || index >= contents.Count) return;
            contents[index] = content;
        }

        public bool IsBlockedAt(int index)
        {
            return index >= 0 && index < blocked.Count && blocked[index];
        }

        /// A free cell (see 0065) is simply a buildable cell without a card -
        /// no marker of its own. Only meaningful in GameMode.FifteenPuzzle,
        /// where it's the slot cards slide into; Card Swap keeps treating
        /// it as an empty card that can be swapped like any other.
        public bool IsFreeAt(int index)
        {
            return index >= 0 && index < width * height && !IsBlockedAt(index) && (index >= pipes.Count || pipes[index] == null);
        }

        /// Number of free cells inside the given area (clamped to the grid) -
        /// a 15-Puzzle area without one is stuck, nothing can ever move.
        public int CountFreeCellsIn(RectInt area)
        {
            int count = 0;
            for (int y = Mathf.Max(0, area.yMin); y < Mathf.Min(height, area.yMax); y++)
            {
                for (int x = Mathf.Max(0, area.xMin); x < Mathf.Min(width, area.xMax); x++)
                {
                    if (IsFreeAt(y * width + x)) count++;
                }
            }
            return count;
        }

        /// Blocking a cell also clears any pipe/content it held - a
        /// non-buildable cell can't carry either layer.
        public void SetBlockedAt(int index, bool isBlocked)
        {
            if (index < 0 || index >= blocked.Count) return;
            blocked[index] = isBlocked;
            if (isBlocked)
            {
                SetPipeAt(index, null);
                SetContentAt(index, null);
            }
        }

        /// This cell's manually-set height override (see 0050) - null if
        /// none was set, in which case TrackBlockSpawner.ResolveStartHeight
        /// falls back to the owning SubLevel's own Start Height. Only
        /// meaningful for a Start pipe or a blocked cell (see the Level
        /// Grid Editor's Selected Cell panel), but not enforced here.
        public float? GetHeightOverrideAt(int index)
        {
            if (index < 0 || index >= heightOverrides.Count) return null;
            float value = heightOverrides[index];
            return float.IsNaN(value) ? (float?)null : value;
        }

        public void SetHeightOverrideAt(int index, float? height)
        {
            if (index < 0 || index >= heightOverrides.Count) return;
            heightOverrides[index] = height ?? float.NaN;
        }

        /// This blocked cell's picture + frame, or null if none was set.
        public CardLook GetBlockedLookAt(int index)
        {
            if (index < 0 || index >= blockedLooks.Count) return null;
            CardLook look = blockedLooks[index];
            return look != null && look.Image != null ? look : null;
        }

        public void SetBlockedLookAt(int index, Sprite image)
        {
            if (index < 0 || index >= blockedLooks.Count) return;
            blockedLooks[index] = image != null ? new CardLook(image) : null;
        }

        /// This cell's manually-set block color (see 0050) - null if none
        /// was set. Applies to every cell, with or without a card (see
        /// ResolveCellBlockColor).
        public Color? GetBlockColorOverrideAt(int index)
        {
            if (index < 0 || index >= blockColorOverrides.Count) return null;
            ColorOverride entry = blockColorOverrides[index];
            // Unity serializes a null entry as a default-constructed one
            // (color 0,0,0,0) - a fully transparent color is never a
            // deliberate block color, so it reads as "not set".
            if (entry == null || entry.Color.a <= 0f) return null;
            return entry.Color;
        }

        public void SetBlockColorOverrideAt(int index, Color? color)
        {
            if (index < 0 || index >= blockColorOverrides.Count) return;
            blockColorOverrides[index] = color.HasValue ? new ColorOverride(color.Value) : null;
        }

        /// The color of an instrument cell (see 0071): a cell with content
        /// whose visual effect is a color flash shows that flash color -
        /// in the 2D planning view (outline/fill) and as its block color
        /// in both views. Null for every other cell. Always opaque.
        public Color? GetInstrumentColorAt(int index)
        {
            if (IsBlockedAt(index) || index < 0 || index >= contents.Count || contents[index] == null) return null;
            CellVisualEffect effect = GetVisualEffectAt(index);
            if (effect == null || !effect.ColorFlash.Enabled) return null;
            Color color = effect.ColorFlash.Color;
            color.a = 1f;
            return color;
        }

        /// The block color of a cell - bound to the CELL, never to the
        /// card lying on it. Highest priority first:
        /// 1. the cell's own Custom Block Color (Visuals tab),
        /// 2. its instrument color (GetInstrumentColorAt),
        /// 3. its SubLevel's default color (or the level-wide one),
        /// null = TrackBlockSpawner's global terrain color.
        public Color? ResolveCellBlockColor(int index, int subLevelIndex)
        {
            Color? cellOverride = GetBlockColorOverrideAt(index);
            if (cellOverride.HasValue) return cellOverride;

            Color? instrument = GetInstrumentColorAt(index);
            if (instrument.HasValue) return instrument;

            return ResolveBlockBaseColor(subLevelIndex);
        }

        /// This cell's visual effect (see 0068), or null if it has none.
        public CellVisualEffect GetVisualEffectAt(int index)
        {
            if (index < 0 || index >= visualEffects.Count) return null;
            CellVisualEffect effect = visualEffects[index];
            return effect != null && effect.IsSet ? effect : null;
        }

        public void SetVisualEffectAt(int index, CellVisualEffect effect)
        {
            if (index < 0 || index >= visualEffects.Count) return;
            visualEffects[index] = effect != null && effect.IsSet ? effect : null;
        }

        /// Base block color of a SubLevel (see 0068) - index -1 (a cell in
        /// no SubLevel, or a level without SubLevels) uses the level-wide
        /// default. Null = no base color set.
        public Color? ResolveBlockBaseColor(int subLevelIndex)
        {
            BlockColorSettings settings = ResolveBlockSettings(subLevelIndex);
            return settings.UseBaseColor ? settings.BaseColor : (Color?)null;
        }

        /// Block look (base color, materials - see 0068/0074) of a
        /// SubLevel; index -1 uses the level-wide default.
        public BlockColorSettings ResolveBlockSettings(int subLevelIndex) =>
            subLevelIndex >= 0 && subLevelIndex < subLevels.Count
                ? subLevels[subLevelIndex].BlockColors
                : DefaultBlockColors;

        public void AddSubLevel(string subLevelName, RectInt area)
        {
            subLevels.Add(new SubLevelDefinition(subLevelName, area));
        }

        public void RemoveSubLevelAt(int index)
        {
            if (index < 0 || index >= subLevels.Count) return;
            subLevels.RemoveAt(index);
        }

        public void SetSubLevelName(int index, string subLevelName)
        {
            if (index < 0 || index >= subLevels.Count) return;
            subLevels[index].SetName(subLevelName);
        }

        public void SetSubLevelArea(int index, RectInt area)
        {
            if (index < 0 || index >= subLevels.Count) return;
            subLevels[index].SetArea(area);
        }

        public void SetSubLevelStartHeight(int index, float startHeight)
        {
            if (index < 0 || index >= subLevels.Count) return;
            subLevels[index].SetStartHeight(startHeight);
        }

        public void SetSubLevelLoopLengthSteps(int index, int steps)
        {
            if (index < 0 || index >= subLevels.Count) return;
            subLevels[index].SetLoopLengthSteps(steps);
        }

        public void SetSubLevelIcon(int index, Sprite icon)
        {
            if (index < 0 || index >= subLevels.Count) return;
            subLevels[index].SetIcon(icon);
        }

        /// The Takt a track in this SubLevel loops on: the SubLevel's own
        /// one if set, else the level's (also for an index of -1, i.e. a
        /// cell that belongs to no SubLevel). 0 = the track loops with its
        /// own step count.
        public int ResolveLoopLengthSteps(int subLevelIndex)
        {
            if (subLevelIndex >= 0 && subLevelIndex < subLevels.Count && subLevels[subLevelIndex].LoopLengthSteps > 0)
                return subLevels[subLevelIndex].LoopLengthSteps;
            return LoopLengthSteps;
        }

        /// True if every Takt in use (level + each SubLevel's resolved one,
        /// ignoring 0 = "own step count") divides or is divided by every
        /// other - only then do all tracks keep landing on a shared
        /// downbeat. `conflict` names the first pair that doesn't.
        public bool AreLoopLengthsCompatible(out string conflict)
        {
            conflict = null;
            List<int> lengths = new List<int>();
            if (subLevels.Count == 0)
            {
                if (LoopLengthSteps > 0) lengths.Add(LoopLengthSteps);
            }
            else
            {
                for (int i = 0; i < subLevels.Count; i++)
                {
                    int steps = ResolveLoopLengthSteps(i);
                    if (steps > 0) lengths.Add(steps);
                }
            }

            for (int i = 0; i < lengths.Count; i++)
            {
                for (int j = i + 1; j < lengths.Count; j++)
                {
                    int a = lengths[i];
                    int b = lengths[j];
                    if (a % b == 0 || b % a == 0) continue;
                    conflict = $"{a} und {b}";
                    return false;
                }
            }
            return true;
        }

        /// Reorders SubLevels - their list position IS their progression
        /// order, so this is the only way to change it.
        public void MoveSubLevel(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= subLevels.Count) return;
            if (toIndex < 0 || toIndex >= subLevels.Count) return;
            if (fromIndex == toIndex) return;

            SubLevelDefinition item = subLevels[fromIndex];
            subLevels.RemoveAt(fromIndex);
            subLevels.Insert(toIndex, item);
        }

        public void EnsureListSizes()
        {
            int required = width * height;
            ResizeList(pipes, required);
            ResizeList(contents, required);
            ResizeList(blocked, required);
            ResizeList(heightOverrides, required, float.NaN);
            ResizeList(blockedLooks, required);
            ResizeList(blockColorOverrides, required);
            ResizeList(visualEffects, required);
        }

        public void ResizeGrid(int newWidth, int newHeight)
        {
            newWidth = Mathf.Max(1, newWidth);
            newHeight = Mathf.Max(1, newHeight);

            List<PipeDefinition> newPipes = RemapGrid(pipes, width, height, newWidth, newHeight);
            List<CellContentDefinition> newContents = RemapGrid(contents, width, height, newWidth, newHeight);
            List<bool> newBlocked = RemapGrid(blocked, width, height, newWidth, newHeight);
            List<float> newHeightOverrides = RemapGrid(heightOverrides, width, height, newWidth, newHeight, float.NaN);
            List<CardLook> newBlockedLooks = RemapGrid(blockedLooks, width, height, newWidth, newHeight);
            List<ColorOverride> newBlockColorOverrides = RemapGrid(blockColorOverrides, width, height, newWidth, newHeight);
            List<CellVisualEffect> newVisualEffects = RemapGrid(visualEffects, width, height, newWidth, newHeight);

            width = newWidth;
            height = newHeight;
            pipes = newPipes;
            contents = newContents;
            blocked = newBlocked;
            heightOverrides = newHeightOverrides;
            blockedLooks = newBlockedLooks;
            blockColorOverrides = newBlockColorOverrides;
            visualEffects = newVisualEffects;
        }

        private static List<T> RemapGrid<T>(List<T> source, int oldWidth, int oldHeight, int newWidth, int newHeight, T fillValue = default)
        {
            T[] cells = new T[newWidth * newHeight];
            for (int i = 0; i < cells.Length; i++) cells[i] = fillValue;
            List<T> result = new List<T>(cells);

            int copyWidth = Mathf.Min(oldWidth, newWidth);
            int copyHeight = Mathf.Min(oldHeight, newHeight);

            for (int y = 0; y < copyHeight; y++)
            {
                for (int x = 0; x < copyWidth; x++)
                {
                    int oldIndex = y * oldWidth + x;
                    int newIndex = y * newWidth + x;
                    if (oldIndex < source.Count)
                    {
                        result[newIndex] = source[oldIndex];
                    }
                }
            }

            return result;
        }

        private static void ResizeList<T>(List<T> list, int required, T fillValue = default)
        {
            if (list.Count > required)
            {
                list.RemoveRange(required, list.Count - required);
            }
            else
            {
                while (list.Count < required)
                {
                    list.Add(fillValue);
                }
            }
        }

        private void OnValidate()
        {
            int required = width * height;
            if (pipes.Count != required)
            {
                Debug.LogWarning($"{name}: expected {required} pipes for a {width}x{height} grid, but has {pipes.Count}.", this);
            }

            if (contents.Count != required)
            {
                Debug.LogWarning($"{name}: expected {required} content slots for a {width}x{height} grid, but has {contents.Count}.", this);
            }

            if (blocked.Count != required)
            {
                Debug.LogWarning($"{name}: expected {required} blocked flags for a {width}x{height} grid, but has {blocked.Count}.", this);
            }

            int startCount = 0;
            int goalCount = 0;
            for (int i = 0; i < pipes.Count; i++)
            {
                PipeDefinition pipe = pipes[i];
                if (pipe == null) continue;
                if (pipe.Role == PipeRole.Start) startCount++;
                if (pipe.Role == PipeRole.Goal) goalCount++;

                bool isStartOrGoal = pipe.Role == PipeRole.Start || pipe.Role == PipeRole.Goal;
                if (isStartOrGoal && i < contents.Count && contents[i] is ITriggerCellContent)
                {
                    Debug.LogWarning($"{name}: cell {i % width},{i / width} holds a {pipe.Role} pipe and trigger content - Start/Goal are always silent, the content is ignored there.", this);
                }

                if (i < blocked.Count && blocked[i])
                {
                    Debug.LogWarning($"{name}: cell {i % width},{i / width} is marked blocked but still holds a pipe.", this);
                }
            }

            if (startCount < 1)
            {
                Debug.LogWarning($"{name}: expected at least 1 Start pipe, found {startCount}.", this);
            }

            if (startCount != goalCount)
            {
                Debug.LogWarning($"{name}: expected the same number of Start and Goal pipes, found {startCount} Start and {goalCount} Goal.", this);
            }

            for (int i = 0; i < subLevels.Count; i++)
            {
                RectInt area = subLevels[i].Area;
                if (area.width <= 0 || area.height <= 0 || area.xMin < 0 || area.yMin < 0 || area.xMax > width || area.yMax > height)
                {
                    Debug.LogWarning($"{name}: SubLevel '{subLevels[i].Name}' has an area outside the {width}x{height} grid.", this);
                }

                if (gameMode == GameMode.FifteenPuzzle && CountFreeCellsIn(area) == 0)
                {
                    Debug.LogWarning($"{name}: SubLevel '{subLevels[i].Name}' has no free cell - in 15-Puzzle mode nothing there can move.", this);
                }
            }

            if (!AreLoopLengthsCompatible(out string loopConflict))
            {
                Debug.LogWarning($"{name}: SubLevel-Takte {loopConflict} sind keine Vielfachen voneinander - die Bahnen laufen auseinander statt sich einen gemeinsamen Downbeat zu teilen.", this);
            }

            if (gameMode == GameMode.FifteenPuzzle && subLevels.Count == 0 && CountFreeCellsIn(new RectInt(0, 0, width, height)) == 0)
            {
                Debug.LogWarning($"{name}: no free cell - in 15-Puzzle mode nothing can move.", this);
            }
        }
    }
}
