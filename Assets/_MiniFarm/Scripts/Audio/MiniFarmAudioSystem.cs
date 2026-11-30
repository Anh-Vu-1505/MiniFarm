using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// Audio presentation only. One persistent owner, two crossfade music
    /// sources, four ambience sources and eight capped one-shot voices.
    /// Audio never spends money/items, advances time or changes the saved world.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    [DisallowMultipleComponent]
    public sealed class MiniFarmAudioSystem : MonoBehaviour
    {
        public const string RuntimeObjectName = "Audio";
        private const string Folder = "Audio/";
        private const string MusicKey = "MiniFarm.GD12RC2.MusicVolume";
        private const string AmbientKey = "MiniFarm.GD12RC2.AmbientVolume";
        private const string SfxKey = "MiniFarm.GD12RC2.SfxVolume";
        private static MiniFarmAudioSystem instance;
        private static bool settingsLoaded, settingsDirty, quitting;
        private static float musicVolume, ambientVolume, sfxVolume, saveSettingsAt;
        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(48);
        private readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>(48);
        private readonly HashSet<string> missing = new HashSet<string>();
        private readonly AudioSource[] music = new AudioSource[2];
        private readonly AudioSource[] ambience = new AudioSource[4];
        private readonly AudioSource[] voices = new AudioSource[8];
        private readonly float[] voiceGains = new float[8], voiceStarted = new float[8];
        private readonly bool[] voiceIsUi = new bool[8];
        private System.Random random;
        private MiniFarmPlayerController player;
        private SpriteRenderer pond;
        private string sceneName = "", selectedMusic = "";
        private int activeMusic;
        private float nextBinding, nextAnimal;
        private bool previousModal, previousPaused, focused = true;
        private bool previousSceneKnown;

        public static float MusicVolume { get { ReadSettings(); return musicVolume; } }
        public static float AmbientVolume { get { ReadSettings(); return ambientVolume; } }
        public static float SfxVolume { get { ReadSettings(); return sfxVolume; } }
        public static int MaximumAudioSources => 14;
        public static void SetMusicVolume(float value)
        {
            ReadSettings(); value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, musicVolume)) return;
            musicVolume = value;
            PlayerPrefs.SetFloat(MusicKey, musicVolume); SaveSettingsSoon();
            if (instance != null) instance.ApplyLoopMutes();
        }
        public static void SetAmbientVolume(float value)
        {
            ReadSettings(); value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, ambientVolume)) return;
            ambientVolume = value;
            PlayerPrefs.SetFloat(AmbientKey, ambientVolume); SaveSettingsSoon();
            if (instance != null) instance.ApplyLoopMutes();
        }
        public static void SetSfxVolume(float value)
        {
            ReadSettings(); value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, sfxVolume)) return;
            sfxVolume = value;
            PlayerPrefs.SetFloat(SfxKey, sfxVolume); SaveSettingsSoon();
            if (instance != null) instance.ApplyVoiceVolumes();
        }
        public static void RestoreDefaults()
        {
            SetMusicVolume(.55f); SetAmbientVolume(.45f); SetSfxVolume(.70f);
        }
        private static void ReadSettings()
        {
            if (settingsLoaded) return;
            musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicKey, .55f));
            ambientVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(AmbientKey, .45f));
            sfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(SfxKey, .70f));
            settingsLoaded = true;
        }
        public static void SaveSettingsSoon()
        {
            settingsDirty = true;
            saveSettingsAt = Time.realtimeSinceStartup + .6f;
            if (!Application.isPlaying) FlushSettings();
        }
        private static void FlushSettings()
        {
            if (!settingsDirty) return;
            PlayerPrefs.Save(); settingsDirty = false;
        }
        public static void RefreshSettings()
        {
            ReadSettings();
            // No scene creation or Resources.Load from a non-playing Editor.
            if (instance != null) { instance.ApplyVoiceVolumes(); instance.ApplyLoopMutes(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null; settingsLoaded = false; settingsDirty = false; quitting = false;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap() { Ensure(); }
        private static MiniFarmAudioSystem Ensure()
        {
            if (!Application.isPlaying || quitting) return null;
            if (instance != null) return instance;
            // Covers Play Mode without domain/scene reload, without adding duplicates.
            MiniFarmAudioSystem existing = FindFirstObjectByType<MiniFarmAudioSystem>();
            if (existing != null) { instance = existing; existing.Initialize(); return existing; }
            return new GameObject(RuntimeObjectName).AddComponent<MiniFarmAudioSystem>();
        }
        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            Initialize();
        }
        private void Initialize()
        {
            // Static fields reset even when Enter Play Mode retains scene
            // objects. Rebind a new session without retaining old timestamps,
            // clip handles or subscriptions, and reuse any retained sources.
            DontDestroyOnLoad(gameObject);
            ReadSettings();
            clips.Clear(); lastPlayed.Clear(); missing.Clear();
            sceneName = selectedMusic = ""; activeMusic = 0;
            previousSceneKnown = previousModal = previousPaused = false;
            focused = Application.isFocused;
            random = new System.Random(120226);
            Array.Clear(voiceGains, 0, voiceGains.Length);
            Array.Clear(voiceStarted, 0, voiceStarted.Length);
            Array.Clear(voiceIsUi, 0, voiceIsUi.Length);
            for (int i = 0; i < music.Length; i++) music[i] = CreateSource("Music_" + i, true, true);
            for (int i = 0; i < ambience.Length; i++) ambience[i] = CreateSource("Ambience_" + i, true, false);
            for (int i = 0; i < voices.Length; i++) voices[i] = CreateSource("Voice_" + i, false, i >= 6);
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneLoaded += SceneLoaded;
            SceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }
        private AudioSource CreateSource(string name, bool loop, bool menu)
        {
            Transform retained = transform.Find(name);
            GameObject child = retained != null ? retained.gameObject : new GameObject(name);
            child.transform.SetParent(transform, false);
            AudioSource source = child.GetComponent<AudioSource>();
            if (source == null) source = child.AddComponent<AudioSource>();
            source.Stop(); source.clip = null; source.mute = !focused;
            source.playOnAwake = false; source.loop = loop; source.spatialBlend = 0f;
            source.dopplerLevel = 0f; source.volume = 0f; source.ignoreListenerPause = menu;
            source.priority = menu ? 80 : loop ? 180 : 110;
            return source;
        }
        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (instance != this) return;
            string old = sceneName;
            sceneName = scene.name;
            player = null; pond = null;
            nextBinding = Time.unscaledTime + .10f;
            nextAnimal = Time.unscaledTime + 8f;
            previousModal = false;
            if (previousSceneKnown && old != sceneName &&
                (sceneName == "MainFarm" || sceneName == "FarmHouse" || sceneName == "MainMenu"))
                Play("scene", .40f);
            previousSceneKnown = true;
        }
        private AudioClip Clip(string cue)
        {
            AudioClip clip;
            if (clips.TryGetValue(cue, out clip)) return clip;
            clip = Resources.Load<AudioClip>(Folder + cue);
            clips[cue] = clip;
            if (clip == null && missing.Add(cue))
                Debug.LogWarning("[MiniFarm Audio] Thiếu âm thanh: " + cue);
            return clip;
        }
        public static void PlayUi(bool error = false)
        {
            if (MiniFarmPreferences.UiSound) Play(error ? "ui_error" : "ui_click", .55f);
        }
        public static void NotifyFailure(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (message.StartsWith("Không", StringComparison.Ordinal) ||
                message.StartsWith("Hết", StringComparison.Ordinal) ||
                message.StartsWith("Thiếu", StringComparison.Ordinal) ||
                message.StartsWith("Chưa đủ", StringComparison.Ordinal) ||
                message.StartsWith("Kho đầy", StringComparison.Ordinal)) PlayUi(true);
        }
        public static void Play(string cue, float gain = 1f)
        {
            if (string.IsNullOrEmpty(cue) || !Application.isPlaying || quitting) return;
            MiniFarmAudioSystem audio = Ensure();
            if (audio != null) audio.PlayVoice(cue, gain, 0f);
        }
        private void PlayVoice(string cue, float gain, float pan)
        {
            // footsteps removed at the player's request, including any legacy cue.
            if (cue.StartsWith("foot_", StringComparison.Ordinal)) return;
            bool ui = cue.StartsWith("ui_", StringComparison.Ordinal) || cue == "save" ||
                cue == "scene" || cue == "sleep" || cue == "fish_bite";
            if (!focused || SfxVolume <= .0001f || (!ui && MiniFarmGameMenu.IsPaused)) return;
            if (cue.StartsWith("ui_", StringComparison.Ordinal) && !MiniFarmPreferences.UiSound) return;
            float now = Time.unscaledTime, before;
            float cooldown = cue == "ui_error" ? .5f : cue.StartsWith("ui_", StringComparison.Ordinal) ? .06f : .075f;
            if (lastPlayed.TryGetValue(cue, out before) && now - before < cooldown) return;
            AudioClip clip = Clip(cue);
            if (clip == null) return;
            int start = ui ? 6 : 0, end = ui ? voices.Length : 6;
            int selected = start;
            for (int i = start; i < end; i++)
            {
                if (!voices[i].isPlaying) { selected = i; break; }
                if (voiceStarted[i] < voiceStarted[selected]) selected = i;
            }
            AudioSource source = voices[selected];
            source.Stop(); source.clip = clip;
            source.panStereo = Mathf.Clamp(pan, -.4f, .4f);
            bool vary = cue == "dig" || cue == "chop" || cue == "rock";
            source.pitch = vary ? .96f + (float)random.NextDouble() * .08f : 1f;
            voiceGains[selected] = Mathf.Clamp01(gain) * .64f;
            source.volume = voiceGains[selected] * SfxVolume;
            source.mute = false; // Guards above already checked focus and this cue's settings.
            voiceIsUi[selected] = ui; voiceStarted[selected] = now;
            source.ignoreListenerPause = ui;
            lastPlayed[cue] = now;
            source.Play();
        }
        private void Update()
        {
            if (instance != this) return;
            if (settingsDirty && Time.realtimeSinceStartup >= saveSettingsAt) FlushSettings();
            float dt = Mathf.Min(.10f, Time.unscaledDeltaTime);
            bool farm = sceneName == "MainFarm", house = sceneName == "FarmHouse";
            bool paused = MiniFarmGameMenu.IsPaused;
            bool night = (farm || house) && MiniFarmAtmosphere.TimeOfDayLabel == "Buổi tối";
            string desiredMusic = sceneName == "MainMenu" ? "music_menu" :
                farm || house ? (night ? "music_night" : "music_day") : "";
            UpdateMusic(desiredMusic, house ? .78f : 1f, paused, dt);
            bool rain = farm && MiniFarmAtmosphere.IsRainy;
            UpdateLoop(ambience[0], "ambient_rain", rain ? .48f : 0f, paused, dt);
            UpdateLoop(ambience[1], "ambient_birds", farm && !rain && !night ? .24f : 0f, paused, dt);
            UpdateLoop(ambience[2], "ambient_crickets", farm && !rain && night ? .25f : 0f, paused, dt);
            float water = 0f;
            if (farm && player != null && pond != null)
                water = .25f * Mathf.Clamp01(1f - Vector2.Distance(player.transform.position,
                    pond.bounds.ClosestPoint(player.transform.position)) / 6f);
            UpdateLoop(ambience[3], "ambient_water", water, paused, dt);
            if (Time.unscaledTime >= nextBinding && (farm || house))
            {
                if (player == null) player = FindFirstObjectByType<MiniFarmPlayerController>();
                if (farm && pond == null)
                {
                    GameObject lake = GameObject.Find("Pond_Visual_VectoRaith");
                    if (lake != null) pond = lake.GetComponent<SpriteRenderer>();
                }
                nextBinding = Time.unscaledTime + 3f;
            }
            bool modal = paused || MiniFarmExpansionSystem.IsUIBlocking || MiniFarmDecorationSystem.InputModal ||
                (MiniFarmFarmGameplay.Instance != null && MiniFarmFarmGameplay.Instance.IsModalOpen);
            if (modal != previousModal)
            {
                // Keyboard panels need feedback; a mouse button that just
                // played its click already has feedback for the same action.
                float clickAt;
                bool recentClick = lastPlayed.TryGetValue("ui_click", out clickAt) &&
                    Time.unscaledTime - clickAt < .12f;
                if ((farm || house) && !recentClick) Play(modal ? "ui_open" : "ui_close", .40f);
                previousModal = modal;
            }
            if (paused && !previousPaused)
                for (int i = 0; i < voices.Length; i++) if (!voiceIsUi[i]) voices[i].Stop();
            previousPaused = paused;
            ApplyVoiceVolumes();
            if (farm && !modal && !paused && focused && Time.unscaledTime >= nextAnimal)
                PlayNearbyAnimal();
        }
        private void UpdateMusic(string desired, float sceneGain, bool paused, float dt)
        {
            if (desired != selectedMusic)
            {
                selectedMusic = desired;
                activeMusic = 1 - activeMusic;
                AudioSource source = music[activeMusic];
                source.Stop(); source.volume = 0f;
                source.clip = string.IsNullOrEmpty(desired) ? null : Clip(desired);
                if (source.clip != null) source.Play();
            }
            for (int i = 0; i < music.Length; i++)
            {
                AudioSource source = music[i];
                float target = i == activeMusic && !string.IsNullOrEmpty(selectedMusic) ?
                    MusicVolume * sceneGain * (paused ? .38f : 1f) : 0f;
                source.volume = Mathf.MoveTowards(source.volume, target, dt * .40f);
                source.mute = !focused || MusicVolume <= .0001f;
                if (i != activeMusic && source.volume < .0001f && source.clip != null)
                { source.Stop(); source.clip = null; }
            }
        }
        private void UpdateLoop(AudioSource source, string cue, float level, bool paused, float dt)
        {
            float target = paused ? 0f : level * AmbientVolume;
            if (target > .0001f && source.clip == null)
            {
                source.clip = Clip(cue);
                if (source.clip != null) source.Play();
            }
            source.volume = Mathf.MoveTowards(source.volume, target, dt * .24f);
            source.mute = !focused || AmbientVolume <= .0001f;
            if (target <= .0001f && source.volume <= .0001f && source.clip != null)
            { source.Stop(); source.clip = null; }
        }
        private void ApplyVoiceVolumes()
        {
            for (int i = 0; i < voices.Length; i++)
                if (voices[i] != null)
                {
                    voices[i].volume = voiceGains[i] * SfxVolume;
                    bool uiCue = voices[i].clip != null &&
                        voices[i].clip.name.StartsWith("ui_", StringComparison.Ordinal);
                    voices[i].mute = !focused || SfxVolume <= .0001f ||
                        (uiCue && !MiniFarmPreferences.UiSound);
                }
        }
        private void ApplyLoopMutes()
        {
            foreach (AudioSource source in music)
                if (source != null) source.mute = !focused || MusicVolume <= .0001f;
            foreach (AudioSource source in ambience)
                if (source != null) source.mute = !focused || AmbientVolume <= .0001f;
        }
        private void PlayNearbyAnimal()
        {
            nextAnimal = Time.unscaledTime + 8f + (float)random.NextDouble() * 9f;
            if (player == null) return;
            Vector2 position; int kind;
            int preferred = random.Next(0, 2) == 0 ? 1 : 2;
            if (!MiniFarmAnimalWander.TryFindNearbySoundSource(player.transform.position, 7f,
                preferred, out position, out kind)) return;
            float distance = Vector2.Distance(position, player.transform.position);
            float gain = .48f * Mathf.Clamp01(1f - distance / 8f);
            PlayVoice(kind == 2 ? "cow" : "chicken", gain,
                (position.x - player.transform.position.x) * .06f);
        }
        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            ApplyVoiceVolumes();
            ApplyLoopMutes();
        }
        private void OnApplicationPause(bool paused) { if (paused) FlushSettings(); }
        private void OnApplicationQuit() { quitting = true; FlushSettings(); }
        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            if (instance == this) { FlushSettings(); instance = null; }
            // Sources are owned children. Loaded resources are Unity-owned assets.
            clips.Clear(); lastPlayed.Clear(); missing.Clear();
        }
        public static string DiagnosticSummary()
        {
            ReadSettings();
            return "Audio runtime: " + (instance != null ? "ĐANG CHẠY" : "CHƯA KHỞI TẠO") +
                "\nNhạc / Môi trường / Hiệu ứng: " + Mathf.RoundToInt(MusicVolume * 100f) + "% / " +
                Mathf.RoundToInt(AmbientVolume * 100f) + "% / " + Mathf.RoundToInt(SfxVolume * 100f) + "%" +
                "\nBước chân: ĐÃ TẮT" +
                "\nAudioSource tối đa: " + MaximumAudioSources +
                "\nNhạc: " + (instance != null ? instance.selectedMusic : "—") +
                "\nClip thiếu: " + (instance != null ? instance.missing.Count : 0);
        }
    }
}
