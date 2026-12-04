using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RadioTray;

public partial class SettingsWindow : Window
{
    public RadioPreferences Preferences { get; private set; } = new();
    private System.Windows.Controls.Button? capturingHotkeyButton;
    private string? previousHotkeyText;
    private CancellationTokenSource? updateCancellation;

    public SettingsWindow(RadioPreferences current)
    {
        InitializeComponent();
        Closed += (_, _) => updateCancellation?.Cancel();
        InstalledVersionText.Text = $"Установленная версия: {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "неизвестно"}";
        StartupBox.IsChecked = current.StartWithWindows;
        MinimizedBox.IsChecked = current.StartMinimized;
        ResumeBox.IsChecked = current.ResumeLastStation;
        HideOnCloseBox.IsChecked = current.HideOnClose;
        GlobalHotkeysBox.IsChecked = current.GlobalHotkeysEnabled;
        BufferBox.SelectedIndex = current.NetworkBufferMs switch { <= 1200 => 0, <= 1800 => 1, <= 4000 => 2, _ => 3 };
        VolumeStepBox.SelectedIndex = current.VolumeStepPercent switch { <= 2 => 0, <= 5 => 1, <= 10 => 2, _ => 3 };
        SleepFadeBox.SelectedIndex = current.SleepFadeOutSeconds switch { <= 0 => 0, <= 5 => 1, <= 10 => 2, <= 20 => 3, _ => 4 };
        SelectAction(TrayLeftClickBox, current.TrayLeftClickAction);
        SelectAction(TrayRightClickBox, current.TrayRightClickAction);
        SelectAction(TrayMiddleClickBox, current.TrayMiddleClickAction);
        PlayPauseHotkeyButton.Content = FormatHotkey(current.PlayPauseHotkey);
        PreviousStationHotkeyButton.Content = FormatHotkey(current.PreviousStationHotkey);
        NextStationHotkeyButton.Content = FormatHotkey(current.NextStationHotkey);
        VolumeUpHotkeyButton.Content = FormatHotkey(current.VolumeUpHotkey);
        VolumeDownHotkeyButton.Content = FormatHotkey(current.VolumeDownHotkey);
        UpdateHotkeyAvailability();
        UpdateOptionAvailability();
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

    private void HeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is System.Windows.Controls.Button) return;
            element = VisualTreeHelper.GetParent(element);
        }
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }

    private void WindowCloseClick(object sender, RoutedEventArgs e) => Close();

    private async void UpdateClick(object sender, RoutedEventArgs e)
    {
        using var cancellation = new CancellationTokenSource();
        updateCancellation = cancellation;
        UpdateButton.IsEnabled = false;
        try
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = "Проверяем наличие новой версии…";
            var release = await AppUpdater.GetLatestReleaseAsync(cancellation.Token);
            if (!AppUpdater.IsNewer(release))
            {
                UpdateStatusText.Text = $"Установлена последняя версия ({AppUpdater.CurrentVersion}).";
                return;
            }

            if (System.Windows.MessageBox.Show(
                    $"Доступна версия {release.Version}. Скачать и запустить установщик?",
                    "Обновление RadioTray",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information) != MessageBoxResult.Yes)
            {
                UpdateStatusText.Text = $"Доступна версия {release.Version}.";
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
            var installerPath = await AppUpdater.DownloadInstallerAsync(release, progress, cancellation.Token);
            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Value = 100;
            UpdateStatusText.Text = "Загрузка завершена. Запускаем установщик…";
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
            if (IsLoaded) UpdateButton.IsEnabled = true;
        }
    }

    private static string FormatBytes(long bytes) => $"{bytes / (1024d * 1024):0.0} МБ";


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
            HotkeySettingsBorder.Background = (System.Windows.Media.Brush)FindResource(enabled ? "Surface" : "Canvas");
    }

    private void UpdateOptionAvailability()
    {
        var enabled = StartupBox?.IsChecked == true;
        if (MinimizedBox != null) MinimizedBox.IsEnabled = enabled;
        if (ResumeBox != null) ResumeBox.IsEnabled = enabled;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (capturingHotkeyButton != null)
        {
            capturingHotkeyButton.Content = previousHotkeyText;
            capturingHotkeyButton = null;
            System.Windows.MessageBox.Show("Сначала нажмите клавишу для выбранного сочетания.", "RadioTray", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var hotkeys = new[] { PlayPauseHotkeyButton, PreviousStationHotkeyButton, NextStationHotkeyButton, VolumeUpHotkeyButton, VolumeDownHotkeyButton }
            .Select(button => button.Content?.ToString()?.Replace(" + ", "+", StringComparison.Ordinal) ?? "")
            .ToArray();
        if (hotkeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != hotkeys.Length)
        {
            System.Windows.MessageBox.Show("Назначьте для каждой команды уникальное сочетание клавиш.", "RadioTray", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var buffer = (BufferBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var volumeStep = (VolumeStepBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var sleepFadeOut = (SleepFadeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        Preferences = new RadioPreferences
        {
            StartWithWindows = StartupBox.IsChecked == true,
            StartMinimized = MinimizedBox.IsChecked == true,
            ResumeLastStation = ResumeBox.IsChecked == true,
            HideOnClose = HideOnCloseBox.IsChecked == true,
            GlobalHotkeysEnabled = GlobalHotkeysBox.IsChecked == true,
            PlayPauseHotkey = hotkeys[0],
            PreviousStationHotkey = hotkeys[1],
            NextStationHotkey = hotkeys[2],
            VolumeUpHotkey = hotkeys[3],
            VolumeDownHotkey = hotkeys[4],
            NetworkBufferMs = int.TryParse(buffer, out var value) ? value : 1800,
            VolumeStepPercent = int.TryParse(volumeStep, out var step) ? step : 5,
            SleepFadeOutSeconds = int.TryParse(sleepFadeOut, out var fade) ? fade : 0,
            TrayLeftClickAction = (TrayLeftClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ShowWindow",
            TrayRightClickAction = (TrayRightClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Menu",
            TrayMiddleClickAction = (TrayMiddleClickBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Menu",
            TrayClickSettingsVersion = 2
        };
        DialogResult = true;
    }

    private void CancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
