using UnityEngine;
using UnityEngine.InputSystem;

namespace MiniFarm
{
    /// <summary>
    /// Giai doan 3 - Cum 1: WASD / mui ten va 4 huong di bo.
    /// Dung Input System moi (khong su dung UnityEngine.Input cu).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class MiniFarmPlayerController : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float moveSpeed = 3.2f;
        [SerializeField, Min(1f)] private float walkFramesPerSecond = 6f;
        [SerializeField] private Sprite[] downFrames = new Sprite[3];
        [SerializeField] private Sprite[] leftFrames = new Sprite[3];
        [SerializeField] private Sprite[] rightFrames = new Sprite[3];
        [SerializeField] private Sprite[] upFrames = new Sprite[3];

        private Rigidbody2D body;
        private SpriteRenderer spriteRenderer;
        private Vector2 inputDirection;
        private float frameTime;
        private Facing facing = Facing.Down;
        private bool inputBlocked;

        private enum Facing { Down, Left, Right, Up }
        private static readonly int[] WalkSequence = { 0, 1, 2, 1 };

        public Vector2 InputDirection => inputDirection;

        private void Awake()
        {
            body = GetComponent<Rigidbody2D>();
            spriteRenderer = GetComponent<SpriteRenderer>();
        }

        private void Update()
        {
            ReadKeyboard();
            UpdateFacingAndSprite(Time.deltaTime);
        }

        private void FixedUpdate()
        {
            if (inputDirection.sqrMagnitude < 0.0001f)
                return;

            body.MovePosition(body.position + inputDirection * (moveSpeed * Time.fixedDeltaTime));
        }

        private void OnDisable()
        {
            inputDirection = Vector2.zero;
            frameTime = 0f;
        }

        // Goi ham nay khi mo UI cua hang / kho / luu game sau nay.
        public void SetInputBlocked(bool blocked)
        {
            inputBlocked = blocked;
            if (blocked) inputDirection = Vector2.zero;
        }

        private void ReadKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (inputBlocked || !Application.isFocused || keyboard == null)
            {
                inputDirection = Vector2.zero;
                return;
            }

            float x = 0f;
            float y = 0f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) x -= 1f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) x += 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) y -= 1f;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) y += 1f;
            inputDirection = Vector2.ClampMagnitude(new Vector2(x, y), 1f);
        }

        private void UpdateFacingAndSprite(float deltaTime)
        {
            bool walking = inputDirection.sqrMagnitude > 0.0001f;
            if (walking)
            {
                // Uu tien truc manh hon, tranh huong dao lien tuc khi di cheo.
                if (Mathf.Abs(inputDirection.x) >= Mathf.Abs(inputDirection.y))
                    facing = inputDirection.x >= 0f ? Facing.Right : Facing.Left;
                else
                    facing = inputDirection.y >= 0f ? Facing.Up : Facing.Down;
                frameTime += deltaTime;
            }
            else
            {
                frameTime = 0f;
            }

            Sprite[] frames = GetFacingFrames();
            if (frames == null || frames.Length < 3)
                return;

            int index = walking
                ? WalkSequence[Mathf.FloorToInt(frameTime * walkFramesPerSecond) % WalkSequence.Length]
                : 1;

            if (frames[index] != null && spriteRenderer.sprite != frames[index])
                spriteRenderer.sprite = frames[index];
        }

        private Sprite[] GetFacingFrames()
        {
            switch (facing)
            {
                case Facing.Left: return leftFrames;
                case Facing.Right: return rightFrames;
                case Facing.Up: return upFrames;
                default: return downFrames;
            }
        }
    }
}
