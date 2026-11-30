using UnityEngine;
using UnityEngine.InputSystem;

namespace MiniFarm
{
    /// <summary>
    /// Giai doan 3 / Cum 3: E opens a small Vietnamese information panel near an
    /// interaction point. E/Escape closes it. No shop/inventory/scene changes yet.
    /// Points are assigned once in the Editor; Update does not search the scene.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MiniFarmPlayerController))]
    public sealed class MiniFarmInteractionController : MonoBehaviour
    {
        [SerializeField] private MiniFarmInteractionSpot[] spots = new MiniFarmInteractionSpot[0];

        private MiniFarmPlayerController movement;
        private MiniFarmInteractionSpot nearest;
        private MiniFarmInteractionSpot opened;

        private void Awake()
        {
            movement = GetComponent<MiniFarmPlayerController>();
        }

        private void Update()
        {
            if (MiniFarmGameMenu.IsPaused) return;
            // MainFarm interactions are exclusively owned by the integrated
            // Farming/Expansion UI. Prevent the legacy prompt from opening
            // behind Shop, Warehouse or Fishing. FarmHouse retains its E/bed logic.
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainFarm")
            {
                opened = null;
                nearest = null;
                return;
            }
            if (MiniFarmFarmGameplay.Instance != null &&
                MiniFarmFarmGameplay.Instance.EHandledThisFrame) return;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !Application.isFocused)
                return;

            // A modal (Shop/Warehouse/Inventory/Save) owns input while visible.
            // Do not open old C3 interaction prompts behind the active window.
            bool newerModal = MiniFarmExpansionSystem.IsUIBlocking ||
                (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen);
            if (newerModal)
            {
                opened = null;
                nearest = null;
                return;
            }
            bool pressedE = keyboard.eKey.wasPressedThisFrame;
            bool pressedEscape = keyboard.escapeKey.wasPressedThisFrame;

            if (opened != null)
            {
                if (pressedE || pressedEscape || !opened.isActiveAndEnabled)
                    ClosePanel();
                return;
            }

            nearest = FindNearestInRange();
            if (pressedE && nearest != null)
            {
                // Only the approved bed uses a sleep action.
                // All other E interactions preserve the original C3 popup logic.
                MiniFarmBedSleepAction bed = nearest.GetComponent<MiniFarmBedSleepAction>();
                if (bed != null && bed.TrySleep())
                {
                    nearest = null;
                    return;
                }
                opened = nearest;
                if (movement != null)
                    movement.SetInputBlocked(true);
            }
        }

        private MiniFarmInteractionSpot FindNearestInRange()
        {
            MiniFarmInteractionSpot closest = null;
            float closestDistanceSq = float.PositiveInfinity;
            Vector2 player = transform.position;
            if (spots == null)
                return null;

            for (int i = 0; i < spots.Length; i++)
            {
                MiniFarmInteractionSpot spot = spots[i];
                if (spot == null || !spot.isActiveAndEnabled)
                    continue;
                // Warehouse E belongs exclusively to the integrated warehouse panel.
                // Do not show the obsolete interaction text box at the same E location.
                if (IsWarehouseSpot(spot.transform))
                    continue;

                Vector2 offset = (Vector2)spot.transform.position - player;
                float distanceSq = offset.sqrMagnitude;
                float radius = spot.InteractRadius;
                if (distanceSq <= radius * radius && distanceSq < closestDistanceSq)
                {
                    closest = spot;
                    closestDistanceSq = distanceSq;
                }
            }
            return closest;
        }

        private static bool IsWarehouseSpot(Transform spot)
        {
            for (Transform parent = spot; parent != null; parent = parent.parent)
                if (parent.name == "Warehouse_Visual") return true;
            return false;
        }

        private void ClosePanel()
        {
            opened = null;
            if (movement != null)
                movement.SetInputBlocked(false);
        }

        private void OnDisable()
        {
            ClosePanel();
            nearest = null;
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainFarm")
                    return;
                if (MiniFarmGameMenu.IsPaused || MiniFarmExpansionSystem.IsUIBlocking ||
                    (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen)) return;
                GUI.depth = opened != null ? -480 : -80;
                if (opened == null && nearest == null)
                    return;

                bool panelOpen = opened != null;
                MiniFarmInteractionSpot spot = panelOpen ? opened : nearest;
                if (spot == null)
                    return;

                // Simple GUI only for this milestone; no new Canvas/package/fonts.
                float width = Mathf.Min(480f, Mathf.Max(240f, Screen.width - 24f));
                float height = panelOpen ? 150f : 48f;
                Rect box = new Rect((Screen.width - width) * .5f,
                    Screen.height - height - 18f, width, height);

                Color oldColor = GUI.color;
                MiniFarmUITheme.Panel(box);

                GUIStyle titleStyle = new GUIStyle(GUI.skin.label);
                titleStyle.fontSize = 16;
                titleStyle.fontStyle = FontStyle.Bold;
                titleStyle.normal.textColor = MiniFarmUITheme.Text;
                titleStyle.wordWrap = true;

                GUIStyle bodyStyle = new GUIStyle(GUI.skin.label);
                bodyStyle.fontSize = 14;
                bodyStyle.normal.textColor = MiniFarmUITheme.Muted;
                bodyStyle.wordWrap = true;

                if (panelOpen)
                {
                    GUI.Label(new Rect(box.x + 16f, box.y + 10f, width - 32f, 28f),
                        spot.DisplayName, titleStyle);
                    GUI.Label(new Rect(box.x + 16f, box.y + 44f, width - 32f, 70f),
                        spot.Description, bodyStyle);
                    GUI.Label(new Rect(box.x + 16f, box.y + height - 33f,
                        width - 32f, 24f), "Nhấn E hoặc Esc để đóng", bodyStyle);
                }
                else
                {
                    GUI.Label(new Rect(box.x + 14f, box.y + 11f, width - 28f, 27f),
                        "Nhấn E để tương tác: " + spot.DisplayName, titleStyle);
                }
            
            }
        }

#if UNITY_EDITOR
        public void EditorSetSpots(MiniFarmInteractionSpot[] configuredSpots)
        {
            spots = configuredSpots;
        }
#endif
    }
}
