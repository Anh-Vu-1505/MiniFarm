using UnityEngine;
using UnityEngine.Tilemaps;

namespace MiniFarm
{
    /// <summary>
    /// Follow player va kep camera trong dia hinh Ground hien co.
    /// Khi mo rong Ground, cellBounds tu dong thay doi.
    /// </summary>
    [DefaultExecutionOrder(500)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class MiniFarmCameraFollow : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private Tilemap ground;
        [SerializeField, Min(0.01f)] private float smoothTime = 0.13f;
        [SerializeField, Min(1f)] private float orthographicSize = 7f;
        [SerializeField] private bool keepInsideGround = true;

        private Camera gameCamera;
        // Never smooth the rounded render position. Feeding it back into
        // SmoothDamp makes low-speed movement stall, then jump by a pixel.
        private Vector3 smoothPosition;
        private Vector3 smoothVelocity;
        private float cameraZ;

        private void Awake()
        {
            gameCamera = GetComponent<Camera>();
            cameraZ = transform.position.z;
            gameCamera.orthographic = true;
            gameCamera.orthographicSize = orthographicSize;
            gameCamera.allowMSAA = false;
            smoothPosition = transform.position;
        }

        private void Start()
        {
            // The authored scene retains a cached atlas sprite array. Refresh the
            // rendering data once so the existing Tile assets use their isolated
            // Terrain textures; do not replace cells, Tile identities or the map.
            if (ground == null || ground.transform.parent == null) return;
            Tilemap[] maps = ground.transform.parent.GetComponentsInChildren<Tilemap>(true);
            foreach (Tilemap map in maps) map.RefreshAllTiles();
        }

        private void LateUpdate()
        {
            if (target == null || gameCamera == null)
                return;

            Vector3 desired = new Vector3(target.position.x, target.position.y, cameraZ);
            if (keepInsideGround && ground != null && ground.cellBounds.size.x > 0)
                desired = ClampToGround(desired);

            smoothPosition = Vector3.SmoothDamp(smoothPosition, desired, ref smoothVelocity, smoothTime);
            smoothPosition.z = cameraZ;
            // A resized window/zoom must not leave the camera outside the map.
            if (keepInsideGround && ground != null && ground.cellBounds.size.x > 0)
                smoothPosition = ClampToGround(smoothPosition);
            transform.position = SnapForRender(smoothPosition);
        }

        private Vector3 SnapForRender(Vector3 position)
        {
            // Use actual render pixels rather than a hard-coded 16 PPU step.
            // This keeps the existing zoom and works in Retina, windowed and
            // non-16:9 views, including odd pixel widths/heights.
            float stepY = gameCamera.orthographicSize * 2f / Mathf.Max(1, gameCamera.pixelHeight);
            float stepX = gameCamera.orthographicSize * gameCamera.aspect * 2f /
                Mathf.Max(1, gameCamera.pixelWidth);
            float phaseX = (gameCamera.pixelWidth & 1) * .5f;
            float phaseY = (gameCamera.pixelHeight & 1) * .5f;
            position.x = (Mathf.Round(position.x / stepX - phaseX) + phaseX) * stepX;
            position.y = (Mathf.Round(position.y / stepY - phaseY) + phaseY) * stepY;

            if (keepInsideGround && ground != null && ground.cellBounds.size.x > 0)
            {
                BoundsInt bounds = ground.cellBounds;
                Vector3 a = ground.CellToWorld(bounds.min), b = ground.CellToWorld(bounds.max);
                float halfHeight = gameCamera.orthographicSize;
                float halfWidth = halfHeight * gameCamera.aspect;
                position.x = ClampPixelAxis(position.x, Mathf.Min(a.x, b.x) + halfWidth,
                    Mathf.Max(a.x, b.x) - halfWidth, stepX, phaseX);
                position.y = ClampPixelAxis(position.y, Mathf.Min(a.y, b.y) + halfHeight,
                    Mathf.Max(a.y, b.y) - halfHeight, stepY, phaseY);
            }
            position.z = cameraZ;
            return position;
        }

        private static float ClampPixelAxis(float value, float min, float max, float step, float phase)
        {
            // When the view is larger than the map, keep the existing centred
            // behaviour. Otherwise use grid points *inside* the safe bounds.
            if (max <= min) return (min + max) * .5f;
            float first = (Mathf.Ceil(min / step - phase) + phase) * step;
            float last = (Mathf.Floor(max / step - phase) + phase) * step;
            return first <= last ? Mathf.Clamp(value, first, last) : (min + max) * .5f;
        }

        private Vector3 ClampToGround(Vector3 desired)
        {
            BoundsInt bounds = ground.cellBounds;
            Vector3 a = ground.CellToWorld(bounds.min);
            Vector3 b = ground.CellToWorld(bounds.max);
            float minX = Mathf.Min(a.x, b.x);
            float maxX = Mathf.Max(a.x, b.x);
            float minY = Mathf.Min(a.y, b.y);
            float maxY = Mathf.Max(a.y, b.y);

            float halfHeight = gameCamera.orthographicSize;
            float halfWidth = halfHeight * gameCamera.aspect;

            desired.x = maxX - minX <= halfWidth * 2f
                ? (minX + maxX) * 0.5f
                : Mathf.Clamp(desired.x, minX + halfWidth, maxX - halfWidth);
            desired.y = maxY - minY <= halfHeight * 2f
                ? (minY + maxY) * 0.5f
                : Mathf.Clamp(desired.y, minY + halfHeight, maxY - halfHeight);
            return desired;
        }

        public void SetTarget(Transform newTarget)
        {
            target = newTarget;
            smoothVelocity = Vector3.zero;
            smoothPosition = transform.position;
        }

        public string DiagnosticSummary()
        {
            Camera cam = gameCamera != null ? gameCamera : GetComponent<Camera>();
            if (cam == null) return "Camera: THIẾU";
            float step = cam.orthographicSize * 2f / Mathf.Max(1, cam.pixelHeight);
            return "Camera: " + cam.pixelWidth + " × " + cam.pixelHeight +
                ", orthographicSize=" + cam.orthographicSize.ToString("0.###") +
                ", bước render=" + step.ToString("0.######") +
                " world/pixel; MSAA camera=" + (cam.allowMSAA ? "BẬT (sẽ tắt khi Awake)" : "TẮT") +
                "; smooth state riêng, giữ zoom và giới hạn Ground.";
        }
    }
}
