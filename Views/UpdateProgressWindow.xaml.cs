using System.Diagnostics;
using System.Windows;

namespace RadioTray;

public partial class UpdateProgressWindow : Window
{
    private readonly string installerPath;
    private readonly int parentProcessId;

    internal UpdateProgressWindow(string installerPath, int parentProcessId)
    {
        this.installerPath = installerPath;
        this.parentProcessId = parentProcessId;
        InitializeComponent();
        Loaded += InstallUpdateAsync;
    }

    private async void InstallUpdateAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            await WaitForProcessExitAsync(parentProcessId);
            StatusText.Text = "Устанавливаем обновление…";
            using var installer = AppUpdater.StartInstaller(installerPath);
            await installer.WaitForExitAsync();
            if (installer.ExitCode != 0)
            {
                ShowError($"Установщик завершился с кодом {installer.ExitCode}.");
                return;
            }

            InstallProgressBar.IsIndeterminate = false;
            InstallProgressBar.Value = 100;
            StatusText.Text = "Обновление установлено. RadioTray запустится снова.";
            await Task.Delay(TimeSpan.FromSeconds(2));
            Close();
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось установить обновление: {ex.Message}");
        }
    }

    private void ShowError(string message)
    {
        InstallProgressBar.Visibility = Visibility.Collapsed;
        StatusText.Text = message;
        CloseButton.Visibility = Visibility.Visible;
    }

    private static async Task WaitForProcessExitAsync(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            await process.WaitForExitAsync();
        }
        catch (ArgumentException)
        {
        }
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}