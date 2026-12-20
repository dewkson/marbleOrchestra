using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// Tilemap-style painter for LevelData: pick a layer (Pipe or Content).
    /// Pipe layer: drag a pattern (one of the 15 usable direction
    /// combinations, or the Blocked pattern, see 0049) from the palette
    /// onto a grid cell to place it; drag an already-placed cell onto
    /// another cell to swap their pipes; click a cell to select it and
    /// toggle its Locked/Start/Goal attributes; right-click to erase (a
    /// blocked cell unblocks). Content layer: pick a brush from the
    /// palette of existing assets, click cells to paint, right-click to
    /// erase. Visuals layer (see 0068): base block colors per SubLevel,
    /// per-cell 3D block colors and per-cell visual effects (e.g. a
    /// SubLevel-wide color flash), all independent of the cell's content.
    /// Replaces authoring via the flat Inspector list.
    /// </summary>
    public class LevelGridEditorWindow : EditorWindow
    {
        private enum PaintLayer
        {
            Pipe,
            Content,
            Visuals,
            Terrain
        }

        private enum VisualTool
        {
            Select,
            Paint,
            Erase
        }

        private static readonly string[] LayerTabLabels = { "Karten", "Inhalte", "Optik", "Terrain" };
        private static readonly string[] VisualToolLabels = { "Auswählen", "Effekt malen", "Radierer" };
        private static readonly Color DefaultTerrainColor = new Color(0.30f, 0.45f, 0.20f); // TrackBlockSpawner's own default terrain color (see 0032)

        private const float CellSize = 48f;
        private const float ContentIconScale = 0.7f; // content icon size relative to the cell (see 0031)

        [MenuItem("MarbleOrchestra/Level Grid Editor")]
        public static void Open()
        {
            GetWindow<LevelGridEditorWindow>("Level Grid Editor");
        }

        public static void OpenFor(LevelData target)
        {
            LevelGridEditorWindow window = GetWindow<LevelGridEditorWindow>("Level Grid Editor");
            window.Bind(target);
        }

        private const string GeneratedPipeFolder = "Assets/Levels/Pipes";
        private const string GeneratedContentFolder = "Assets/Levels/Contents";
        private const string PipePatternDragKey = "MarbleOrchestra.PipePattern";
        private const string PipeCellDragKey = "MarbleOrchestra.PipeCellSwap";
        private const string PipeBlockDragKey = "MarbleOrchestra.PipeBlock";

        /// The 15 connection combinations with at least one open side (the
        /// all-closed "None" pattern isn't a usable pipe), in a fixed
        /// 5-row x 3-column layout specified by the user rather than a
        /// derived/sorted order (see 0049 follow-up).
        private static readonly Direction[] AllDirectionPatterns =
        {
            Direction.Up, Direction.Left, Direction.Down,
            Direction.Right, Direction.Left | Direction.Right, Direction.Up | Direction.Down,
            Direction.Down | Direction.Right, Direction.Left | Direction.Down | Direction.Right, Direction.Left | Direction.Down,
            Direction.Up | Direction.Right | Direction.Down, Direction.Up | Direction.Right | Direction.Down | Direction.Left, Direction.Up | Direction.Left | Direction.Down,
            Direction.Up | Direction.Right, Direction.Left | Direction.Up | Direction.Right, Direction.Left | Direction.Up,
        };

        private LevelData level;
        private PaintLayer activeLayer;
        private readonly TerrainPuzzleEditorPanel terrainPanel = new TerrainPuzzleEditorPanel();
        private readonly TerrainAuthoringPanel terrainAuthoringPanel = new TerrainAuthoringPanel();
        private PipeDefinition[] availablePipes = new PipeDefinition[0];
        private CellContentDefinition[] availableContents = new CellContentDefinition[0];
        private UnityEngine.Object selectedBrush;
        private int pendingWidth;
        private int pendingHeight;
        private Vector2 paletteScroll;
        private Vector2 sidePanelScroll;
        private Vector2 gridScroll;

        private const float SidePanelWidth = 300f; // fixed left column width of the Pipe/Content/Visuals tabs
        private const float TerrainSidePanelWidth = 460f; // the Terrain tab's settings need more room (ticket 0085)
        private float CurrentSidePanelWidth => activeLayer == PaintLayer.Terrain ? TerrainSidePanelWidth : SidePanelWidth;

        // Cards have no background color of their own any more - block
        // colors belong to the cell (Visuals tab). New pipes still get this
        // neutral value, which nothing renders.
        private readonly Color customBackgroundColor = new Color(0.15f, 0.15f, 0.15f);

        private bool useCustomContent;
        private AudioClip customClip;
        private InstrumentType customInstrument = InstrumentType.Xylophone;
        private Sprite customIcon;

        private bool subLevelsFoldout = true;
        private int selectedSubLevelIndex = -1;
        private Rect[,] cellRects;
        private int? selectedCellIndex; // sole selected cell in the Pipe layer, awaiting attribute toggles - see DrawCellAttributesPanel
        private readonly HashSet<int> selectedCellIndices = new HashSet<int>(); // authoritative selection (see 0051) - kept in sync with selectedCellIndex via SelectSingleCell/SoleSelectedIndex
        private int? pipeDragCandidateIndex; // cell pressed in the Pipe layer, may turn into a swap-drag - see HandlePipeCellDragStart
        private Sprite multiEditSprite;
        private Color multiEditBlockColor = new Color(0.30f, 0.45f, 0.20f); // matches TrackBlockSpawner's own default terrain color (see 0032)

        private VisualTool visualTool = VisualTool.Select;
        private CellVisualEffect brushEffect = NewDefaultBrushEffect();

        private static CellVisualEffect NewDefaultBrushEffect()
        {
            CellVisualEffect effect = new CellVisualEffect();
            effect.ColorFlash.Enabled = true; // the brush's old default: SubLevel Color Flash, white, 0.4 s
            return effect;
        }

        private static readonly Color[] SubLevelPalette =
        {
            new Color(0.95f, 0.35f, 0.35f),
            new Color(0.35f, 0.75f, 0.95f),
            new Color(0.95f, 0.75f, 0.25f),
            new Color(0.55f, 0.85f, 0.45f),
            new Color(0.75f, 0.45f, 0.95f),
            new Color(0.95f, 0.55f, 0.75f),
        };

        private void OnEnable()
        {
            RefreshPalette();
            Undo.undoRedoPerformed += Repaint;
            Undo.undoRedoPerformed += terrainAuthoringPanel.OnUndoRedo;
            terrainAuthoringPanel.Enable();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Repaint;
            Undo.undoRedoPerformed -= terrainAuthoringPanel.OnUndoRedo;
            terrainAuthoringPanel.Dispose();
        }

        private void OnFocus()
        {
            RefreshPalette();
        }

        private void OnSelectionChange()
        {
            if (Selection.activeObject is LevelData selected && selected != level)
            {
                Bind(selected);
                Repaint();
            }
        }

        private void Bind(LevelData target)
        {
            level = target;
            if (level == null) return;

            pendingWidth = level.Width;
            pendingHeight = level.Height;
            selectedSubLevelIndex = -1;
            cellRects = null;
            SelectSingleCell(null);
            pipeDragCandidateIndex = null;

            int required = level.Width * level.Height;
            if (level.Pipes.Count != required || level.Contents.Count != required || level.Blocked.Count != required || level.HeightOverrides.Count != required || level.BlockedLooks.Count != required || level.BlockColorOverrides.Count != required || level.VisualEffects.Count != required)
            {
                Undo.RecordObject(level, "Listengrößen korrigieren");
                level.EnsureListSizes();
                EditorUtility.SetDirty(level);
            }
        }

        private void RefreshPalette()
        {
            availablePipes = LoadAllAssets<PipeDefinition>();
            availableContents = LoadAllAssets<CellContentDefinition>();
        }

        private static T[] LoadAllAssets<T>() where T : UnityEngine.Object
        {
            string[] guids = AssetDatabase.FindAssets($"t:{typeof(T).Name}");
            List<T> results = new List<T>(guids.Length);
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                T asset = AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null) results.Add(asset);
            }
            return results.ToArray();
        }

        private void OnGUI()
        {
            LevelData newLevel = (LevelData)EditorGUILayout.ObjectField(new GUIContent("Level", "Das Level-Asset, das bearbeitet wird. Alle Änderungen landen direkt in diesem Asset."), level, typeof(LevelData), false);
            if (newLevel != level)
            {
                Bind(newLevel);
            }

            if (level == null)
            {
                EditorGUILayout.HelpBox("Oben ein Level (LevelData-Asset) auswählen, um sein Raster zu bearbeiten.", MessageType.Info);
                return;
            }

            DrawGameModeTabs();
            EditorGUILayout.Space();

            DrawResizeControls();
            EditorGUILayout.Space();

            DrawLoopLengthControl();
            DrawCardStylePanel();
            EditorGUILayout.Space();

            DrawSubLevelPanel();
            EditorGUILayout.Space();

            PaintLayer newLayer = (PaintLayer)GUILayout.Toolbar((int)activeLayer, LayerTabLabels);
            if (newLayer != activeLayer)
            {
                activeLayer = newLayer;
                SelectSingleCell(null);
                pipeDragCandidateIndex = null;
            }

            HandlePipeCellDragStart();

            EditorGUILayout.Space();

            // Left column: fixed width per tab (wider for Terrain), scrolls vertically on its
            // own. Right side: the grid in a scroll view filling the rest.
            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));

            sidePanelScroll = EditorGUILayout.BeginScrollView(sidePanelScroll, false, false,
                GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none,
                GUILayout.Width(CurrentSidePanelWidth), GUILayout.ExpandHeight(true));
            DrawPalette();
            EditorGUILayout.EndScrollView();

            gridScroll = EditorGUILayout.BeginScrollView(gridScroll, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawGrid();
            EditorGUILayout.EndScrollView();

            EditorGUILayout.EndHorizontal();
        }

        private static readonly string[] GameModeTabLabels = { "Karten tauschen", "15-Puzzle" };

        /// One tab per GameMode (see 0063/0064) - the selected tab IS the
        /// level's game mode, followed by that mode's own section: Card
        /// Swap needs nothing beyond the shared tools below, 15-Puzzle
        /// gets its free-cell overview (see DrawFifteenPuzzlePanel).
        private void DrawGameModeTabs()
        {
            EditorGUILayout.LabelField("Spielmodus", EditorStyles.boldLabel);
            GameMode newMode = (GameMode)GUILayout.Toolbar((int)level.GameMode, GameModeTabLabels);
            if (newMode != level.GameMode)
            {
                Undo.RecordObject(level, "Spielmodus ändern");
                level.SetGameMode(newMode);
                EditorUtility.SetDirty(level);
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            if (level.GameMode == GameMode.CardSwap)
            {
                EditorGUILayout.LabelField("Zwei beliebige, nicht gesperrte Karten werden per Klick-Klick oder Drag & Drop getauscht. Leere Zellen sind leere Karten und tauschen mit.", EditorStyles.wordWrappedMiniLabel);
            }
            else
            {
                DrawFifteenPuzzlePanel();
            }
            EditorGUILayout.EndVertical();
        }

        /// 15-Puzzle section (see 0065): free cells are simply buildable
        /// cells without a card (right-click a card to clear it), so this
        /// only explains that and lists how many each puzzle area has -
        /// an area without one is stuck, an area with only free cells has
        /// nothing to slide.
        private void DrawFifteenPuzzlePanel()
        {
            EditorGUILayout.LabelField("Karten werden in freie Zellen geschoben - eine Karte in derselben Reihe/Spalte wie eine freie Zelle schiebt alle Karten dazwischen mit. Freie Zelle = nicht blockierte Zelle ohne Karte (Rechtsklick auf eine Karte leert sie). Gesperrte Karten und blockierte Zellen stoppen einen Schub. Klick schiebt nur bei genau einer möglichen Richtung, sonst per Wischen.", EditorStyles.wordWrappedMiniLabel);

            if (level.SubLevels.Count == 0)
            {
                DrawFreeCellCount("Ganzes Raster", new RectInt(0, 0, level.Width, level.Height));
                return;
            }

            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                DrawFreeCellCount(level.SubLevels[i].Name, level.SubLevels[i].Area);
            }
        }

        private void DrawFreeCellCount(string areaName, RectInt area)
        {
            int free = level.CountFreeCellsIn(area);
            EditorGUILayout.LabelField(areaName, $"{free} freie Zelle(n)");
            if (free == 0)
            {
                EditorGUILayout.HelpBox($"'{areaName}' hat keine freie Zelle - dort kann sich nichts bewegen.", MessageType.Warning);
            }
        }

        private void DrawResizeControls()
        {
            EditorGUILayout.BeginHorizontal();
            pendingWidth = EditorGUILayout.IntField(new GUIContent("Breite", "Anzahl der Spalten des Rasters. Wird erst mit „Größe übernehmen“ angewendet."), pendingWidth);
            pendingHeight = EditorGUILayout.IntField(new GUIContent("Höhe", "Anzahl der Zeilen des Rasters. Wird erst mit „Größe übernehmen“ angewendet."), pendingHeight);
            if (GUILayout.Button(new GUIContent("Größe übernehmen", "Ändert die Rastergröße auf Breite × Höhe. Zellen außerhalb des neuen Rasters gehen verloren (Rückgängig ist möglich)."), GUILayout.Width(120)))
            {
                Undo.RecordObject(level, "Rastergröße ändern");
                level.ResizeGrid(pendingWidth, pendingHeight);
                EditorUtility.SetDirty(level);
                pendingWidth = level.Width;
                pendingHeight = level.Height;
            }
            EditorGUILayout.EndHorizontal();
        }

        /// Global Takt for this level (see LevelData.loopLengthSteps/0043):
        /// how many beats the shared loop covers before every track
        /// restarts on the same downbeat. 0 = each track loops with its
        /// own step count instead of a shared Takt.
        private void DrawLoopLengthControl()
        {
            int newLoopLength = EditorGUILayout.IntField(
                new GUIContent("Takt (Schritte pro Loop)", "Wie viele Beats der gemeinsame Loop hat, bevor alle Bahnen wieder auf demselben Downbeat neu starten. 0 = jede Bahn loopt mit ihrer eigenen Schrittzahl. SubLevels können unten einen eigenen Takt setzen (0 = diesen verwenden)."),
                level.LoopLengthSteps);
            newLoopLength = Mathf.Max(0, newLoopLength);

            if (newLoopLength != level.LoopLengthSteps)
            {
                Undo.RecordObject(level, "Takt ändern");
                level.SetLoopLengthSteps(newLoopLength);
                EditorUtility.SetDirty(level);
            }

            if (!level.AreLoopLengthsCompatible(out string conflict))
            {
                EditorGUILayout.HelpBox($"Die Takte {conflict} sind keine Vielfachen voneinander - die Bahnen teilen sich dann keinen gemeinsamen Downbeat.", MessageType.Warning);
            }
        }

        private bool cardStyleFoldout = true;

        /// Level-wide card look (see 0030): frame width, whether pipes are
        /// drawn over pictures, and the frame colors that carry all state
        /// feedback in the 2D planning view (see PipeVisual.UpdateFrameColor).
        private void DrawCardStylePanel()
        {
            cardStyleFoldout = EditorGUILayout.Foldout(cardStyleFoldout, new GUIContent("Kartenstil", "Aussehen der Karten in der 2D-Planungsansicht: Rahmenbreite, Rohre über Bildern und die Rahmenfarben, die den Zustand einer Karte anzeigen."), true);
            if (!cardStyleFoldout) return;

            EditorGUI.indentLevel++;
            DrawCardBorderWidthControl();
            DrawShowPipesOnImagesControl();

            Color normal = EditorGUILayout.ColorField(new GUIContent("Rahmen", "Rahmenfarbe einer normalen, beweglichen Karte."), level.CardBorderColor);
            Color locked = EditorGUILayout.ColorField(new GUIContent("Rahmen (gesperrt)", "Rahmenfarbe einer gesperrten Karte, die der Spieler nicht bewegen kann."), level.LockedBorderColor);
            Color blocked = EditorGUILayout.ColorField(new GUIContent("Rahmen (blockiert)", "Rahmenfarbe einer blockierten Zelle (nicht bebaubar)."), level.BlockedBorderColor);
            Color complete = EditorGUILayout.ColorField(new GUIContent("Rahmen (gültige Strecke)", "Rahmenfarbe der Karten, sobald sie eine vollständige Strecke von Start bis Ziel bilden."), level.PathCompleteBorderColor);

            if (normal != level.CardBorderColor || locked != level.LockedBorderColor ||
                blocked != level.BlockedBorderColor || complete != level.PathCompleteBorderColor)
            {
                Undo.RecordObject(level, "Rahmenfarben ändern");
                level.SetCardBorderColors(normal, locked, blocked, complete);
                EditorUtility.SetDirty(level);
            }
            EditorGUI.indentLevel--;
        }

        private void DrawShowPipesOnImagesControl()
        {
            bool show = EditorGUILayout.Toggle(
                new GUIContent("Rohre über Bildern", "Weiße Rohre (Hub/Arme) über den Kartenbildern anzeigen. Ausschalten, wenn die Rohre schon auf den Sprites zu sehen sind."),
                level.ShowPipesOnImageCards);

            if (show == level.ShowPipesOnImageCards) return;

            Undo.RecordObject(level, "Rohre über Bildern umschalten");
            level.SetShowPipesOnImageCards(show);
            EditorUtility.SetDirty(level);
        }

        /// Frame width shared by every card picture in this level (see
        /// 0030) - one setting for the whole level instead of per card.
        private void DrawCardBorderWidthControl()
        {
            float newThickness = EditorGUILayout.Slider(
                new GUIContent("Rahmenbreite", "Rahmenbreite aller Karten mit Bild in diesem Level, als Anteil der Kartenkante. 0 = kein Rahmen, 0,3 = sehr breiter Rahmen."),
                level.CardBorderThickness, 0f, 0.3f);

            if (Mathf.Approximately(newThickness, level.CardBorderThickness)) return;

            Undo.RecordObject(level, "Rahmenbreite ändern");
            level.SetCardBorderThickness(newThickness);
            EditorUtility.SetDirty(level);
        }

        /// Lists every SubLevel (see 0046) as one row: a color swatch
        /// matching its overlay on the grid (see DrawSubLevelOverlays),
        /// name, area (x/y/w/h), reorder buttons (list order IS
        /// progression order) and remove. Mutations that would change the
        /// list while it's being iterated (reorder/remove) are collected
        /// and applied after the loop instead, since IMGUI re-lays-out the
        /// same frame it's drawn in.
        private void DrawSubLevelPanel()
        {
            subLevelsFoldout = EditorGUILayout.Foldout(subLevelsFoldout, new GUIContent("SubLevels", "Teilbereiche des Rasters, die nacheinander gelöst werden – jeder mit eigenem Bereich, eigener Starthöhe, eigenem Takt und Icon. Die Reihenfolge der Liste ist die Spielreihenfolge."), true);
            if (!subLevelsFoldout) return;

            int removeIndex = -1;
            int moveFrom = -1;
            int moveTo = -1;

            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                SubLevelDefinition subLevel = level.SubLevels[i];
                EditorGUILayout.BeginHorizontal(selectedSubLevelIndex == i ? EditorStyles.helpBox : GUIStyle.none);

                Rect swatch = GUILayoutUtility.GetRect(14, 14, GUILayout.Width(14), GUILayout.Height(14));
                EditorGUI.DrawRect(swatch, SubLevelColor(i));

                if (GUILayout.Button(new GUIContent("Wählen", "Hebt diesen SubLevel im Raster hervor."), GUILayout.Width(50)))
                {
                    selectedSubLevelIndex = i;
                }

                string newName = EditorGUILayout.TextField(subLevel.Name, GUILayout.Width(100));
                if (newName != subLevel.Name)
                {
                    Undo.RecordObject(level, "SubLevel umbenennen");
                    level.SetSubLevelName(i, newName);
                    EditorUtility.SetDirty(level);
                }

                RectInt area = subLevel.Area;
                EditorGUILayout.LabelField(new GUIContent("x", "Linke Spalte des Bereichs (0 = ganz links)."), GUILayout.Width(10));
                int x = EditorGUILayout.IntField(area.x, GUILayout.Width(30));
                EditorGUILayout.LabelField(new GUIContent("y", "Untere Zeile des Bereichs (0 = ganz unten)."), GUILayout.Width(10));
                int y = EditorGUILayout.IntField(area.y, GUILayout.Width(30));
                EditorGUILayout.LabelField(new GUIContent("B", "Breite des Bereichs in Zellen."), GUILayout.Width(12));
                int w = EditorGUILayout.IntField(area.width, GUILayout.Width(30));
                EditorGUILayout.LabelField(new GUIContent("H", "Höhe des Bereichs in Zellen."), GUILayout.Width(12));
                int h = EditorGUILayout.IntField(area.height, GUILayout.Width(30));

                RectInt newArea = new RectInt(x, y, Mathf.Max(1, w), Mathf.Max(1, h));
                if (!newArea.Equals(area))
                {
                    Undo.RecordObject(level, "SubLevel-Bereich ändern");
                    level.SetSubLevelArea(i, newArea);
                    EditorUtility.SetDirty(level);
                }

                EditorGUILayout.LabelField(new GUIContent("Y0", "Starthöhe dieses SubLevels: auf dieser Höhe beginnt die Rille am Start, alle weiteren Blöcke hängen daran. Größer = die ganze Strecke liegt höher. Eine eigene Höhe an einer Start-Karte oder blockierten Zelle (Abschnitt „Ausgewählte Zelle“) hat Vorrang."), GUILayout.Width(20));
                float startHeight = EditorGUILayout.FloatField(subLevel.StartHeight, GUILayout.Width(40));
                if (!Mathf.Approximately(startHeight, subLevel.StartHeight))
                {
                    Undo.RecordObject(level, "SubLevel-Starthöhe ändern");
                    level.SetSubLevelStartHeight(i, startHeight);
                    EditorUtility.SetDirty(level);
                }

                EditorGUILayout.LabelField(new GUIContent("Takt", "Eigener Takt (Loop-Länge in Steps) dieses SubLevels, z.B. kurzer Kick-Loop vs. lange Melodie. 0 = Level-Takt verwenden. Takte sollten Vielfache voneinander sein, damit alle Bahnen einen gemeinsamen Downbeat behalten."), GUILayout.Width(30));
                int subLevelLoop = Mathf.Max(0, EditorGUILayout.IntField(subLevel.LoopLengthSteps, GUILayout.Width(30)));
                if (subLevelLoop != subLevel.LoopLengthSteps)
                {
                    Undo.RecordObject(level, "SubLevel-Takt ändern");
                    level.SetSubLevelLoopLengthSteps(i, subLevelLoop);
                    EditorUtility.SetDirty(level);
                }

                EditorGUILayout.LabelField(new GUIContent("Icon", "Icon dieses SubLevels (z.B. sein Instrument, siehe 0073) - erscheint im Spiel in der Fortschrittsanzeige: ungelöst in Grautönen, gelöst in voller Farbe."), GUILayout.Width(30));
                Sprite icon = (Sprite)EditorGUILayout.ObjectField(subLevel.Icon, typeof(Sprite), false, GUILayout.Width(110));
                if (icon != subLevel.Icon)
                {
                    Undo.RecordObject(level, "SubLevel-Icon ändern");
                    level.SetSubLevelIcon(i, icon);
                    EditorUtility.SetDirty(level);
                }

                GUILayout.FlexibleSpace();

                // Scoped to this SubLevel's own Area only (see
                // RandomizePipesInArea) - shuffling across the whole grid
                // would mix pipes between SubLevels that are meant to be
                // independent puzzles.
                if (GUILayout.Button(new GUIContent("Mischen", "Mischt die beweglichen Karten innerhalb dieses SubLevels zufällig durch."), GUILayout.Width(80))) RandomizePipesInArea(area);

                GUI.enabled = i > 0;
                if (GUILayout.Button(new GUIContent("↑", "In der Spielreihenfolge nach vorne."), GUILayout.Width(20))) { moveFrom = i; moveTo = i - 1; }
                GUI.enabled = i < level.SubLevels.Count - 1;
                if (GUILayout.Button(new GUIContent("↓", "In der Spielreihenfolge nach hinten."), GUILayout.Width(20))) { moveFrom = i; moveTo = i + 1; }
                GUI.enabled = true;

                if (GUILayout.Button(new GUIContent("Entfernen", "Löscht diesen SubLevel. Die Karten im Raster bleiben erhalten."), GUILayout.Width(70))) removeIndex = i;

                EditorGUILayout.EndHorizontal();
            }

            if (moveFrom >= 0)
            {
                Undo.RecordObject(level, "SubLevels umsortieren");
                level.MoveSubLevel(moveFrom, moveTo);
                selectedSubLevelIndex = moveTo;
                EditorUtility.SetDirty(level);
            }

            if (removeIndex >= 0)
            {
                Undo.RecordObject(level, "SubLevel entfernen");
                level.RemoveSubLevelAt(removeIndex);
                if (selectedSubLevelIndex >= level.SubLevels.Count) selectedSubLevelIndex = level.SubLevels.Count - 1;
                EditorUtility.SetDirty(level);
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("SubLevel hinzufügen", "Legt einen neuen SubLevel über das ganze Raster an; Bereich danach anpassen."), GUILayout.Width(140)))
            {
                Undo.RecordObject(level, "SubLevel hinzufügen");
                level.AddSubLevel($"SubLevel {level.SubLevels.Count + 1}", new RectInt(0, 0, level.Width, level.Height));
                selectedSubLevelIndex = level.SubLevels.Count - 1;
                EditorUtility.SetDirty(level);
            }

            // No SubLevels defined at all: the whole grid acts as a single
            // implicit one (same convention as PathGrid.ActiveSubLevelArea
            // at runtime), so Randomize still needs a home here rather
            // than just disappearing for these simpler, un-sublevel'd
            // level assets.
            if (level.SubLevels.Count == 0 && GUILayout.Button(new GUIContent("Mischen (ganzes Raster)", "Mischt alle beweglichen Karten des Levels zufällig durch."), GUILayout.Width(160)))
            {
                RandomizePipesInArea(new RectInt(0, 0, level.Width, level.Height));
            }
            EditorGUILayout.EndHorizontal();
        }

        private static Color SubLevelColor(int index)
        {
            return SubLevelPalette[index % SubLevelPalette.Length];
        }

        private void DrawPalette()
        {
            // Leave room for the side panel's vertical scrollbar.
            EditorGUILayout.BeginVertical(GUILayout.Width(CurrentSidePanelWidth - 16f));

            if (activeLayer == PaintLayer.Pipe)
            {
                DrawPipePalette();
                EditorGUILayout.EndVertical();
                return;
            }

            if (activeLayer == PaintLayer.Visuals)
            {
                DrawVisualsPalette();
                EditorGUILayout.EndVertical();
                return;
            }

            if (activeLayer == PaintLayer.Terrain)
            {
                // Authoring first (terrain-first workflow, ticket 0085);
                // the terrain blocks are cut from it at the very end.
                terrainAuthoringPanel.Draw(level);
                EditorGUILayout.Space();
                terrainPanel.Draw(level);
                EditorGUILayout.EndVertical();
                return;
            }

            EditorGUILayout.LabelField(new GUIContent("Inhalte", "Was auf einer Zelle liegt, z. B. ein Sound-Trigger. Inhalt auswählen und Zellen anklicken; Inhalte bleiben auf ihrer Zelle, auch wenn Karten getauscht werden."), EditorStyles.boldLabel);

            paletteScroll = EditorGUILayout.BeginScrollView(paletteScroll, GUILayout.Height(160));

            bool eraserSelected = !useCustomContent && selectedBrush == null;
            if (DrawPaletteEntry("Radierer", Color.clear, eraserSelected))
            {
                selectedBrush = null;
                useCustomContent = false;
            }

            foreach (CellContentDefinition content in availableContents)
            {
                bool selected = !useCustomContent && selectedBrush == content;
                string label = $"{content.ContentId} ({content.GetType().Name})";
                if (DrawPaletteEntry(label, new Color(0.4f, 0.6f, 0.9f), selected, content.Icon))
                {
                    selectedBrush = content;
                    useCustomContent = false;
                }
            }

            EditorGUILayout.EndScrollView();

            DrawCustomContentBuilder();

            EditorGUILayout.EndVertical();
        }

        /// Palette + workflow for the Pipe layer (see 0049): all direction
        /// patterns (plus the Blocked pattern, see follow-up) are listed as
        /// drag sources instead of a flat list of existing PipeDefinition
        /// assets, shown in full (no scrolling - there's room for all of
        /// them at once); Locked/Start/Goal are edited per-selected-cell
        /// afterwards instead of being baked into the brush before
        /// painting; and swapping two cells is a drag directly on the grid
        /// instead of a separate layer/tab.
        private void DrawPipePalette()
        {
            EditorGUILayout.LabelField(new GUIContent("Kartenmuster", "Alle möglichen Karten nach ihren Öffnungen. Ein Muster auf eine Zelle ziehen legt dort eine Karte mit diesen Öffnungen ab."), EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Muster auf eine Zelle ziehen, um eine Karte zu legen – oder „Blockiert“, um die Zelle unbebaubar zu machen. Eine belegte Zelle auf eine andere ziehen tauscht die beiden. Zelle anklicken wählt sie aus; ihre Eigenschaften stehen unten. Shift/Strg-Klick fügt Zellen zur Mehrfachauswahl hinzu oder entfernt sie. Rechtsklick leert eine Zelle (eine blockierte wird freigegeben, eine leere blockiert).", MessageType.None);

            DrawPatternGrid();

            EditorGUILayout.Space();
            DrawBlockedPatternRow();

            EditorGUILayout.Space();
            if (GUILayout.Button(new GUIContent("Leere Zellen blockieren", "Blockiert alle Zellen ohne Karte und ohne Inhalt.")) && ConfirmBlockEmptyCells()) FillEmptyCellsWithBlocked();

            if (selectedCellIndices.Count > 1)
            {
                DrawMultiEditPanel();
            }
            else
            {
                DrawCellAttributesPanel();
            }
        }

        private void DrawPatternGrid()
        {
            const float boxSize = 44f;
            const int columns = 3;

            for (int i = 0; i < AllDirectionPatterns.Length; i += columns)
            {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < columns; c++)
                {
                    int patternIndex = i + c;
                    if (patternIndex >= AllDirectionPatterns.Length)
                    {
                        GUILayout.FlexibleSpace();
                        continue;
                    }
                    DrawPatternEntry(AllDirectionPatterns[patternIndex], boxSize);
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawPatternEntry(Direction pattern, float boxSize)
        {
            Rect rect = GUILayoutUtility.GetRect(boxSize, boxSize, GUILayout.Width(boxSize), GUILayout.Height(boxSize));
            EditorGUI.DrawRect(rect, customBackgroundColor);

            Rect hub = new Rect(rect.x + rect.width * 0.35f, rect.y + rect.height * 0.35f, rect.width * 0.3f, rect.height * 0.3f);
            EditorGUI.DrawRect(hub, Color.white);
            DrawConnectionArms(rect, pattern, Color.white);
            DrawGridLines(rect);

            HandlePatternDragSource(rect, pattern);
        }

        /// Starts an in-window drag carrying the pattern's Direction combo
        /// as generic data - picked up by HandlePipeDrop on whichever grid
        /// cell the drag is released over.
        private static void HandlePatternDragSource(Rect rect, Direction pattern)
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0 || !rect.Contains(e.mousePosition)) return;

            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(PipePatternDragKey, pattern);
            DragAndDrop.StartDrag("Pipe Pattern");
            e.Use();
        }

        /// The Blocked "pattern" (see 0049 follow-up): drawn apart from
        /// the direction-pattern grid since it isn't a connections
        /// combination, but dragged onto a cell the same way to mark it
        /// unbuildable - replaces the old dedicated Blocked layer/tab.
        private void DrawBlockedPatternRow()
        {
            const float boxSize = 44f;

            EditorGUILayout.BeginHorizontal();
            DrawBlockedPatternEntry(boxSize);
            EditorGUILayout.LabelField(new GUIContent("Blockiert", "Auf eine Zelle ziehen: Die Zelle ist nicht bebaubar, Karten können dort weder liegen noch hingeschoben werden."), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawBlockedPatternEntry(float boxSize)
        {
            Rect rect = GUILayoutUtility.GetRect(boxSize, boxSize, GUILayout.Width(boxSize), GUILayout.Height(boxSize));
            EditorGUI.DrawRect(rect, new Color(0.18f, 0.18f, 0.18f));
            DrawBlockedOverlay(rect);
            DrawGridLines(rect);

            HandleBlockedPatternDragSource(rect);
        }

        /// Starts an in-window drag carrying no payload beyond the
        /// PipeBlockDragKey's presence - picked up by HandlePipeDrop on
        /// whichever grid cell the drag is released over.
        private static void HandleBlockedPatternDragSource(Rect rect)
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0 || !rect.Contains(e.mousePosition)) return;

            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(PipeBlockDragKey, true);
            DragAndDrop.StartDrag("Block Cell");
            e.Use();
        }

        /// In 15-Puzzle mode an empty cell is a free cell (see 0065), so
        /// blocking all of them would leave nothing to slide into - ask
        /// first instead of silently wiping them out.
        private bool ConfirmBlockEmptyCells()
        {
            if (level.GameMode != GameMode.FifteenPuzzle) return true;
            return EditorUtility.DisplayDialog("Leere Zellen blockieren",
                "Im 15-Puzzle-Modus sind leere Zellen die freien Zellen. Wirklich alle leeren Zellen (ohne Content) blockieren?",
                "Blockieren", "Abbrechen");
        }

        /// Bulk action requested alongside dropping the dedicated Blocked
        /// layer/tab (see 0049 follow-up): blocks every cell that has
        /// neither a pipe nor content yet, across the whole grid (not
        /// scoped to a SubLevel - unlike Randomize, blocking is a one-off
        /// setup step rather than something done per-puzzle-area).
        private void FillEmptyCellsWithBlocked()
        {
            bool changed = false;
            int cellCount = level.Width * level.Height;

            for (int index = 0; index < cellCount; index++)
            {
                if (level.IsBlockedAt(index)) continue;

                bool hasPipe = index < level.Pipes.Count && level.Pipes[index] != null;
                bool hasContent = index < level.Contents.Count && level.Contents[index] != null;
                if (hasPipe || hasContent) continue;

                if (!changed)
                {
                    Undo.RecordObject(level, "Leere Zellen blockieren");
                    changed = true;
                }
                level.SetBlockedAt(index, true);
            }

            if (!changed) return;
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Shown below the pattern palette while the Pipe layer is active:
        /// lets the user flip Locked/Start/Goal for whichever cell was
        /// last clicked (see HandleCellClick), by resolving/creating a
        /// PipeDefinition variant with the same connections+color but the
        /// new attributes (same mechanism as GetOrCreateCustomPipe already
        /// used for brush painting). A Start pipe or a blocked cell also
        /// gets a Custom Height field here (see 0050) - the per-cell
        /// override TrackBlockSpawner.ResolveStartHeight now prefers over
        /// the owning SubLevel's own Start Height.
        private void DrawCellAttributesPanel()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Ausgewählte Zelle", EditorStyles.boldLabel);

            if (!selectedCellIndex.HasValue)
            {
                EditorGUILayout.HelpBox("Eine Zelle anklicken, um sie auszuwählen.", MessageType.None);
                return;
            }

            int index = selectedCellIndex.Value;

            if (level.IsBlockedAt(index))
            {
                EditorGUILayout.HelpBox("Blockierte Zelle. Abgeschnittene blockierte oder ungenutzte Bereiche, für die sich aus der Umgebung keine Höhe ableiten lässt, liegen auf der Höhe unten – ohne eigene Höhe auf der Starthöhe des SubLevels.", MessageType.None);
                DrawHeightOverrideField(index);
                DrawBlockedLookFields(index);
                return;
            }

            if (index >= level.Pipes.Count || level.Pipes[index] == null)
            {
                EditorGUILayout.HelpBox(level.GameMode == GameMode.FifteenPuzzle
                    ? "Freie Zelle (15-Puzzle) - Karten können hierher geschoben werden. Ein Muster draufziehen, um sie zu belegen."
                    : "Die Zelle hat noch keine Karte – erst ein Muster draufziehen.", MessageType.None);
                return;
            }

            PipeDefinition pipe = level.Pipes[index];
            bool wasLocked = pipe.Locked;
            bool wasStart = pipe.Role == PipeRole.Start;
            bool wasGoal = pipe.Role == PipeRole.Goal;

            bool nowLocked = GUILayout.Toggle(wasLocked, new GUIContent("Gesperrt", "Der Spieler kann diese Karte nicht bewegen; sie bleibt immer auf ihrer Zelle."), EditorStyles.miniButton);

            EditorGUILayout.BeginHorizontal();
            bool nowStart = GUILayout.Toggle(wasStart, new GUIContent("Start", "Hier beginnt die Murmel. Die Karte darf nur eine Öffnung haben."), EditorStyles.miniButton);
            bool nowGoal = GUILayout.Toggle(wasGoal, new GUIContent("Ziel", "Hier endet die Strecke. Die Karte darf nur eine Öffnung haben."), EditorStyles.miniButton);
            EditorGUILayout.EndHorizontal();

            // Only one of Start/Goal toggles can have actually changed
            // this frame (a single click), so whichever one just turned on
            // wins the (mutually exclusive) Role; turning the active one
            // off falls back to Normal.
            PipeRole newRole = pipe.Role;
            if (nowStart && !wasStart) newRole = PipeRole.Start;
            else if (nowGoal && !wasGoal) newRole = PipeRole.Goal;
            else if (wasStart && !nowStart) newRole = PipeRole.Normal;
            else if (wasGoal && !nowGoal) newRole = PipeRole.Normal;

            if (nowLocked != wasLocked || newRole != pipe.Role)
            {
                PipeDefinition updated = GetOrCreateCustomPipe(pipe.Connections, pipe.BackgroundColor, newRole, nowLocked, pipe.CardImage);
                Undo.RecordObject(level, "Karteneigenschaften ändern");
                level.SetPipeAt(index, updated);
                EditorUtility.SetDirty(level);
                Repaint();
            }

            if (newRole == PipeRole.Start)
            {
                DrawHeightOverrideField(index);
            }

            DrawCardLookFields(index, level.Pipes[index]);
        }

        /// Bulk counterpart to DrawCellAttributesPanel/DrawCardLookFields
        /// (see 0051): shown instead of the single-cell panel once more
        /// than one cell is selected, and applies a property to every
        /// selected cell that has it (pipe cells for Background
        /// Color/Locked, pipe or blocked cells for the image) rather than
        /// requiring each cell to be edited one at a time. Uses explicit
        /// Apply buttons instead of live-apply-on-change, since a single
        /// shared field can't reflect each selected cell's own current
        /// value.
        private void DrawMultiEditPanel()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Mehrfachauswahl ({selectedCellIndices.Count} Zellen)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Wird auf alle ausgewählten Zellen mit Karte angewendet (das Bild auch auf blockierte Zellen). Blockfarben gehören zur Zelle und werden im Optik-Reiter gepflegt.", MessageType.None);

            EditorGUILayout.BeginHorizontal();
            multiEditSprite = (Sprite)EditorGUILayout.ObjectField(new GUIContent("Bild", "Kartenbild für alle ausgewählten Zellen; wird mit „Übernehmen“ gesetzt. Leer = Bild entfernen."), multiEditSprite, typeof(Sprite), false);
            if (GUILayout.Button("Übernehmen", GUILayout.Width(90))) ApplyImageToSelection(multiEditSprite);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Alle sperren", "Sperrt alle ausgewählten Karten, der Spieler kann sie nicht mehr bewegen."))) ApplyLockedToSelection(true);
            if (GUILayout.Button(new GUIContent("Alle entsperren", "Macht alle ausgewählten Karten wieder beweglich."))) ApplyLockedToSelection(false);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Alle blockieren", "Macht alle ausgewählten Zellen unbebaubar. Karten und Inhalte darauf werden entfernt."))) ApplyBlockedToSelection(true);
            if (GUILayout.Button(new GUIContent("Alle freigeben", "Macht alle ausgewählten blockierten Zellen wieder bebaubar."))) ApplyBlockedToSelection(false);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            if (GUILayout.Button("Auswahl aufheben")) SelectSingleCell(null);
        }

        /// Blocks/unblocks every selected cell. Blocking wipes a cell's
        /// pipe and content (see LevelData.SetBlockedAt), so ask first when
        /// the selection holds any - Undo would restore them, but it's easy
        /// to miss a pipe hidden in a large selection.
        private void ApplyBlockedToSelection(bool blocked)
        {
            if (blocked)
            {
                int filled = 0;
                foreach (int index in selectedCellIndices)
                {
                    if (level.IsBlockedAt(index)) continue;
                    bool hasPipe = index < level.Pipes.Count && level.Pipes[index] != null;
                    bool hasContent = index < level.Contents.Count && level.Contents[index] != null;
                    if (hasPipe || hasContent) filled++;
                }
                if (filled > 0 && !EditorUtility.DisplayDialog("Ausgewählte Zellen blockieren",
                        $"{filled} der ausgewählten Zellen haben eine Pipe oder Content, der beim Blockieren entfernt wird. Trotzdem blockieren?",
                        "Blockieren", "Abbrechen"))
                    return;
            }

            Undo.RecordObject(level, blocked ? "Zellen blockieren (mehrere)" : "Zellen freigeben (mehrere)");
            bool changed = false;
            foreach (int index in selectedCellIndices)
            {
                if (level.IsBlockedAt(index) == blocked) continue;
                level.SetBlockedAt(index, blocked);
                changed = true;
            }

            if (!changed) return;
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Sets the card image on every selected cell - a pipe cell's
        /// CardImage or a blocked cell's CardLook image (see
        /// DrawCardLookFields/DrawBlockedLookFields), whichever applies.
        private void ApplyImageToSelection(Sprite sprite)
        {
            Undo.RecordObject(level, "Bild setzen (mehrere)");
            bool changed = false;
            foreach (int index in selectedCellIndices)
            {
                if (level.IsBlockedAt(index))
                {
                    level.SetBlockedLookAt(index, sprite);
                    changed = true;
                    continue;
                }

                if (index >= level.Pipes.Count || level.Pipes[index] == null) continue;
                PipeDefinition pipe = level.Pipes[index];
                PipeDefinition updated = GetOrCreateCustomPipe(pipe.Connections, pipe.BackgroundColor, pipe.Role, pipe.Locked, sprite);
                level.SetPipeAt(index, updated);
                changed = true;
            }

            if (!changed) return;
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Sets the block color on every selected cell (see
        /// LevelData.SetBlockColorOverrideAt/0050) - with or without a
        /// card, the color belongs to the cell. color null clears it
        /// instead (see "Clear Block Color").
        private void ApplyBlockColorToSelection(Color? color)
        {
            if (selectedCellIndices.Count == 0) return;

            Undo.RecordObject(level, "Blockfarbe setzen (mehrere)");
            foreach (int index in selectedCellIndices)
            {
                level.SetBlockColorOverrideAt(index, color);
            }

            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// True when this cell holds a placed card - i.e. it is not
        /// blocked and has a PipeDefinition.
        private bool HasCardAt(int index)
        {
            return !level.IsBlockedAt(index) && index < level.Pipes.Count && level.Pipes[index] != null;
        }

        /// Sets Locked on every selected cell that has a placed pipe.
        private void ApplyLockedToSelection(bool locked)
        {
            Undo.RecordObject(level, "Sperre setzen (mehrere)");
            bool changed = false;
            foreach (int index in selectedCellIndices)
            {
                if (level.IsBlockedAt(index) || index >= level.Pipes.Count || level.Pipes[index] == null) continue;
                PipeDefinition pipe = level.Pipes[index];
                if (pipe.Locked == locked) continue;
                PipeDefinition updated = GetOrCreateCustomPipe(pipe.Connections, pipe.BackgroundColor, pipe.Role, locked, pipe.CardImage);
                level.SetPipeAt(index, updated);
                changed = true;
            }

            if (!changed) return;
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Collapses the selection to a single cell (or none), keeping
        /// selectedCellIndex and selectedCellIndices in sync (see 0051) -
        /// used by every non-additive selection change (plain click,
        /// placing/swapping a pipe, losing the layer focus).
        private void SelectSingleCell(int? index)
        {
            selectedCellIndex = index;
            selectedCellIndices.Clear();
            if (index.HasValue) selectedCellIndices.Add(index.Value);
        }

        /// The sole member of selectedCellIndices, or null if it holds zero
        /// or more than one cell.
        private int? SoleSelectedIndex()
        {
            if (selectedCellIndices.Count != 1) return null;
            foreach (int index in selectedCellIndices) return index;
            return null;
        }

        /// Per-cell card picture + frame color (see 0030), shown in the
        /// 2D planning view. Stored on the PipeDefinition variant so the
        /// look travels with the card when it's swapped.
        private void DrawCardLookFields(int index, PipeDefinition pipe)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Kartenbild", EditorStyles.boldLabel);

            Sprite newImage = (Sprite)EditorGUILayout.ObjectField(new GUIContent("Bild", "Bild auf der Karte in der 2D-Planungsansicht. Es wandert mit der Karte, wenn sie getauscht wird."), pipe.CardImage, typeof(Sprite), false);

            if (newImage == pipe.CardImage) return;

            PipeDefinition updated = GetOrCreateCustomPipe(pipe.Connections, pipe.BackgroundColor, pipe.Role, pipe.Locked, newImage);
            Undo.RecordObject(level, "Kartenbild ändern");
            level.SetPipeAt(index, updated);
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Picture + frame for a blocked cell (see 0030), stored directly on
        /// the LevelData since a blocked cell holds no PipeDefinition.
        private void DrawBlockedLookFields(int index)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Kartenbild", EditorStyles.boldLabel);

            CardLook look = level.GetBlockedLookAt(index);
            Sprite image = look != null ? look.Image : null;

            Sprite newImage = (Sprite)EditorGUILayout.ObjectField(new GUIContent("Bild", "Bild auf der blockierten Zelle in der 2D-Planungsansicht."), image, typeof(Sprite), false);

            if (newImage == image) return;

            Undo.RecordObject(level, "Bild der blockierten Zelle ändern");
            level.SetBlockedLookAt(index, newImage);
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// A toggle-gated float field for one cell's height override (see
        /// LevelData.SetHeightOverrideAt/0050): off leaves the cell at
        /// "not set" (null), so ResolveStartHeight falls back to the
        /// owning SubLevel's own Start Height.
        private void DrawHeightOverrideField(int index)
        {
            float? current = level.GetHeightOverrideAt(index);
            bool hadOverride = current.HasValue;

            bool wantsOverride = EditorGUILayout.Toggle(new GUIContent("Eigene Höhe", "An: Diese Zelle bekommt ihre eigene Höhe statt der Starthöhe ihres SubLevels (Y0). Bei einer Start-Karte beginnt die Strecke dort."), hadOverride);

            if (!wantsOverride)
            {
                if (hadOverride)
                {
                    Undo.RecordObject(level, "Eigene Höhe entfernen");
                    level.SetHeightOverrideAt(index, null);
                    EditorUtility.SetDirty(level);
                }
                return;
            }

            float newValue = EditorGUILayout.FloatField(new GUIContent("Höhe", "Höhe der Rillensohle an dieser Zelle in Welteinheiten. Größer = höher."), current ?? 0f);
            if (!hadOverride || !Mathf.Approximately(newValue, current.Value))
            {
                Undo.RecordObject(level, "Eigene Höhe setzen");
                level.SetHeightOverrideAt(index, newValue);
                EditorUtility.SetDirty(level);
            }
        }

        /// A toggle-gated color field for this cell's own block color (see
        /// LevelData.SetBlockColorOverrideAt/0050) - for EVERY cell, with
        /// or without a card: the color belongs to the cell, a card lying
        /// on it never overrides it. Off leaves the cell at "not set"
        /// (null) and shows the color it resolves to instead (instrument
        /// color, SubLevel default color or global terrain color - see
        /// LevelData.ResolveCellBlockColor).
        private void DrawBlockColorOverrideField(int index)
        {
            Color? current = level.GetBlockColorOverrideAt(index);
            bool hadOverride = current.HasValue;

            bool wantsOverride = EditorGUILayout.Toggle(new GUIContent("Eigene Blockfarbe", "An: Der 3D-Block dieser Zelle bekommt die Farbe unten, egal welche Karte dort liegt. Aus: Die Farbe kommt aus Instrument, SubLevel oder globaler Terrain-Farbe (siehe Quelle)."), hadOverride);

            if (!wantsOverride)
            {
                if (hadOverride)
                {
                    Undo.RecordObject(level, "Blockfarbe entfernen");
                    level.SetBlockColorOverrideAt(index, null);
                    EditorUtility.SetDirty(level);
                }

                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ColorField(new GUIContent("Blockfarbe", BlockColorSourceLabel(index)), ResolveEditorBlockColor(index));
                }
                EditorGUILayout.LabelField(BlockColorSourceLabel(index), EditorStyles.miniLabel);
                return;
            }

            Color newValue = EditorGUILayout.ColorField(new GUIContent("Blockfarbe", "Farbe des 3D-Blocks dieser Zelle."), current ?? ResolveEditorBlockColor(index));
            if (!hadOverride || newValue != current.Value)
            {
                Undo.RecordObject(level, "Blockfarbe setzen");
                level.SetBlockColorOverrideAt(index, newValue);
                EditorUtility.SetDirty(level);
            }
        }

        // ---------------------------------------------------------------
        // Visuals layer (see 0068)
        // ---------------------------------------------------------------

        /// Palette column of the Visuals layer: level-wide switches, base
        /// block colors per SubLevel, the effect tool/brush and the
        /// selected cell(s) - everything about how the 3D blocks look and
        /// react, kept apart from the Pipe (cards) and Content (sound)
        /// layers.
        private void DrawVisualsPalette()
        {
            EditorGUILayout.LabelField("Optik", EditorStyles.boldLabel);
            DrawSurfaceStyleField();
            DrawInstrumentAnimationToggle();
            using (new EditorGUI.DisabledScope(level.SurfaceStyle == SurfaceStyle.SeamlessTerrain))
                DrawBlockEdgeRadiusField();

            EditorGUILayout.Space();
            DrawBaseColorPanel();

            EditorGUILayout.Space();
            DrawVisualToolPanel();

            if (visualTool != VisualTool.Select) return;

            if (selectedCellIndices.Count > 1) DrawVisualMultiEditPanel();
            else DrawVisualCellPanel();
        }

        private void DrawInstrumentAnimationToggle()
        {
            bool enabled = EditorGUILayout.ToggleLeft(
                new GUIContent("Instrument-Animation", "Aufleuchten, Vergrößern und Treffer-Clip des 3D-Instruments (Xylophon-Leiste, Drums, externe Modelle), wenn die Murmel es trifft. Aus = sichtbare Reaktionen kommen nur noch aus den Effekten dieses Reiters."),
                level.InstrumentHitAnimation);
            if (enabled == level.InstrumentHitAnimation) return;

            Undo.RecordObject(level, "Instrument-Animation umschalten");
            level.SetInstrumentHitAnimation(enabled);
            EditorUtility.SetDirty(level);
        }

        /// Blocks with edges vs. one seamless terrain (see 0088).
        private void DrawSurfaceStyleField()
        {
            SurfaceStyle style = (SurfaceStyle)EditorGUILayout.EnumPopup(
                new GUIContent("3D-Oberfläche", "Blocks: Jede Zelle ist ein eigener Block mit Kanten (klassischer Look). Seamless Terrain: Die Schienen liegen in einer durchgehenden Landschaft ohne Kanten und Stufen – sie kommt aus dem Terrain-Reiter bzw. den Terrain-Blöcken des Puzzles."),
                level.SurfaceStyle);
            if (style == level.SurfaceStyle) return;

            Undo.RecordObject(level, "3D-Oberfläche ändern");
            level.SetSurfaceStyle(style);
            EditorUtility.SetDirty(level);
        }

        /// Rounded top edges of every 3D TrackBlock (see 0074).
        private void DrawBlockEdgeRadiusField()
        {
            float radius = EditorGUILayout.Slider(
                new GUIContent("Kantenradius", "Rundet die oberen Kanten der 3D-Trackblocks ab (0 = scharfe Kanten). Wird pro Block begrenzt, damit die Rundung nie in die Rille reicht."),
                level.BlockEdgeRadius, 0f, 0.3f);
            if (Mathf.Approximately(radius, level.BlockEdgeRadius)) return;

            Undo.RecordObject(level, "Kantenradius ändern");
            level.SetBlockEdgeRadius(radius);
            EditorUtility.SetDirty(level);
        }

        /// Default block color per SubLevel (plus the level-wide one for
        /// cells outside every SubLevel) - every cell of that area gets it,
        /// in the 2D planning view and in 3D, unless the cell resolves to
        /// an instrument color or has its own Custom Block Color (see
        /// LevelData.ResolveCellBlockColor).
        private void DrawBaseColorPanel()
        {
            EditorGUILayout.LabelField(new GUIContent("Standardfarbe & Material der Trackblöcke", "Standardfarbe: Farbe aller Zellen des Bereichs (2D-Planung und 3D). Instrumentenzellen (Inhalt + Farbblitz) bekommen ihre Blitzfarbe, eine eigene Blockfarbe einer Zelle hat immer Vorrang.\nMaterial: Material des Blockkörpers; die aufgelöste Zellfarbe tönt es ein.\nRille: eigenes Material für die Rille, leer = globale Rillenfarbe."), EditorStyles.boldLabel);

            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                DrawBaseColorRow(level.SubLevels[i].Name, level.SubLevels[i].BlockColors, SubLevelColor(i));
            }

            DrawBaseColorRow(level.SubLevels.Count == 0 ? "Ganzes Raster" : "Ohne SubLevel", level.DefaultBlockColors, new Color(0.6f, 0.6f, 0.6f));
        }

        private void DrawBaseColorRow(string label, BlockColorSettings settings, Color swatchColor)
        {
            EditorGUILayout.BeginHorizontal();
            Rect swatch = GUILayoutUtility.GetRect(10, 14, GUILayout.Width(10), GUILayout.Height(14));
            EditorGUI.DrawRect(swatch, swatchColor);
            bool use = EditorGUILayout.ToggleLeft(label, settings.UseBaseColor, GUILayout.Width(100));
            Color color = settings.BaseColor;
            using (new EditorGUI.DisabledScope(!use))
            {
                color = EditorGUILayout.ColorField(GUIContent.none, settings.BaseColor, GUILayout.Width(60));
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(14);
            EditorGUILayout.LabelField(new GUIContent("Material", "Material des Blockkörpers (leer = Farbe)"), GUILayout.Width(50));
            Material material = (Material)EditorGUILayout.ObjectField(settings.Material, typeof(Material), false, GUILayout.MinWidth(60));
            EditorGUILayout.LabelField(new GUIContent("Rille", "Material der Rille (leer = globale Rillenfarbe)"), GUILayout.Width(32));
            Material grooveMaterial = (Material)EditorGUILayout.ObjectField(settings.GrooveMaterial, typeof(Material), false, GUILayout.MinWidth(60));
            EditorGUILayout.EndHorizontal();

            if (material != settings.Material || grooveMaterial != settings.GrooveMaterial)
            {
                Undo.RecordObject(level, "Blockmaterial ändern");
                settings.SetMaterials(material, grooveMaterial);
                EditorUtility.SetDirty(level);
            }

            if (use == settings.UseBaseColor && color == settings.BaseColor) return;

            Undo.RecordObject(level, "Standardfarbe ändern");
            settings.Set(use, color);
            EditorUtility.SetDirty(level);
        }

        private void DrawVisualToolPanel()
        {
            EditorGUILayout.LabelField("Effekte", EditorStyles.boldLabel);
            VisualTool newTool = (VisualTool)GUILayout.Toolbar((int)visualTool, VisualToolLabels, EditorStyles.miniButton);
            if (newTool != visualTool)
            {
                visualTool = newTool;
                if (visualTool != VisualTool.Select) SelectSingleCell(null);
            }

            switch (visualTool)
            {
                case VisualTool.Select:
                    EditorGUILayout.HelpBox("Zelle anklicken (Shift/Ctrl für Mehrfachauswahl), um Blockfarbe und Effekt zu bearbeiten. Rechtsklick entfernt den Effekt einer Zelle.", MessageType.None);
                    break;
                case VisualTool.Paint:
                    EditorGUILayout.HelpBox("Zellen anklicken, um den Effekt unten zu setzen. Er feuert, wenn die Murmel die Zelle triggert (Start/Ziel ausgenommen). Rechtsklick entfernt ihn.", MessageType.None);
                    DrawEffectBrushFields();
                    break;
                case VisualTool.Erase:
                    EditorGUILayout.HelpBox("Zellen anklicken, um ihren Effekt zu entfernen.", MessageType.None);
                    break;
            }
        }

        private void DrawEffectBrushFields()
        {
            brushEffect = DrawEffectFields(brushEffect);
        }

        /// One checkbox per effect, its parameters indented below while it
        /// is ticked - shared by the brush, the Selected Cell panel and
        /// Multi Edit. Works on a copy: returns `source` itself if nothing
        /// changed, else the edited copy (so undo/dirty only fire on edits).
        private static CellVisualEffect DrawEffectFields(CellVisualEffect source)
        {
            CellVisualEffect e = source != null ? source.Clone() : new CellVisualEffect();

            ColorFlashEffect colorFlash = e.ColorFlash;
            colorFlash.Enabled = EditorGUILayout.ToggleLeft(new GUIContent("Farbblitz", "Blöcke springen auf die Blitzfarbe und blenden zurück zur Basisfarbe. Die Farbe wird bei Instrumentenzellen auch zur Blockfarbe."), colorFlash.Enabled, EditorStyles.boldLabel);
            if (colorFlash.Enabled)
            {
                EditorGUI.indentLevel++;
                colorFlash.Scope = (ColorFlashScope)EditorGUILayout.EnumPopup(new GUIContent("Bereich", "SubLevel: alle Blöcke des SubLevels. Block: nur der Block der Zelle."), colorFlash.Scope);
                colorFlash.Color = EditorGUILayout.ColorField(new GUIContent("Blitzfarbe", "Farbe, auf die die Blöcke springen. Bei Instrumentenzellen auch die Grundfarbe des Blocks."), colorFlash.Color);
                colorFlash.Duration = EditorGUILayout.FloatField(new GUIContent("Dauer (s)", "Sekunden vom Aufblitzen zurück zur Basisfarbe."), colorFlash.Duration);
                EditorGUI.indentLevel--;
            }

            GlowFlashEffect flash = e.Flash;
            flash.Enabled = EditorGUILayout.ToggleLeft(new GUIContent("Aufleuchten", "Der ausgelöste Block leuchtet kurz grell (fast weiß) auf."), flash.Enabled, EditorStyles.boldLabel);
            if (flash.Enabled)
            {
                EditorGUI.indentLevel++;
                flash.Color = EditorGUILayout.ColorField(new GUIContent("Farbe", "Farbe des Leuchtens."), flash.Color);
                flash.Intensity = EditorGUILayout.Slider(new GUIContent("Intensität", "HDR-Stärke - ab ca. 1 greift Bloom."), flash.Intensity, 0f, 10f);
                flash.Duration = EditorGUILayout.FloatField(new GUIContent("Dauer (s)", "Sekunden, bis der Flash abgeklungen ist."), flash.Duration);
                EditorGUI.indentLevel--;
            }

            GlowWaveEffect wave = e.Wave;
            wave.Enabled = EditorGUILayout.ToggleLeft(new GUIContent("Welle", "Leuchten + Skalierungspuls laufen vom ausgelösten Block aus durch das SubLevel."), wave.Enabled, EditorStyles.boldLabel);
            if (wave.Enabled)
            {
                EditorGUI.indentLevel++;
                wave.Color = EditorGUILayout.ColorField(new GUIContent("Farbe", "Farbe des Leuchtens."), wave.Color);
                wave.Intensity = EditorGUILayout.Slider(new GUIContent("Intensität", "HDR-Stärke - ab ca. 1 greift Bloom."), wave.Intensity, 0f, 10f);
                wave.PropagationSpeed = EditorGUILayout.Slider(new GUIContent("Ausbreitung (Zellen/s)", "Wie schnell die Welle durch das SubLevel läuft."), wave.PropagationSpeed, 0.1f, 60f);
                wave.PulseStrength = EditorGUILayout.Slider(new GUIContent("Puls-Stärke", "Zusätzliche Skalierung jedes Blocks, wenn die Welle ihn erreicht (0,04 = 1,0 → 1,04 → 1,0)."), wave.PulseStrength, 0f, 0.25f);
                wave.PulseDuration = EditorGUILayout.FloatField(new GUIContent("Puls-Dauer (s)", "Wie lange ein einzelner Block aufleuchtet und pulsiert."), wave.PulseDuration);
                EditorGUI.indentLevel--;
            }

            ResonanceEffect resonance = e.Resonance;
            resonance.Enabled = EditorGUILayout.ToggleLeft(new GUIContent("Resonanz", "Das ganze SubLevel leuchtet gemeinsam stark auf und blendet dann aus."), resonance.Enabled, EditorStyles.boldLabel);
            if (resonance.Enabled)
            {
                EditorGUI.indentLevel++;
                resonance.Color = EditorGUILayout.ColorField(new GUIContent("Farbe", "Farbe des Leuchtens."), resonance.Color);
                resonance.Intensity = EditorGUILayout.Slider(new GUIContent("Intensität", "HDR-Stärke - ab ca. 1 greift Bloom."), resonance.Intensity, 0f, 10f);
                resonance.FadeDuration = EditorGUILayout.FloatField(new GUIContent("Ausblenden (s)", "Sekunden, in denen das SubLevel zurück zum Grundlook verblasst."), resonance.FadeDuration);
                resonance.AfterWave = EditorGUILayout.Toggle(new GUIContent("Nach der Welle", "Startet erst, wenn die Welle dieser Zelle das SubLevel durchlaufen hat (nur wenn „Welle“ angehakt ist)."), resonance.AfterWave);
                resonance.Delay = EditorGUILayout.FloatField(new GUIContent("Verzögerung (s)", "Zusätzliche Wartezeit vor dem Aufleuchten."), resonance.Delay);
                EditorGUI.indentLevel--;
            }

            return e.SameAs(source) ? source : e;
        }

        private CellVisualEffect BuildBrushEffect() => brushEffect.Clone();

        private void HandleVisualsCellClick(int index, bool additive)
        {
            switch (visualTool)
            {
                case VisualTool.Select:
                    if (additive)
                    {
                        if (!selectedCellIndices.Remove(index)) selectedCellIndices.Add(index);
                        selectedCellIndex = SoleSelectedIndex();
                    }
                    else
                    {
                        SelectSingleCell(index);
                    }
                    Repaint();
                    break;
                case VisualTool.Paint:
                    if (!level.IsBlockedAt(index)) SetVisualEffect(index, BuildBrushEffect(), "Effekt malen");
                    break;
                case VisualTool.Erase:
                    SetVisualEffect(index, null, "Effekt entfernen");
                    break;
            }
        }

        private void SetVisualEffect(int index, CellVisualEffect effect, string undoName)
        {
            CellVisualEffect current = level.GetVisualEffectAt(index);
            bool unchanged = effect == null || !effect.IsSet ? current == null : effect.SameAs(current);
            if (unchanged) return;

            Undo.RecordObject(level, undoName);
            level.SetVisualEffectAt(index, effect);
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Single selected cell in the Visuals layer: its 3D block color
        /// (own override for a card-less cell, read-only resolved color
        /// for a card cell) and its visual effect.
        private void DrawVisualCellPanel()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Ausgewählte Zelle", EditorStyles.boldLabel);

            if (!selectedCellIndex.HasValue)
            {
                EditorGUILayout.HelpBox("Eine Zelle anklicken, um sie auszuwählen.", MessageType.None);
                return;
            }

            int index = selectedCellIndex.Value;
            EditorGUILayout.LabelField($"Zelle {index % level.Width},{index / level.Width}", EditorStyles.miniLabel);

            DrawBlockColorOverrideField(index);

            if (level.IsBlockedAt(index)) return; // a blocked cell never carries a track, so it can't trigger an effect

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Effekt", EditorStyles.boldLabel);

            PipeDefinition pipe = HasCardAt(index) ? level.Pipes[index] : null;
            if (pipe != null && pipe.Role != PipeRole.Normal)
            {
                EditorGUILayout.HelpBox("Start/Ziel triggern keine Effekte.", MessageType.None);
            }

            CellVisualEffect current = level.GetVisualEffectAt(index);
            CellVisualEffect edited = DrawEffectFields(current);
            if (edited != current) SetVisualEffect(index, edited.IsSet ? edited : null, "Effekt setzen");

            if (current != null && GUILayout.Button(new GUIContent("Als Pinsel übernehmen", "Kopiert die Effekte dieser Zelle in den Pinsel (für „Effekt malen“ und die Mehrfachauswahl).")))
            {
                brushEffect = current.Clone();
            }
        }

        private void DrawVisualMultiEditPanel()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Mehrfachauswahl ({selectedCellIndices.Count} Zellen)", EditorStyles.boldLabel);

            EditorGUILayout.HelpBox("Die Blockfarbe gehört zur Zelle selbst – egal ob dort eine Karte liegt.", MessageType.None);
            EditorGUILayout.BeginHorizontal();
            multiEditBlockColor = EditorGUILayout.ColorField(new GUIContent("Blockfarbe", "Farbe für die 3D-Blöcke aller ausgewählten Zellen; wird mit „Übernehmen“ gesetzt."), multiEditBlockColor);
            if (GUILayout.Button("Übernehmen", GUILayout.Width(90))) ApplyBlockColorToSelection(multiEditBlockColor);
            EditorGUILayout.EndHorizontal();
            if (GUILayout.Button(new GUIContent("Blockfarbe entfernen", "Entfernt die eigene Blockfarbe der ausgewählten Zellen; die Farbe kommt dann wieder aus Instrument, SubLevel oder Terrain."))) ApplyBlockColorToSelection(null);

            EditorGUILayout.Space();
            DrawEffectBrushFields();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Effekt setzen")) ApplyVisualEffectToSelection(BuildBrushEffect());
            if (GUILayout.Button("Effekt entfernen")) ApplyVisualEffectToSelection(null);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            if (GUILayout.Button("Auswahl aufheben")) SelectSingleCell(null);
        }

        private void ApplyVisualEffectToSelection(CellVisualEffect effect)
        {
            Undo.RecordObject(level, effect != null ? "Effekt setzen (mehrere)" : "Effekt entfernen (mehrere)");
            bool changed = false;
            foreach (int index in selectedCellIndices)
            {
                if (level.IsBlockedAt(index)) continue;
                level.SetVisualEffectAt(index, effect?.Clone()); // one instance per cell, so editing one never touches another
                changed = true;
            }

            if (!changed) return;
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// The color this cell's block will get - mirrors
        /// PathGrid.GetBlockColorOverride (Custom Block Color > instrument
        /// color > SubLevel default color > spawner terrain color) on the
        /// authored data, for the editor grid's card faces and the Visuals
        /// layer's preview strip. Never depends on the card lying there.
        private Color ResolveEditorBlockColor(int index)
        {
            Color? resolved = level.ResolveCellBlockColor(index, SubLevelIndexAt(index));
            if (resolved.HasValue) return resolved.Value;

            // A Visuals-tab body material without a tint (see 0074) - show
            // its own color.
            Material material = level.ResolveBlockSettings(SubLevelIndexAt(index)).Material;
            if (material != null)
            {
                if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
                if (material.HasProperty("_Color")) return material.color;
            }

            return DefaultTerrainColor;
        }

        /// Where a cell's block color comes from, for the Selected Cell panel.
        private string BlockColorSourceLabel(int index)
        {
            if (level.GetBlockColorOverrideAt(index).HasValue) return "Quelle: eigene Zellfarbe";
            if (level.GetInstrumentColorAt(index).HasValue) return "Quelle: Instrumentfarbe (Farbblitz)";
            if (level.ResolveBlockBaseColor(SubLevelIndexAt(index)).HasValue) return "Quelle: Standardfarbe des SubLevels";
            return "Quelle: globale Terrain-Farbe";
        }

        private int SubLevelIndexAt(int index)
        {
            Vector2Int coord = new Vector2Int(index % level.Width, index / level.Width);
            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                if (level.SubLevels[i].Area.Contains(coord)) return i;
            }
            return -1;
        }

        /// Bottom strip of a cell in the Visuals layer: the 3D block color it resolves to.
        private void DrawBlockColorStrip(Rect rect, int index)
        {
            Rect strip = new Rect(rect.x + 1, rect.yMax - 9, rect.width - 2, 8);
            EditorGUI.DrawRect(strip, new Color(0f, 0f, 0f, 0.6f));
            Color color = ResolveEditorBlockColor(index);
            color.a = 1f;
            EditorGUI.DrawRect(new Rect(strip.x + 1, strip.y + 1, strip.width - 2, strip.height - 2), color);
        }

        private static readonly Color FlashMarkerRim = new Color(1f, 0.85f, 0.2f);
        private static readonly Color WaveMarkerRim = new Color(0.2f, 0.85f, 1f);
        private static readonly Color ResonanceMarkerRim = new Color(0.65f, 0.4f, 1f);

        /// One small badge (bottom-right, right to left) per ticked effect,
        /// filled with that effect's color. Rim: black = Color Flash
        /// SubLevel, white = Color Flash Block, yellow = Flash, cyan = Wave,
        /// violet = Resonance.
        private static void DrawVisualEffectMarker(Rect rect, CellVisualEffect effect)
        {
            float x = rect.xMax - 14;
            if (effect.ColorFlash.Enabled) DrawEffectBadge(ref x, rect, effect.ColorFlash.Scope == ColorFlashScope.Block ? Color.white : Color.black, effect.ColorFlash.Color);
            if (effect.Flash.Enabled) DrawEffectBadge(ref x, rect, FlashMarkerRim, effect.Flash.Color);
            if (effect.Wave.Enabled) DrawEffectBadge(ref x, rect, WaveMarkerRim, effect.Wave.Color);
            if (effect.Resonance.Enabled) DrawEffectBadge(ref x, rect, ResonanceMarkerRim, effect.Resonance.Color);
        }

        private static void DrawEffectBadge(ref float x, Rect cell, Color rim, Color fill)
        {
            Rect badge = new Rect(x, cell.yMax - 24, 12, 12);
            EditorGUI.DrawRect(badge, rim);
            fill.a = 1f;
            EditorGUI.DrawRect(new Rect(badge.x + 2, badge.y + 2, badge.width - 4, badge.height - 4), fill);
            x -= 13;
        }

        private void DrawCustomContentBuilder()
        {
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(useCustomContent ? EditorStyles.helpBox : GUIStyle.none);
            EditorGUILayout.LabelField(new GUIContent("Eigener Sound-Trigger", "Baut aus Clip, Pad-Form und Icon einen neuen Sound-Trigger. Mit „Eigenen verwenden“ wird er zum Pinsel; beim Malen wird das Asset automatisch angelegt."), EditorStyles.boldLabel);

            customClip = (AudioClip)EditorGUILayout.ObjectField(new GUIContent("Clip", "Der Sound, der spielt, wenn die Murmel auf das Pad dieser Zelle fällt."), customClip, typeof(AudioClip), false);
            customInstrument = (InstrumentType)EditorGUILayout.EnumPopup(new GUIContent("Instrument (Pad)", "Form des Pads, auf das die Murmel fällt. Sichtbare Effekte werden im Optik-Reiter gepflegt."), customInstrument);
            customIcon = (Sprite)EditorGUILayout.ObjectField(new GUIContent("Icon", "Bild des Instruments in der 2D-Zelle des Editors (z.B. Assets/Sprites/Instruments)."), customIcon, typeof(Sprite), false);

            if (GUILayout.Button(useCustomContent ? "Eigener (aktiv)" : "Eigenen verwenden"))
            {
                useCustomContent = true;
                selectedBrush = null;
            }

            EditorGUILayout.EndVertical();
        }

        private bool DrawPaletteEntry(string label, Color swatchColor, bool selected, Sprite icon = null)
        {
            EditorGUILayout.BeginHorizontal(selected ? EditorStyles.helpBox : GUIStyle.none);

            Rect swatchRect = GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18), GUILayout.Height(18));
            if (icon != null)
            {
                EditorGUI.DrawRect(swatchRect, new Color(0.2f, 0.2f, 0.2f));
                DrawSpriteInRect(swatchRect, icon);
            }
            else
            {
                EditorGUI.DrawRect(swatchRect, swatchColor.a > 0f ? swatchColor : new Color(0.2f, 0.2f, 0.2f));
            }

            bool clicked = GUILayout.Button(label, GUILayout.ExpandWidth(true));

            EditorGUILayout.EndHorizontal();
            return clicked;
        }

        private void DrawGrid()
        {
            if (cellRects == null || cellRects.GetLength(0) != level.Width || cellRects.GetLength(1) != level.Height)
            {
                cellRects = new Rect[level.Width, level.Height];
            }

            EditorGUILayout.BeginVertical();

            for (int y = level.Height - 1; y >= 0; y--)
            {
                EditorGUILayout.BeginHorizontal();
                for (int x = 0; x < level.Width; x++)
                {
                    DrawCell(x, y);
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndVertical();

            DrawSubLevelOverlays();
        }

        private void DrawCell(int x, int y)
        {
            int index = y * level.Width + x;
            Rect rect = GUILayoutUtility.GetRect(CellSize, CellSize, GUILayout.Width(CellSize), GUILayout.Height(CellSize));
            cellRects[x, y] = rect;

            bool isBlocked = level.IsBlockedAt(index);
            PipeDefinition pipe = isBlocked || index >= level.Pipes.Count ? null : level.Pipes[index];
            CellContentDefinition content = isBlocked || index >= level.Contents.Count ? null : level.Contents[index];

            // Card faces show the CELL's block color, like the game does -
            // a card has no background color of its own.
            Color background = pipe != null ? ResolveEditorBlockColor(index) : new Color(0.18f, 0.18f, 0.18f);

            if (pipe != null)
            {
                // Frame in the level's configured color (locked cards use
                // their own), the card face inset by the border width.
                EditorGUI.DrawRect(rect, pipe.Locked ? level.LockedBorderColor : level.CardBorderColor);
                Rect face = InsetRect(rect, level.CardBorderThickness);
                EditorGUI.DrawRect(face, background);
                if (pipe.CardImage != null) DrawSpriteInRect(face, pipe.CardImage);
            }
            else if (!isBlocked && level.GameMode == GameMode.FifteenPuzzle)
            {
                // Free cell (see 0065) - drawn as an open slot rather than
                // an empty card, so it's obvious where cards can slide.
                EditorGUI.DrawRect(rect, new Color(0.08f, 0.08f, 0.08f));
                GUI.Label(rect, "frei", GetFreeCellLabelStyle());
            }
            else
            {
                EditorGUI.DrawRect(rect, background);
            }

            if (pipe != null)
            {
                if (pipe.CardImage == null || level.ShowPipesOnImageCards)
                {
                    Rect hub = new Rect(rect.x + rect.width * 0.35f, rect.y + rect.height * 0.35f, rect.width * 0.3f, rect.height * 0.3f);
                    EditorGUI.DrawRect(hub, pipe.Color);
                    DrawConnectionArms(rect, pipe.Connections, pipe.Color);
                }

                if (pipe.Role != PipeRole.Normal)
                {
                    DrawRoleBadge(rect, pipe.Role);
                }
            }

            if (content != null)
            {
                if (content.Icon != null)
                {
                    // Instrument icon (see 0031) centered in the cell; the
                    // label stays top-left to tell apart contents sharing an
                    // icon (e.g. two different snare clips).
                    float iconSize = rect.width * ContentIconScale;
                    Rect iconRect = new Rect(rect.center.x - iconSize * 0.5f, rect.center.y - iconSize * 0.5f, iconSize, iconSize);
                    DrawSpriteInRect(iconRect, content.Icon);
                }

                Rect marker = new Rect(rect.x + 2, rect.y + 2, 14, 14);
                EditorGUI.DrawRect(marker, new Color(0f, 0f, 0f, 0.55f));
                GUI.Label(marker, content.Label, GetContentLabelStyle());
            }

            if (isBlocked)
            {
                CardLook blockedLook = level.GetBlockedLookAt(index);
                EditorGUI.DrawRect(rect, level.BlockedBorderColor);
                Rect blockedFace = InsetRect(rect, level.CardBorderThickness);
                EditorGUI.DrawRect(blockedFace, new Color(0.18f, 0.18f, 0.18f));
                if (blockedLook != null) DrawSpriteInRect(blockedFace, blockedLook.Image);
                DrawBlockedOverlay(rect, blockedLook != null ? 0.25f : 0.6f);
            }

            if (activeLayer == PaintLayer.Visuals)
            {
                DrawBlockColorStrip(rect, index);
            }

            CellVisualEffect effect = isBlocked ? null : level.GetVisualEffectAt(index);
            if (effect != null)
            {
                DrawVisualEffectMarker(rect, effect);
            }

            bool selectionVisible = activeLayer == PaintLayer.Pipe || (activeLayer == PaintLayer.Visuals && visualTool == VisualTool.Select);
            if (selectionVisible && selectedCellIndices.Contains(index))
            {
                DrawSelectedCellBorder(rect);
            }

            if (activeLayer == PaintLayer.Terrain && terrainPanel.ShowCellOverlay) DrawTerrainBlockLabel(rect, index);

            DrawGridLines(rect);

            HandleCellEvents(rect, index);
        }

        private GUIStyle terrainLabelStyle;

        /// Terrain puzzle overlay (while its panel is open): the id of the
        /// block lying on the cell and its drop, bottom left.
        private void DrawTerrainBlockLabel(Rect rect, int index)
        {
            string label = TerrainPuzzleEditorPanel.CellLabel(level, index);
            if (label == null) return;

            if (terrainLabelStyle == null)
            {
                terrainLabelStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.LowerLeft, fontSize = 9 };
                terrainLabelStyle.normal.textColor = Color.white;
            }
            Rect labelRect = new Rect(rect.x + 2, rect.yMax - 13, rect.width - 4, 12);
            EditorGUI.DrawRect(new Rect(labelRect.x, labelRect.y, Mathf.Min(labelRect.width, 8 + label.Length * 5), labelRect.height), new Color(0f, 0f, 0f, 0.55f));
            GUI.Label(labelRect, label, terrainLabelStyle);
        }

        /// Card picture inset in a frame of the cell's border color (see 0030).
        private static Rect InsetRect(Rect rect, float borderThickness)
        {
            float frame = rect.width * Mathf.Clamp(borderThickness, 0f, 0.45f);
            return new Rect(rect.x + frame, rect.y + frame, rect.width - frame * 2f, rect.height - frame * 2f);
        }

        private static void DrawSpriteInRect(Rect inner, Sprite sprite)
        {
            Texture2D texture = sprite.texture;
            Rect r = sprite.textureRect;
            Rect uv = new Rect(r.x / texture.width, r.y / texture.height, r.width / texture.width, r.height / texture.height);
            GUI.DrawTextureWithTexCoords(inner, texture, uv);
        }

        private static void DrawBlockedOverlay(Rect rect, float dimAlpha = 0.6f)
        {
            EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, dimAlpha));

            Handles.BeginGUI();
            Handles.color = new Color(1f, 0.2f, 0.2f, 0.8f);
            Handles.DrawLine(new Vector3(rect.xMin, rect.yMin), new Vector3(rect.xMax, rect.yMax));
            Handles.DrawLine(new Vector3(rect.xMax, rect.yMin), new Vector3(rect.xMin, rect.yMax));
            Handles.EndGUI();
        }

        /// Highlights the cell currently selected for attribute toggling
        /// (see DrawCellAttributesPanel) - a distinct magenta so it reads
        /// apart from Locked (orange) and Blocked (red X).
        private static void DrawSelectedCellBorder(Rect rect)
        {
            const float thickness = 3f;
            Color color = new Color(1f, 0.3f, 0.85f);

            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        /// Draws a colored border + name label over each SubLevel's own
        /// area (see 0046), using the cell rects DrawCell just stored -
        /// drawn as a post-pass after the whole grid, so overlays never
        /// get painted over by a later cell's own background.
        private void DrawSubLevelOverlays()
        {
            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                SubLevelDefinition subLevel = level.SubLevels[i];
                RectInt area = ClampAreaToGrid(subLevel.Area);
                if (area.width <= 0 || area.height <= 0) continue;

                Rect bottomLeft = cellRects[area.xMin, area.yMin];
                Rect topRight = cellRects[area.xMax - 1, area.yMax - 1];
                Rect screenRect = Rect.MinMaxRect(bottomLeft.xMin, topRight.yMin, topRight.xMax, bottomLeft.yMax);

                Color color = SubLevelColor(i);
                DrawSubLevelBorder(screenRect, color, i == selectedSubLevelIndex ? 3f : 2f);
                GUI.Label(new Rect(screenRect.x + 3, screenRect.y + 2, screenRect.width - 6, 16), subLevel.Name, BuildSubLevelLabelStyle(color));
            }
        }

        private RectInt ClampAreaToGrid(RectInt area)
        {
            int xMin = Mathf.Clamp(area.xMin, 0, level.Width - 1);
            int yMin = Mathf.Clamp(area.yMin, 0, level.Height - 1);
            int xMax = Mathf.Clamp(area.xMax, xMin + 1, level.Width);
            int yMax = Mathf.Clamp(area.yMax, yMin + 1, level.Height);
            return new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
        }

        private static void DrawSubLevelBorder(Rect rect, Color color, float thickness)
        {
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        private static GUIStyle BuildSubLevelLabelStyle(Color color)
        {
            return new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.UpperLeft,
                normal = { textColor = color }
            };
        }

        private static void DrawGridLines(Rect rect)
        {
            Color color = new Color(1f, 1f, 1f, 0.5f);

            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1f, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), color);
        }

        private GUIStyle contentLabelStyle;

        private GUIStyle GetContentLabelStyle()
        {
            if (contentLabelStyle == null)
            {
                contentLabelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.white }
                };
            }
            return contentLabelStyle;
        }

        private GUIStyle freeCellLabelStyle;

        private GUIStyle GetFreeCellLabelStyle()
        {
            if (freeCellLabelStyle == null)
            {
                freeCellLabelStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(1f, 1f, 1f, 0.45f) }
                };
            }
            return freeCellLabelStyle;
        }

        private GUIStyle roleLabelStyle;

        private GUIStyle GetRoleLabelStyle()
        {
            if (roleLabelStyle == null)
            {
                roleLabelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.black }
                };
            }
            return roleLabelStyle;
        }

        private void DrawRoleBadge(Rect rect, PipeRole role)
        {
            Rect badge = new Rect(rect.xMax - 16, rect.y + 2, 14, 14);
            Color badgeColor = role == PipeRole.Start ? new Color(0.2f, 0.8f, 0.3f) : new Color(1f, 0.84f, 0.2f);
            EditorGUI.DrawRect(badge, badgeColor);
            GUI.Label(badge, role == PipeRole.Start ? "S" : "Z", GetRoleLabelStyle());
        }

        private static void DrawConnectionArms(Rect rect, Direction connections, Color armColor)
        {
            if (connections == Direction.None) return;

            float thickness = rect.width * 0.16f;
            float armLength = rect.width * 0.35f;

            if ((connections & Direction.Up) != 0)
            {
                EditorGUI.DrawRect(new Rect(rect.x + rect.width * 0.5f - thickness * 0.5f, rect.y, thickness, armLength), armColor);
            }

            if ((connections & Direction.Down) != 0)
            {
                EditorGUI.DrawRect(new Rect(rect.x + rect.width * 0.5f - thickness * 0.5f, rect.yMax - armLength, thickness, armLength), armColor);
            }

            if ((connections & Direction.Left) != 0)
            {
                EditorGUI.DrawRect(new Rect(rect.x, rect.y + rect.height * 0.5f - thickness * 0.5f, armLength, thickness), armColor);
            }

            if ((connections & Direction.Right) != 0)
            {
                EditorGUI.DrawRect(new Rect(rect.xMax - armLength, rect.y + rect.height * 0.5f - thickness * 0.5f, armLength, thickness), armColor);
            }
        }

        private void HandleCellEvents(Rect rect, int index)
        {
            Event e = Event.current;
            if (!rect.Contains(e.mousePosition)) return;
            if (activeLayer == PaintLayer.Terrain) return; // the terrain is edited in 3D, the grid only shows the track here

            if (activeLayer == PaintLayer.Pipe && HandlePipeDrop(e, index)) return;

            if (e.type == EventType.MouseDown && e.button == 0)
            {
                HandleCellClick(index, e.shift || e.control || e.command);
                e.Use();
            }
            else if (e.type == EventType.MouseDown && e.button == 1)
            {
                ClearCell(index);
                e.Use();
            }
        }

        /// Drop target side of both Pipe-layer drags: a pattern dropped
        /// from the palette (see HandlePatternDragSource) places a fresh
        /// pipe, a cell dropped from elsewhere on the grid (see
        /// HandlePipeCellDragStart) swaps the two cells' pipes. Returns
        /// true once it has consumed the event (drag hover or drop), so
        /// HandleCellEvents skips the normal click handling for that event.
        private bool HandlePipeDrop(Event e, int index)
        {
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return false;

            if (DragAndDrop.GetGenericData(PipePatternDragKey) is Direction pattern)
            {
                if (level.IsBlockedAt(index))
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                    e.Use();
                    return true;
                }

                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (e.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    PlacePipePattern(index, pattern);
                }
                e.Use();
                return true;
            }

            if (DragAndDrop.GetGenericData(PipeCellDragKey) is int sourceIndex)
            {
                if (sourceIndex == index || level.IsBlockedAt(index))
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                    e.Use();
                    return true;
                }

                DragAndDrop.visualMode = DragAndDropVisualMode.Move;
                if (e.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    SwapPipes(sourceIndex, index);
                    SelectSingleCell(index);
                    Repaint();
                }
                e.Use();
                return true;
            }

            if (DragAndDrop.GetGenericData(PipeBlockDragKey) != null)
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Move;
                if (e.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    Undo.RecordObject(level, "Zelle blockieren");
                    level.SetBlockedAt(index, true);
                    EditorUtility.SetDirty(level);
                    selectedCellIndices.Remove(index);
                    if (selectedCellIndex == index) selectedCellIndex = SoleSelectedIndex();
                    Repaint();
                }
                e.Use();
                return true;
            }

            return false;
        }

        /// additive is true for a Shift/Ctrl/Cmd-click (see 0051): toggles
        /// the cell's membership in the multi-selection instead of
        /// replacing it, and never starts a swap-drag (which assumes
        /// exactly one selected cell) since multiple cells being selected
        /// is ambiguous for that gesture.
        private void HandleCellClick(int index, bool additive)
        {
            if (activeLayer == PaintLayer.Visuals)
            {
                HandleVisualsCellClick(index, additive);
                return;
            }

            if (activeLayer == PaintLayer.Pipe)
            {
                if (additive)
                {
                    if (!selectedCellIndices.Remove(index)) selectedCellIndices.Add(index);
                    selectedCellIndex = SoleSelectedIndex();
                    pipeDragCandidateIndex = null;
                }
                else
                {
                    SelectSingleCell(index);
                    pipeDragCandidateIndex = !level.IsBlockedAt(index) && index < level.Pipes.Count && level.Pipes[index] != null
                        ? index
                        : (int?)null;
                }
                Repaint();
                return;
            }

            ApplyBrush(index);
        }

        /// Turns a pressed Pipe cell (see HandleCellClick) into a swap-drag
        /// once the mouse actually moves - called once per OnGUI (not per
        /// cell) since the resulting MouseDrag event is only visible to
        /// whichever cell rect currently contains the pointer, which by
        /// then is no longer the source cell. The drop side lives in
        /// HandlePipeDrop, which does run per-cell since DragUpdated/
        /// DragPerform need the target cell's index.
        private void HandlePipeCellDragStart()
        {
            if (!pipeDragCandidateIndex.HasValue) return;

            Event e = Event.current;
            if (e.type == EventType.MouseDrag)
            {
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.SetGenericData(PipeCellDragKey, pipeDragCandidateIndex.Value);
                DragAndDrop.StartDrag("Swap Pipe");
                pipeDragCandidateIndex = null;
                e.Use();
            }
            else if (e.type == EventType.MouseUp)
            {
                pipeDragCandidateIndex = null;
            }
        }

        /// Places a fresh Normal/unlocked pipe of the dropped pattern
        /// (re-dropping onto an already-placed cell resets its attributes -
        /// use DrawCellAttributesPanel afterwards to set Locked/Start/Goal).
        private void PlacePipePattern(int index, Direction pattern)
        {
            if (level.IsBlockedAt(index)) return;

            PipeDefinition previous = index < level.Pipes.Count ? level.Pipes[index] : null;
            PipeDefinition pipe = GetOrCreateCustomPipe(pattern, customBackgroundColor, PipeRole.Normal, false,
                previous != null ? previous.CardImage : null);

            Undo.RecordObject(level, "Karte legen");
            level.SetPipeAt(index, pipe);
            EditorUtility.SetDirty(level);
            SelectSingleCell(index);
            Repaint();
        }

        private void ApplyBrush(int index)
        {
            if (level.IsBlockedAt(index)) return;

            Undo.RecordObject(level, "Zelle bemalen");
            CellContentDefinition content = useCustomContent
                ? GetOrCreateCustomContent(customClip, customInstrument, customIcon)
                : selectedBrush as CellContentDefinition;
            level.SetContentAt(index, content);
            EditorUtility.SetDirty(level);
            Repaint();
        }

        private PipeDefinition GetOrCreateCustomPipe(Direction connections, Color backgroundColor, PipeRole role, bool locked, Sprite cardImage = null)
        {

            foreach (PipeDefinition existing in availablePipes)
            {
                if (existing.Connections == connections &&
                    existing.BackgroundColor == backgroundColor &&
                    existing.Role == role &&
                    existing.Locked == locked &&
                    existing.CardImage == cardImage)
                {
                    return existing;
                }
            }

            return CreateCustomPipeAsset(connections, backgroundColor, role, locked, cardImage);
        }

        private PipeDefinition CreateCustomPipeAsset(Direction connections, Color backgroundColor, PipeRole role, bool locked, Sprite cardImage)
        {
            PipeDefinition asset = CreateInstance<PipeDefinition>();

            SerializedObject serialized = new SerializedObject(asset);
            serialized.FindProperty("connections").intValue = (int)connections;
            serialized.FindProperty("backgroundColor").colorValue = backgroundColor;
            serialized.FindProperty("role").enumValueIndex = (int)role;
            serialized.FindProperty("locked").boolValue = locked;
            serialized.FindProperty("cardImage").objectReferenceValue = cardImage;
            string pipeId = BuildPipeId(connections, role, locked);
            if (cardImage != null) pipeId += $"_{cardImage.name}";
            serialized.FindProperty("pipeId").stringValue = pipeId;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            if (!AssetDatabase.IsValidFolder(GeneratedPipeFolder))
            {
                AssetDatabase.CreateFolder("Assets/Levels", "Pipes");
            }

            string path = AssetDatabase.GenerateUniqueAssetPath($"{GeneratedPipeFolder}/Pipe_{pipeId}.asset");
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();

            RefreshPalette();
            return asset;
        }

        private static string BuildPipeId(Direction connections, PipeRole role, bool locked)
        {
            string id = connections == Direction.None ? "None" : connections.ToString().Replace(", ", "");
            if (role != PipeRole.Normal) id += $"_{role}";
            if (locked) id += "_Locked";
            return id;
        }

        private SoundTriggerContent GetOrCreateCustomContent(AudioClip clip, InstrumentType instrument, Sprite icon)
        {
            foreach (CellContentDefinition existing in availableContents)
            {
                if (existing is SoundTriggerContent sound &&
                    sound.Clip == clip && sound.Instrument == instrument && sound.Icon == icon)
                {
                    return sound;
                }
            }

            return CreateCustomContentAsset(clip, instrument, icon);
        }

        private SoundTriggerContent CreateCustomContentAsset(AudioClip clip, InstrumentType instrument, Sprite icon)
        {
            SoundTriggerContent asset = CreateInstance<SoundTriggerContent>();

            SerializedObject serialized = new SerializedObject(asset);
            serialized.FindProperty("clip").objectReferenceValue = clip;
            serialized.FindProperty("instrument").enumValueIndex = (int)instrument;
            serialized.FindProperty("icon").objectReferenceValue = icon;
            string contentId = BuildContentId(clip, instrument);
            serialized.FindProperty("contentId").stringValue = contentId;
            serialized.FindProperty("label").stringValue = BuildContentLabel(contentId);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            if (!AssetDatabase.IsValidFolder(GeneratedContentFolder))
            {
                AssetDatabase.CreateFolder("Assets/Levels", "Contents");
            }

            string path = AssetDatabase.GenerateUniqueAssetPath($"{GeneratedContentFolder}/Sound_{contentId}.asset");
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();

            RefreshPalette();
            return asset;
        }

        private static string BuildContentId(AudioClip clip, InstrumentType instrument)
        {
            string id = clip != null ? clip.name : "Empty";
            return instrument != InstrumentType.Xylophone ? $"{id}_{instrument}" : id;
        }

        private static string BuildContentLabel(string contentId)
        {
            return contentId.Length > 0 ? contentId.Substring(0, 1).ToUpperInvariant() : "?";
        }

        /// Shuffles pipes among the free (unblocked, unlocked) cells of a
        /// single SubLevel's own Area (or the whole grid, for a level that
        /// doesn't use SubLevels at all - see DrawSubLevelPanel) - never
        /// across the whole grid regardless of SubLevel boundaries, since
        /// that would mix pipes between SubLevels meant to be independent
        /// puzzles.
        private void RandomizePipesInArea(RectInt area)
        {
            if (level.GameMode == GameMode.FifteenPuzzle)
            {
                RandomizeBySlides(area);
                return;
            }

            List<int> freeSlots = new List<int>();
            List<PipeDefinition> pipesToShuffle = new List<PipeDefinition>();

            // Terrain puzzle (see TerrainPuzzleData): each card's terrain
            // block - and each empty card's - moves along with it.
            bool moveTerrain = TerrainPuzzleLevelBridge.IsUsable(level);
            int[] terrainIds = moveTerrain ? level.TerrainPuzzle.GetPlacementArray() : null;
            List<int> pipeBlockIds = new List<int>();
            List<int> emptyBlockIds = new List<int>();

            for (int y = area.yMin; y < area.yMax; y++)
            {
                for (int x = area.xMin; x < area.xMax; x++)
                {
                    if (x < 0 || x >= level.Width || y < 0 || y >= level.Height) continue;

                    int index = y * level.Width + x;
                    if (level.IsBlockedAt(index)) continue;

                    PipeDefinition pipe = index < level.Pipes.Count ? level.Pipes[index] : null;
                    if (pipe != null && pipe.Locked) continue;

                    freeSlots.Add(index);
                    if (pipe != null) pipesToShuffle.Add(pipe);
                    if (moveTerrain) (pipe != null ? pipeBlockIds : emptyBlockIds).Add(terrainIds[index]);
                }
            }

            if (pipesToShuffle.Count == 0 || freeSlots.Count < 2) return;

            for (int i = freeSlots.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (freeSlots[i], freeSlots[j]) = (freeSlots[j], freeSlots[i]);
            }

            Undo.RecordObject(level, "Karten mischen");
            for (int i = 0; i < freeSlots.Count; i++)
            {
                PipeDefinition pipe = i < pipesToShuffle.Count ? pipesToShuffle[i] : null;
                level.SetPipeAt(freeSlots[i], pipe);
                if (moveTerrain) terrainIds[freeSlots[i]] = i < pipeBlockIds.Count ? pipeBlockIds[i] : emptyBlockIds[i - pipeBlockIds.Count];
            }
            if (moveTerrain) level.TerrainPuzzle.SetPlacement(terrainIds);
            EditorUtility.SetDirty(level);
            Repaint();
        }

        private const int SlideShuffleMovesPerCell = 20;

        /// 15-Puzzle Randomize (see 0065): instead of an arbitrary
        /// permutation - which, like in the classic 15-Puzzle, can be
        /// impossible to slide back into a solution - plays many random
        /// legal slides (FifteenPuzzleRules, the very rule the player
        /// uses), so the scrambled layout is always reachable from the
        /// authored one and therefore solvable. Never immediately undoes
        /// the previous slide, which would just waste moves.
        private void RandomizeBySlides(RectInt area)
        {
            RectInt bounds = ClampAreaToGrid(area);
            int width = level.Width;
            PipeDefinition[] cells = new PipeDefinition[level.Width * level.Height];
            for (int i = 0; i < cells.Length && i < level.Pipes.Count; i++) cells[i] = level.Pipes[i];
            bool moveTerrain = TerrainPuzzleLevelBridge.IsUsable(level); // terrain blocks slide with their cards (see TerrainPuzzleData)
            int[] terrainIds = moveTerrain ? level.TerrainPuzzle.GetPlacementArray() : null;

            PuzzleCell CellAt(Vector2Int c)
            {
                int index = c.y * width + c.x;
                if (level.IsBlockedAt(index)) return PuzzleCell.Blocked;
                PipeDefinition pipe = cells[index];
                if (pipe == null) return PuzzleCell.Free;
                return pipe.Locked ? PuzzleCell.LockedCard : PuzzleCell.Card;
            }

            List<(Vector2Int from, Direction dir)> moves = new List<(Vector2Int, Direction)>();
            List<(Vector2Int from, Direction dir)> undoMoves = new List<(Vector2Int, Direction)>();
            List<Vector2Int> line = new List<Vector2Int>();
            Vector2Int? lastFreeCell = null; // the free cell the previous slide left behind
            Direction lastDir = Direction.None;
            int moveCount = bounds.width * bounds.height * SlideShuffleMovesPerCell;
            bool moved = false;

            for (int step = 0; step < moveCount; step++)
            {
                moves.Clear();
                undoMoves.Clear();
                for (int y = bounds.yMin; y < bounds.yMax; y++)
                {
                    for (int x = bounds.xMin; x < bounds.xMax; x++)
                    {
                        Vector2Int from = new Vector2Int(x, y);
                        foreach (Direction dir in DirectionExtensions.All)
                        {
                            if (!FifteenPuzzleRules.TryGetSlideLine(from, dir, bounds, CellAt, line, out Vector2Int freeCell)) continue;

                            // Sliding back into the cell the last slide
                            // just vacated (fully or partly) undoes it.
                            bool undoesLast = dir == lastDir.Opposite() && lastFreeCell == freeCell;
                            (undoesLast ? undoMoves : moves).Add((from, dir));
                        }
                    }
                }

                // Only the undo move left (e.g. a single row with one free
                // cell at its end) - take it rather than stopping early.
                if (moves.Count == 0) moves.AddRange(undoMoves);
                if (moves.Count == 0) break;

                (Vector2Int moveFrom, Direction moveDir) = moves[UnityEngine.Random.Range(0, moves.Count)];
                FifteenPuzzleRules.TryGetSlideLine(moveFrom, moveDir, bounds, CellAt, line, out _);
                Vector2Int offset = moveDir.ToGridOffset();
                for (int i = line.Count - 1; i >= 0; i--)
                {
                    int source = line[i].y * width + line[i].x;
                    int target = (line[i] + offset).y * width + (line[i] + offset).x;
                    cells[target] = cells[source];
                    cells[source] = null;
                    if (moveTerrain)
                    {
                        terrainIds[target] = terrainIds[source];
                        terrainIds[source] = TerrainPuzzleData.NoBlock;
                    }
                }
                lastFreeCell = moveFrom;
                lastDir = moveDir;
                moved = true;
            }

            if (!moved) return;

            Undo.RecordObject(level, "Karten mischen (Schieben)");
            for (int i = 0; i < cells.Length; i++) level.SetPipeAt(i, cells[i]);
            if (moveTerrain) level.TerrainPuzzle.SetPlacement(terrainIds);
            EditorUtility.SetDirty(level);
            Repaint();
        }

        /// Right-click erase: a blocked cell always unblocks first (there's
        /// no separate Blocked layer any more to target it directly, see
        /// 0049 follow-up), a fully empty cell (no pipe, no content) gets
        /// blocked instead - so right-click toggles empty <-> blocked for
        /// quick blocking - otherwise clears whatever the active layer owns.
        private void ClearCell(int index)
        {
            if (activeLayer == PaintLayer.Visuals)
            {
                // Right-click in the Visuals layer only ever removes the
                // cell's effect - never (un)blocks it, which would wipe
                // pipes/content from a tab that doesn't show them.
                SetVisualEffect(index, null, "Effekt entfernen");
                return;
            }

            Undo.RecordObject(level, "Zelle leeren");
            bool hasPipe = index < level.Pipes.Count && level.Pipes[index] != null;
            bool hasContent = index < level.Contents.Count && level.Contents[index] != null;
            if (level.IsBlockedAt(index))
            {
                level.SetBlockedAt(index, false);
            }
            else if (!hasPipe && !hasContent)
            {
                level.SetBlockedAt(index, true);
            }
            else if (activeLayer == PaintLayer.Pipe)
            {
                level.SetPipeAt(index, null);
            }
            else
            {
                level.SetContentAt(index, null);
            }
            EditorUtility.SetDirty(level);
            selectedCellIndices.Remove(index);
            if (selectedCellIndex == index) selectedCellIndex = SoleSelectedIndex();
            Repaint();
        }

        /// Swaps two cells' pipes - triggered by dragging one Pipe cell
        /// onto another on the grid (see HandlePipeDrop/
        /// HandlePipeCellDragStart, 0049 follow-up), the level-editor
        /// equivalent of GridInputHandler's runtime click-click swap,
        /// without needing to enter Play mode to test a reorder.
        private void SwapPipes(int indexA, int indexB)
        {
            if (indexA == indexB) return;

            PipeDefinition pipeA = indexA < level.Pipes.Count ? level.Pipes[indexA] : null;
            PipeDefinition pipeB = indexB < level.Pipes.Count ? level.Pipes[indexB] : null;

            bool moveTerrain = TerrainPuzzleLevelBridge.IsUsable(level) && !level.IsBlockedAt(indexA) && !level.IsBlockedAt(indexB);

            Undo.RecordObject(level, "Karten tauschen");
            level.SetPipeAt(indexA, pipeB);
            level.SetPipeAt(indexB, pipeA);
            if (moveTerrain) level.TerrainPuzzle.SwapPlacement(indexA, indexB); // the terrain blocks move with their cards
            EditorUtility.SetDirty(level);
        }
    }
}
