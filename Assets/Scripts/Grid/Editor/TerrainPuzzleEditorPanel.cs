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
            foldout = EditorGUILayout.Foldout(foldout, "Terrain Puzzle", true, EditorStyles.foldoutHeader);
            if (!foldout) return;

            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.LabelField("The landscape is generated from the original solution: build the working track first, then Generate, then Randomize. Terrain blocks travel with their cards; music triggers stay on their cell.", EditorStyles.wordWrappedMiniLabel);

            bool enabled = EditorGUILayout.Toggle(new GUIContent("Enabled", "The level runs as a terrain puzzle (cards carry terrain blocks)."), puzzle.Enabled);
            if (enabled != puzzle.Enabled)
            {
                Undo.RecordObject(level, "Toggle Terrain Puzzle");
                puzzle.SetEnabled(enabled);
                EditorUtility.SetDirty(level);
            }

            settingsFoldout = EditorGUILayout.Foldout(settingsFoldout, "Generation", true);
            if (settingsFoldout)
            {
                SerializedObject serialized = new SerializedObject(level);
                SerializedProperty settings = serialized.FindProperty("terrainPuzzle").FindPropertyRelative("settings");
                EditorGUI.indentLevel++;
                foreach (SerializedProperty child in VisibleChildren(settings)) EditorGUILayout.PropertyField(child, true);
                EditorGUI.indentLevel--;
                serialized.ApplyModifiedProperties();
            }

            DrawStatus(level);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Generate", "Generates the terrain from the current layout - it becomes the reference solution."))) Generate(level);
            GUI.enabled = puzzle.Blocks.Count > 0;
            if (GUILayout.Button(new GUIContent("Restore Original", "Puts every card/terrain block back on its original cell."))) RestoreOriginal(level);
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            bool consistent = puzzle.Blocks.Count > 0 && TerrainPuzzleLevelBridge.FindInconsistency(level) == null;
            GUI.enabled = consistent;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Check", "Rates the current layout (stars) and checks that the original can be rebuilt seamlessly."))) Check(level);
            if (GUILayout.Button(new GUIContent("Find Alternatives", "Finds arrangements (one swap away from the original) that are functional but not the original."))) FindAlternatives(level);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("3D Preview Original")) BuildPreview(level, puzzle.GetOriginalPlacement(), "original");
            if (GUILayout.Button("3D Preview Layout")) BuildPreview(level, puzzle.GetPlacementArray(), "current layout");
            GUI.enabled = true;
            if (GUILayout.Button("Remove Preview", GUILayout.Width(120))) RemovePreview();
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
                EditorGUILayout.HelpBox("No terrain generated yet.", MessageType.None);
                return;
            }

            string inconsistency = TerrainPuzzleLevelBridge.FindInconsistency(level);
            if (inconsistency != null)
            {
                EditorGUILayout.HelpBox($"Terrain is out of date - {inconsistency}\nRegenerate after solving (or 'Restore Original').", MessageType.Warning);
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

            EditorGUILayout.LabelField($"{puzzle.Blocks.Count} blocks ({movable} movable, {onPath} on the track, {drops} with a drop) - layout {(isOriginal ? "= original" : "shuffled")}", EditorStyles.miniLabel);
        }

        private void Generate(LevelData level)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            if (puzzle.Blocks.Count > 0 && TerrainPuzzleLevelBridge.FindInconsistency(level) == null)
            {
                int[] original = puzzle.GetOriginalPlacement();
                bool isOriginal = true;
                for (int i = 0; i < original.Length; i++) if (original[i] != puzzle.Placement[i]) { isOriginal = false; break; }
                if (!isOriginal && !EditorUtility.DisplayDialog("Regenerate terrain?",
                        "The current layout is shuffled. Generating makes it the new reference solution - the previous solution is lost.\n\nTip: 'Restore Original' first.",
                        "Generate anyway", "Cancel")) return;
            }

            Undo.RecordObject(level, "Generate Terrain Puzzle");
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
                report = "Terrain does not match the grid size - regenerate.";
                reportType = MessageType.Error;
                return;
            }

            Undo.RecordObject(level, "Restore Original Terrain Layout");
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
            report = inconsistency == null ? "Original layout restored." : $"Restored, but still inconsistent: {inconsistency}";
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
                text.AppendLine($"[{name}] Original: {(perfect ? "perfect & seamless" : "ERROR")} | Layout: {Stars(rating)} (Path {YesNo(rating.Playable)}, Music {YesNo(rating.MusicCorrect)}, Landscape {YesNo(rating.PerfectLandscape)})");
                if (rating.Hint != null) text.AppendLine($"    -> {rating.Hint}");
                text.AppendLine($"    Music triggers (Star 2, timing ignored): {string.Join(" ", reference.ExpectedTriggers(area))}");
                foreach (MusicSequence sequence in reference.ExpectedMusic(area)) text.AppendLine($"    Original music from {sequence.Start} (timing, Star 3): {sequence.Describe(context)}");
                areaIndex++;
            }

            foreach (TerrainTrackEvaluation track in current.Tracks)
            {
                if (track.Problem != null) text.AppendLine($"• Track from {track.Start}: {track.Problem}");
            }
            foreach (TerrainSeam seam in original.Seams) text.AppendLine($"• Seam in the ORIGINAL: {seam}");
            if (current.Seams.Count > 0) text.AppendLine($"Layout has {current.Seams.Count} visible seam(s).");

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
                text.AppendLine($"[{name}] {alternatives.Count}{(alternatives.Count >= 50 ? "+" : "")} alternative functional arrangement(s) one swap away.");
                for (int i = 0; i < alternatives.Count && i < 4; i++)
                {
                    TerrainCompatibilityValidator.AlternativeArrangement alternative = alternatives[i];
                    TerrainBlockData a = puzzle.GetBlock(alternative.BlockA);
                    TerrainBlockData b = puzzle.GetBlock(alternative.BlockB);
                    PuzzleRating rating = reference.Rate(alternative.Evaluation, area);
                    text.AppendLine($"  • Block {a.BlockId} {a.OriginalCell} <-> Block {b.BlockId} {b.OriginalCell}: {Stars(rating)}, {alternative.Evaluation.Seams.Count} seam(s)");
                }
                areaIndex++;
            }

            List<List<TerrainBlockData>> groups = TerrainCompatibilityValidator.FindEquivalentGroups(puzzle);
            text.AppendLine($"{groups.Count} group(s) of functionally equivalent blocks (same openings + same drop, different terrain):");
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

            report = $"3D preview ({label}) in the Scene view at {PreviewOffset} - {evaluation.Seams.Count} seam(s). Not saved.";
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

        private static string YesNo(bool value) => value ? "yes" : "no";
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
