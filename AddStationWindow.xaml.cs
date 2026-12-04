using System.Windows;
using System.Windows.Input;
using MessageBox = System.Windows.MessageBox;
namespace RadioTray;
public partial class AddStationWindow : Window
{
    public string StationName=>NameBox.Text.Trim(); public string StationUrl=>UrlBox.Text.Trim();
    public AddStationWindow(){InitializeComponent();}
    private void HeaderDrag(object sender, MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed){try{DragMove();}catch(InvalidOperationException){}}}
    private void WindowCloseClick(object sender,RoutedEventArgs e)=>DialogResult=false;
    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (StationName.Length == 0)
        {
            MessageBox.Show("Введите название станции или плейлиста.");
            return;
        }

        if (YouTubePlaylistLink.TryGetPlaylistId(StationUrl, out _) ||
            (Uri.TryCreate(StationUrl, UriKind.Absolute, out var uri) &&
             (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
             !YouTubePlaylistLink.IsYouTubeUrl(StationUrl)))
        {
            DialogResult = true;
            return;
        }

        MessageBox.Show("Укажите ссылку на HTTP(S)-поток радио или YouTube-плейлист со ссылкой list=. Одиночные видео не поддерживаются.");
    }
    private void CancelClick(object sender,RoutedEventArgs e)=>DialogResult=false;
}
