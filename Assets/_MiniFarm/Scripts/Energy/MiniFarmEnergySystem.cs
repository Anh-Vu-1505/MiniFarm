using UnityEngine;
using UnityEngine.InputSystem;

namespace MiniFarm
{
    /// <summary>
    /// one persistent energy pool, 100 maximum. Walking never consumes energy;
    /// work tools use TrySpend, and BOTH manual and automatic sleep refill to 100.
    /// The five-slot save API stays identical to earlier versions.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmEnergySystem : MonoBehaviour
    {
        public static MiniFarmEnergySystem Instance { get; private set; }
        [SerializeField, Range(1, 100)] private int maxEnergy = 100;
        private float energy;
        private int lastDay = -1;
        private GUIStyle labelStyle;

        public float Energy => energy;
        public float MaxEnergy => maxEnergy;

        public bool TrySpend(float cost)
        {
            if (cost < 0f || energy + .001f < cost) return false;
            energy = Mathf.Max(0f, energy - cost);
            return true;
        }

        public void RestoreFromSave(float restoredEnergy, int restoredDay)
        {
            energy = Mathf.Clamp(restoredEnergy, 0f, maxEnergy);
            lastDay = Mathf.Max(1, restoredDay);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            { Destroy(gameObject); return; }
            Instance = this;
            energy = maxEnergy;
            // Authored managers are grouped under Systems in Edit Mode.
            transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (Instance != this) return;
            MiniFarmGameClock clock = MiniFarmGameClock.Instance;
            if (clock != null)
            {
                if (lastDay < 0) lastDay = clock.Day;
                else if (clock.Day > lastDay)
                {
                    energy = maxEnergy; // A full night's sleep, not +30.
                    lastDay = clock.Day;
                }
                else if (clock.Day < lastDay) lastDay = clock.Day;
            }
#if UNITY_EDITOR
            // Existing test shortcuts remain available only inside the editor.
            Keyboard keys = Keyboard.current;
            if (keys != null && keys.f8Key.wasPressedThisFrame)
                energy = Mathf.Max(0f, energy - 35f);
            if (keys != null && keys.f9Key.wasPressedThisFrame)
                energy = maxEnergy;
#endif
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if (Instance != this || MiniFarmGameMenu.IsPaused) return;
                if (MiniFarmExpansionSystem.IsUIBlocking ||
                    (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen)) return;
                if (labelStyle == null)
                {
                    labelStyle = new GUIStyle(GUI.skin.label);
                    labelStyle.fontSize = 14;
                    labelStyle.fontStyle = FontStyle.Bold;
                    labelStyle.alignment = TextAnchor.MiddleCenter;
                    labelStyle.normal.textColor = MiniFarmUITheme.Text;
                }
                float panelWidth = 170f;
                float x = Mathf.Max(8f, Screen.width - panelWidth - 14f);
                Rect bg = new Rect(x, 12f, panelWidth, 52f);
                Color old = GUI.color;
                MiniFarmUITheme.Panel(bg);
                GUI.Label(new Rect(x + 6f, 15f, panelWidth - 12f, 22f),
                    string.Format("Năng lượng {0}/100", Mathf.CeilToInt(energy)), labelStyle);
                GUI.color = MiniFarmUITheme.DisplayColor(new Color(.72f, .66f, .49f, 1f));
                GUI.DrawTexture(new Rect(x + 10f, 41f, panelWidth - 20f, 11f), Texture2D.whiteTexture);
                GUI.color = MiniFarmUITheme.DisplayColor(energy > 25f ? new Color(.35f, .56f, .28f) : new Color(.81f, .39f, .20f));
                GUI.DrawTexture(new Rect(x + 10f, 41f, (panelWidth - 20f) * energy / maxEnergy, 11f), Texture2D.whiteTexture);
                GUI.color = old;
            
            }
        }
    }
}
