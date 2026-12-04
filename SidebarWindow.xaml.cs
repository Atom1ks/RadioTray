using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RadioTray;

public enum SidebarSection
{
    Library,
    Catalog,
    YouTubePlaylists
}

public partial class SidebarWindow : Window
{
    public event Action<SidebarSection>? SectionSelected;

    public SidebarWindow()
    {
        InitializeComponent();
    }

    public void SetSelectedSection(SidebarSection section)
    {
        SetNavigationButtonState(LibraryNavigationButton, section == SidebarSection.Library);
        SetNavigationButtonState(CatalogNavigationButton, section == SidebarSection.Catalog);
        SetNavigationButtonState(YouTubePlaylistsNavigationButton, section == SidebarSection.YouTubePlaylists);
    }

    private void SetNavigationButtonState(System.Windows.Controls.Button button, bool isSelected)
    {
        button.Background = isSelected ? (System.Windows.Media.Brush)FindResource("NavigationSelected") : System.Windows.Media.Brushes.Transparent;
        button.Foreground = isSelected ? (System.Windows.Media.Brush)FindResource("Accent") : (System.Windows.Media.Brush)FindResource("MainText");
    }

    public void SetJoinedSide(bool isOnLeft)
    {
        SidebarBorder.Margin = new Thickness(4);
        SidebarBorder.CornerRadius = isOnLeft ? new CornerRadius(17, 0, 0, 17) : new CornerRadius(0, 17, 17, 0);
        SidebarBorder.BorderThickness = isOnLeft
            ? new Thickness(1, 1, 0, 1)
            : new Thickness(0, 1, 1, 1);
    }

    public void ShowSidebar()
    {
        if (!IsVisible)
            Show();
    }

    public void HideSidebar(Action? completed = null)
    {
        Hide();
        completed?.Invoke();
    }

    public void HideImmediately() => Hide();

    private void LibraryNavigationClick(object sender, RoutedEventArgs e) => SectionSelected?.Invoke(SidebarSection.Library);

    private void CatalogNavigationClick(object sender, RoutedEventArgs e) => SectionSelected?.Invoke(SidebarSection.Catalog);

    private void YouTubePlaylistsNavigationClick(object sender, RoutedEventArgs e) => SectionSelected?.Invoke(SidebarSection.YouTubePlaylists);

    private void WindowDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed || FindVisualParent<System.Windows.Controls.Button>(e.OriginalSource as DependencyObject) != null) return;
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }

    private static T? FindVisualParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T match) return match;
            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }
}