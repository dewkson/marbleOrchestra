using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// Creates a visible "Environment" object in the open scene holding
    /// SkyBackground and GroundIsland (see 0075), so their settings can be
    /// edited and saved in the Inspector instead of only existing at
    /// runtime (CameraModeTransition only adds them as a fallback when the
    /// scene has none). Undoable; save the scene afterwards.
    /// </summary>
    public static class EnvironmentSetupMenu
    {
        [MenuItem("Marble Orchestra/Umgebung (Himmel + Insel) in Szene anlegen")]
        private static void CreateEnvironment()
        {
            SkyBackground existingSky = Object.FindAnyObjectByType<SkyBackground>();
            GroundIsland existingIsland = Object.FindAnyObjectByType<GroundIsland>();
            if (existingSky != null && existingIsland != null)
            {
                Selection.activeGameObject = existingSky.gameObject;
                EditorGUIUtility.PingObject(existingSky.gameObject);
                Debug.Log("Environment: SkyBackground und GroundIsland sind schon in der Szene - ausgewählt.");
                return;
            }

            GameObject environment = new GameObject("Environment");
            Undo.RegisterCreatedObjectUndo(environment, "Umgebung anlegen");
            if (existingSky == null) Undo.AddComponent<SkyBackground>(environment);
            if (existingIsland == null) Undo.AddComponent<GroundIsland>(environment);

            Selection.activeGameObject = environment;
            EditorSceneManager.MarkSceneDirty(environment.scene);
        }
    }
}
