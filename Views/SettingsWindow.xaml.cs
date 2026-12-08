using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RadioTray;

public partial class SettingsWindow : Window
{
    public RadioPreferences Preferences { get; private set; } = new();
    private System.Windows.Controls.Button? capturingHotkeyButton;
    private string? previousHotkeyText;
    private CancellationTokenSource? updateCancellation;
    private AppRelease? pendingUpdateRelease;
    private readonly List<AudioEqualizerProfile> customAudioProfiles;
    private readonly List<Slider> audioBandSliders = new();
    private bool loadingAudioProfile;
    private readonly string? originalTheme;
    private string selectedTheme = App.DefaultTheme;

    public SettingsWindow(RadioPreferences current)
    {
        InitializeComponent();
        BerryThemeOption.Visibility = Visibility.Collapsed;
        originalTheme = current.Theme;
        Closed += (_, _) =>
        {
            updateCancellation?.Cancel();
            if (DialogResult != true)
                App.ApplyTheme(originalTheme);
        };
        Loaded += async (_, _) => await ShowStartupUpdateCheckAsync();
        customAudioProfiles = (current.CustomAudioProfiles ?? new List<AudioEqualizerProfile>())
            .Select(CloneAudioProfile).ToList();
        InitializeAudioEqualizer(current);
        SelectTheme(current.Theme);
        InstalledVersionText.Text = $"Установленная версия: {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "неизвестно"}";
        StartupBox.IsChecked = current.StartWithWindows;
        MinimizedBox.IsChecked = current.StartMinimized;
        ResumeBox.IsChecked = current.ResumeLastStation;
        HideOnCloseBox.IsChecked = current.HideOnClose;
        GlobalHotkeysBox.IsChecked = current.GlobalHotkeysEnabled;
        BufferBox.SelectedIndex = current.NetworkBufferMs switch { <= 1200 => 0, <= 1800 => 1, <= 4000 => 2, _ => 3 };
        VolumeStepBox.SelectedIndex = current.VolumeStepPercent switch { <= 2 => 0, <= 5 => 1, <= 10 => 2, _ => 3 };
        SelectAction(TrayLeftClickBox, current.TrayLeftClickAction);
        SelectAction(TrayRightClickBox, current.TrayRightClickAction);
        SelectAction(TrayMiddleClickBox, current.TrayMiddleClickAction);
        SelectAction(TrayDoubleClickBox, current.TrayDoubleClickAction);
        PlayPauseHotkeyButton.Content = FormatHotkey(current.PlayPauseHotkey);
        PreviousStationHotkeyButton.Content = FormatHotkey(current.PreviousStationHotkey);
        NextStationHotkeyButton.Content = FormatHotkey(current.NextStationHotkey);
        VolumeUpHotkeyButton.Content = FormatHotkey(current.VolumeUpHotkey);
        VolumeDownHotkeyButton.Content = FormatHotkey(current.VolumeDownHotkey);
        UpdateHotkeyAvailability();
        UpdateOptionAvailability();
    }

    private async Task ShowStartupUpdateCheckAsync()
    {
        UpdateStatusText.Text = "Проверяем наличие новой версии…";
        UpdateButton.IsEnabled = false;
        try
        {
            var result = await AppUpdater.CheckForUpdatesAtStartupAsync();
            if (!IsLoaded) return;

            LatestUpdateText.Text = result.LatestRelease == null
                ? "Последнее обновление: дата недоступна."
                : FormatPublishedAt(result.LatestRelease);

            if (result.Release != null)
            {
                pendingUpdateRelease = result.Release;
                UpdateStatusText.Text = $"Доступна новая версия RadioTray {result.Release.Version}. Скачать и установить её сейчас?";
            }
            else if (result.IsUpToDate)
            {
                UpdateStatusText.Text = $"Установлена последняя версия ({AppUpdater.CurrentVersion}).";
            }
            else
            {
                UpdateStatusText.Text = "Не удалось автоматически проверить обновления. Нажмите кнопку, чтобы повторить проверку.";
            }
        }
        finally
        {
            if (IsLoaded)
            {
                UpdateButton.Content = pendingUpdateRelease == null ? "Проверить обновления" : "Скачать и установить";
                UpdateButton.IsEnabled = true;
            }
        }
    }

