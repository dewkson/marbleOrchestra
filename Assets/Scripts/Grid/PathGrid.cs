using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Parametric grid of PathPipes built from a LevelData asset.
    /// Owns the swap logic so it works independent of any input method.
    /// Also owns the content layer (e.g. sound triggers), which is bound to
    /// the cell coordinate and stays fixed regardless of pipe swaps.
    /// </summary>
    public class PathGrid : MonoBehaviour
    {
        [SerializeField] private LevelData level;
        [SerializeField] private float cellSize = 1.2f;
        [SerializeField] private float cardScale = 1f;
        [Tooltip("Seconds a card takes to glide into its new cell after a 15-Puzzle slide (see 0067). 0 = jump instantly.")]
        [SerializeField] private float slideDuration = 0.15f;
        [Header("Content Icons (see 0069)")]
        [Tooltip("Größe des Instrument-Icons relativ zur Karte.")]
        [SerializeField, Range(0.1f, 1f)] private float contentIconScale = 0.55f;
        [Tooltip("Versatz des Icons von der Kartenmitte (in Kartengrößen), z.B. (0.25, -0.25) für unten rechts.")]
        [SerializeField] private Vector2 contentIconOffset = Vector2.zero;
        [SerializeField] private Color contentIconTint = Color.white;
        [Tooltip("Deckkraft des Icons, solange eine Pipekarte auf der Zelle liegt (1 = voll sichtbar, 0 = unsichtbar).")]
        [SerializeField, Range(0f, 1f)] private float coveredContentIconAlpha = 0.85f;
        [Tooltip("Über allen Karten-Renderern (max. 5), aber unter einer gezogenen Karte (+100).")]
        [SerializeField] private int contentIconSortingOrder = 10;

        private PathPipe[,] pipes;
        private CellContentDefinition[,] contents;
        private bool[,] blocked;
        private PipeVisual[,] blockedVisuals; // one per blocked cell, with or without a picture (see 0030/0054) - purely decorative, no collider
        private TerrainCardImageView[,] slotTerrain; // 15-Puzzle terrain puzzle (see 0084): the terrain view of each slot, shown only while no card lies there
        private PipeVisual[,] slotVisuals; // 15-Puzzle only (see 0067): an empty slot under every buildable cell, drawn below the cards so it only shows where a cell is free - no collider
        private SpriteRenderer[,] contentIcons; // instrument icon per content cell (see 0069) - bound to the cell like the content itself, so it stays put while cards swap/slide underneath; no collider
        private GameObject[,] cellBases; // fixed anchor per cell for its base block in the cell's own color (see CreateCellBase) - bound to the cell, never moves with a card
        private int activeSubLevelIndex;
        private int highestReachedSubLevelIndex; // stays put when stepping back, so SubLevels already reached keep validating/playing (see IsInUnlockedSubLevel)

        public int Width { get; private set; }
        public int Height { get; private set; }
        public float CellSize => cellSize;
        public LevelData Level => level;
        public bool IsFifteenPuzzle => level != null && level.GameMode == GameMode.FifteenPuzzle;
        public IReadOnlyList<PathValidationResult> LastValidations { get; private set; } = new List<PathValidationResult>();

        // Terrain puzzle (see TerrainPuzzleData): null unless the level has
        // a usable one. Cell-bound facts are snapshotted once per Build;
        // the arrangement itself is read off the live cards' block ids.
        private TerrainPuzzleContext terrainContext;

        /// The level runs as a terrain puzzle: every card carries a
        /// TerrainBlockId, and every Revalidate also evaluates the
        /// arrangement (LastTerrainEvaluation).
        public bool IsTerrainPuzzle => terrainContext != null;
        public TerrainPuzzleContext TerrainContext => terrainContext;

        /// Functional/visual evaluation of the current arrangement (see
        /// TerrainCompatibilityValidator.Evaluate) - refreshed by every
        /// Revalidate. Null without a terrain puzzle.
        public TerrainArrangementEvaluation LastTerrainEvaluation { get; private set; }

        /// The terrain block lying on `cell` in the current arrangement and
        /// its absolute reference height there (see 0085) - false without a
        /// terrain puzzle or on a cell without a block.
        public bool TryGetPlacedTerrainBlock(Vector2Int cell, out TerrainBlockData block, out float absoluteReference)
        {
            block = null;
            absoluteReference = 0f;
            TerrainArrangementEvaluation evaluation = LastTerrainEvaluation;
            if (evaluation == null || TerrainReference == null || cell.x < 0 || cell.y < 0 || cell.x >= Width || cell.y >= Height) return false;

            int index = cell.y * Width + cell.x;
            block = TerrainReference.Data.GetBlock(evaluation.Placement[index]);
            absoluteReference = evaluation.PlacedReference[index];
            return block != null && !float.IsNaN(absoluteReference);
        }

        /// The reference solution (original arrangement + expected music),
        /// evaluated once per Build. Null without a terrain puzzle.
        public PuzzleReference TerrainReference { get; private set; }

        private PuzzleRating[] puzzleRatings = new PuzzleRating[0];
        private PuzzleRating[] bestPuzzleRatings = new PuzzleRating[0];

        /// The three stars (see PuzzleValidator) of one puzzle area - a
        /// SubLevel by index, or 0 for a level without SubLevels - for the
        /// current arrangement, refreshed by every Revalidate.
        public PuzzleRating GetPuzzleRating(int areaIndex) =>
            areaIndex >= 0 && areaIndex < puzzleRatings.Length ? puzzleRatings[areaIndex] : default;

        /// The best rating this area has reached since the level was built,
        /// star by star.
        public PuzzleRating GetBestPuzzleRating(int areaIndex) =>
            areaIndex >= 0 && areaIndex < bestPuzzleRatings.Length ? bestPuzzleRatings[areaIndex] : default;

        public int ActiveSubLevelIndex => activeSubLevelIndex;
        public int SubLevelCount => level != null ? level.SubLevels.Count : 0;
        public int HighestReachedSubLevelIndex => highestReachedSubLevelIndex;
        public bool HasNextSubLevel => activeSubLevelIndex < SubLevelCount - 1;
        public bool HasPreviousSubLevel => SubLevelCount > 0 && activeSubLevelIndex > 0;

        /// The area shown/editable in the 2D planning view right now (see
        /// 0046's follow-up) - the active SubLevel's own Area, or the
        /// whole grid if the level defines none (a single implicit
        /// SubLevel, keeping older single-puzzle levels working unchanged).
        /// NOT the same as "unlocked for gameplay" (see IsInUnlockedSubLevel) -
        /// every earlier SubLevel keeps validating and playing once
        /// reached, but only this one, the newest, stays editable.
        public RectInt ActiveSubLevelArea
        {
            get
            {
                if (level == null || level.SubLevels.Count == 0) return new RectInt(0, 0, Width, Height);
                int index = Mathf.Clamp(activeSubLevelIndex, 0, level.SubLevels.Count - 1);
                return level.SubLevels[index].Area;
            }
        }

        /// Area of the SubLevel at this list index (clamped), or the whole
        /// grid without SubLevels.
        public RectInt GetSubLevelArea(int index)
        {
            if (level == null || level.SubLevels.Count == 0) return new RectInt(0, 0, Width, Height);
            return level.SubLevels[Mathf.Clamp(index, 0, level.SubLevels.Count - 1)].Area;
        }

        /// Display name of the SubLevel at this list index as set in the
        /// level editor; without SubLevels the level asset's own name.
        public string GetSubLevelName(int index)
        {
            if (level == null) return string.Empty;
            if (level.SubLevels.Count == 0) return level.name;
            return level.SubLevels[Mathf.Clamp(index, 0, level.SubLevels.Count - 1)].Name;
        }

        public bool IsInActiveSubLevel(Vector2Int coord)
        {
            return ActiveSubLevelArea.Contains(coord);
        }

        /// True for every cell belonging to a SubLevel reached so far
        /// (index <= the highest SubLevel ever advanced to, even after
        /// stepping back to an earlier one) - PathValidator resolves ALL of
        /// these concurrently (see 0046 follow-up), not just the newest
        /// one, so every earlier SubLevel's track keeps spawning marbles
        /// and looping once built: several simultaneous tracks are the
        /// whole point (layered musical voices), not a single active
        /// puzzle. A level with no SubLevels at all is a single implicit
        /// one - always unlocked.
        public bool IsInUnlockedSubLevel(Vector2Int coord)
        {
            if (level == null || level.SubLevels.Count == 0) return true;
            return TryGetSubLevelIndexAt(coord, out int index) && index <= highestReachedSubLevelIndex;
        }

        /// The Area of whichever SubLevel owns this cell - used to keep a
        /// single track's own traversal confined to ITS OWN SubLevel even
        /// though several SubLevels validate at once (see
        /// IsInUnlockedSubLevel), so a Start in one SubLevel can never
        /// bridge into a neighbouring one's pipes. A cell that belongs to
        /// no defined SubLevel (a gap in an otherwise SubLevel-divided
        /// grid) is isolated to just itself, so it can't bridge two
        /// SubLevels either.
        public RectInt GetOwnSubLevelArea(Vector2Int coord)
        {
            if (level == null || level.SubLevels.Count == 0) return new RectInt(0, 0, Width, Height);
            if (TryGetSubLevelIndexAt(coord, out int index)) return level.SubLevels[index].Area;
            return new RectInt(coord.x, coord.y, 1, 1);
        }

        /// Which SubLevel (by list index) owns this cell, if any - used by
        /// TrackBlockSpawner (see ResolveStartHeight/0047 follow-up) to
        /// look up a Start block's own SubLevel-specific height.
        public bool TryGetSubLevelIndexAt(Vector2Int coord, out int index)
        {
            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                if (level.SubLevels[i].Area.Contains(coord))
                {
                    index = i;
                    return true;
                }
            }
            index = -1;
            return false;
        }

        /// Moves the EDITABLE SubLevel forward in LevelData.SubLevels (its
        /// list order is the progression order) - false/no-op if there
        /// isn't one, e.g. no SubLevels defined at all or already on the
        /// last. The SubLevel left behind stays unlocked (see
        /// IsInUnlockedSubLevel) and keeps validating/playing - only its
        /// own 2D pipes stop being shown/editable (see
        /// UpdateActiveSubLevelVisibility).
        public bool AdvanceToNextSubLevel()
        {
            if (level == null) return false;
            int count = level.SubLevels.Count;
            if (count == 0 || activeSubLevelIndex >= count - 1) return false;

            activeSubLevelIndex++;
            highestReachedSubLevelIndex = Mathf.Max(highestReachedSubLevelIndex, activeSubLevelIndex);
            UpdateActiveSubLevelVisibility();
            Revalidate();
            return true;
        }

        /// Moves the EDITABLE SubLevel one back so an earlier puzzle can be
        /// reworked. Everything reached so far stays unlocked (see
        /// IsInUnlockedSubLevel) - only GoalReached tracks ever play, so a
        /// later SubLevel keeps looping exactly as long as its own track
        /// stays valid.
        public bool GoToPreviousSubLevel()
        {
            if (!HasPreviousSubLevel) return false;

            activeSubLevelIndex--;
            UpdateActiveSubLevelVisibility();
            Revalidate();
            return true;
        }

        /// Makes any SubLevel the EDITABLE one (MarbleController decides
        /// whether that is allowed) - also counts as reached, like
        /// AdvanceToNextSubLevel.
        public bool GoToSubLevel(int index)
        {
            if (level == null || index < 0 || index >= level.SubLevels.Count || index == activeSubLevelIndex) return false;

            activeSubLevelIndex = index;
            highestReachedSubLevelIndex = Mathf.Max(highestReachedSubLevelIndex, index);
            UpdateActiveSubLevelVisibility();
            Revalidate();
            return true;
        }

        /// Every visual bound to a cell of this SubLevel - card, blocked
        /// cell, empty 15-Puzzle slot, content icon - with its cell, for
        /// SubLevelSwitchAnimator's fly-in/fly-out.
        public void CollectSubLevelVisuals(int index, List<KeyValuePair<Vector2Int, Transform>> into)
        {
            if (pipes == null) return;
            RectInt area = GetSubLevelArea(index);

            for (int y = Mathf.Max(0, area.yMin); y < Mathf.Min(Height, area.yMax); y++)
            {
                for (int x = Mathf.Max(0, area.xMin); x < Mathf.Min(Width, area.xMax); x++)
                {
                    Vector2Int coord = new Vector2Int(x, y);
                    if (blockedVisuals != null && blockedVisuals[x, y] != null) into.Add(new KeyValuePair<Vector2Int, Transform>(coord, blockedVisuals[x, y].transform));
                    if (slotVisuals != null && slotVisuals[x, y] != null) into.Add(new KeyValuePair<Vector2Int, Transform>(coord, slotVisuals[x, y].transform));
                    if (contentIcons != null && contentIcons[x, y] != null) into.Add(new KeyValuePair<Vector2Int, Transform>(coord, contentIcons[x, y].transform));
                    if (cellBases != null && cellBases[x, y] != null) into.Add(new KeyValuePair<Vector2Int, Transform>(coord, cellBases[x, y].transform));
                    if (pipes[x, y] != null) into.Add(new KeyValuePair<Vector2Int, Transform>(coord, pipes[x, y].transform));
                }
            }
        }

        /// Temporarily shows a non-active SubLevel's visuals (during a
        /// SubLevel switch animation); RefreshSubLevelVisibility undoes it.
        public void ShowSubLevelVisuals(int index)
        {
            List<KeyValuePair<Vector2Int, Transform>> visuals = new List<KeyValuePair<Vector2Int, Transform>>();
            CollectSubLevelVisuals(index, visuals);
            foreach (KeyValuePair<Vector2Int, Transform> visual in visuals) visual.Value.gameObject.SetActive(true);
        }

        public void RefreshSubLevelVisibility() => UpdateActiveSubLevelVisibility();

        /// Only the active SubLevel's own pipes are shown/interactable in
        /// the 2D planning view (see 0046's follow-up) - a cell outside it
        /// gets its PathPipe GameObject disabled entirely, which as a
        /// side effect also drops its collider out of GridInputHandler's
        /// raycasts, so a SubLevel already left behind can't accidentally
        /// be re-edited either.
        private void UpdateActiveSubLevelVisibility()
        {
            if (pipes == null) return;

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    bool active = IsInActiveSubLevel(new Vector2Int(x, y));

                    PipeVisual blockedVisual = blockedVisuals != null ? blockedVisuals[x, y] : null;
                    if (blockedVisual != null) blockedVisual.gameObject.SetActive(active);

                    PipeVisual slotVisual = slotVisuals != null ? slotVisuals[x, y] : null;
                    if (slotVisual != null) slotVisual.gameObject.SetActive(active);

                    SpriteRenderer contentIcon = contentIcons != null ? contentIcons[x, y] : null;
                    if (contentIcon != null) contentIcon.gameObject.SetActive(active);

                    GameObject cellBase = cellBases != null ? cellBases[x, y] : null;
                    if (cellBase != null) cellBase.SetActive(active);

                    PathPipe pipe = pipes[x, y];
                    if (pipe == null) continue;
                    pipe.gameObject.SetActive(active);
                }
            }

            UpdateFreeCellVisuals();
        }

        /// The empty 15-Puzzle slot only shows on a free cell of the active
        /// SubLevel (see 0077). Runs after every visibility change and
        /// every move (Revalidate).
        private void UpdateFreeCellVisuals()
        {
            if (pipes == null) return;

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    // Other SubLevels keep what UpdateActiveSubLevelVisibility
                    // (or a running SubLevelSwitchAnimator) gave them.
                    if (!IsInActiveSubLevel(new Vector2Int(x, y))) continue;
                    bool show = pipes[x, y] == null;

                    PipeVisual slotVisual = slotVisuals != null ? slotVisuals[x, y] : null;
                    if (slotVisual != null) slotVisual.gameObject.SetActive(show);
                }
            }
        }

        /// A blocked cell's 2D stand-in, if this cell is blocked - see
        /// PlanningCardBlocks/0077, which puts a card block below it.
        public PipeVisual GetBlockedVisual(Vector2Int coord)
        {
            return IsInBounds(coord) && blockedVisuals != null ? blockedVisuals[coord.x, coord.y] : null;
        }

        private readonly List<KeyValuePair<SpriteRenderer, Color>> fadedSprites = new List<KeyValuePair<SpriteRenderer, Color>>();
        private readonly List<KeyValuePair<TextMesh, Color>> fadedTexts = new List<KeyValuePair<TextMesh, Color>>();
        private bool overlayFaded;

        /// Fades every sprite and label of the planning view - frames,
        /// Start/Ziel labels, instrument icons and outlines - to `alpha`
        /// times its own color (see 0077: they fade out while the card
        /// blocks below turn into the growing 3D track). The colors are
        /// remembered on the first call below 1 and restored exactly by a
        /// call with 1, so nothing may recolor them in between - only used
        /// while Play has the editing locked.
        public void SetOverlayFade(float alpha)
        {
            alpha = Mathf.Clamp01(alpha);

            if (!overlayFaded)
            {
                if (alpha >= 1f) return;
                overlayFaded = true;
                fadedSprites.Clear();
                fadedTexts.Clear();
                foreach (SpriteRenderer sprite in GetComponentsInChildren<SpriteRenderer>(true)) fadedSprites.Add(new KeyValuePair<SpriteRenderer, Color>(sprite, sprite.color));
                foreach (TextMesh text in GetComponentsInChildren<TextMesh>(true)) fadedTexts.Add(new KeyValuePair<TextMesh, Color>(text, text.color));
            }

            foreach (KeyValuePair<SpriteRenderer, Color> entry in fadedSprites)
            {
                if (entry.Key == null) continue;
                Color color = entry.Value;
                color.a *= alpha;
                entry.Key.color = color;
            }
            foreach (KeyValuePair<TextMesh, Color> entry in fadedTexts)
            {
                if (entry.Key == null) continue;
                Color color = entry.Value;
                color.a *= alpha;
                entry.Key.color = color;
            }

            if (alpha >= 1f)
            {
                overlayFaded = false;
                fadedSprites.Clear();
                fadedTexts.Clear();
            }
        }

        private void Awake()
        {
            if (level != null)
            {
                Build(level);
            }
        }

        public void Build(LevelData levelData)
        {
            level = levelData;
            activeSubLevelIndex = 0;
            highestReachedSubLevelIndex = 0;
            Width = levelData.Width;
            Height = levelData.Height;
            pipes = new PathPipe[Width, Height];
            contents = new CellContentDefinition[Width, Height];
            blocked = new bool[Width, Height];
            blockedVisuals = new PipeVisual[Width, Height];
            slotVisuals = new PipeVisual[Width, Height];
            slotTerrain = new TerrainCardImageView[Width, Height];
            contentIcons = new SpriteRenderer[Width, Height];
            cellBases = new GameObject[Width, Height];
            bool fifteenPuzzle = IsFifteenPuzzle;

            terrainContext = null;
            LastTerrainEvaluation = null;
            TerrainReference = null;
            puzzleRatings = new PuzzleRating[0];
            bestPuzzleRatings = new PuzzleRating[0];
            if (levelData.TerrainPuzzle.Enabled)
            {
                string inconsistency = TerrainPuzzleLevelBridge.FindInconsistency(levelData);
                if (inconsistency == null)
                {
                    terrainContext = TerrainPuzzleLevelBridge.BuildContext(levelData);
                    TerrainReference = new PuzzleReference(levelData.TerrainPuzzle, terrainContext);
                    int areaCount = Mathf.Max(1, levelData.SubLevels.Count);
                    puzzleRatings = new PuzzleRating[areaCount];
                    bestPuzzleRatings = new PuzzleRating[areaCount];
                    TerrainStarsUI.EnsureFor(this); // star display (see 0083) - on its own object, the grid is hidden in 3D
                }
                else Debug.LogWarning($"PathGrid: terrain puzzle of '{levelData.name}' is out of date and ignored - {inconsistency} Regenerate it in the Level Grid Editor.", levelData);
            }

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int index = y * Width + x;
                    cellBases[x, y] = CreateCellBase(new Vector2Int(x, y));
                    bool isBlocked = levelData.IsBlockedAt(index);
                    blocked[x, y] = isBlocked;
                    if (isBlocked)
                    {
                        blockedVisuals[x, y] = CreateBlockedVisual(new Vector2Int(x, y), levelData.GetBlockedLookAt(index));
                        continue;
                    }

                    contents[x, y] = index < levelData.Contents.Count ? levelData.Contents[index] : null;
                    if (contents[x, y] != null && contents[x, y].Icon != null)
                    {
                        contentIcons[x, y] = CreateContentIcon(new Vector2Int(x, y), contents[x, y].Icon);
                    }

                    PipeDefinition definition = index < levelData.Pipes.Count ? levelData.Pipes[index] : null;

                    // 15-Puzzle (see 0065): a cell without a card stays
                    // genuinely empty - no PathPipe at all - so it's the
                    // free slot cards slide into. Card Swap keeps building
                    // an empty, swappable card there as before.
                    if (fifteenPuzzle)
                    {
                        slotVisuals[x, y] = CreateSlotVisual(new Vector2Int(x, y));
                        if (definition == null) continue;
                    }

                    pipes[x, y] = CreatePipe(new Vector2Int(x, y), definition);
                    if (terrainContext != null)
                    {
                        int blockId = levelData.TerrainPuzzle.GetBlockIdAt(index);
                        pipes[x, y].SetTerrainBlockId(blockId);
                        pipes[x, y].gameObject.AddComponent<TerrainCardMarker>().Init(levelData.TerrainPuzzle.GetBlock(blockId)); // downhill arrows (see 0084)
                    }
                }
            }

            UpdateActiveSubLevelVisibility();
            Revalidate();
        }

        public PathPipe GetPipe(Vector2Int coord)
        {
            return IsInBounds(coord) ? pipes[coord.x, coord.y] : null;
        }

        public CellContentDefinition GetContent(Vector2Int coord)
        {
            return IsInBounds(coord) ? contents[coord.x, coord.y] : null;
        }

        public bool IsInBounds(Vector2Int coord)
        {
            return coord.x >= 0 && coord.x < Width && coord.y >= 0 && coord.y < Height;
        }

        public bool IsBlocked(Vector2Int coord)
        {
            return !IsInBounds(coord) || blocked[coord.x, coord.y];
        }

        /// This cell's manually-set height override (see 0050,
        /// LevelData.GetHeightOverrideAt) - null if none was set. Used by
        /// TrackBlockSpawner.ResolveStartHeight, which falls back to the
        /// owning SubLevel's own Start Height when this is null.
        public float? GetHeightOverride(Vector2Int coord)
        {
            if (level == null || !IsInBounds(coord)) return null;
            return level.GetHeightOverrideAt(coord.y * Width + coord.x);
        }

        /// The block color of this cell - null means "no color of its
        /// own", i.e. TrackBlockSpawner falls back to its global terrain
        /// color. Bound to the CELL, never to the card lying on it: a card
        /// takes on the color of whichever cell it is moved to. Priority
        /// (see LevelData.ResolveCellBlockColor): the cell's own Custom
        /// Block Color > its instrument color > its SubLevel's default
        /// color.
        public Color? GetBlockColorOverride(Vector2Int coord)
        {
            if (level == null || !IsInBounds(coord)) return null;
            return level.ResolveCellBlockColor(coord.y * Width + coord.x, SubLevelIndexOrNone(coord));
        }
        /// The block look (base color, materials) of this cell's SubLevel,
        /// or the level-wide one (see 0068/0074). Null without a level.
        public BlockColorSettings GetBlockSettings(Vector2Int coord)
        {
            if (level == null || !IsInBounds(coord)) return null;
            return level.ResolveBlockSettings(SubLevelIndexOrNone(coord));
        }

        /// This cell's visual effect (see 0068), or null if it has none.
        public CellVisualEffect GetVisualEffect(Vector2Int coord)
        {
            if (level == null || !IsInBounds(coord)) return null;
            return level.GetVisualEffectAt(coord.y * Width + coord.x);
        }

        /// The area a SubLevel-wide visual effect fired from this cell
        /// covers (see 0068): its own SubLevel's Area, or the whole grid
        /// for a level without SubLevels / a cell outside all of them.
        public RectInt GetVisualEffectArea(Vector2Int coord)
        {
            int index = SubLevelIndexOrNone(coord);
            return index >= 0 ? level.SubLevels[index].Area : new RectInt(0, 0, Width, Height);
        }

        private int SubLevelIndexOrNone(Vector2Int coord)
        {
            if (level == null || level.SubLevels.Count == 0) return -1;
            return TryGetSubLevelIndexAt(coord, out int index) ? index : -1;
        }

        public IReadOnlyList<PathPipe> FindPipesByRole(PipeRole role)
        {
            List<PathPipe> result = new List<PathPipe>();
            if (pipes == null) return result;

            foreach (PathPipe pipe in pipes)
            {
                if (pipe != null && pipe.Role == role) result.Add(pipe);
            }

            return result;
        }

        /// Returns true if a swap actually happened.
        public bool SwapCards(Vector2Int a, Vector2Int b)
        {
            // Content layer is intentionally untouched here — it is bound to
            // the cell coordinate, not to the pipe occupying it.
            if (!IsInBounds(a) || !IsInBounds(b) || a == b) return false;
            if (IsBlocked(a) || IsBlocked(b)) return false;

            PathPipe pipeA = pipes[a.x, a.y];
            PathPipe pipeB = pipes[b.x, b.y];

            pipes[a.x, a.y] = pipeB;
            pipes[b.x, b.y] = pipeA;

            if (pipeA != null)
            {
                pipeA.SetCoord(b);
                pipeA.transform.localPosition = CellToLocalPosition(b);
            }

            if (pipeB != null)
            {
                pipeB.SetCoord(a);
                pipeB.transform.localPosition = CellToLocalPosition(a);
            }

            Revalidate();
            return true;
        }

        /// A buildable cell without a card - the slot 15-Puzzle cards slide
        /// into (see 0065). Always false in Card Swap, where every
        /// buildable cell holds a (possibly empty) card.
        public bool IsFree(Vector2Int coord)
        {
            return IsInBounds(coord) && !blocked[coord.x, coord.y] && pipes[coord.x, coord.y] == null;
        }

        private PuzzleCell GetPuzzleCell(Vector2Int coord)
        {
            if (IsBlocked(coord)) return PuzzleCell.Blocked;
            PathPipe pipe = pipes[coord.x, coord.y];
            if (pipe == null) return PuzzleCell.Free;
            return pipe.IsLocked ? PuzzleCell.LockedCard : PuzzleCell.Card;
        }

        /// Which cards a 15-Puzzle slide starting at `from` would move (see
        /// FifteenPuzzleRules) - confined to `from`'s own SubLevel, so a
        /// slide never pushes cards across into a neighbouring puzzle.
        /// Direction.None only succeeds if exactly one direction is open
        /// (a plain click, see FifteenPuzzleRules.TryGetOnlySlide); a given
        /// direction only tries that one (a drag).
        public bool TryGetSlide(Vector2Int from, Direction direction, List<Vector2Int> line, out Direction resolvedDirection)
        {
            resolvedDirection = Direction.None;
            if (!IsFifteenPuzzle || !IsInBounds(from)) return false;

            RectInt bounds = GetOwnSubLevelArea(from);
            if (direction == Direction.None)
                return FifteenPuzzleRules.TryGetOnlySlide(from, bounds, GetPuzzleCell, line, out resolvedDirection);

            if (!FifteenPuzzleRules.TryGetSlideLine(from, direction, bounds, GetPuzzleCell, line, out _)) return false;
            resolvedDirection = direction;
            return true;
        }

        /// Whether this card can slide anywhere at all (by click or drag).
        public bool CanSlideAny(Vector2Int from)
        {
            if (!IsFifteenPuzzle || !IsInBounds(from)) return false;
            return FifteenPuzzleRules.CanSlideAny(from, GetOwnSubLevelArea(from), GetPuzzleCell);
        }

        /// Performs a 15-Puzzle slide (see 0066): every card from `from`
        /// up to the free cell moves one step in the resolved direction,
        /// gliding there over slideDuration (see 0067). Like SwapCards,
        /// the content layer stays bound to its cell. Returns true if
        /// anything moved.
        public bool SlideCards(Vector2Int from, Direction direction = Direction.None)
        {
            List<Vector2Int> line = new List<Vector2Int>();
            if (!TryGetSlide(from, direction, line, out Direction resolved)) return false;

            Vector2Int offset = resolved.ToGridOffset();

            // Front of the line (next to the free cell) first, so every
            // card always moves into a cell that has just been vacated.
            for (int i = line.Count - 1; i >= 0; i--)
            {
                Vector2Int source = line[i];
                Vector2Int target = source + offset;
                PathPipe pipe = pipes[source.x, source.y];

                pipes[target.x, target.y] = pipe;
                pipes[source.x, source.y] = null;
                pipe.SetCoord(target);
                pipe.SlideTo(CellToLocalPosition(target), slideDuration);
            }

            Revalidate();
            return true;
        }

        /// Godmode (see 0072): rearranges the cards of every SubLevel (or
        /// the whole grid without SubLevels) into a solved layout found by
        /// LevelAutoSolver and unlocks every SubLevel, so the level counts
        /// as complete (MarbleController.IsLevelComplete). The edited
        /// SubLevel stays the same. Returns true if every area got a track.
        public bool SolveAllSubLevels()
        {
            if (pipes == null || level == null) return false;

            int areaCount = Mathf.Max(1, SubLevelCount);
            bool allSolved = true;
            Dictionary<Vector2Int, PathPipe> arrangement = new Dictionary<Vector2Int, PathPipe>();

            // Terrain puzzle (see 0086): the stored reference solution IS the
            // answer - every card back on the cell its block was cut from.
            if (terrainContext != null)
            {
                ApplyArrangement(BuildOriginalTerrainArrangement());
                if (SubLevelCount > 0) highestReachedSubLevelIndex = SubLevelCount - 1;
                UpdateActiveSubLevelVisibility();
                Revalidate();
                return true;
            }

            for (int i = 0; i < areaCount; i++)
            {
                if (!LevelAutoSolver.TrySolve(this, GetSubLevelArea(i), arrangement))
                {
                    allSolved = false;
                    Debug.LogWarning($"PathGrid: Godmode hat für '{GetSubLevelName(i)}' keine Lösung gefunden.");
                }
                ApplyArrangement(arrangement);
            }

            if (SubLevelCount > 0) highestReachedSubLevelIndex = SubLevelCount - 1;
            UpdateActiveSubLevelVisibility();
            Revalidate();
            return allSolved;
        }

        /// Every buildable cell -> the card whose terrain block was cut from it
        /// (null = a 15-Puzzle free slot).
        private Dictionary<Vector2Int, PathPipe> BuildOriginalTerrainArrangement()
        {
            Dictionary<Vector2Int, PathPipe> arrangement = new Dictionary<Vector2Int, PathPipe>();
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    if (!blocked[x, y]) arrangement[new Vector2Int(x, y)] = null;

            foreach (PathPipe pipe in pipes)
            {
                TerrainBlockData block = pipe != null ? level.TerrainPuzzle.GetBlock(pipe.TerrainBlockId) : null;
                if (block != null && arrangement.ContainsKey(block.OriginalCell)) arrangement[block.OriginalCell] = pipe;
            }
            return arrangement;
        }

        /// Puts the given card (or null = free 15-Puzzle cell) on each listed
        /// cell - the cards glide there like after a slide when visible.
        private void ApplyArrangement(Dictionary<Vector2Int, PathPipe> arrangement)
        {
            foreach (KeyValuePair<Vector2Int, PathPipe> entry in arrangement)
            {
                Vector2Int cell = entry.Key;
                PathPipe pipe = entry.Value;
                pipes[cell.x, cell.y] = pipe;
                if (pipe == null || pipe.Coord == cell) continue;

                pipe.SetCoord(cell);
                pipe.SlideTo(CellToLocalPosition(cell), pipe.gameObject.activeInHierarchy ? slideDuration : 0f);
            }
        }

        /// The terrain block id on every cell right now (row-major, -1 =
        /// none) - read off the live cards, so it follows every swap,
        /// slide and godmode arrangement. Blocked cells keep their fixed
        /// block. Empty without a terrain puzzle.
        public int[] GetTerrainPlacement()
        {
            if (terrainContext == null) return new int[0];

            int[] placement = new int[Width * Height];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int index = y * Width + x;
                    PathPipe pipe = pipes[x, y];
                    placement[index] = blocked[x, y] ? level.TerrainPuzzle.GetBlockIdAt(index)
                        : pipe != null ? pipe.TerrainBlockId : TerrainPuzzleData.NoBlock;
                }
            }
            return placement;
        }

        /// Terrain puzzle part of Revalidate: evaluates the arrangement, rates
        /// every area's three stars (see PuzzleValidator) and applies Star 1
        /// to the game - a track whose pipes reach the Goal but which the
        /// marble would have to roll uphill (or below the floor) does NOT
        /// count as complete: no PathComplete frame, no Play, no SubLevel
        /// progress. Its cards stay "connected", and the offending card's
        /// downhill arrow turns red.
        private IReadOnlyList<PathValidationResult> ApplyTerrainPuzzle(IReadOnlyList<PathValidationResult> results)
        {
            TerrainArrangementEvaluation evaluation = TerrainCompatibilityValidator.Evaluate(level.TerrainPuzzle, terrainContext, GetTerrainPlacement());
            LastTerrainEvaluation = evaluation;

            List<PathValidationResult> adjusted = new List<PathValidationResult>(results.Count);
            HashSet<Vector2Int> problemCells = new HashSet<Vector2Int>();
            foreach (PathValidationResult result in results)
            {
                TerrainTrackEvaluation track = result.ConnectedOrder.Count > 0 ? evaluation.Tracks.Find(t => t.Start == result.ConnectedOrder[0]) : null;
                if (result.GoalReached && track != null && !track.HeightsValid)
                {
                    problemCells.Add(track.ProblemCell);
                    adjusted.Add(new PathValidationResult(result.ConnectedCells, false, new List<Vector2Int>(), result.ConnectedOrder, result.CameFrom));
                }
                else
                {
                    adjusted.Add(result);
                }
            }

            foreach (PathPipe pipe in pipes)
            {
                if (pipe != null && pipe.TryGetComponent(out TerrainCardMarker marker)) marker.SetProblem(problemCells.Contains(pipe.Coord));
            }

            for (int i = 0; i < puzzleRatings.Length; i++)
            {
                puzzleRatings[i] = TerrainReference.Rate(evaluation, GetSubLevelArea(i));
                bestPuzzleRatings[i] = bestPuzzleRatings[i].Best(puzzleRatings[i]);
            }

            return adjusted;
        }

        public IReadOnlyList<PathValidationResult> Revalidate()
        {
            UpdateSlotTerrainVisibility();
            IReadOnlyList<PathValidationResult> results = PathValidator.EvaluateAll(this);
            if (terrainContext != null) results = ApplyTerrainPuzzle(results);
            LastValidations = results;

            foreach (PathPipe pipe in pipes)
            {
                if (pipe == null) continue;

                CellConnectivity connectivity = CellConnectivity.Disconnected;
                foreach (PathValidationResult result in results)
                {
                    if (!result.ConnectedCells.Contains(pipe.Coord)) continue;
                    connectivity = result.GoalReached ? CellConnectivity.PathComplete : CellConnectivity.Connected;
                    break;
                }

                pipe.SetConnectivity(connectivity);
            }

            UpdateContentIconCoverage();
            UpdateFreeCellVisuals();
            return results;
        }

        /// A content icon shows fully on a cell without a pipe card and
        /// slightly transparent (coveredContentIconAlpha) while a card lies
        /// on it. Runs from Revalidate, which every swap/slide/build ends
        /// with. An empty card (no PipeDefinition) doesn't count as covering it.
        private void UpdateContentIconCoverage()
        {
            if (contentIcons == null) return;

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    SpriteRenderer icon = contentIcons[x, y];
                    if (icon == null) continue;

                    PathPipe pipe = pipes[x, y];
                    bool covered = pipe != null && pipe.Definition != null;
                    Color color = contentIconTint;
                    if (covered) color.a *= coveredContentIconAlpha;
                    icon.color = color;
                }
            }
        }

        public Vector3 CellToLocalPosition(Vector2Int coord)
        {
            return new Vector3(coord.x * cellSize, coord.y * cellSize, 0f);
        }

        /// The 2D stand-in for a blocked cell - built for EVERY blocked
        /// cell, whether or not a picture was assigned to it (0054). It
        /// used to bail out on a null look, which left an unpictured
        /// blocked cell as a literal hole in the planning view while the
        /// 3D view built solid filler terrain over the very same spot -
        /// the transition between the two read as incomplete.
        /// Deliberately no BoxCollider, unlike CreatePipe: that is the
        /// whole of its non-interactivity, since GridInputHandler only
        /// ever finds a cell by raycasting against one (and SwapCards
        /// refuses a blocked coord on top of that).
        private PipeVisual CreateBlockedVisual(Vector2Int coord, CardLook look)
        {
            GameObject go = new GameObject($"Blocked_{coord.x}_{coord.y}");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = CellToLocalPosition(coord);
            go.transform.localScale = Vector3.one * cardScale;

            PipeVisual visual = go.AddComponent<PipeVisual>();
            visual.RefreshBlocked(look, level);
            return visual;
        }

        /// The empty slot of a 15-Puzzle cell (see 0067) - built under
        /// every buildable cell, not just the initially free ones, since
        /// the free cells move with every slide; a card lying on top
        /// covers it completely. No collider, like CreateBlockedVisual -
        /// a free cell is never something to click on directly.
        private PipeVisual CreateSlotVisual(Vector2Int coord)
        {
            GameObject go = new GameObject($"Slot_{coord.x}_{coord.y}");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = CellToLocalPosition(coord);
            go.transform.localScale = Vector3.one * cardScale;

            PipeVisual visual = go.AddComponent<PipeVisual>();
            visual.RefreshFreeSlot(level);
            return visual;
        }

        /// The instrument icon of a content cell in the 2D planning view
        /// (see 0069) - its own child of the grid rather than part of the
        /// card, since content belongs to the cell and cards move across
        /// it. Sized to contentIconScale of a card regardless of the
        /// sprite's pixels-per-unit. Hidden with the rest of the grid when
        /// Play switches to 3D (MarbleController deactivates the grid).
        private SpriteRenderer CreateContentIcon(Vector2Int coord, Sprite icon)
        {
            GameObject go = new GameObject($"ContentIcon_{coord.x}_{coord.y}");
            go.transform.SetParent(transform, false);
            Vector2 offset = contentIconOffset * cardScale;
            // Floats with the card sprites above the card blocks (see 0077).
            go.transform.localPosition = CellToLocalPosition(coord) + new Vector3(offset.x, offset.y, -PipeVisual.OverlayLift * cardScale);

            Vector2 size = icon.bounds.size;
            float target = cardScale * contentIconScale;
            float longest = Mathf.Max(size.x, size.y);
            go.transform.localScale = Vector3.one * (longest > 0f ? target / longest : 1f);

            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = icon;
            renderer.color = contentIconTint;
            renderer.sortingOrder = contentIconSortingOrder;
            return renderer;
        }

        /// Fixed anchor of a cell's own base block in the planning view:
        /// PlanningCardBlocks puts a flat block in the CELL's color (see
        /// GetBlockColorOverride) below it - for every cell, free, blocked,
        /// instrument or covered by a card alike. Bound to the cell like the
        /// content icon, so the color never moves with a card; the cards
        /// themselves only carry their frame and groove on top. No collider.
        private GameObject CreateCellBase(Vector2Int coord)
        {
            GameObject go = new GameObject($"CellBase_{coord.x}_{coord.y}");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = CellToLocalPosition(coord);
            go.transform.localScale = Vector3.one * cardScale;
            return go;
        }

        /// The fixed base anchor of this cell (see CreateCellBase).
        /// True for a 15-Puzzle cell with an empty-slot visual (see 0067).
        public bool HasSlotVisual(Vector2Int coord) =>
            IsInBounds(coord) && slotVisuals != null && slotVisuals[coord.x, coord.y] != null;

        /// The terrain top view of a 15-Puzzle cell (see 0084, built by
        /// PlanningCardBlocks from the authored terrain): drawn on the
        /// cell's empty slot, and - like in the game, where a cell without
        /// a block shows the authored landscape - only while no card lies
        /// there. Shown/hidden explicitly in Revalidate (after every swap
        /// or slide) rather than left to the depth order, so the original
        /// terrain never shows below a card. Takes ownership of `image`.
        public void SetSlotTerrainImage(Vector2Int coord, Texture2D image)
        {
            if (!HasSlotVisual(coord))
            {
                Destroy(image);
                return;
            }

            if (slotTerrain[coord.x, coord.y] != null) Destroy(slotTerrain[coord.x, coord.y].gameObject);
            PipeVisual slot = slotVisuals[coord.x, coord.y];
            slotTerrain[coord.x, coord.y] = TerrainCardImageView.Create(slot.transform, "SlotTerrain", image,
                new Vector3(0f, 0f, -PipeVisual.OverlayLift - TerrainCardMarker.ImageLift), slot.FreeSlotSortingOrder + 1); // up with the cards' own views (the slot's face lies below the cell's base block); below every card sprite by sorting
            UpdateSlotTerrainVisibility();
        }

        /// Free slot terrain view, if any (see SetSlotTerrainImage).
        public SpriteRenderer GetSlotTerrainImage(Vector2Int coord) =>
            IsInBounds(coord) && slotTerrain != null && slotTerrain[coord.x, coord.y] != null ? slotTerrain[coord.x, coord.y].Renderer : null;

        private void UpdateSlotTerrainVisibility()
        {
            if (slotTerrain == null || pipes == null) return;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    if (slotTerrain[x, y] != null) slotTerrain[x, y].Renderer.enabled = pipes[x, y] == null;
                }
            }
        }

        public Transform GetCellBase(Vector2Int coord)
        {
            return IsInBounds(coord) && cellBases != null && cellBases[coord.x, coord.y] != null ? cellBases[coord.x, coord.y].transform : null;
        }

        private PathPipe CreatePipe(Vector2Int coord, PipeDefinition definition)
        {
            GameObject go = new GameObject($"Pipe_{coord.x}_{coord.y}");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = CellToLocalPosition(coord);
            go.transform.localScale = Vector3.one * cardScale;

            // A 3D BoxCollider rather than BoxCollider2D deliberately -
            // Physics2D only ever considers a transform's position.xy and
            // its rotation around Z, so it silently breaks once the grid
            // is rotated out of a pure front-on X/Y orientation (see 0029's
            // top-down planning view). A thin 3D box, raycast against with
            // Physics.Raycast (see GridInputHandler), works under any
            // grid/camera orientation.
            BoxCollider collider = go.AddComponent<BoxCollider>();
            collider.size = new Vector3(1f, 1f, 0.1f);

            PathPipe pipe = go.AddComponent<PathPipe>();
            pipe.Initialize(definition, coord, level);
            return pipe;
        }
    }
}
