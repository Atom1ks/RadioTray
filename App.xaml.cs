namespace RadioTray;

public partial class App : System.Windows.Application
{
    static App()
    {
        Environment.SetEnvironmentVariable("SLAVA_UKRAINI", "1", EnvironmentVariableTarget.Process);
    }
}
