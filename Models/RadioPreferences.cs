namespace RadioTray;

public sealed class RadioPreferences
{
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool ResumeLastStation { get; set; } = true;
    public bool HideOnClose { get; set; } = true;
    public int NetworkBufferMs { get; set; } = 1800;
    public string Theme { get; set; } = "Mint";
    public int AudioProfile { get; set; }
    public string AudioProfileName { get; set; } = "";
    public float AudioEqualizerPreamp { get; set; }
    public float[] AudioEqualizerGains { get; set; } = new float[10];
    public List<AudioEqualizerProfile> CustomAudioProfiles { get; set; } = new();
    public string TrayLeftClickAction { get; set; } = "HideWindow";
    public string TrayRightClickAction { get; set; } = "Menu";
    public string TrayMiddleClickAction { get; set; } = "Menu";
    public string TrayDoubleClickAction { get; set; } = "HideWindow";
    public int TrayClickSettingsVersion { get; set; } = 3;
    public bool GlobalHotkeysEnabled { get; set; } = true;
    public string PlayPauseHotkey { get; set; } = "Ctrl+Alt+Space";
    public string PreviousStationHotkey { get; set; } = "Ctrl+Alt+Left";
    public string NextStationHotkey { get; set; } = "Ctrl+Alt+Right";
    public string VolumeUpHotkey { get; set; } = "Ctrl+Alt+Up";
    public string VolumeDownHotkey { get; set; } = "Ctrl+Alt+Down";
    public int VolumeStepPercent { get; set; } = 5;
}

public sealed class AudioEqualizerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public float Preamp { get; set; }
    public float[] Gains { get; set; } = new float[10];
}
