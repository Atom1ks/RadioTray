using System.Windows;
using System.Windows.Input;
namespace RadioTray;
public partial class AddStationWindow : Window
{
    public string StationName => NameBox.Text.Trim();
    public string StationUrl => GetUrlTokens().FirstOrDefault() ?? string.Empty;
    private readonly bool radioStationOnly;
    public IReadOnlyList<string> YouTubePlaylistUrls => GetUrlTokens()
        .Where(url => YouTubePlaylistLink.TryGetPlaylistId(url, out _))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public AddStationWindow(bool radioStationOnly = false)
    {
        InitializeComponent();
        this.radioStationOnly = radioStationOnly;
        if (!radioStationOnly) return;

        Title = "Добавить радиостанцию";
        HeaderText.Text = "Добавить радиостанцию";
        DescriptionText.Text = "Укажите название и прямую ссылку на интернет-радио.";
        NameLabel.Text = "НАЗВАНИЕ СТАНЦИИ";
        UrlLabel.Text = "ССЫЛКА НА РАДИОПОТОК";
        UrlBox.AcceptsReturn = false;
        UrlBox.TextWrapping = TextWrapping.NoWrap;
        UrlBox.VerticalContentAlignment = VerticalAlignment.Center;
        UrlBox.VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled;
    }

    private string[] GetUrlTokens() => UrlBox.Text
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Select(token => token.Trim().TrimStart('(', '[', '<', '"').TrimEnd('.', ',', ';', ')', ']', '}', '"'))
        .Where(token => token.Length > 0)
        .ToArray();
    private void HeaderDrag(object sender, MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed){try{DragMove();}catch(InvalidOperationException){}}}
    private void AddClick(object sender, RoutedEventArgs e)
    {
        var urlTokens = GetUrlTokens();
        if (radioStationOnly)
        {
            if (urlTokens.Length == 1 && StationName.Length > 0 &&
                Uri.TryCreate(urlTokens[0], UriKind.Absolute, out var stationUri) &&
                (stationUri.Scheme == Uri.UriSchemeHttp || stationUri.Scheme == Uri.UriSchemeHttps) &&
                !YouTubePlaylistLink.IsYouTubeUrl(urlTokens[0]))
            {
                DialogResult = true;
                return;
            }

            AddPlaylistResultWindow.ShowMessage(this, "Проверьте данные", "Укажите название и одну HTTP(S)-ссылку на радиопоток. Ссылки YouTube не поддерживаются.");
            return;
        }

        var playlistUrls = YouTubePlaylistUrls;
        if (urlTokens.Length > 0 && playlistUrls.Count > 0 &&
            urlTokens.All(url => YouTubePlaylistLink.TryGetPlaylistId(url, out _)))
        {
            DialogResult = true;
            return;
        }

        AddPlaylistResultWindow.ShowMessage(this, "Проверьте данные", "Укажите одну или несколько ссылок на YouTube-плейлисты со ссылкой list=. Радиопотоки и одиночные видео не поддерживаются.");
    }
    private void CancelClick(object sender,RoutedEventArgs e)=>DialogResult=false;
}
