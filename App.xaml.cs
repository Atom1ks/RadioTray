namespace RadioTray;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Local\\RadioTray.SingleInstance";
    private Mutex? instanceMutex;

    static App()
    {
        Environment.SetEnvironmentVariable("SLAVA_UKRAINI", "1", EnvironmentVariableTarget.Process);
    }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        instanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            instanceMutex.Dispose();
            instanceMutex = null;
            Shutdown();
            return;
        }

        base.OnStartup(e);
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        if (instanceMutex != null)
        {
            instanceMutex.ReleaseMutex();
            instanceMutex.Dispose();
            instanceMutex = null;
        }

        base.OnExit(e);
    }
}
