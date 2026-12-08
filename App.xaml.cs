using System.Windows.Media;

namespace RadioTray;

public partial class App : System.Windows.Application
{
    public const string DefaultTheme = "Mint";
    private const string SingleInstanceMutexName = "Local\\RadioTray.SingleInstance";
    private static readonly string[] ThemeColorKeys =
    {
        "CanvasColor", "SurfaceColor", "RaisedColor", "TextColor", "MutedColor", "AccentColor",
        "NavigationSelectedColor", "BorderColor", "ControlBorderColor", "ButtonHoverColor", "ButtonPressedColor",
        "AccentHoverColor", "AccentPressedColor", "DangerHoverColor", "DangerPressedColor", "AccentContrastColor"
    };
    private static readonly string[] ThemeBrushKeys =
    {
        "Canvas", "Surface", "Raised", "MainText", "Muted", "Accent", "NavigationSelected", "Border",
        "ControlBorder", "ButtonHover", "ButtonPressed", "AccentHover", "AccentPressed", "DangerHover",
        "DangerPressed", "AccentContrast"
    };
    private static readonly Dictionary<string, string[]> ThemePalettes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mint"] = new[]
        {
            "#101216", "#191C23", "#222630", "#F4F6F8", "#9198A5", "#8DE2C1", "#263B36", "#39424D",
            "#303540", "#36584B", "#284237", "#B4F4D5", "#62C99B", "#C42B1C", "#9E2015", "#10221D"
        },
        ["Ocean"] = new[]
        {
            "#101827", "#182235", "#22314A", "#F2F7FC", "#9EACC1", "#59BDEA", "#203D5B", "#354965",
            "#2B3D55", "#315A7D", "#244664", "#A5E2FA", "#389BC9", "#C42B1C", "#9E2015", "#0E2638"
        },
        ["Light"] = new[]
        {
            "#F2F4F7", "#FFFFFF", "#E7EBF0", "#18222D", "#667383", "#138776", "#DCECE8", "#D0D8E0",
            "#D5DCE4", "#CDE5DF", "#B6D7CF", "#41A998", "#0F6E60", "#C42B1C", "#9E2015", "#F7FFFC"
        },
        ["Amber"] = new[]
        {
            "#151311", "#211C18", "#2D241D", "#FFF5E8", "#B7A58F", "#FFB454", "#49331F", "#60452B",
            "#49382A", "#5A3D22", "#402A18", "#FFD08A", "#E3932E", "#C42B1C", "#9E2015", "#2B1A08"
        }
    };
    private Mutex? instanceMutex;

    public static void ApplyTheme(string? theme)
    {
        if (Current is not App app) return;
        if (!ThemePalettes.TryGetValue(theme ?? DefaultTheme, out var colors))
            colors = ThemePalettes[DefaultTheme];

        var converter = new System.Windows.Media.ColorConverter();
        for (var index = 0; index < ThemeColorKeys.Length; index++)
        {
            var color = (System.Windows.Media.Color)converter.ConvertFromInvariantString(colors[index])!;
            app.Resources[ThemeColorKeys[index]] = color;
            if (app.Resources[ThemeBrushKeys[index]] is SolidColorBrush brush)
            {
                if (brush.IsFrozen)
                    app.Resources[ThemeBrushKeys[index]] = new SolidColorBrush(color);
                else
                    brush.Color = color;
            }
        }
    }

    static App()
    {
        Environment.SetEnvironmentVariable("SLAVA_UKRAINI", "1", EnvironmentVariableTarget.Process);
    }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Controls.Primitives.ButtonBase),
            System.Windows.Controls.ToolTipService.ToolTipOpeningEvent,
            new System.Windows.RoutedEventHandler((_, args) => args.Handled = true),
            true);

        if (e.Args.Length == 3 && e.Args[0] == "--install-update" &&
            int.TryParse(e.Args[2], out var parentProcessId))
        {
            base.OnStartup(e);
            MainWindow = new UpdateProgressWindow(e.Args[1], parentProcessId);
            MainWindow.Show();
            return;
        }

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
