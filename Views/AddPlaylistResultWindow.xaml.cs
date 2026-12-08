using System.Windows;
using System.Windows.Input;

namespace RadioTray;

public partial class AddPlaylistResultWindow : Window
{
    private readonly MessageBoxButton buttons;

    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

    public AddPlaylistResultWindow(string message)
        : this("Результат добавления", message, MessageBoxButton.OK)
    {
    }

    private AddPlaylistResultWindow(string title, string message, MessageBoxButton buttons)
    {
        InitializeComponent();
        this.buttons = buttons;
        TitleText.Text = title;
        ResultText.Text = message;
        if (buttons == MessageBoxButton.YesNo)
        {
            ActionButton.Content = "Да";
            NoButton.Visibility = Visibility.Visible;
        }
    }

    public static MessageBoxResult ShowMessage(Window owner, string title, string message, MessageBoxButton buttons = MessageBoxButton.OK)
    {
        var dialog = new AddPlaylistResultWindow(title, message, buttons) { Owner = owner };
        dialog.ShowDialog();
        return dialog.Result;
    }

    private void HeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseClick(object sender, RoutedEventArgs e)
    {
        Result = buttons == MessageBoxButton.YesNo ? MessageBoxResult.Yes : MessageBoxResult.OK;
        DialogResult = true;
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        Result = MessageBoxResult.No;
        DialogResult = false;
    }
}