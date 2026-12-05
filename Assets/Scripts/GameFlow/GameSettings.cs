using System.Collections.Generic;
using UnityEngine;

// The player's settings, kept on this computer. Changed from the Settings screen (title screen and Esc menu).
public static class GameSettings
{
    private const string Prefix = "Takeover.Settings.";
    public const float MinSensitivity = 0.2f, MaxSensitivity = 3f, MinFov = 55f, MaxFov = 100f;

    private static bool loaded;
    private static float sensitivity = 1f, fov = 60f, volume = 1f;
    private static bool invertY, guideArrow = true, vSync = true;
    private static int quality = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => loaded = false;

    // Applied once when the game starts (not in a windowless test copy).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ApplyAtStart()
    {
        Load();
        AudioListener.volume = volume;
        if (Application.isBatchMode) return;
        QualitySettings.vSyncCount = vSync ? 1 : 0;
        if (quality >= 0 && quality < QualitySettings.names.Length && quality != QualitySettings.GetQualityLevel())
            QualitySettings.SetQualityLevel(quality, true);
    }

    // Reads the saved settings the first time they are needed.
    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "Sensitivity", 1f), MinSensitivity, MaxSensitivity);
        fov = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "Fov", 60f), MinFov, MaxFov);
        volume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "Volume", 1f));
        invertY = PlayerPrefs.GetInt(Prefix + "InvertY", 0) != 0;
        guideArrow = PlayerPrefs.GetInt(Prefix + "GuideArrow", 1) != 0;
        vSync = PlayerPrefs.GetInt(Prefix + "VSync", 1) != 0;
        quality = PlayerPrefs.GetInt(Prefix + "Quality", -1);
    }

    // Saves a number.
    private static void Save(string key, float value) { PlayerPrefs.SetFloat(Prefix + key, value); PlayerPrefs.Save(); }
    // Saves an on/off choice.
    private static void Save(string key, bool value) { PlayerPrefs.SetInt(Prefix + key, value ? 1 : 0); PlayerPrefs.Save(); }

    // ---------------- controls ----------------
    // Multiplies the mouse speed (1 = the game's normal speed).
    public static float Sensitivity
    {
        get { Load(); return sensitivity; }
        set { sensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity); Save("Sensitivity", sensitivity); }
    }
    public static bool InvertY
    {
        get { Load(); return invertY; }
        set { invertY = value; Save("InvertY", value); }
    }
    // +1, or -1 with "invert look" on: multiply the mouse's up/down by this.
    public static float LookY => InvertY ? -1f : 1f;
    public static float Fov
    {
        get { Load(); return fov; }
        set { fov = Mathf.Clamp(value, MinFov, MaxFov); Save("Fov", fov); }
    }
    public static bool GuideArrow
    {
        get { Load(); return guideArrow; }
        set { guideArrow = value; Save("GuideArrow", value); }
    }

    // ---------------- sound ----------------
    public static float Volume
    {
        get { Load(); return volume; }
        set { volume = Mathf.Clamp01(value); AudioListener.volume = volume; Save("Volume", volume); }
    }

    // Voice chat only runs during a game, so outside one these are read from and written to the saved values.
    public static bool VoiceEnabled
    {
        get => GameVoiceChat.Instance != null ? GameVoiceChat.Instance.VoiceEnabled : PlayerPrefs.GetInt("Takeover.Voice.Enabled", 1) != 0;
        set
        {
            if (GameVoiceChat.Instance != null) GameVoiceChat.Instance.SetVoiceEnabled(value);
            else { PlayerPrefs.SetInt("Takeover.Voice.Enabled", value ? 1 : 0); PlayerPrefs.Save(); }
        }
    }
    public static bool NoiseSuppression
    {
        get => GameVoiceChat.Instance != null ? GameVoiceChat.Instance.NoiseSuppression : PlayerPrefs.GetInt("Takeover.Voice.Suppression", 1) != 0;
        set
        {
            if (GameVoiceChat.Instance != null) GameVoiceChat.Instance.SetNoiseSuppression(value);
            else { PlayerPrefs.SetInt("Takeover.Voice.Suppression", value ? 1 : 0); PlayerPrefs.Save(); }
        }
    }
    // "" = the system's default microphone.
    public static string Microphone
    {
        get => GameVoiceChat.Instance != null ? GameVoiceChat.Instance.SelectedDevice : PlayerPrefs.GetString("Takeover.Voice.Microphone", "");
        set
        {
            if (GameVoiceChat.Instance != null) GameVoiceChat.Instance.SelectMicrophone(value);
            else { PlayerPrefs.SetString("Takeover.Voice.Microphone", value ?? ""); PlayerPrefs.Save(); }
        }
    }

    // ---------------- picture ----------------
    public static bool Fullscreen
    {
        get => Screen.fullScreenMode != FullScreenMode.Windowed;
        set
        {
            if (value)
            {
                var native = Screen.currentResolution;
                Screen.SetResolution(native.width, native.height, FullScreenMode.FullScreenWindow);
            }
            else Screen.SetResolution(Mathf.Min(1600, Screen.currentResolution.width - 160), Mathf.Min(900, Screen.currentResolution.height - 140), FullScreenMode.Windowed);
        }
    }

    // Window sizes this screen offers (each size once), smallest first.
    public static List<Vector2Int> Resolutions()
    {
        var list = new List<Vector2Int>();
        foreach (var resolution in Screen.resolutions)
        {
            var size = new Vector2Int(resolution.width, resolution.height);
            if (size.x >= 1024 && !list.Contains(size)) list.Add(size);
        }
        var now = new Vector2Int(Screen.width, Screen.height);
        if (!list.Contains(now)) list.Add(now);
        list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        return list;
    }

    public static void SetResolution(Vector2Int size) => Screen.SetResolution(size.x, size.y, Screen.fullScreenMode);

    public static bool VSync
    {
        get { Load(); return vSync; }
        set { vSync = value; QualitySettings.vSyncCount = value ? 1 : 0; Save("VSync", value); }
    }

    public static int Quality
    {
        get => QualitySettings.GetQualityLevel();
        set
        {
            int level = Mathf.Clamp(value, 0, QualitySettings.names.Length - 1);
            QualitySettings.SetQualityLevel(level, true);
            QualitySettings.vSyncCount = VSync ? 1 : 0;      // a quality level brings its own v-sync setting
            quality = level;
            PlayerPrefs.SetInt(Prefix + "Quality", level); PlayerPrefs.Save();
        }
    }
}
