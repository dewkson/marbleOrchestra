using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// The "Features" section of the Level Grid Editor's Terrain tab
    /// (ticket 0090, Phase 2): pick a feature type, choose a tool (Single /
    /// Paint / Erase - the Scene-view part is TerrainFeatureTool), the brush
    /// settings, the selected feature's values, and the rules check after
    /// the terrain changed. Drawn by TerrainAuthoringPanel between the 3D
    /// preview and the grid cut. All UI text German.
    /// </summary>
    public sealed class TerrainFeaturePanel
    {
        private const string DefinitionPref = "MarbleOrchestra.TerrainFeatures.Definition";
        private const string ExampleFolder = "Assets/Levels/Terrain Features";

        private static readonly GUIContent[] ModeLabels =
        {
            new GUIContent("Aus", "Kein Werkzeug – die Scene-Ansicht verhält sich normal."),
            new GUIContent("Einzeln", "Klick aufs Gelände setzt ein Feature. Klick auf ein Feature wählt es aus, Ziehen verschiebt es (auch in ein anderes Feld). Ring = drehen, Würfel = Größe. Strg + Klick oder Entf löscht."),
            new GUIContent("Malen", "Mit gedrückter Maustaste über das Gelände malen – verteilt Features des gewählten Typs bis zur eingestellten Dichte. Shift + Malen radiert diesen Typ. [ und ] ändern die Pinselgröße."),
            new GUIContent("Radieren", "Entfernt Features unter dem Pinsel – nur den gewählten Typ, außer „Alle Typen“ ist an. [ und ] ändern die Pinselgröße.")
        };

        private readonly TerrainFeatureTool tool = new TerrainFeatureTool();
        private readonly List<KeyValuePair<TerrainFeatureInstance, TerrainFeatureSpot>> violations = new List<KeyValuePair<TerrainFeatureInstance, TerrainFeatureSpot>>();
        private bool definitionLoaded;
        private TerrainFeatureDefinition lastDefinition;
        private string corridorKey;
        private TerrainFeatureCorridor corridor;
        private bool violationsChecked;
        private TerrainAuthoringPreview currentPreview;

        public void Disable() => tool.SetMode(TerrainFeatureToolMode.Off);

        public void OnUndoRedo()
        {
            tool.Invalidate();
            violationsChecked = false;
        }

        public void Draw(LevelData level, TerrainAuthoringData data, TerrainAuthoringContext context, TrackLayout layout,
            TerrainAuthoringPreview preview, bool sculpting, System.Action showPreview)
        {
            currentPreview = preview;
            EditorGUILayout.LabelField("Features", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Bäume, Büsche, Felsen usw. sind eine eigene Ebene über dem Gelände: Sie merken sich ihr Feld und ihre Lage darin, die Höhe kommt immer aus dem aktuellen Gelände. Modellieren oder neu erzeugen löscht sie nicht.", EditorStyles.wordWrappedMiniLabel);

            TerrainFeatureLayer layer = data.Features;
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            int outside = data.HasTerrain ? layer.CountOutside(space) : 0;
            EditorGUILayout.LabelField($"{layer.Count} Feature(s) im Terrain-Asset" + (outside > 0 ? $" · {outside} außerhalb des Rasters (werden nicht gezeigt)" : ""), EditorStyles.miniLabel);

            DrawDefinitionField();

            tool.SetContext(data, preview, GetCorridor(data, layout), context.Space);
            string blocked = BlockedReason(level, data, preview, sculpting);
            tool.Blocked = blocked != null;

            using (new EditorGUI.DisabledScope(!data.HasTerrain || sculpting))
            {
                TerrainFeatureToolMode mode = (TerrainFeatureToolMode)GUILayout.Toolbar((int)tool.Mode, ModeLabels);
                if (mode != tool.Mode)
                {
                    tool.SetMode(mode);
                    if (mode != TerrainFeatureToolMode.Off)
                    {
                        if (!preview.IsVisible) showPreview();
                        preview.ShowFeatures = true;
                        SceneView.lastActiveSceneView?.Focus();
                    }
                }
            }
            if (tool.Mode != TerrainFeatureToolMode.Off && blocked != null) EditorGUILayout.HelpBox(blocked, MessageType.Warning);

            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 150f;
            switch (tool.Mode)
            {
                case TerrainFeatureToolMode.Single:
                    DrawVariation(rotation: true);
                    DrawSelected(data);
                    break;
                case TerrainFeatureToolMode.Paint:
                    DrawBrushSize();
                    tool.Brush.density = EditorGUILayout.Slider(new GUIContent("Dichte",
                        "Wie viele Features dieses Typs pro Feld (1,2 × 1,2) der Pinsel anstrebt. Klein = einzelne Bäume, groß = dichter Wald. Vorhandene zählen mit – nochmal drübermalen macht es also nicht dichter, erst eine höhere Dichte."), tool.Brush.density, 0.5f, 40f);
                    DrawVariation(rotation: true);
                    tool.Brush.keepSpacing = EditorGUILayout.Toggle(new GUIContent("Abstand einhalten",
                        "An: Neue Features halten den Mindestabstand ihrer Definition zu allen anderen Features ein – keine ineinander steckenden Bäume. Aus: nur Dichte, Hang und Schiene zählen."), tool.Brush.keepSpacing);
                    if (tool.Definition != null)
                        EditorGUILayout.LabelField($"Regeln von „{tool.Definition.DisplayName}“: max. Hang {tool.Definition.Placement.maxSlopeDegrees:0}°, Mindestabstand {tool.Definition.Placement.minSpacing:0.00}" + (tool.Definition.Placement.avoidTrackCorridor ? ", nicht auf der Schiene" : "") + " (in der Definition einstellbar).", EditorStyles.wordWrappedMiniLabel);
                    break;
                case TerrainFeatureToolMode.Erase:
                    DrawBrushSize();
                    tool.EraseAllTypes = EditorGUILayout.Toggle(new GUIContent("Alle Typen",
                        "Aus: Der Radierer entfernt nur Features des oben gewählten Typs (z. B. nur Kiefern, Felsen bleiben). An: alles unter dem Pinsel."), tool.EraseAllTypes);
                    break;
            }
            EditorGUIUtility.labelWidth = labelWidth;

            if (tool.Mode != TerrainFeatureToolMode.Off && !string.IsNullOrEmpty(tool.Status))
                EditorGUILayout.LabelField(tool.Status, EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.BeginHorizontal();
            bool show = EditorGUILayout.ToggleLeft(new GUIContent("In der 3D-Vorschau zeigen", "Blendet die Features in der 3D-Vorschau ein oder aus. Ändert nichts an den Daten."), preview.ShowFeatures);
            if (show != preview.ShowFeatures) preview.ShowFeatures = show;
            EditorGUILayout.EndHorizontal();

            DrawRulesCheck(data, layout, preview);

            using (new EditorGUI.DisabledScope(layer.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("Alle Features entfernen", "Löscht alle Features aus dem Terrain-Asset. Das Gelände bleibt unverändert. Rückgängig ist möglich."))
                    && EditorUtility.DisplayDialog("Features entfernen", $"Alle {layer.Count} Features aus dem Terrain-Asset löschen?", "Entfernen", "Abbrechen"))
                {
                    Undo.RecordObject(data, "Features entfernen");
                    layer.Clear();
                    Save(data, preview);
                }
            }
        }

        /// Message for the report after the terrain changed (sculpt applied,
        /// base regenerated): the features follow the new surface on their
        /// own - only rule breaks need the designer.
        public string CheckAfterTerrainChange(TerrainAuthoringData data, TrackLayout layout)
        {
            if (data == null || data.Features.Count == 0) return "";
            TerrainFeaturePlacement.FindViolations(data.Features, data, GetCorridor(data, layout), violations);
            violationsChecked = true;
            tool.Invalidate();
            return violations.Count == 0
                ? $" Alle {data.Features.Count} Features stehen auf der neuen Oberfläche und halten ihre Regeln ein."
                : $" {data.Features.Count} Features folgen der neuen Oberfläche – {violations.Count} davon verletzen jetzt ihre Regeln (Abschnitt Features → „Regeln prüfen“).";
        }

        // ------------------------------------------------------------------

        private string BlockedReason(LevelData level, TerrainAuthoringData data, TerrainAuthoringPreview preview, bool sculpting)
        {
            if (sculpting) return "Während des Modellierens sind die Feature-Werkzeuge aus.";
            if (!data.HasTerrain) return "Es gibt noch kein Terrain.";
            if (!data.Matches(level.Width, level.Height)) return "Das Terrain passt nicht zur Grid-Größe – erst neu erzeugen.";
            if (!preview.IsVisible) return "Die Werkzeuge arbeiten in der 3D-Vorschau – bitte „3D-Vorschau“ einschalten.";
            if (preview.CutGap > 0f) return "Für die Werkzeuge „Abstand zwischen Blöcken“ (Rasterschnitt) auf 0 stellen.";
            return null;
        }

        private void DrawDefinitionField()
        {
            if (!definitionLoaded)
            {
                definitionLoaded = true;
                string path = AssetDatabase.GUIDToAssetPath(EditorPrefs.GetString(DefinitionPref, ""));
                if (!string.IsNullOrEmpty(path)) tool.Definition = AssetDatabase.LoadAssetAtPath<TerrainFeatureDefinition>(path);
                lastDefinition = tool.Definition;
                ApplyDefinitionDefaults();
            }

            EditorGUILayout.BeginHorizontal();
            TerrainFeatureDefinition chosen = (TerrainFeatureDefinition)EditorGUILayout.ObjectField(new GUIContent("Feature-Typ",
                "Welche Art Feature gesetzt, gemalt oder radiert wird (eine Feature-Definition, z. B. Kiefer). Ohne Prefab erscheint ein einfacher Platzhalter."), tool.Definition, typeof(TerrainFeatureDefinition), false);
            if (GUILayout.Button(new GUIContent("Beispiele anlegen", $"Legt die Definitionen Kiefer, Busch und Fels (mit Platzhaltern) in „{ExampleFolder}“ an, falls sie fehlen, und wählt die Kiefer aus."), GUILayout.Width(120)))
                chosen = CreateExampleDefinitions();
            using (new EditorGUI.DisabledScope(tool.Definition == null))
            {
                if (GUILayout.Button(new GUIContent("Bearbeiten", "Wählt die Definition aus, damit ihre Regeln (Hang, Abstand, Größe) im Inspector einstellbar sind."), GUILayout.Width(80)))
                    Selection.activeObject = tool.Definition;
            }
            EditorGUILayout.EndHorizontal();

            if (chosen != tool.Definition)
            {
                tool.Definition = chosen;
                EditorPrefs.SetString(DefinitionPref, chosen != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(chosen)) : "");
            }
            if (lastDefinition != tool.Definition)
            {
                lastDefinition = tool.Definition;
                ApplyDefinitionDefaults();
            }
        }

        /// A new type brings its own size range.
        private void ApplyDefinitionDefaults()
        {
            if (tool.Definition == null) return;
            tool.Brush.minScale = tool.Definition.MinScale;
            tool.Brush.maxScale = tool.Definition.MaxScale;
            tool.Brush.rotationVariation = tool.Definition.RandomYaw ? 360f : 0f;
        }

        private void DrawBrushSize()
        {
            tool.Brush.radius = EditorGUILayout.Slider(new GUIContent("Pinselgröße",
                "Radius des Pinsels (Welteinheiten, 1 Feld = 1,2). Auch mit [ und ] in der Scene-Ansicht."), tool.Brush.radius, 0.05f, 5f);
        }

        private void DrawVariation(bool rotation)
        {
            float min = tool.Brush.minScale, max = tool.Brush.maxScale;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("Größen-Variation",
                "Neue Features bekommen eine zufällige Größe zwischen diesen beiden Werten (1 = Originalgröße). Gleiche Werte = alle gleich groß."));
            min = EditorGUILayout.FloatField(min, GUILayout.Width(40));
            EditorGUILayout.MinMaxSlider(ref min, ref max, 0.2f, 3f);
            max = EditorGUILayout.FloatField(max, GUILayout.Width(40));
            EditorGUILayout.EndHorizontal();
            tool.Brush.minScale = Mathf.Clamp(min, 0.05f, 10f);
            tool.Brush.maxScale = Mathf.Clamp(Mathf.Max(max, tool.Brush.minScale), 0.05f, 10f);

            if (rotation)
                tool.Brush.rotationVariation = EditorGUILayout.Slider(new GUIContent("Drehungs-Variation",
                    "Wie weit neue Features zufällig um die Hochachse gedreht werden (Grad). 360 = jede Richtung, 0 = alle gleich ausgerichtet."), tool.Brush.rotationVariation, 0f, 360f);
        }

        private void DrawSelected(TerrainAuthoringData data)
        {
            TerrainFeatureInstance selected = tool.Selected;
            if (selected == null)
            {
                EditorGUILayout.LabelField("Klick aufs Gelände setzt ein Feature, Klick auf ein Feature wählt es aus.", EditorStyles.wordWrappedMiniLabel);
                return;
            }

            EditorGUILayout.LabelField($"Ausgewählt: #{selected.Id} {(selected.Definition != null ? selected.Definition.DisplayName : selected.FeatureTypeId)} · Feld ({selected.OriginalCell.x}, {selected.OriginalCell.y}) · Lage ({selected.LocalPosition.x:0.00}, {selected.LocalPosition.y:0.00})", EditorStyles.miniBoldLabel);
            EditorGUI.BeginChangeCheck();
            float yaw = EditorGUILayout.Slider(new GUIContent("Drehung", "Drehung um die Hochachse (Grad). Auch mit dem gelben Ring in der Scene-Ansicht."), Mathf.Repeat(selected.Rotation.eulerAngles.y, 360f), 0f, 360f);
            float scale = EditorGUILayout.Slider(new GUIContent("Größe", "1 = Originalgröße. Auch mit dem Würfel über dem Feature."), selected.Scale.x, 0.05f, 5f);
            float offset = EditorGUILayout.Slider(new GUIContent("Höhenversatz", "Hebt (+) oder senkt (−) das Feature gegenüber dem Gelände (Welteinheiten). Bleibt beim Modellieren erhalten – das Feature folgt immer der Oberfläche."), selected.HeightOffset, -0.5f, 0.5f);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(data, "Feature ändern");
                selected.Rotation = Quaternion.Euler(0f, yaw, 0f);
                selected.Scale = Vector3.one * scale;
                selected.HeightOffset = offset;
                tool.ApplyChange(selected);
            }
            if (GUILayout.Button(new GUIContent("Ausgewähltes Feature entfernen", "Löscht dieses Feature (Rückgängig möglich).")))
            {
                Undo.RecordObject(data, "Feature entfernen");
                data.Features.Remove(selected.Id);
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                tool.Invalidate(); // drops the selection (no longer in the layer)
                currentPreview?.RemoveFeatureView(selected.Id);
                SceneView.RepaintAll();
            }
        }

        private void DrawRulesCheck(TerrainAuthoringData data, TrackLayout layout, TerrainAuthoringPreview preview)
        {
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!data.HasTerrain || data.Features.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("Regeln prüfen", "Prüft alle Features gegen das aktuelle Gelände: zu steiler Hang, auf der Schiene, außerhalb des Rasters. Die Höhe passt sich ohnehin immer automatisch an – das hier findet nur Features, die nach dem Modellieren oder einer Streckenänderung an ungünstiger Stelle stehen.")))
                {
                    TerrainFeaturePlacement.FindViolations(data.Features, data, GetCorridor(data, layout), violations);
                    violationsChecked = true;
                }
            }
            using (new EditorGUI.DisabledScope(!violationsChecked || violations.Count == 0))
            {
                if (GUILayout.Button(new GUIContent($"Regelverstöße entfernen ({(violationsChecked ? violations.Count : 0)})", "Löscht die bei „Regeln prüfen“ gefundenen Features (Rückgängig möglich).")))
                {
                    Undo.RecordObject(data, "Regelverstöße entfernen");
                    foreach (KeyValuePair<TerrainFeatureInstance, TerrainFeatureSpot> entry in violations) data.Features.Remove(entry.Key.Id);
                    violations.Clear();
                    Save(data, preview);
                }
            }
            EditorGUILayout.EndHorizontal();

            if (!violationsChecked) return;
            if (violations.Count == 0)
            {
                EditorGUILayout.LabelField("Alle Features halten ihre Regeln ein.", EditorStyles.miniLabel);
                return;
            }
            Dictionary<TerrainFeatureSpot, int> counts = new Dictionary<TerrainFeatureSpot, int>();
            foreach (KeyValuePair<TerrainFeatureInstance, TerrainFeatureSpot> entry in violations)
                counts[entry.Value] = counts.TryGetValue(entry.Value, out int n) ? n + 1 : 1;
            List<string> parts = new List<string>();
            foreach (KeyValuePair<TerrainFeatureSpot, int> entry in counts) parts.Add($"{entry.Value}× {TerrainFeaturePlacement.Describe(entry.Key)}");
            EditorGUILayout.HelpBox($"{violations.Count} Feature(s) verletzen ihre Regeln: {string.Join(", ", parts)}.", MessageType.Warning);
        }

        private void Save(TerrainAuthoringData data, TerrainAuthoringPreview preview)
        {
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            tool.Invalidate();
            preview.RefreshFeatures();
            violationsChecked = false;
        }

        /// The track's no-go mask, cached until track or lattice change.
        private TerrainFeatureCorridor GetCorridor(TerrainAuthoringData data, TrackLayout layout)
        {
            if (data == null || !data.HasTerrain || layout == null || layout.Width != data.CellsX || layout.Height != data.CellsY) return null;
            string key = $"{layout.ComputeFingerprint()}|{data.StepsPerCell}|{data.Settings.railShoulderWidth}|{data.CellSize}|{data.CellsX}x{data.CellsY}";
            if (key == corridorKey && corridor != null) return corridor;
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, data.StepsPerCell, data.Settings.railShoulderWidth, data.CellSize);
            corridor = new TerrainFeatureCorridor(frame.Pinned, frame.SamplesX, frame.SamplesY, data.StepsPerCell, data.CellSize);
            corridorKey = key;
            return corridor;
        }

        /// Kiefer, Busch and Fels with placeholder shapes - created once in
        /// ExampleFolder, reused afterwards. Returns the pine.
        private static TerrainFeatureDefinition CreateExampleDefinitions()
        {
            if (!AssetDatabase.IsValidFolder(ExampleFolder))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(ExampleFolder).Replace('\\', '/'), Path.GetFileName(ExampleFolder));

            TerrainFeatureDefinition Example(string file, string typeId, string label, TerrainFeaturePlaceholderShape shape, Color color, float align, float spacing)
            {
                string path = $"{ExampleFolder}/{file}.asset";
                TerrainFeatureDefinition existing = AssetDatabase.LoadAssetAtPath<TerrainFeatureDefinition>(path);
                if (existing != null) return existing;
                TerrainFeatureDefinition definition = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
                definition.Configure(typeId, label, TerrainFeatureKind.Local, shape, color);
                definition.Placement.alignToSurface = align;
                definition.Placement.minSpacing = spacing;
                AssetDatabase.CreateAsset(definition, path);
                return definition;
            }

            TerrainFeatureDefinition pine = Example("Kiefer", "pine_tree", "Kiefer", TerrainFeaturePlaceholderShape.Tree, new Color(0.18f, 0.40f, 0.20f), 0f, 0.14f);
            Example("Busch", "bush", "Busch", TerrainFeaturePlaceholderShape.Bush, new Color(0.35f, 0.55f, 0.22f), 0.5f, 0.12f);
            Example("Fels", "rock", "Fels", TerrainFeaturePlaceholderShape.Rock, new Color(0.52f, 0.50f, 0.48f), 1f, 0.1f);
            AssetDatabase.SaveAssets();
            return pine;
        }
    }
}
