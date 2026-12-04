using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Keeps the full-screen overlays (Start Screen, Intro, Credits) out of the Scene view, where their canvases cover the
// level: hidden each time a scene opens. Only the editor's view, kept per user outside the scene file: they stay active,
// so play and builds are unchanged, and turning the Start Screen or Intro off in the scene still skips it. The eye in the
// Hierarchy, or Tools > Toggle Overlays In Scene View, shows them again.
[InitializeOnLoad]
internal static class OverlaysHiddenInSceneView
{
    static OverlaysHiddenInSceneView()
    {
        EditorSceneManager.sceneOpened += Hide;
        // once an editor session, for the scene already open as it starts; after that only opening a scene hides them
        if (SessionState.GetBool(nameof(OverlaysHiddenInSceneView), false)) return;
        SessionState.SetBool(nameof(OverlaysHiddenInSceneView), true);
        EditorApplication.delayCall += HideInOpenScenes;
    }

    [MenuItem("Tools/Toggle Overlays In Scene View")]
    private static void Toggle()
    {
        List<GameObject> overlays = OpenScenes().SelectMany(Overlays).ToList();
        bool show = overlays.Exists(overlay => SceneVisibilityManager.instance.IsHidden(overlay));
        foreach (GameObject overlay in overlays)
            if (show) SceneVisibilityManager.instance.Show(overlay, true);
            else SceneVisibilityManager.instance.Hide(overlay, true);
    }

    private static void HideInOpenScenes()
    {
        foreach (Scene scene in OpenScenes()) Hide(scene, OpenSceneMode.Single);
    }

    private static void Hide(Scene scene, OpenSceneMode mode)
    {
        foreach (GameObject overlay in Overlays(scene)) SceneVisibilityManager.instance.Hide(overlay, true);
    }

    private static IEnumerable<Scene> OpenScenes() =>
        Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(scene => scene.isLoaded);

    // the overlays' roots, inactive ones too
    private static IEnumerable<GameObject> Overlays(Scene scene) => scene.GetRootGameObjects()
        .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true))
        .Where(behaviour => behaviour is StartScreen || behaviour is Intro || behaviour is Credits)
        .Select(behaviour => behaviour.gameObject);
}
