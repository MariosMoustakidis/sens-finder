using UnityEngine;

namespace SensFinder
{
    /// <summary>Starts the app in whatever scene is open, so the project needs no hand-built scene.</summary>
    static class Bootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (Object.FindFirstObjectByType<App>() != null) return;
            var go = new GameObject("SensFinder");
            go.AddComponent<App>();
        }
    }
}
