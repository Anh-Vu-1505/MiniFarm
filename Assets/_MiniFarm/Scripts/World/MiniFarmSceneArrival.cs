using UnityEngine;

namespace MiniFarm
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed class MiniFarmSceneArrival : MonoBehaviour
    {
        private void Start()
        {
            Vector2 position;
            if (!MiniFarmSceneTravel.TryConsume(gameObject.scene.name, out position)) return;
            Rigidbody2D body = GetComponent<Rigidbody2D>();
            transform.position = new Vector3(position.x, position.y, transform.position.z);
            body.position = position;
            body.linearVelocity = Vector2.zero;
        }
    }
}