    private static string FormatHotkey(string? shortcut) => string.IsNullOrWhiteSpace(shortcut)
        ? "Ctrl + Alt + Space"
        : shortcut.Replace("+", " + ", StringComparison.Ordinal);

    private void HotkeyButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button) return;
        if (capturingHotkeyButton != null)
            capturingHotkeyButton.Content = previousHotkeyText;

        capturingHotkeyButton = button;
        previousHotkeyText = button.Content?.ToString();
        button.Content = "Нажмите сочетание…";
        button.Focus();
    }

    private void HotkeyPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (capturingHotkeyButton == null) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            capturingHotkeyButton.Content = previousHotkeyText;
            capturingHotkeyButton = null;
            e.Handled = true;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) parts.Add("Win");
        if (parts.Count == 0)
        {
            capturingHotkeyButton.Content = "Добавьте Ctrl, Alt, Shift или Win";
            e.Handled = true;
            return;
        }

        if (key == Key.None)
        {
            e.Handled = true;
            return;
        }

        parts.Add(key.ToString());
        capturingHotkeyButton.Content = string.Join(" + ", parts);
        capturingHotkeyButton = null;
        e.Handled = true;
    }

    private static void SelectAction(System.Windows.Controls.ComboBox box, string? action)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag?.ToString() == action) ?? box.Items[0];
    }

    private void InitializeAudioEqualizer(RadioPreferences current)
    {
        AudioPreampSlider.ValueChanged += AudioSettingChanged;
        foreach (var preset in AudioEqualizerProfiles.BuiltIn)
            AudioProfileBox.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset.Id });
        AudioProfileBox.Items.Add(new ComboBoxItem { Content = "Пользовательская настройка", Tag = AudioEqualizerProfiles.ManualId });
        foreach (var profile in customAudioProfiles)
            AudioProfileBox.Items.Add(CreateCustomProfileItem(profile));

        var frequencies = new[] { "60 Гц", "170 Гц", "310 Гц", "600 Гц", "1 кГц", "3 кГц", "6 кГц", "12 кГц", "14 кГц", "16 кГц" };
        for (var index = 0; index < frequencies.Length; index++)
        {
            var valueText = new TextBlock { Text = "0.0 дБ", FontSize = 10, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            valueText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var slider = new Slider { Minimum = -12, Maximum = 12, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0), Tag = valueText };
            slider.ValueChanged += AudioSettingChanged;
            var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(53) });
            var label = new TextBlock { Text = frequencies[index], FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(valueText, 2);
            row.Children.Add(label);
            row.Children.Add(slider);
            row.Children.Add(valueText);
            AudioBandsPanel.Children.Add(row);
            audioBandSliders.Add(slider);
        }

        var profileId = string.IsNullOrWhiteSpace(current.AudioProfileName)
            ? AudioEqualizerProfiles.GetLegacyId(current.AudioProfile)
            : current.AudioProfileName;
        var selected = AudioProfileBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag?.ToString() == profileId)
            ?? AudioProfileBox.Items.OfType<ComboBoxItem>().First(item => item.Tag?.ToString() == AudioEqualizerProfiles.ManualId);
        AudioProfileBox.SelectedItem = selected;
        if (selected.Tag?.ToString() == AudioEqualizerProfiles.ManualId)
            SetEqualizerValues(current.AudioEqualizerPreamp, current.AudioEqualizerGains);
        var selectedProfileId = selected.Tag?.ToString() ?? "";
        AudioProfileNameBox.Text = selectedProfileId.StartsWith("custom:", StringComparison.Ordinal)
            ? customAudioProfiles.FirstOrDefault(profile => profile.Id == selectedProfileId[7..])?.Name ?? ""
            : "";
        UpdateAudioProfileControls();
    }

    private static ComboBoxItem CreateCustomProfileItem(AudioEqualizerProfile profile) => new() { Content = profile.Name, Tag = $"custom:{profile.Id}" };

    private static AudioEqualizerProfile CloneAudioProfile(AudioEqualizerProfile profile) => new()
    {
        Id = string.IsNullOrWhiteSpace(profile.Id) ? Guid.NewGuid().ToString("N") : profile.Id,
        Name = profile.Name ?? "",
        Preamp = profile.Preamp,
        Gains = profile.Gains?.ToArray() ?? new float[10]
    };

    private void AudioProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingAudioProfile || AudioProfileBox.SelectedItem is not ComboBoxItem item) return;
        var id = item.Tag?.ToString() ?? AudioEqualizerProfiles.ManualId;
        if (id.StartsWith("custom:", StringComparison.Ordinal))
        {
            var profile = customAudioProfiles.FirstOrDefault(candidate => candidate.Id == id[7..]);
            if (profile != null) SetEqualizerValues(profile.Preamp, profile.Gains);
            AudioProfileNameBox.Text = profile?.Name ?? "";
        }
        else if (id == AudioEqualizerProfiles.ManualId)
        {
            AudioProfileNameBox.Text = "";
        }
        else if (AudioEqualizerProfiles.Find(id) is { } preset)
        {
            SetEqualizerValues(preset.Preamp, preset.Gains);
            AudioProfileNameBox.Text = "";
        }
        UpdateAudioProfileControls();
    }

    private void SetEqualizerValues(float preamp, float[]? gains)
    {
        loadingAudioProfile = true;
        AudioPreampSlider.Value = Math.Clamp(float.IsFinite(preamp) ? preamp : 0, -12, 0);
        for (var index = 0; index < audioBandSliders.Count; index++)
        {
            var gain = gains != null && index < gains.Length ? gains[index] : 0;
            audioBandSliders[index].Value = Math.Clamp(float.IsFinite(gain) ? gain : 0, -12, 12);
        }
        UpdateEqualizerValueLabels();
        loadingAudioProfile = false;
    }

    private void AudioSettingChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateEqualizerValueLabels();
        if (loadingAudioProfile) return;
        var profileName = AudioProfileNameBox.Text;
        var manual = AudioProfileBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag?.ToString() == AudioEqualizerProfiles.ManualId);
        if (manual != null)
        {
            AudioProfileBox.SelectedItem = manual;
            AudioProfileNameBox.Text = profileName;
        }
    }

    private void UpdateEqualizerValueLabels()
    {
        if (AudioPreampValue != null) AudioPreampValue.Text = $"{AudioPreampSlider.Value:+0.0;-0.0;0.0} дБ";
        foreach (var slider in audioBandSliders)
            if (slider.Tag is TextBlock valueText)
                valueText.Text = $"{slider.Value:+0.0;-0.0;0.0} дБ";
    }

    private void UpdateAudioProfileControls()
    {
        var id = (AudioProfileBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        RemoveAudioProfileButton.IsEnabled = id.StartsWith("custom:", StringComparison.Ordinal);
    }

    private void SaveAudioProfileClick(object sender, RoutedEventArgs e)
    {
        var name = AudioProfileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            AudioProfileNotification.Visibility = Visibility.Visible;
            AudioProfileNotificationButton.Focus();
            return;
        }

        var selectedId = (AudioProfileBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        var preamp = (float)AudioPreampSlider.Value;
        var gains = audioBandSliders.Select(slider => (float)slider.Value).ToArray();
        var existing = selectedId.StartsWith("custom:", StringComparison.Ordinal)
            ? customAudioProfiles.FirstOrDefault(profile => profile.Id == selectedId[7..])
            : null;
        existing ??= customAudioProfiles.FirstOrDefault(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = new AudioEqualizerProfile { Name = name, Preamp = preamp, Gains = gains };
            customAudioProfiles.Add(existing);
            var item = CreateCustomProfileItem(existing);
            AudioProfileBox.Items.Add(item);
            AudioProfileBox.SelectedItem = item;
        }
        else
        {
            existing.Name = name;
            existing.Preamp = preamp;
            existing.Gains = gains;
            var item = AudioProfileBox.Items.OfType<ComboBoxItem>().FirstOrDefault(candidate => candidate.Tag?.ToString() == $"custom:{existing.Id}");
            if (item != null)
            {
                item.Content = name;
                AudioProfileBox.SelectedItem = item;
            }
        }
        existing.Preamp = preamp;
        existing.Gains = gains;
        AudioProfileNameBox.Text = name;
        UpdateAudioProfileControls();
    }

    private void DismissAudioProfileNotificationClick(object sender, RoutedEventArgs e)
    {
        AudioProfileNotification.Visibility = Visibility.Collapsed;
        AudioProfileNameBox.Focus();
    }

    private void RemoveAudioProfileClick(object sender, RoutedEventArgs e)
    {
        var id = (AudioProfileBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (id == null || !id.StartsWith("custom:", StringComparison.Ordinal)) return;
        var profileId = id[7..];
        customAudioProfiles.RemoveAll(profile => profile.Id == profileId);
        var item = AudioProfileBox.Items.OfType<ComboBoxItem>().FirstOrDefault(candidate => candidate.Tag?.ToString() == id);
        if (item != null) AudioProfileBox.Items.Remove(item);
        AudioProfileBox.SelectedItem = AudioProfileBox.Items.OfType<ComboBoxItem>().First(candidate => candidate.Tag?.ToString() == AudioEqualizerProfiles.ManualId);
    }

    private void HeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is System.Windows.Controls.Button) return;
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }

    private void WindowCloseClick(object sender, RoutedEventArgs e) => Close();

    private async void UpdateClick(object sender, RoutedEventArgs e)
    {
        var releaseToInstall = pendingUpdateRelease;
        using var cancellation = new CancellationTokenSource();
        updateCancellation = cancellation;
        UpdateButton.IsEnabled = false;
        try
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            if (releaseToInstall == null)
            {
                UpdateStatusText.Text = "Проверяем наличие новой версии…";
                var release = await AppUpdater.GetLatestReleaseAsync(cancellation.Token);
                LatestUpdateText.Text = FormatPublishedAt(release);
                if (!AppUpdater.IsNewer(release))
                {
                    UpdateStatusText.Text = $"Установлена последняя версия ({AppUpdater.CurrentVersion}).";
                    return;
                }

                pendingUpdateRelease = release;
                UpdateStatusText.Text = $"Доступна новая версия RadioTray {release.Version}. Скачать и установить её сейчас?";
                return;
            }

            UpdateStatusText.Text = "Скачиваем установщик…";
            UpdateProgressBar.Value = 0;
            UpdateProgressBar.IsIndeterminate = true;
            UpdateProgressBar.Visibility = Visibility.Visible;
            var progress = new Progress<InstallerDownloadProgress>(download =>
            {
                if (!IsLoaded) return;
                if (download.TotalBytes is > 0)
                {
                    var percentage = Math.Clamp(download.BytesReceived * 100d / download.TotalBytes.Value, 0, 100);
                    UpdateProgressBar.IsIndeterminate = false;
                    UpdateProgressBar.Value = percentage;
                    UpdateStatusText.Text = $"Скачивание: {percentage:0}% ({FormatBytes(download.BytesReceived)} из {FormatBytes(download.TotalBytes.Value)})";
                }
                else
                {
                    UpdateProgressBar.IsIndeterminate = true;
                    UpdateStatusText.Text = $"Скачивание: {FormatBytes(download.BytesReceived)}";
                }
            });
            var installerPath = await AppUpdater.DownloadInstallerAsync(releaseToInstall, progress, cancellation.Token);
            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Value = 100;
            UpdateStatusText.Text = "Загрузка завершена. RadioTray закроется; ход установки будет показан в отдельном окне. После установки приложение запустится снова.";
            AppUpdater.StartInstaller(installerPath);
            if (System.Windows.Application.Current.MainWindow is MainWindow mainWindow)
                mainWindow.ExitApplication();
            else
                System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            if (IsLoaded)
            {
                UpdateProgressBar.Visibility = Visibility.Collapsed;
                UpdateStatusText.Text = $"Не удалось обновить приложение: {ex.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(updateCancellation, cancellation)) updateCancellation = null;
            if (IsLoaded)
            {
                UpdateButton.Content = pendingUpdateRelease == null ? "Проверить обновления" : "Скачать и установить";
                UpdateButton.IsEnabled = true;
            }
        }
    }

    private static string FormatBytes(long bytes) => $"{bytes / (1024d * 1024):0.0} МБ";

    private static string FormatPublishedAt(AppRelease release) => release.PublishedAt is { } publishedAt
        ? $"Последнее обновление: {publishedAt.ToLocalTime():dd.MM.yyyy HH:mm}"
        : "Последнее обновление: дата недоступна.";


    private void StartupToggled(object sender, RoutedEventArgs e) => UpdateOptionAvailability();

    private void GlobalHotkeysToggled(object sender, RoutedEventArgs e) => UpdateHotkeyAvailability();

    private void UpdateHotkeyAvailability()
    {
        var enabled = GlobalHotkeysBox?.IsChecked == true;
        if (HotkeyOptionsPanel != null)
        {
            HotkeyOptionsPanel.IsEnabled = enabled;
            HotkeyOptionsPanel.Opacity = enabled ? 1 : 0.45;
        }
        if (HotkeySettingsBorder != null)
            HotkeySettingsBorder.SetResourceReference(Border.BackgroundProperty, enabled ? "Surface" : "Canvas");
    }

    private void UpdateOptionAvailability()
    {
        var enabled = StartupBox?.IsChecked == true;
        if (MinimizedBox != null) MinimizedBox.IsEnabled = enabled;
    }

    private void SelectTheme(string? theme)
    {
        var options = new[] { MintThemeOption, OceanThemeOption, LightThemeOption, AmberThemeOption };
        var selected = options.FirstOrDefault(option => string.Equals(option.Tag?.ToString(), theme, StringComparison.OrdinalIgnoreCase)) ?? MintThemeOption;
        selected.IsChecked = true;
        selectedTheme = selected.Tag?.ToString() ?? App.DefaultTheme;
    }

    private void ThemeOptionChecked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton { Tag: string theme })
        {
            selectedTheme = theme;
            App.ApplyTheme(theme);
        }
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (capturingHotkeyButton != null)
        {
            capturingHotkeyButton.Content = previousHotkeyText;
            capturingHotkeyButton = null;
            AddPlaylistResultWindow.ShowMessage(this, "Сочетание клавиш", "Сначала нажмите клавишу для выбранного сочетания.");
            return;
        }

        var hotkeys = new[] { PlayPauseHotkeyButton, PreviousStationHotkeyButton, NextStationHotkeyButton, VolumeUpHotkeyButton, VolumeDownHotkeyButton }
            .Select(button => button.Content?.ToString()?.Replace(" + ", "+", StringComparison.Ordinal) ?? "")
            .ToArray();
        if (hotkeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != hotkeys.Length)
        {
            AddPlaylistResultWindow.ShowMessage(this, "Сочетания клавиш", "Назначьте для каждой команды уникальное сочетание клавиш.");
            return;
        }

        var buffer = (BufferBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var audioProfile = (AudioProfileBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? AudioEqualizerProfiles.ManualId;
        var volumeStep = (VolumeStepBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        Preferences = new RadioPreferences
        {
            StartWithWindows = StartupBox.IsChecked == true,
            StartMinimized = MinimizedBox.IsChecked == true,
            ResumeLastStation = ResumeBox.IsChecked == true,
            HideOnClose = HideOnCloseBox.IsChecked == true,
            Theme = selectedTheme,
            GlobalHotkeysEnabled = GlobalHotkeysBox.IsChecked == true,
            PlayPauseHotkey = hotkeys[0],
            PreviousStationHotkey = hotkeys[1],
            NextStationHotkey = hotkeys[2],
            VolumeUpHotkey = hotkeys[3],
            VolumeDownHotkey = hotkeys[4],
            NetworkBufferMs = int.TryParse(buffer, out var value) ? value : 1800,
            AudioProfile = AudioEqualizerProfiles.GetLegacyIndex(audioProfile),
            AudioProfileName = audioProfile,
            AudioEqualizerPreamp = (float)AudioPreampSlider.Value,
            AudioEqualizerGains = audioBandSliders.Select(slider => (float)slider.Value).ToArray(),
            CustomAudioProfiles = customAudioProfiles.Select(CloneAudioProfile).ToList(),
            VolumeStepPercent = int.TryParse(volumeStep, out var step) ? step : 5,
            TrayLeftClickAction = (TrayLeftClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "HideWindow",
            TrayRightClickAction = (TrayRightClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Menu",
            TrayMiddleClickAction = (TrayMiddleClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Menu",
            TrayDoubleClickAction = (TrayDoubleClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "HideWindow",
            TrayClickSettingsVersion = 3
        };
        DialogResult = true;
    }

    private void CancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
