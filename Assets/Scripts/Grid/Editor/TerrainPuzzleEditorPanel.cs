using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// The Terrain tab's "Terrain-Puzzle testen" section, below "Terrain-
    /// Blöcke" (TerrainAuthoringPanel, which cuts the blocks): switch the
    /// puzzle on, restore the original arrangement, check arrangements
    /// (stars, seams), look for alternative functional solutions and build
    /// a 3D preview of an arrangement. Randomize and the drag swap move the
    /// blocks along with the pipes (see LevelGridEditorWindow.RandomizePipesInArea/SwapPipes).
    /// </summary>
    public class TerrainPuzzleEditorPanel
    {
        private const string PreviewRootName = "TerrainPuzzlePreview";
        private static readonly Vector3 PreviewOffset = new Vector3(200f, 0f, 0f); // far away from the game scene
        private const float PreviewCellSize = 1.2f; // PathGrid's default cellSize

        private bool foldout = true;
        private string report;
        private MessageType reportType = MessageType.Info;

        public bool ShowCellOverlay => foldout;

        public void Draw(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (puzzle.Blocks.Count == 0) return; // nothing to test before „Terrain-Blöcke erzeugen“

            foldout = EditorGUILayout.Foldout(foldout, new GUIContent("Terrain-Puzzle testen", "Prüfen, mischen und vergleichen der geschnittenen Terrain-Blöcke."), true, EditorStyles.foldoutHeader);
            if (!foldout) return;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            if (!puzzle.FromAuthoredTerrain)
                EditorGUILayout.HelpBox("Diese Blöcke stammen noch aus dem alten Zufallsgenerator. Bitte oben mit „Terrain-Blöcke erzeugen“ neu schneiden.", MessageType.Warning);

            bool enabled = EditorGUILayout.Toggle(new GUIContent("Aktiv", "Das Level läuft als Terrain-Puzzle: Karten tragen ihre Terrain-Blöcke mit sich, und die Sterne bewerten die Anordnung."), puzzle.Enabled);
            if (enabled != puzzle.Enabled)
            {
                Undo.RecordObject(level, "Terrain-Puzzle umschalten");
                puzzle.SetEnabled(enabled);
                EditorUtility.SetDirty(level);
            }

            DrawStatus(level);

            bool consistent = TerrainPuzzleLevelBridge.FindInconsistency(level) == null;
            if (GUILayout.Button(new GUIContent("Original wiederherstellen", "Legt jede Karte bzw. jeden Terrain-Block zurück auf ihr ursprüngliches Feld."))) RestoreOriginal(level);

            GUI.enabled = consistent;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Prüfen", "Bewertet die aktuelle Anordnung (Sterne) und prüft, ob sich das Original nahtlos wieder zusammensetzen lässt."))) Check(level);
            if (GUILayout.Button(new GUIContent("Alternativen suchen", "Sucht Anordnungen (eine Vertauschung vom Original entfernt), die funktionieren, aber nicht das Original sind."))) FindAlternatives(level);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("3D-Vorschau Original", "Baut die Blöcke in der Original-Anordnung neben dem Level in der Scene-Ansicht auf."))) BuildPreview(level, puzzle.GetOriginalPlacement(), "Original");
            if (GUILayout.Button(new GUIContent("3D-Vorschau Anordnung", "Baut die Blöcke in der aktuellen Anordnung neben dem Level in der Scene-Ansicht auf – Nähte zeigen falsch liegende Blöcke."))) BuildPreview(level, puzzle.GetPlacementArray(), "aktuelle Anordnung");
            GUI.enabled = true;
            if (GUILayout.Button(new GUIContent("Vorschau entfernen", "Entfernt die 3D-Vorschau aus der Scene-Ansicht."), GUILayout.Width(140))) RemovePreview();
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, reportType);

            EditorGUILayout.EndVertical();
        }

        private static void DrawStatus(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            string inconsistency = TerrainPuzzleLevelBridge.FindInconsistency(level);
            if (inconsistency != null)
            {
                EditorGUILayout.HelpBox($"Die Blöcke passen nicht mehr zum Level – {inconsistency}\n„Original wiederherstellen“ oder oben neu schneiden.", MessageType.Warning);
                return;
            }

            int movable = 0, onPath = 0;
            foreach (TerrainBlockData block in puzzle.Blocks)
            {
                if (!block.IsFixed) movable++;
                if (block.OnOriginalPath) onPath++;
            }
            bool isOriginal = true;
            int[] original = puzzle.GetOriginalPlacement();
            for (int i = 0; i < original.Length; i++) if (original[i] != puzzle.Placement[i]) { isOriginal = false; break; }

            EditorGUILayout.LabelField($"{puzzle.Blocks.Count} Blöcke ({movable} beweglich, {onPath} auf der Strecke) – Anordnung {(isOriginal ? "= Original" : "gemischt")}", EditorStyles.miniLabel);
        }

        private void RestoreOriginal(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (!puzzle.HasTerrainFor(level.Width, level.Height))
            {
                report = "Die Blöcke passen nicht zur Rastergröße – bitte oben neu schneiden.";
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
                string name = level.SubLevels.Count > 0 ? level.SubLevels[areaIndex].Name : "Raster";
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

            // Terrain features (ticket 0090, Phase 5): the stored snapshot, then the arrangement.
            TerrainFeatureReport cut = TerrainFeatureValidator.ValidateCut(puzzle, level.Width, level.Height);
            TerrainFeatureReport arranged = TerrainFeatureValidator.ValidateArrangement(puzzle, current, level.Width);
            if (cut.InstanceCount + cut.PieceCount > 0)
            {
                text.AppendLine($"Features: {cut.InstanceCount} lokal, {cut.RiverCount} Fluss/Flüsse in {cut.PieceCount} Abschnitten – gespeicherte Daten {(cut.IsValid ? "stimmig" : $"mit {cut.Issues.Count} Fehler(n)")}.");
                for (int i = 0; i < cut.Issues.Count && i < 8; i++) text.AppendLine($"• Daten: {cut.Issues[i].Message}");
                if (arranged.IsValid) text.AppendLine(arranged.Displaced > 0 ? $"    Anordnung: alle Flüsse durchgehend, {arranged.Displaced} Feature(s) nicht auf ihrem Originalfeld." : "    Anordnung: alle Features an ihrem Platz, alle Flüsse durchgehend.");
                for (int i = 0; i < arranged.Issues.Count && i < 8; i++) text.AppendLine($"• Anordnung: {arranged.Issues[i].Message}");
            }

            report = text.ToString().TrimEnd();
            reportType = originalOk && cut.IsValid ? MessageType.Info : MessageType.Error;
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
                string name = level.SubLevels.Count > 0 ? level.SubLevels[areaIndex].Name : "Raster";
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
            text.AppendLine($"{groups.Count} Gruppe(n) funktional gleichwertiger Blöcke (gleiche Öffnungen, andere Landschaft):");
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

            // The features the blocks carry, on the cell each block lies on
            // (ticket 0090, Phase 4) - cell corners at whole multiples here.
            PlacedFeatureSurface features = new PlacedFeatureSurface(level.TerrainPuzzle, evaluation, level.Width, PreviewCellSize, 0.5f);
            TerrainFeatureRenderer featureRenderer = TerrainFeatureRenderer.Create(root.transform, HideFlags.DontSave);
            featureRenderer.RebuildPlaced(features);

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView != null)
            {
                Bounds bounds = new Bounds(PreviewOffset + new Vector3(level.Width, 0f, level.Height) * PreviewCellSize * 0.5f,
                    new Vector3(level.Width * PreviewCellSize, 1.5f, level.Height * PreviewCellSize));
                sceneView.Frame(bounds, false);
            }

            string featureText = featureRenderer.ViewCount + featureRenderer.PieceViewCount > 0
                ? $", {featureRenderer.ViewCount} Feature(s) und {featureRenderer.PieceViewCount} Flussabschnitt(e)" : "";
            report = $"3D-Vorschau ({label}) in der Scene-Ansicht bei {PreviewOffset} – {evaluation.Seams.Count} Naht/Nähte{featureText}. Wird nicht gespeichert.";
            reportType = MessageType.Info;
        }

        private static void RemovePreview()
        {
            GameObject existing;
            while ((existing = GameObject.Find(PreviewRootName)) != null)
            {
                // Features first: their meshes and materials are shared or
                // freed by their renderer - not the blocks' own to destroy.
                foreach (TerrainFeatureRenderer features in existing.GetComponentsInChildren<TerrainFeatureRenderer>())
                {
                    features.Clear(); // frees its generated meshes (OnDestroy doesn't run in edit mode)
                    Object.DestroyImmediate(features.gameObject);
                }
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

        /// Short per-cell label for the grid overlay: the block id.
        public static string CellLabel(LevelData level, int cellIndex)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            TerrainBlockData block = puzzle.GetBlock(puzzle.GetBlockIdAt(cellIndex));
            return block != null ? $"#{block.BlockId}" : null;
        }
    }
}
