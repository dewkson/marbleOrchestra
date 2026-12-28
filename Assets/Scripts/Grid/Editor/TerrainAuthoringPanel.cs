using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// The Level Grid Editor's Terrain tab, authoring part (ticket 0085,
    /// terrain-first workflow): assign or create the level's
    /// TerrainAuthoringData, generate (or reset to) the base terrain from
    /// the current track (BaseTerrainGenerator), sculpt it with Unity's
    /// terrain brushes (TerrainSculptSession) and look at it in 3D
    /// (TerrainAuthoringPreview). The track itself is never touched here -
    /// it stays defined by the Pipe/Content tabs; the terrain only reads it
    /// (TrackLayout) and warns when it changed since generating.
    /// All UI text is German (see Labels).
    /// </summary>
    public sealed class TerrainAuthoringPanel
    {
        /// German labels of BaseTerrainSettings' fields (their tooltips are
        /// the fields' own [Tooltip]s).
        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { "stepsPerCell", "Punkte je Feld" },
            { "railShoulderWidth", "Schulterbreite" },
            { "grooveMaterial", "Rillenmaterial" },
            { "protectionMargin", "Schutzabstand" },
            { "blendDistance", "Übergangsbreite" },
            { "landscapeOffset", "Landschaftshöhe" },
            { "noiseAmplitude", "Hügelhöhe" },
            { "noiseFrequency", "Hügeldichte" },
            { "seed", "Zufallswert" },
            { "minHeight", "Mindesthöhe" },
            { "maxHeight", "Maximalhöhe" }
        };

        private readonly TerrainAuthoringPreview preview = new TerrainAuthoringPreview();
        private readonly TerrainSculptSession sculpt = new TerrainSculptSession();
        private LevelData previewLevel;
        private bool cutLines;
        private bool cellInfo;
        private float cutGap;
        private string report;
        private MessageType reportType = MessageType.Info;

        // Features (ticket 0090, Phase 1 test section).
        private const string FeatureDefinitionPref = "MarbleOrchestra.TerrainFeatures.Definition";
        private const string ExampleFolder = "Assets/Levels/Terrain Features";
        private TerrainFeatureDefinition featureDefinition;
        private bool featureDefinitionLoaded;
        private Vector2Int featureCell;
        private Vector2 featureLocal;
        private readonly List<TerrainFeatureInstance> cellFeatures = new List<TerrainFeatureInstance>();

        /// Editor window enabled (also after a script reload).
        public void Enable()
        {
            if (!sculpt.IsActive) TerrainSculptSession.RemoveLeftovers();
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        /// Editor window closes: ask what to do with unsaved sculpting.
        public void Dispose()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            if (sculpt.IsActive)
            {
                if (sculpt.HasChanges && EditorUtility.DisplayDialog("Terrain modellieren",
                        "Das Modellieren läuft noch. Sollen die Änderungen ins Terrain-Asset übernommen werden?", "Übernehmen", "Verwerfen"))
                    sculpt.Apply();
                else
                    sculpt.End();
            }
            preview.Hide();
        }

        /// After Undo/Redo: the terrain asset or the workbench may have
        /// changed - resync.
        public void OnUndoRedo()
        {
            sculpt.OnUndoRedo();
            if (!preview.IsVisible || previewLevel == null || previewLevel.TerrainAuthoring == null) return;
            TerrainAuthoringContext context = TerrainAuthoringContext.Resolve();
            ShowPreview(previewLevel, previewLevel.TerrainAuthoring, context, context.BuildLayout(previewLevel));
        }

        // Play mode and script reloads would lose the workbench: keep the
        // work by applying it.
        private void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode && sculpt.IsActive) sculpt.Apply();
        }

        private void OnBeforeAssemblyReload()
        {
            if (!sculpt.IsActive) return;
            if (sculpt.HasChanges) sculpt.Apply();
            else sculpt.End();
        }

        public void Draw(LevelData level)
        {
            if (previewLevel != level && preview.IsVisible) preview.Hide();
            if (sculpt.IsActive && sculpt.Level != level) EndSculpt(apply: sculpt.HasChanges);

            EditorGUILayout.LabelField("Terrain", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Die Strecke (Reiter Karten/Inhalte) ist fest – das Terrain passt sich ihr an. Erst ein Basis-Terrain erzeugen, dann von Hand modellieren.", EditorStyles.wordWrappedMiniLabel);

            if (level.SurfaceStyle != SurfaceStyle.SeamlessTerrain)
            {
                EditorGUILayout.HelpBox("Im Spiel erscheint das Terrain nur mit der 3D-Oberfläche „Seamless Terrain“ (Reiter Optik).", MessageType.Info);
                if (GUILayout.Button("Auf Seamless Terrain umstellen"))
                {
                    Undo.RecordObject(level, "Seamless Terrain einschalten");
                    level.SetSurfaceStyle(SurfaceStyle.SeamlessTerrain);
                    EditorUtility.SetDirty(level);
                }
            }

            TerrainAuthoringData data = DrawAssetField(level);
            if (data == null) return;

            TerrainAuthoringContext context = TerrainAuthoringContext.Resolve();
            TrackLayout layout = context.BuildLayout(level);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(sculpt.IsActive))
            {
                DrawSettings(data);
            }
            DrawStatus(level, data, context, layout);

            using (new EditorGUI.DisabledScope(sculpt.IsActive))
            {
                string generateLabel = data.HasTerrain ? "Basis-Terrain neu erzeugen" : "Basis-Terrain erzeugen";
                if (GUILayout.Button(new GUIContent(generateLabel, "Erzeugt das Gelände aus der aktuellen Strecke und den Einstellungen oben. Ersetzt das bisherige Terrain inklusive allem, was modelliert wurde (Rückgängig ist möglich). Die Strecke selbst bleibt unverändert.")))
                    Generate(level, data, context, layout);
            }

            EditorGUILayout.Space();
            DrawSculpt(level, data, context, layout);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(!data.HasTerrain || sculpt.IsActive))
            {
                EditorGUILayout.BeginHorizontal();
                bool show = GUILayout.Toggle(preview.IsVisible, new GUIContent("3D-Vorschau", "Zeigt das Terrain in der Scene-Ansicht so, wie es im Spiel aussieht: Landschaft mit eingelassener Rille. Sand = fester Schienenkorridor, orange = Schutzbereich, grün bis braun = freie Landschaft nach Höhe."), "Button");
                if (show && !preview.IsVisible) ShowPreview(level, data, context, layout);
                else if (!show && preview.IsVisible) preview.Hide();
                using (new EditorGUI.DisabledScope(!preview.IsVisible))
                {
                    if (GUILayout.Button(new GUIContent("Hinzoomen", "Richtet die Scene-Ansicht auf die Vorschau aus."), GUILayout.Width(90))) preview.Frame();
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space();
            DrawFeatures(level, data, context, layout);

            EditorGUILayout.Space();
            DrawCut(level, data, context, layout);

            EditorGUILayout.Space();
            DrawBlocks(level, data, context, layout);

            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, reportType);
        }

        /// Ticket 0090, Phase 1: the feature layer of the terrain asset -
        /// a small test section (set one feature in a chosen cell, list a
        /// cell's features, remove all). The real placement tools follow in
        /// Phase 2.
        private void DrawFeatures(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            EditorGUILayout.LabelField("Features (Test)", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Bäume, Büsche, Felsen usw. sind eine eigene Ebene über dem Gelände: Sie merken sich ihr Feld und ihre Lage darin, die Höhe kommt immer aus dem aktuellen Gelände. Modellieren oder neu erzeugen löscht sie nicht.", EditorStyles.wordWrappedMiniLabel);

            TerrainFeatureLayer layer = data.Features;
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            int outside = data.HasTerrain ? layer.CountOutside(space) : 0;
            EditorGUILayout.LabelField($"{layer.Count} Feature(s) im Terrain-Asset · nächste ID {layer.NextId}" + (outside > 0 ? $" · {outside} außerhalb des Rasters (werden nicht gezeigt)" : ""), EditorStyles.miniLabel);

            if (!featureDefinitionLoaded)
            {
                featureDefinitionLoaded = true;
                string path = AssetDatabase.GUIDToAssetPath(EditorPrefs.GetString(FeatureDefinitionPref, ""));
                if (!string.IsNullOrEmpty(path)) featureDefinition = AssetDatabase.LoadAssetAtPath<TerrainFeatureDefinition>(path);
            }

            EditorGUILayout.BeginHorizontal();
            TerrainFeatureDefinition chosen = (TerrainFeatureDefinition)EditorGUILayout.ObjectField(new GUIContent("Feature-Typ",
                "Welche Art Feature gesetzt wird (eine Feature-Definition, z. B. Kiefer). Ohne Prefab erscheint ein einfacher Platzhalter."), featureDefinition, typeof(TerrainFeatureDefinition), false);
            if (GUILayout.Button(new GUIContent("Beispiele anlegen", $"Legt die Definitionen Kiefer, Busch und Fels (mit Platzhaltern) in „{ExampleFolder}“ an, falls sie fehlen, und wählt die Kiefer aus."), GUILayout.Width(120)))
                chosen = CreateExampleDefinitions();
            EditorGUILayout.EndHorizontal();
            if (chosen != featureDefinition)
            {
                featureDefinition = chosen;
                EditorPrefs.SetString(FeatureDefinitionPref, chosen != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(chosen)) : "");
            }

            using (new EditorGUI.DisabledScope(!data.HasTerrain || sculpt.IsActive))
            {
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 150f;
                featureCell = EditorGUILayout.Vector2IntField(new GUIContent("Feld",
                    "Das Feld (Spalte x, Zeile y, unten links = 0,0), in das das Test-Feature kommt und dessen Features unten aufgelistet werden."), featureCell);
                featureCell = new Vector2Int(Mathf.Clamp(featureCell.x, 0, Mathf.Max(0, data.CellsX - 1)), Mathf.Clamp(featureCell.y, 0, Mathf.Max(0, data.CellsY - 1)));
                featureLocal = EditorGUILayout.Vector2Field(new GUIContent("Lage im Feld",
                    $"Verschiebung von der Feldmitte (Welteinheiten, X nach rechts, Y nach oben). Erlaubt: ±{space.HalfCell:0.##} – größere Werte werden auf den Feldrand begrenzt."), featureLocal);
                featureLocal = space.ClampLocal(featureLocal);
                EditorGUIUtility.labelWidth = labelWidth;

                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(featureDefinition == null || featureDefinition.Kind != TerrainFeatureKind.Local))
                {
                    if (GUILayout.Button(new GUIContent("Test-Feature setzen", "Setzt ein Feature des gewählten Typs an die angegebene Stelle – mit zufälliger Drehung/Größe aus der Definition. Rückgängig ist möglich.")))
                        AddTestFeature(level, data, context, layout);
                }
                using (new EditorGUI.DisabledScope(layer.Count == 0))
                {
                    if (GUILayout.Button(new GUIContent("Alle Features entfernen", "Löscht alle Features aus dem Terrain-Asset. Das Gelände bleibt unverändert. Rückgängig ist möglich."))
                        && EditorUtility.DisplayDialog("Features entfernen", $"Alle {layer.Count} Features aus dem Terrain-Asset löschen?", "Entfernen", "Abbrechen"))
                    {
                        Undo.RecordObject(data, "Features entfernen");
                        layer.Clear();
                        SaveFeatures(data, $"Alle Features entfernt.");
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            bool showFeatures = EditorGUILayout.ToggleLeft(new GUIContent("Features in der 3D-Vorschau zeigen", "Blendet die Features in der 3D-Vorschau ein oder aus. Ändert nichts an den Daten."), preview.ShowFeatures);
            if (showFeatures != preview.ShowFeatures) preview.ShowFeatures = showFeatures;

            layer.GetInCell(featureCell, cellFeatures);
            if (cellFeatures.Count > 0)
            {
                EditorGUILayout.LabelField($"Features in Feld ({featureCell.x}, {featureCell.y}):", EditorStyles.miniBoldLabel);
                foreach (TerrainFeatureInstance instance in cellFeatures)
                {
                    EditorGUILayout.BeginHorizontal();
                    float yaw = instance.Rotation.eulerAngles.y;
                    EditorGUILayout.LabelField($"#{instance.Id}  {instance.FeatureTypeId}  Lage ({instance.LocalPosition.x:0.00}, {instance.LocalPosition.y:0.00})  Drehung {yaw:0}°  Größe {instance.Scale.x:0.00}", EditorStyles.miniLabel);
                    if (GUILayout.Button(new GUIContent("x", "Dieses Feature entfernen."), EditorStyles.miniButton, GUILayout.Width(22)))
                    {
                        Undo.RecordObject(data, "Feature entfernen");
                        layer.Remove(instance.Id);
                        SaveFeatures(data, $"Feature #{instance.Id} entfernt.");
                        GUIUtility.ExitGUI();
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }
        }

        private void AddTestFeature(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            Undo.RecordObject(data, "Feature setzen");
            TerrainFeatureInstance instance = data.Features.AddAt(featureDefinition, featureCell, featureLocal);
            System.Random random = new System.Random(instance.Seed);
            float yaw = featureDefinition.RandomYaw ? (float)random.NextDouble() * 360f : 0f;
            float size = Mathf.Lerp(featureDefinition.MinScale, featureDefinition.MaxScale, (float)random.NextDouble());
            instance.Rotation = Quaternion.Euler(0f, yaw, 0f);
            instance.Scale = Vector3.one * size;
            SaveFeatures(data, $"Feature #{instance.Id} ({featureDefinition.DisplayName}) in Feld ({featureCell.x}, {featureCell.y}) gesetzt.");
            if (!preview.IsVisible) ShowPreview(level, data, context, layout);
        }

        private void SaveFeatures(TerrainAuthoringData data, string message)
        {
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            preview.RefreshFeatures();
            report = message;
            reportType = MessageType.Info;
        }

        /// Kiefer, Busch and Fels with placeholder shapes - created once in
        /// ExampleFolder, reused afterwards. Returns the pine.
        private static TerrainFeatureDefinition CreateExampleDefinitions()
        {
            if (!AssetDatabase.IsValidFolder(ExampleFolder))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(ExampleFolder).Replace('\\', '/'), Path.GetFileName(ExampleFolder));

            TerrainFeatureDefinition Example(string file, string typeId, string label, TerrainFeaturePlaceholderShape shape, Color color, float align)
            {
                string path = $"{ExampleFolder}/{file}.asset";
                TerrainFeatureDefinition existing = AssetDatabase.LoadAssetAtPath<TerrainFeatureDefinition>(path);
                if (existing != null) return existing;
                TerrainFeatureDefinition definition = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
                definition.Configure(typeId, label, TerrainFeatureKind.Local, shape, color);
                definition.Placement.alignToSurface = align;
                AssetDatabase.CreateAsset(definition, path);
                return definition;
            }

            TerrainFeatureDefinition pine = Example("Kiefer", "pine_tree", "Kiefer", TerrainFeaturePlaceholderShape.Tree, new Color(0.18f, 0.40f, 0.20f), 0f);
            Example("Busch", "bush", "Busch", TerrainFeaturePlaceholderShape.Bush, new Color(0.35f, 0.55f, 0.22f), 0.5f);
            Example("Fels", "rock", "Fels", TerrainFeaturePlaceholderShape.Rock, new Color(0.52f, 0.50f, 0.48f), 1f);
            AssetDatabase.SaveAssets();
            return pine;
        }

        /// Phase 4: how the terrain will be cut into blocks (TerrainCut).
        private void DrawCut(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            EditorGUILayout.LabelField("Rasterschnitt", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(!data.Matches(level.Width, level.Height) || sculpt.IsActive))
            {
                EditorGUI.BeginChangeCheck();
                bool lines = EditorGUILayout.ToggleLeft(new GUIContent("Schnittlinien anzeigen",
                    "Zeigt in der 3D-Vorschau, wo das Terrain später in Blöcke geschnitten wird: eine Linie entlang jeder Feldkante, die der Oberfläche folgt. Rot = an dieser Kante passen die beiden Nachbarn nicht aufeinander (eine Stufe, z. B. an einem Trigger-Fall)."), cutLines);
                bool info = EditorGUILayout.ToggleLeft(new GUIContent("Feldinfos anzeigen",
                    "Schreibt über jedes Feld, was daraus für ein Block wird: Koordinate, Landschaft oder Schiene (mit Strecke-Block-Nummer und Art) und den Höhenbereich des Blocks."), cellInfo);
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 150f;
                float gap = EditorGUILayout.Slider(new GUIContent("Abstand zwischen Blöcken",
                    "Zieht die Blöcke in der Vorschau auseinander, so wie sie später ausgeschnitten werden (Welteinheiten). 0 = zusammengesetzt wie im Spiel."), cutGap, 0f, 0.5f);
                EditorGUIUtility.labelWidth = labelWidth;
                if (EditorGUI.EndChangeCheck())
                {
                    cutLines = lines;
                    cellInfo = info;
                    cutGap = gap;
                    if ((lines || info || gap > 0f) && !preview.IsVisible && data.HasTerrain) ShowPreview(level, data, context, layout);
                }
            }
            preview.SetCutView(cutLines, cellInfo, cutGap);
            if ((cutLines || cellInfo || cutGap > 0f) && preview.IsVisible && !string.IsNullOrEmpty(preview.CutSummary))
                EditorGUILayout.HelpBox(preview.CutSummary, MessageType.None);
        }

        /// Phase 5: cut the authored terrain into terrain-puzzle blocks
        /// (AuthoredTerrainSlicer via TerrainPuzzleLevelBridge.GenerateFromAuthored).
        private void DrawBlocks(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            EditorGUILayout.LabelField("Terrain-Blöcke", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Schneidet das Terrain entlang des Rasters in Blöcke für das Terrain-Puzzle. Jeder Block wandert mit seiner Karte; in der Original-Anordnung ergibt sich wieder genau dieses Terrain.", EditorStyles.wordWrappedMiniLabel);

            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            bool matches = data.Matches(level.Width, level.Height);
            bool trackChanged = matches && data.TrackFingerprint != layout.ComputeFingerprint();

            if (puzzle.Blocks.Count > 0)
            {
                if (!puzzle.FromAuthoredTerrain)
                    EditorGUILayout.HelpBox("Die vorhandenen Blöcke stammen aus dem alten Zufallsgenerator. „Terrain-Blöcke erzeugen“ ersetzt sie.", MessageType.Info);
                else
                {
                    string inconsistency = TerrainPuzzleLevelBridge.FindInconsistency(level);
                    if (inconsistency != null)
                        EditorGUILayout.HelpBox($"Die Blöcke passen nicht mehr zum Level – {inconsistency}", MessageType.Warning);
                    else if (matches && puzzle.AuthoredSource != data.ComputeHeightsHash())
                        EditorGUILayout.HelpBox("Das Terrain wurde seit dem Schneiden verändert. Im Spiel gelten noch die alten Blöcke – bitte neu schneiden.", MessageType.Warning);
                    else
                        EditorGUILayout.LabelField($"{puzzle.Blocks.Count} Blöcke aus diesem Terrain geschnitten – Anordnung {(IsOriginal(puzzle) ? "= Original" : "gemischt")}. Prüfen und Vorschau: Abschnitt „Terrain-Puzzle testen“ unten.", EditorStyles.wordWrappedMiniLabel);
                }
            }

            if (trackChanged)
                EditorGUILayout.HelpBox("Die Strecke hat sich seit dem Erzeugen des Terrains geändert. Erst das Basis-Terrain neu erzeugen, dann schneiden.", MessageType.Warning);

            using (new EditorGUI.DisabledScope(!matches || trackChanged || sculpt.IsActive))
            {
                string label = puzzle.FromAuthoredTerrain && puzzle.Blocks.Count > 0 ? "Terrain-Blöcke neu erzeugen" : "Terrain-Blöcke erzeugen";
                if (GUILayout.Button(new GUIContent(label, "Schneidet das Terrain in einen Block pro Feld. Jeder Block speichert seine Form, seine Feldposition, die Nummer des Strecken-Blocks und die Höhen an den vier Kanten. Die aktuelle Anordnung wird zur Lösung und das Level läuft danach als Terrain-Puzzle. Rückgängig ist möglich.")))
                    CutBlocks(level, data, context, layout);
            }
        }

        private void CutBlocks(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (puzzle.Blocks.Count > 0 && TerrainPuzzleLevelBridge.FindInconsistency(level) == null && !IsOriginal(puzzle)
                && !EditorUtility.DisplayDialog("Terrain-Blöcke neu erzeugen?",
                    "Die Karten sind gerade gemischt. Erzeugen macht diese Anordnung zur neuen Lösung – die bisherige geht verloren.\n\nTipp: vorher „Original wiederherstellen“ (Abschnitt „Terrain-Puzzle testen“).",
                    "Trotzdem erzeugen", "Abbrechen")) return;

            Undo.RecordObject(level, "Terrain-Blöcke erzeugen");
            bool success = TerrainPuzzleLevelBridge.GenerateFromAuthored(level, layout, context.FallbackStartHeight, out string text);
            if (success && !puzzle.Enabled) puzzle.SetEnabled(true);
            EditorUtility.SetDirty(level);
            report = text;
            reportType = success ? MessageType.Info : MessageType.Error;
        }

        private static bool IsOriginal(TerrainPuzzleData puzzle)
        {
            int[] original = puzzle.GetOriginalPlacement();
            for (int i = 0; i < original.Length; i++) if (original[i] != puzzle.Placement[i]) return false;
            return true;
        }

        private void DrawSculpt(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            EditorGUILayout.LabelField("Modellieren", EditorStyles.boldLabel);

            if (!sculpt.IsActive)
            {
                using (new EditorGUI.DisabledScope(!data.Matches(level.Width, level.Height)))
                {
                    if (GUILayout.Button(new GUIContent("Modellieren starten", "Legt ein vorübergehendes Unity-Terrain über das Level und wählt es aus. Im Inspector dann z. B. „Raise or Lower Terrain“, „Smooth Height“ oder „Set Height“ wählen und in der Scene-Ansicht malen. Der Schienenkorridor bleibt dabei immer auf Schienenhöhe.")))
                    {
                        preview.Hide();
                        string error = sculpt.Begin(level, data, layout, context);
                        report = error ?? "Modellieren gestartet. Im Inspector unter „Paint Terrain“ einen Pinsel wählen (z. B. Raise or Lower Terrain) und in der Scene-Ansicht malen. Shift + Klick senkt ab.";
                        reportType = error != null ? MessageType.Error : MessageType.Info;
                    }
                }
                return;
            }

            EditorGUILayout.HelpBox("Pinsel, Größe und Stärke stellst du im Inspector des ausgewählten Terrains ein (Paint Terrain). Farben: sand = Schienenkorridor (bleibt fest), orange = Schutzbereich, grün = freie Landschaft.", MessageType.None);
            sculpt.ProtectMargin = EditorGUILayout.ToggleLeft(new GUIContent("Übergang schützen",
                "An: Pinsel wirken zur Strecke hin immer schwächer (Schutzabstand + Übergangsbreite), sodass das Gelände sanft an die Bahn anschließt. Aus: Pinsel wirken bis direkt an den Korridor. Der Schienenkorridor selbst bleibt immer fest."), sculpt.ProtectMargin);
            if (sculpt.LastCorrected > 0)
                EditorGUILayout.LabelField($"Letzter Strich: {sculpt.LastCorrected} Punkte am Schienenkorridor/Schutzbereich zurückgesetzt.", EditorStyles.miniLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Terrain auswählen", "Wählt das Arbeits-Terrain wieder aus, damit die Pinsel im Inspector erscheinen.")))
                Selection.activeGameObject = sculpt.Workbench;
            if (GUILayout.Button(new GUIContent("Übernehmen", "Schreibt das modellierte Gelände ins Terrain-Asset (Rückgängig möglich) und beendet das Modellieren.")))
                EndSculpt(apply: true);
            if (GUILayout.Button(new GUIContent("Verwerfen", "Beendet das Modellieren ohne zu speichern – das Terrain-Asset bleibt wie vorher.")))
            {
                if (!sculpt.HasChanges || EditorUtility.DisplayDialog("Modellieren verwerfen", "Alle Änderungen seit „Modellieren starten“ gehen verloren.", "Verwerfen", "Abbrechen"))
                    EndSculpt(apply: false);
            }
            EditorGUILayout.EndHorizontal();
        }

        private void EndSculpt(bool apply)
        {
            LevelData level = sculpt.Level;
            TerrainAuthoringData data = sculpt.Data;
            if (apply) sculpt.Apply();
            else sculpt.End();
            report = apply ? "Modelliertes Gelände übernommen." : "Modellieren verworfen.";
            reportType = MessageType.Info;
            if (level != null && data != null)
            {
                TerrainAuthoringContext context = TerrainAuthoringContext.Resolve();
                ShowPreview(level, data, context, context.BuildLayout(level));
            }
        }

        private static TerrainAuthoringData DrawAssetField(LevelData level)
        {
            TerrainAuthoringData data = (TerrainAuthoringData)EditorGUILayout.ObjectField(
                new GUIContent("Terrain-Asset", "Das Gelände dieses Levels – eine eigene Datei, die vom Level referenziert wird."), level.TerrainAuthoring, typeof(TerrainAuthoringData), false);
            if (data != level.TerrainAuthoring)
            {
                Undo.RecordObject(level, "Terrain-Asset zuweisen");
                level.SetTerrainAuthoring(data);
                EditorUtility.SetDirty(level);
            }

            if (data == null && GUILayout.Button(new GUIContent("Terrain-Asset anlegen", "Legt „<Level>_Terrain“ neben dem Level-Asset an und weist es zu.")))
            {
                data = CreateAsset(level);
            }
            return data;
        }

        private static TerrainAuthoringData CreateAsset(LevelData level)
        {
            string levelPath = AssetDatabase.GetAssetPath(level);
            string folder = string.IsNullOrEmpty(levelPath) ? "Assets" : Path.GetDirectoryName(levelPath).Replace('\\', '/');
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{level.name}_Terrain.asset");

            TerrainAuthoringData data = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            AssetDatabase.CreateAsset(data, path);
            AssetDatabase.SaveAssets();

            Undo.RecordObject(level, "Terrain-Asset anlegen");
            level.SetTerrainAuthoring(data);
            EditorUtility.SetDirty(level);
            return data;
        }

        private static void DrawSettings(TerrainAuthoringData data)
        {
            EditorGUILayout.LabelField("Einstellungen für das Basis-Terrain", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Maus über einen Namen halten für eine Erklärung. Änderungen wirken nach „Basis-Terrain neu erzeugen“.", EditorStyles.wordWrappedMiniLabel);

            SerializedObject serialized = new SerializedObject(data);
            SerializedProperty settings = serialized.FindProperty("settings");
            SerializedProperty iterator = settings.Copy();
            SerializedProperty end = settings.GetEndProperty();
            bool enterChildren = true;
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 150f;
            while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, end))
            {
                enterChildren = false;
                string label = Labels.TryGetValue(iterator.name, out string german) ? german : iterator.displayName;
                EditorGUILayout.PropertyField(iterator, new GUIContent(label, iterator.tooltip), true);
            }
            EditorGUIUtility.labelWidth = labelWidth;
            serialized.ApplyModifiedProperties();
        }

        private static void DrawStatus(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            if (!context.FromScene)
                EditorGUILayout.HelpBox("Kein TrackBlockSpawner in der offenen Szene – es werden Standardwerte für Rille und Gefälle verwendet. Für exakte Schienen die Spielszene öffnen.", MessageType.Warning);

            if (layout.Tracks.Count == 0)
                EditorGUILayout.HelpBox("Keine vollständige Strecke von Start bis Ziel. Das Terrain folgt trotzdem allen Karten, sinnvoll ist es aber erst mit der gelösten Strecke.", MessageType.Warning);

            if (!data.HasTerrain)
            {
                EditorGUILayout.HelpBox("Noch kein Terrain erzeugt.", MessageType.None);
                return;
            }

            if (!data.Matches(level.Width, level.Height))
            {
                EditorGUILayout.HelpBox($"Das Terrain wurde für ein {data.CellsX}x{data.CellsY}-Grid erzeugt, das Level ist {level.Width}x{level.Height}. Bitte neu erzeugen – bis dahin ignoriert das Spiel es.", MessageType.Warning);
                return;
            }

            if (data.TrackFingerprint != layout.ComputeFingerprint())
            {
                EditorGUILayout.HelpBox("Die Strecke wurde seit dem Erzeugen geändert. Das Spiel biegt das Terrain auf die neuen Schienen; für ein sauberes Ergebnis das Basis-Terrain neu erzeugen.", MessageType.Warning);
                return;
            }

            EditorGUILayout.HelpBox($"Terrain passt zur Strecke: {data.CellsX}x{data.CellsY} Felder, {data.StepsPerCell} Punkte je Feld ({data.SamplesX}x{data.SamplesY} Höhenpunkte), {layout.RailCellCount} Schienenfelder.", MessageType.None);
        }

        private void Generate(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            if (data.HasTerrain && !EditorUtility.DisplayDialog("Basis-Terrain neu erzeugen",
                    "Das aktuelle Terrain durch ein neues Basis-Terrain aus der Strecke ersetzen? Modellierte Änderungen gehen verloren (Rückgängig ist möglich).", "Neu erzeugen", "Abbrechen"))
                return;

            BaseTerrainSettings settings = data.Settings;
            float[] heights = BaseTerrainGenerator.Generate(layout, settings, context.Solver.CellSize, context.FallbackStartHeight);

            Undo.RecordObject(data, "Basis-Terrain erzeugen");
            data.Assign(level.Width, level.Height, settings.Steps, context.Solver.CellSize, heights, layout.ComputeFingerprint());
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);

            report = $"Basis-Terrain aus {layout.Tracks.Count} Strecke(n) und {layout.RailCellCount} Schienenfeldern erzeugt.";
            reportType = MessageType.Info;
            ShowPreview(level, data, context, layout);
        }

        private void ShowPreview(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout)
        {
            previewLevel = level;
            preview.Show(data, layout, context);
        }
    }
}
