namespace RadioTray;

public sealed class RadioPreferences
{
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool ResumeLastStation { get; set; }
    public bool HideOnClose { get; set; } = true;
    public int NetworkBufferMs { get; set; } = 1800;
    public string TrayLeftClickAction { get; set; } = "ShowWindow";
    public string TrayRightClickAction { get; set; } = "Menu";
    public string TrayMiddleClickAction { get; set; } = "Menu";
    public int TrayClickSettingsVersion { get; set; } = 2;
    public bool GlobalHotkeysEnabled { get; set; } = true;
    public string PlayPauseHotkey { get; set; } = "Ctrl+Alt+Space";
    public string PreviousStationHotkey { get; set; } = "Ctrl+Alt+Left";
    public string NextStationHotkey { get; set; } = "Ctrl+Alt+Right";
    public string VolumeUpHotkey { get; set; } = "Ctrl+Alt+Up";
    public string VolumeDownHotkey { get; set; } = "Ctrl+Alt+Down";
    public int VolumeStepPercent { get; set; } = 5;
    public int SleepFadeOutSeconds { get; set; }
}
