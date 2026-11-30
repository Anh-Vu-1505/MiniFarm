using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>Groups scene-owned visuals without making them persistent.</summary>
    public static class MiniFarmRuntimeHierarchy
    {
        public const string RootName = "Runtime";

        public static void Attach(GameObject owner, Scene scene)
        {
            if (owner == null || !Application.isPlaying || !scene.IsValid() || !scene.isLoaded)
                return;
            Transform parent = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != RootName) continue;
                parent = root.transform;
                break;
            }
            if (parent == null)
            {
                GameObject root = new GameObject(RootName);
                SceneManager.MoveGameObjectToScene(root, scene);
                parent = root.transform;
            }
            if (owner.scene != scene)
            {
                owner.transform.SetParent(null, true);
                SceneManager.MoveGameObjectToScene(owner, scene);
            }
            owner.transform.SetParent(parent, true);
        }
    }
}
