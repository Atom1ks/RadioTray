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
        SetNavigationButtonState(LibraryNavigationButton, section == SidebarSection.Library || section == SidebarSection.Catalog);
        SetNavigationButtonState(YouTubePlaylistsNavigationButton, section == SidebarSection.YouTubePlaylists);
    }

    private void SetNavigationButtonState(System.Windows.Controls.Button button, bool isSelected)
    {
        if (isSelected)
            button.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "NavigationSelected");
        else
            button.Background = System.Windows.Media.Brushes.Transparent;
        button.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, isSelected ? "Accent" : "MainText");
    }

    public void SetJoinedSide(bool isOnLeft)
    {
        SidebarBorder.Margin = new Thickness(4);
        SidebarBorder.CornerRadius = isOnLeft ? new CornerRadius(16, 0, 0, 16) : new CornerRadius(0, 16, 16, 0);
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