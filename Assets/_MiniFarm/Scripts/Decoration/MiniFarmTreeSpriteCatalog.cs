using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Tree decorations reference the very same imported sprites as MainFarm.
    /// The small Resources asset keeps those references available in player builds
    /// without copying, reslicing or moving the original map artwork.
    /// </summary>
    public sealed class MiniFarmTreeSpriteCatalog : ScriptableObject
    {
        public const int TreeCount = 5;
        public const string ResourcesPath = "TreeCatalog/TreeDecorSprites";

        // Pine green, pine olive, broad green, broad pink, broad autumn.
        // This ordering is the append-only decoration catalog range 23..27.
        [SerializeField] private Sprite[] sprites = new Sprite[TreeCount];

        private static MiniFarmTreeSpriteCatalog cached;
        private static bool attemptedLoad;
        private static bool reportedMissing;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            cached = null;
            attemptedLoad = false;
            reportedMissing = false;
        }

        private static MiniFarmTreeSpriteCatalog Catalog()
        {
            if (!attemptedLoad)
            {
                attemptedLoad = true;
                cached = Resources.Load<MiniFarmTreeSpriteCatalog>(ResourcesPath);
            }
            return cached;
        }

        public static bool HasCompleteCatalog()
        {
            MiniFarmTreeSpriteCatalog catalog = Catalog();
            if (catalog == null || catalog.sprites == null || catalog.sprites.Length != TreeCount)
                return false;
            for (int i = 0; i < TreeCount; i++)
                if (catalog.sprites[i] == null) return false;
            return true;
        }

        public static Sprite Load(int treeIndex)
        {
            if (treeIndex < 0 || treeIndex >= TreeCount) return null;
            if (HasCompleteCatalog()) return cached.sprites[treeIndex];
            if (!reportedMissing)
            {
                reportedMissing = true;
                Debug.LogError("MiniFarm: thieu sprite cay canh. Chay kiem tra cay canh trong Tools > MiniFarm > Checks.");
            }
            return null;
        }
    }
}
