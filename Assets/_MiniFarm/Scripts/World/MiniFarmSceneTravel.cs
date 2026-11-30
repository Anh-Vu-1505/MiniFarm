using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Small in-memory handoff between MainFarm and FarmHouse. Not a save system.
    /// Consumed exactly once by MiniFarmSceneArrival after LoadScene.
    /// </summary>
    internal static class MiniFarmSceneTravel
    {
        private static string pendingScene;
        private static Vector2 pendingPosition;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            pendingScene = null;
            pendingPosition = Vector2.zero;
        }

        internal static void Set(string scene, Vector2 position)
        {
            pendingScene = scene;
            pendingPosition = position;
        }

        internal static bool TryConsume(string scene, out Vector2 position)
        {
            position = Vector2.zero;
            if (pendingScene != scene || string.IsNullOrEmpty(pendingScene)) return false;
            position = pendingPosition;
            pendingScene = null;
            return true;
        }
    }

}
