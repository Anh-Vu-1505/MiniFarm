using UnityEngine;

namespace MiniFarm
{
    /// <summary>stable scene obstacle reference. A cleared object is disabled,
    /// not destroyed, so its original Sprite, Collider and transforms are recoverable.</summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmClearable : MonoBehaviour
    {
        public enum ObstacleKind { Tree = 0, Rock = 1, Stump = 2, Bush = 3, Decor = 5 }
        // Old Swamp numeric value 4 is deliberately reserved for compatibility;
        // MainFarm no longer contains swamp objects and editor cannot create any.
        [SerializeField] private string persistentId;
        [SerializeField] private ObstacleKind kind;
        public string PersistentId => persistentId;
        public ObstacleKind Kind => kind;
        public void SetCleared(bool cleared) { gameObject.SetActive(!cleared); }

#if UNITY_EDITOR
        public void EditorConfigure(string id, ObstacleKind type)
        {
            persistentId = id;
            kind = type;
        }
#endif
    }
}
