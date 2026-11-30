using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Render objects from their ground-contact Y, not from the sprite's top.
    /// The reserved range [1, 95] is above terrain tilemaps (-100..-10)
    /// and below AbovePlayer (100). Only the moving Player needs per-frame updates.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class MiniFarmYSort2D : MonoBehaviour
    {
        [SerializeField] private Collider2D groundCollider;
        [SerializeField] private bool updateWhileMoving;
        [SerializeField, Range(-1f, 1f)] private float groundOffsetY;
        [SerializeField, Range(1, 95)] private int minOrder = 1;
        [SerializeField, Range(1, 95)] private int maxOrder = 95;
        [SerializeField] private int centerOrder = 48;
        [SerializeField, Min(0.01f)] private float ordersPerUnit = 3f;

        private SpriteRenderer spriteRenderer;

        private void Awake()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
            ApplySorting();
        }

        private void OnEnable()
        {
            if (spriteRenderer == null)
                spriteRenderer = GetComponent<SpriteRenderer>();
            ApplySorting();
        }

        private void LateUpdate()
        {
            if (updateWhileMoving)
                ApplySorting();
        }

        public void Configure(Collider2D contact, bool dynamicObject)
        {
            groundCollider = contact;
            updateWhileMoving = dynamicObject;
            if (spriteRenderer == null)
                spriteRenderer = GetComponent<SpriteRenderer>();
            ApplySorting();
        }

        public void ApplySorting()
        {
            if (spriteRenderer == null)
                return;

            // Existing authored grass already has this component. Use the shared
            // Ground-cover layer rule on load as well as for newly purchased grass, without
            // editing Scene files or applying actor Y-sorting to ground cover.
            if (MiniFarmDecorationVisual.IsGroundCoverSprite(spriteRenderer.sprite))
            {
                spriteRenderer.sortingOrder = MiniFarmDecorationVisual.GroundCoverSortingOrder;
                return;
            }

            float y = spriteRenderer.bounds.min.y;
            if (groundCollider != null && groundCollider.enabled &&
                groundCollider.gameObject.activeInHierarchy)
                y = groundCollider.bounds.min.y;

            // Do not lower any sprite below terrain, nor put it above AbovePlayer.
            int order = Mathf.RoundToInt(centerOrder - (y + groundOffsetY) * ordersPerUnit);
            spriteRenderer.sortingOrder = Mathf.Clamp(order,
                Mathf.Min(minOrder, maxOrder), Mathf.Max(minOrder, maxOrder));
        }
    }
}
