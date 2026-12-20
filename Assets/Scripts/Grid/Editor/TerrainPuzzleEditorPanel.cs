using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// The Level Grid Editor's "Terrain-Puzzle" section (see
    /// TerrainGenerator): switch it on, tune the generation, generate the
    /// terrain from the CURRENT (solved) layout, check arrangements, look
    /// for alternative functional solutions and preview the terrain in 3D.
    /// Randomize and the drag swap move the blocks along with the pipes
    /// (see LevelGridEditorWindow.RandomizePipesInArea/SwapPipes).
    /// </summary>
    public class TerrainPuzzleEditorPanel
    {
        private static readonly System.Collections.Generic.Dictionary<string, string> SettingLabels = new System.Collections.Generic.Dictionary<string, string>
        {
            { "seed", "Zufallswert" },
            { "samplesPerEdge", "Punkte je Blockkante" },
            { "minTrackHeight", "Mindesthöhe der Rille" },
            { "defaultStartHeight", "Standard-Starthöhe" },
            { "trackCorridorHalfWidth", "Halbe Wegbreite" },
            { "blendDistance", "Übergangsbreite" },
            { "noiseAmplitude", "Hügelhöhe" },
            { "noiseFrequency", "Hügeldichte" },
            { "mountainThreshold", "Berg-Schwelle" },
            { "lakeThreshold", "See-Schwelle" },
            { "minTerrainHeight", "Mindesthöhe Gelände" },
            { "river", "Fluss" },
            { "riverWidth", "Flussbreite" },
            { "riverDepth", "Flusstiefe" },
            { "riverMeander", "Flussschleifen" }
        };

        private const string PreviewRootName = "TerrainPuzzlePreview";
        private static readonly Vector3 PreviewOffset = new Vector3(200f, 0f, 0f); // far away from the game scene
        private const float PreviewCellSize = 1.2f; // PathGrid's default cellSize

        private bool foldout;
        private bool settingsFoldout;
        private string report;
        private MessageType reportType = MessageType.Info;

        public bool ShowCellOverlay => foldout;

        public void Draw(LevelData level)
        {
            foldout = EditorGUILayout.Foldout(foldout, "Terrain-Puzzle (alt)", true, EditorStyles.foldoutHeader);
            if (!foldout) return;

            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.LabelField("Die Landschaft wird aus der Originallösung erzeugt: erst die funktionierende Strecke bauen, dann „Erzeugen“, dann mischen. Terrain-Blöcke wandern mit ihren Karten, Musik-Trigger bleiben auf ihrem Feld.", EditorStyles.wordWrappedMiniLabel);

            if (puzzle.FromAuthoredTerrain)
                EditorGUILayout.HelpBox("Die Blöcke wurden aus dem Terrain oben geschnitten (Abschnitt „Terrain-Blöcke“). „Erzeugen“ hier würde sie durch eine zufällige Landschaft ersetzen.", MessageType.Info);

            bool enabled = EditorGUILayout.Toggle(new GUIContent("Aktiv", "Das Level läuft als Terrain-Puzzle: Karten tragen Terrain-Blöcke mit sich."), puzzle.Enabled);
            if (enabled != puzzle.Enabled)
            {
                Undo.RecordObject(level, "Terrain-Puzzle umschalten");
                puzzle.SetEnabled(enabled);
                EditorUtility.SetDirty(level);
            }

            settingsFoldout = EditorGUILayout.Foldout(settingsFoldout, "Erzeugung", true);
            if (settingsFoldout)
            {
                SerializedObject serialized = new SerializedObject(level);
                SerializedProperty settings = serialized.FindProperty("terrainPuzzle").FindPropertyRelative("settings");
                EditorGUI.indentLevel++;
                foreach (SerializedProperty child in VisibleChildren(settings))
                    EditorGUILayout.PropertyField(child, new GUIContent(SettingLabels.TryGetValue(child.name, out string german) ? german : child.displayName, child.tooltip), true);
                EditorGUI.indentLevel--;
                serialized.ApplyModifiedProperties();
            }

            DrawStatus(level);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Erzeugen", "Erzeugt die Landschaft aus der aktuellen Anordnung – sie wird zur Referenzlösung."))) Generate(level);
            GUI.enabled = puzzle.Blocks.Count > 0;
            if (GUILayout.Button(new GUIContent("Original wiederherstellen", "Legt jede Karte bzw. jeden Terrain-Block zurück auf ihr ursprüngliches Feld."))) RestoreOriginal(level);
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            bool consistent = puzzle.Blocks.Count > 0 && TerrainPuzzleLevelBridge.FindInconsistency(level) == null;
            GUI.enabled = consistent;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Prüfen", "Bewertet die aktuelle Anordnung (Sterne) und prüft, ob sich das Original nahtlos wieder zusammensetzen lässt."))) Check(level);
            if (GUILayout.Button(new GUIContent("Alternativen suchen", "Sucht Anordnungen (eine Vertauschung vom Original entfernt), die funktionieren, aber nicht das Original sind."))) FindAlternatives(level);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("3D-Vorschau Original", "Baut die Originalanordnung neben dem Level in der Scene-Ansicht auf."))) BuildPreview(level, puzzle.GetOriginalPlacement(), "Original");
            if (GUILayout.Button(new GUIContent("3D-Vorschau Anordnung", "Baut die aktuelle Anordnung neben dem Level in der Scene-Ansicht auf."))) BuildPreview(level, puzzle.GetPlacementArray(), "aktuelle Anordnung");
            GUI.enabled = true;
            if (GUILayout.Button("Vorschau entfernen", GUILayout.Width(140))) RemovePreview();
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, reportType);

            EditorGUILayout.EndVertical();
        }

        private static IEnumerable<SerializedProperty> VisibleChildren(SerializedProperty parent)
        {
            SerializedProperty iterator = parent.Copy();
            SerializedProperty end = parent.GetEndProperty();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, end))
            {
                enterChildren = false;
                yield return iterator.Copy();
            }
        }

        private static void DrawStatus(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (puzzle.Blocks.Count == 0)
            {
                EditorGUILayout.HelpBox("Noch keine Landschaft erzeugt.", MessageType.None);
                return;
            }

            string inconsistency = TerrainPuzzleLevelBridge.FindInconsistency(level);
            if (inconsistency != null)
            {
                EditorGUILayout.HelpBox($"Landschaft ist veraltet – {inconsistency}\nNach dem Lösen neu erzeugen (oder „Original wiederherstellen“).", MessageType.Warning);
                return;
            }

            int movable = 0, onPath = 0, drops = 0;
            foreach (TerrainBlockData block in puzzle.Blocks)
            {
                if (!block.IsFixed) movable++;
                if (block.OnOriginalPath) onPath++;
                if (block.DropSteps > 0) drops++;
            }
            bool isOriginal = true;
            int[] original = puzzle.GetOriginalPlacement();
            for (int i = 0; i < original.Length; i++) if (original[i] != puzzle.Placement[i]) { isOriginal = false; break; }

            EditorGUILayout.LabelField($"{puzzle.Blocks.Count} Blöcke ({movable} beweglich, {onPath} auf der Strecke, {drops} mit Stufe) – Anordnung {(isOriginal ? "= Original" : "gemischt")}", EditorStyles.miniLabel);
        }

        private void Generate(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (puzzle.Blocks.Count > 0 && TerrainPuzzleLevelBridge.FindInconsistency(level) == null)
            {
                int[] original = puzzle.GetOriginalPlacement();
                bool isOriginal = true;
                for (int i = 0; i < original.Length; i++) if (original[i] != puzzle.Placement[i]) { isOriginal = false; break; }
                if (!isOriginal && !EditorUtility.DisplayDialog("Landschaft neu erzeugen?",
                        "Die aktuelle Anordnung ist gemischt. Erzeugen macht sie zur neuen Referenzlösung – die bisherige Lösung geht verloren.\n\nTipp: vorher „Original wiederherstellen“.",
                        "Trotzdem erzeugen", "Abbrechen")) return;
            }

            Undo.RecordObject(level, "Terrain-Puzzle erzeugen");
            bool success = TerrainPuzzleLevelBridge.Generate(level, out string text);
            if (success && !puzzle.Enabled) puzzle.SetEnabled(true);
            EditorUtility.SetDirty(level);
            report = text;
            reportType = success ? MessageType.Info : MessageType.Error;
        }

        private void RestoreOriginal(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (!puzzle.HasTerrainFor(level.Width, level.Height))
            {
                report = "Landschaft passt nicht zur Grid-Größe – bitte neu erzeugen.";
                reportType = MessageType.Error;
                return;
            }

            Undo.RecordObject(level, "Original-Anordnung wiederherstellen");
            int[] original = puzzle.GetOriginalPlacement();
            for (int index = 0; index < original.Length; index++)
            {
                if (level.IsBlockedAt(index)) continue;
                TerrainBlockData block = puzzle.GetBlock(original[index]);
                level.SetPipeAt(index, block != null && block.Kind == TerrainBlockKind.Card ? block.Pipe : null);
            }
            puzzle.SetPlacement(original);
            EditorUtility.SetDirty(level);

            string inconsistency = TerrainPuzzleLevelBridge.FindInconsistency(level);
            report = inconsistency == null ? "Original-Anordnung wiederhergestellt." : $"Wiederhergestellt, aber weiterhin inkonsistent: {inconsistency}";
            reportType = inconsistency == null ? MessageType.Info : MessageType.Warning;
        }

        private void Check(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            TerrainPuzzleContext context = TerrainPuzzleLevelBridge.BuildContext(level);
            TerrainArrangementEvaluation original = TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetOriginalPlacement());
            TerrainArrangementEvaluation current = TerrainCompatibilityValidator.Evaluate(puzzle, context, puzzle.GetPlacementArray());
            PuzzleReference reference = new PuzzleReference(puzzle, context);

            StringBuilder text = new StringBuilder();
            bool originalOk = true;
            int areaIndex = 0;
            foreach (RectInt area in context.Areas())
            {
                string name = level.SubLevels.Count > 0 ? level.SubLevels[areaIndex].Name : "Grid";
                bool perfect = original.IsPerfect(area);
                originalOk &= perfect;
                PuzzleRating rating = reference.Rate(current, area);
                text.AppendLine($"[{name}] Original: {(perfect ? "perfekt & nahtlos" : "FEHLER")} | Anordnung: {Stars(rating)} (Weg {YesNo(rating.Playable)}, Musik {YesNo(rating.MusicCorrect)}, Landschaft {YesNo(rating.PerfectLandscape)})");
                if (rating.Hint != null) text.AppendLine($"    -> {rating.Hint}");
                text.AppendLine($"    Musik-Trigger (Stern 2, ohne Timing): {string.Join(" ", reference.ExpectedTriggers(area))}");
                foreach (MusicSequence sequence in reference.ExpectedMusic(area)) text.AppendLine($"    Originalmusik ab {sequence.Start} (mit Timing, Stern 3): {sequence.Describe(context)}");
                areaIndex++;
            }

            foreach (TerrainTrackEvaluation track in current.Tracks)
            {
                if (track.Problem != null) text.AppendLine($"• Strecke ab {track.Start}: {track.Problem}");
            }
            foreach (TerrainSeam seam in original.Seams) text.AppendLine($"• Naht im ORIGINAL: {seam}");
            if (current.Seams.Count > 0) text.AppendLine($"Die Anordnung hat {current.Seams.Count} sichtbare Naht/Nähte.");

            report = text.ToString().TrimEnd();
            reportType = originalOk ? MessageType.Info : MessageType.Error;
        }

        private void FindAlternatives(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            TerrainPuzzleContext context = TerrainPuzzleLevelBridge.BuildContext(level);
            PuzzleReference reference = new PuzzleReference(puzzle, context);
            StringBuilder text = new StringBuilder();

            int areaIndex = 0;
            foreach (RectInt area in context.Areas())
            {
                string name = level.SubLevels.Count > 0 ? level.SubLevels[areaIndex].Name : "Grid";
                List<TerrainCompatibilityValidator.AlternativeArrangement> alternatives = TerrainCompatibilityValidator.FindAlternativeArrangements(puzzle, context, area, 50);
                text.AppendLine($"[{name}] {alternatives.Count}{(alternatives.Count >= 50 ? "+" : "")} funktionierende alternative Anordnung(en), eine Vertauschung entfernt.");
                for (int i = 0; i < alternatives.Count && i < 4; i++)
                {
                    TerrainCompatibilityValidator.AlternativeArrangement alternative = alternatives[i];
                    TerrainBlockData a = puzzle.GetBlock(alternative.BlockA);
                    TerrainBlockData b = puzzle.GetBlock(alternative.BlockB);
                    PuzzleRating rating = reference.Rate(alternative.Evaluation, area);
                    text.AppendLine($"  • Block {a.BlockId} {a.OriginalCell} <-> Block {b.BlockId} {b.OriginalCell}: {Stars(rating)}, {alternative.Evaluation.Seams.Count} Naht/Nähte");
                }
                areaIndex++;
            }

            List<List<TerrainBlockData>> groups = TerrainCompatibilityValidator.FindEquivalentGroups(puzzle);
            text.AppendLine($"{groups.Count} Gruppe(n) funktional gleichwertiger Blöcke (gleiche Öffnungen + gleiche Stufe, andere Landschaft):");
            for (int i = 0; i < groups.Count && i < 6; i++)
            {
                List<string> members = new List<string>();
                foreach (TerrainBlockData block in groups[i]) members.Add($"{block.BlockId}{block.OriginalCell}");
                text.AppendLine($"  • {string.Join(", ", members)}");
            }

            report = text.ToString().TrimEnd();
            reportType = MessageType.Info;
        }

        private void BuildPreview(LevelData level, int[] placement, string label)
        {
            TerrainArrangementEvaluation evaluation = TerrainPuzzleLevelBridge.Evaluate(level, placement);
            RemovePreview();

            GameObject root = new GameObject(PreviewRootName) { hideFlags = HideFlags.DontSave };
            root.transform.position = PreviewOffset;
            TerrainBlockMeshBuilder.BuildArrangement(level.TerrainPuzzle, evaluation, level.Width, PreviewCellSize, root.transform);
            foreach (Transform child in root.transform) child.gameObject.hideFlags = HideFlags.DontSave;

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView != null)
            {
                Bounds bounds = new Bounds(PreviewOffset + new Vector3(level.Width, 0f, level.Height) * PreviewCellSize * 0.5f,
                    new Vector3(level.Width * PreviewCellSize, 1.5f, level.Height * PreviewCellSize));
                sceneView.Frame(bounds, false);
            }

            report = $"3D-Vorschau ({label}) in der Scene-Ansicht bei {PreviewOffset} – {evaluation.Seams.Count} Naht/Nähte. Wird nicht gespeichert.";
            reportType = MessageType.Info;
        }

        private static void RemovePreview()
        {
            GameObject existing;
            while ((existing = GameObject.Find(PreviewRootName)) != null)
            {
                foreach (MeshRenderer renderer in existing.GetComponentsInChildren<MeshRenderer>())
                {
                    if (renderer.sharedMaterial != null)
                    {
                        Object.DestroyImmediate(renderer.sharedMaterial.mainTexture);
                        Object.DestroyImmediate(renderer.sharedMaterial);
                    }
                }
                foreach (MeshFilter filter in existing.GetComponentsInChildren<MeshFilter>()) Object.DestroyImmediate(filter.sharedMesh);
                Object.DestroyImmediate(existing);
            }
        }

        private static string YesNo(bool value) => value ? "ja" : "nein";
        private static string Stars(PuzzleRating rating) => new string('★', rating.Stars) + new string('☆', 3 - rating.Stars);

        /// Short per-cell label for the grid overlay: block id and its drop.
        public static string CellLabel(LevelData level, int cellIndex)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            TerrainBlockData block = puzzle.GetBlock(puzzle.GetBlockIdAt(cellIndex));
            if (block == null) return null;
            string drop = block.DropSteps > 0 ? $" ↓{block.DropSteps}" : "";
            return $"#{block.BlockId}{drop}";
        }
    }
}
