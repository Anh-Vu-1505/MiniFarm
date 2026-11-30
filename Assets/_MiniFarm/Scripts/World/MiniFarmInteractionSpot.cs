using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Giai doan 3 / Cum 3: interaction point close to a door or a locked-area sign.
    /// This component has no Collider2D and does not alter physics or Y sorting.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmInteractionSpot : MonoBehaviour
    {
        [SerializeField] private string displayName = "Tuong tac";
        [SerializeField, TextArea(2, 5)] private string description = "Chua co noi dung.";
        [SerializeField, Min(0.5f)] private float interactRadius = 1.55f;

        public string DisplayName => displayName;
        public string Description => description;
        public float InteractRadius => Mathf.Max(0.5f, interactRadius);

#if UNITY_EDITOR
        public void EditorConfigure(string newName, string newDescription, float radius)
        {
            displayName = newName;
            description = newDescription;
            interactRadius = Mathf.Max(0.5f, radius);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, InteractRadius);
            Gizmos.DrawSphere(transform.position, 0.07f);
        }
#endif
    }
}
