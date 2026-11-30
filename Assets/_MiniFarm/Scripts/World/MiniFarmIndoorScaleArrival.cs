using UnityEngine;

namespace MiniFarm
{
    /// <summary>
    /// Preserves scene portals and the game clock by migrating their
    /// two old FarmHouse arrival coordinates after MiniFarmSceneArrival.Start().
    /// Does not change the established scene travel scripts or MainFarm.
    /// </summary>
    [DefaultExecutionOrder(500)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed class MiniFarmIndoorScaleArrival : MonoBehaviour
    {
        [SerializeField, Range(1.0f, 1.5f)] private float houseScale = 1.20f;
        [SerializeField] private Vector2 legacyDoorSpawn = new Vector2(0f, -3.75f);
        [SerializeField] private Vector2 legacyBedtimeSpawn = new Vector2(-3.55f, 1.20f);
        [SerializeField, Min(0.01f)] private float matchTolerance = 0.08f;

        private void Start()
        {
            if (gameObject.scene.name != "FarmHouse") return;
            Rigidbody2D body = GetComponent<Rigidbody2D>();
            Vector2 current = body.position;
            Vector2 translated;
            if (Vector2.Distance(current, legacyDoorSpawn) <= matchTolerance)
                translated = legacyDoorSpawn * houseScale;
            else if (Vector2.Distance(current, legacyBedtimeSpawn) <= matchTolerance)
                translated = legacyBedtimeSpawn * houseScale;
            else
                return;  // a custom spawn is not moved

            body.position = translated;
            body.linearVelocity = Vector2.zero;
            transform.position = new Vector3(translated.x, translated.y, transform.position.z);
        }

#if UNITY_EDITOR
        public void EditorConfigure(float scale)
        {
            houseScale = scale;
            legacyDoorSpawn = new Vector2(0f, -3.75f);
            legacyBedtimeSpawn = new Vector2(-3.55f, 1.20f);
            matchTolerance = 0.08f;
        }
#endif
    }
}
