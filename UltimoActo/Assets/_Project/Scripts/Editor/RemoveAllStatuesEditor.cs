using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UltimoActo.Narrative;

namespace UltimoActo.EditorTools
{
    [InitializeOnLoad]
    public static class RemoveAllStatuesEditor
    {
        static RemoveAllStatuesEditor()
        {
            EditorApplication.delayCall += RunAutomaticCleanupOnce;
        }

        private static void RunAutomaticCleanupOnce()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.isLoaded) return;

            int removed = StatueSceneCleanupAndUrnReplacer.CleanupAndReplaceAllStatues(isEditor: true);
            if (removed > 0)
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
                Debug.Log($"[RemoveAllStatuesEditor] Se eliminaron {removed} objetos de estatuas de '{activeScene.name}' y se guardó la escena limpia.");
            }
        }

        [MenuItem("Ultimo Acto/Limpiar Todas las Estatuas de la Escena")]
        public static void CleanMenu()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            int removed = StatueSceneCleanupAndUrnReplacer.CleanupAndReplaceAllStatues(isEditor: true);
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
            Debug.Log($"[RemoveAllStatuesEditor] Limpieza manual completada ({removed} objetos eliminados).");
        }
    }
}
