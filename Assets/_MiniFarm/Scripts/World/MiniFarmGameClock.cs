using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// A single clock for MainFarm and FarmHouse, restored by the five-slot save.
    /// The atmosphere reads this clock; presentation never advances it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiniFarmGameClock : MonoBehaviour
    {
        public static MiniFarmGameClock Instance { get; private set; }

        [SerializeField, Min(0.1f)] private float realSecondsPerGameMinute = 0.75f;
        [SerializeField] private int startHour = 6;

        private const int MorningMinutes = 6 * 60;
        private const int EarliestBedtimeMinutes = 18 * 60;
        private const int AutomaticBedtimeMinutes = 22 * 60;
        private int day = 1;
        private int minuteOfDay;
        private float timeAccumulator;
        private float noticeEndsAt;
        private string notice;
        private GUIStyle infoStyle;
        private GUIStyle noticeStyle;
        private GUIStyle weatherStyle;

        public int Day => day;
        public int Hour => minuteOfDay / 60;
        public int Minute => minuteOfDay % 60;
        public bool CanSleep => minuteOfDay >= EarliestBedtimeMinutes;

        // Used exclusively by the new 5-slot farming save system.
        public void RestoreFromSave(int restoredDay, int restoredHour, int restoredMinute)
        {
            day = Mathf.Clamp(restoredDay, 1, 999999);
            minuteOfDay = Mathf.Clamp(restoredHour * 60 + restoredMinute,
                MorningMinutes, AutomaticBedtimeMinutes - 1);
            timeAccumulator = 0f;
            ShowNotice("Đã tải thời gian của bản lưu.");
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            // Authored managers are grouped under Systems in Edit Mode.
            transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
            day = 1;
            minuteOfDay = Mathf.Clamp(startHour, 0, 21) * 60;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (Instance != this) return;

#if UNITY_EDITOR
            // Play Mode test shortcuts, not included in a built game.
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f6Key.wasPressedThisFrame)
            {
                minuteOfDay = EarliestBedtimeMinutes;
                timeAccumulator = 0f;
                ShowNotice("THỬ NGHIỆM: Đã chuyển đến 18:00.");
            }
            if (keyboard != null && keyboard.f7Key.wasPressedThisFrame)
            {
                minuteOfDay = AutomaticBedtimeMinutes - 5;
                timeAccumulator = 0f;
                ShowNotice("THỬ NGHIỆM: Đã chuyển đến 21:55.");
            }
#endif

            timeAccumulator += Time.deltaTime;
            float secondsPerMinute = Mathf.Max(0.1f, realSecondsPerGameMinute);
            int minutes = Mathf.FloorToInt(timeAccumulator / secondsPerMinute);
            if (minutes <= 0) return;

            timeAccumulator -= minutes * secondsPerMinute;
            minuteOfDay += minutes;
            if (minuteOfDay >= AutomaticBedtimeMinutes)
                AdvanceDay(true);
        }

        /// <summary>
        /// Called only by the approved bedroom interaction point on E.
        /// Returns false before 18:00, preserving the original information popup.
        /// </summary>
        public bool TrySleepAtBed()
        {
            if (!CanSleep) return false;
            AdvanceDay(false);
            return true;
        }

        private void AdvanceDay(bool automatic)
        {
            day++;
            minuteOfDay = MorningMinutes;
            timeAccumulator = 0f;
            MiniFarmAudioSystem.Play("sleep");
            ShowNotice(automatic
                ? "22:00 • Đã nghỉ ngơi. Bắt đầu ngày mới!"
                : "Chúc ngủ ngon! Ngày mới bắt đầu lúc 06:00.");

            // After automatic bedtime outdoors, wake up inside the farmhouse.
            // The existing two-scene arrival system handles the spawn position.
            if (automatic && SceneManager.GetActiveScene().name == "MainFarm")
            {
                MiniFarmSceneTravel.Set("FarmHouse", new Vector2(-3.55f, 1.20f));
                SceneManager.LoadScene("FarmHouse", LoadSceneMode.Single);
            }
        }

        private void ShowNotice(string message)
        {
            notice = message;
            noticeEndsAt = Time.unscaledTime + 5f;
            if (SceneManager.GetActiveScene().name == "MainFarm" && MiniFarmExpansionSystem.Instance != null)
                MiniFarmExpansionSystem.Instance.PostToast(message);
        }

        private void OnGUI()
        {
            using (MiniFarmUITheme.Begin())
            {
                if (Instance != this || MiniFarmGameMenu.IsPaused) return;
                if (MiniFarmExpansionSystem.IsUIBlocking ||
                    (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen)) return;

                if (infoStyle == null)
                {
                    infoStyle = new GUIStyle(GUI.skin.label);
                    infoStyle.fontSize = 16;
                    infoStyle.fontStyle = FontStyle.Bold;
                    infoStyle.normal.textColor = MiniFarmUITheme.Text;
                    infoStyle.alignment = TextAnchor.MiddleLeft;
                }
                if (noticeStyle == null)
                {
                    noticeStyle = new GUIStyle(GUI.skin.label);
                    noticeStyle.fontSize = 14;
                    noticeStyle.wordWrap = true;
                    noticeStyle.normal.textColor = MiniFarmUITheme.Text;
                    noticeStyle.alignment = TextAnchor.MiddleCenter;
                }

                if (weatherStyle == null)
                {
                    weatherStyle = new GUIStyle(GUI.skin.label) {
                        fontSize = 12, alignment = TextAnchor.MiddleLeft, wordWrap = false
                    };
                    weatherStyle.normal.textColor = MiniFarmUITheme.Muted;
                }
                Rect hud = new Rect(14f, 12f, 236f, 52f);
                MiniFarmUITheme.Panel(hud);
                GUI.Label(new Rect(hud.x + 11f, hud.y + 3f, hud.width - 22f, 25f),
                    string.Format("Ngày {0}  |  {1:00}:{2:00}", Day, Hour, Minute), infoStyle);
                string sky = MiniFarmAtmosphere.TimeOfDayLabel + "  •  " +
                    MiniFarmAtmosphere.WeatherLabel;
                if (MiniFarmAtmosphere.IsPreviewActive) sky += "  [Xem thử]";
                GUI.Label(new Rect(hud.x + 11f, hud.y + 28f, hud.width - 22f, 19f), sky, weatherStyle);

                // MainFarm has one shared toast, so the clock does not cover the
                // shovel mode banner with a second notice after loading a save.
                if ((SceneManager.GetActiveScene().name != "MainFarm" || MiniFarmExpansionSystem.Instance == null) &&
                    !string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeEndsAt)
                {
                    float w = Mathf.Min(410f, Screen.width - 24f);
                    Rect box = new Rect((Screen.width - w) / 2f, 112f, w, 46f);
                    MiniFarmUITheme.Panel(box);
                    GUI.Label(new Rect(box.x + 10f, box.y + 4f, w - 20f, 38f), notice, noticeStyle);
                }
            
            }
        }
    }
}
