using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// E transfers Player to another scene without persisting/duplicating
    /// the old Player. The destination scene has its own Player and Camera.
    /// Does not alter the verified C3 interaction controller.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmScenePortal : MonoBehaviour
    {
        [SerializeField] private MiniFarmPlayerController player;
        [SerializeField] private string destinationScene = "FarmHouse";
        [SerializeField] private Vector2 spawnPosition;
        [SerializeField] private string prompt = "Nhấn E để vào nhà";
        [SerializeField, Min(0.5f)] private float radius = 1.35f;
        private bool loading;
        private float showErrorUntil;

        private bool InRange()
        {
            if (player == null || !player.isActiveAndEnabled) return false;
            return ((Vector2)player.transform.position - (Vector2)transform.position).sqrMagnitude
                <= radius * radius;
        }

        private void Update()
        {
            if (MiniFarmGameMenu.IsPaused || loading || !Application.isFocused || !InRange()) return;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.eKey.wasPressedThisFrame) return;
            if (!Application.CanStreamedLevelBeLoaded(destinationScene))
            {
                Debug.LogError("[MiniFarm C4] Scene chua nam trong Build Profiles: " + destinationScene);
                showErrorUntil = Time.unscaledTime + 5f;
                return;
            }

            loading = true;
            MiniFarmSceneTravel.Set(destinationScene, spawnPosition);
            SceneManager.LoadScene(destinationScene, LoadSceneMode.Single);
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if (MiniFarmGameMenu.IsPaused || MiniFarmExpansionSystem.IsUIBlocking ||
                    (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen)) return;
                GUI.depth = -70;
                if (loading || !InRange()) return;
                float w = Mathf.Min(390f, Screen.width - 20f);
                Rect box = new Rect((Screen.width - w) / 2f, Screen.height - 71f, w, 48f);
                Color oldColor = GUI.color;
                MiniFarmUITheme.Panel(box);
                GUIStyle style = new GUIStyle(GUI.skin.label);
                style.alignment = TextAnchor.MiddleCenter;
                style.fontSize = 16;
                style.normal.textColor = MiniFarmUITheme.Text;
                GUI.Label(box, Time.unscaledTime < showErrorUntil
                    ? "Thiếu Scene trong Build Profiles – xem Console" : prompt, style);
                GUI.color = oldColor;
            
            }
        }

#if UNITY_EDITOR
        public void EditorConfigure(MiniFarmPlayerController actor, string destination,
            Vector2 destinationSpawn, string label, float interactionRadius)
        {
            player = actor;
            destinationScene = destination;
            spawnPosition = destinationSpawn;
            prompt = label;
            radius = Mathf.Max(0.5f, interactionRadius);
        }
#endif
    }
}
