using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using YoutubeExplode;
using YoutubeExplode.Common;
using YoutubeExplode.Search;
using YoutubeExplode.Videos.Streams;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace RadioTray;

public partial class MainWindow : Window
{
    private static readonly HttpClient DirectoryHttp = CreateDirectoryClient();
    private static readonly HttpClient MetadataHttp = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly HttpClient StationHealthHttp = CreateStationHealthClient();
    private static readonly string[] ApiFallbacks = ["de1.api.radio-browser.info", "de2.api.radio-browser.info", "nl1.api.radio-browser.info"];
    private static readonly string[] PreferredTrackTitleKeys = ["songtitle", "song_title", "currenttrack", "current_track", "currenttracktitle", "current_track_title", "currentsong", "current_song", "nowplaying", "now_playing", "currentlyplaying", "currently_playing", "yp_currently_playing"];
    private static readonly string[] FallbackTrackTitleKeys = ["tracktitle", "track_title", "trackname", "track_name", "songname", "song_name", "song", "track", "title"];
    private static readonly string[] SpecificTrackTitleKeys = PreferredTrackTitleKeys
        .Concat(FallbackTrackTitleKeys)
        .Where(key => key is not ("title" or "track" or "song"))
        .ToArray();
    private static readonly HashSet<string> NormalizedTrackTitleKeys = SpecificTrackTitleKeys
        .Select(NormalizeTrackTitleKey)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex HtmlTagPattern = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespacePattern = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex StreamIdentifierPattern = new(
        @"^(?:rt|http|https|feed|stream|mount)[-_\/].*(?:mp3|aac|ogg|opus)?[-_]?(?:\d{2,4}|128|320)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex WebAddressPattern = new(
        @"^(?:https?://)?(?:www\.)?[\p{L}\d-]+(?:\.[\p{L}\d-]+)+(?:\:\d+)?(?:/[\p{L}\d./?&=%_-]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex PlaceholderTrackPattern = new(
        @"^(?:unknown|untitled|live stream|now playing|no information|неизвестно|без названия)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex StationAudioFormatPattern = new(
        @"(?:aacp?|mp3|m3u8?|ogg|opus|flac|wma|m4a|wav)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex StationBitratePattern = new(
        @"(?:64|96|128|160|192|256|320)\s*(?:kbps|kbit)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex MountAudioFormatPattern = new(
        @"\.(?:aacp?|mp3|ogg|opus|m3u8?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex MountBitratePattern = new(
        @"(?:64|96|128|160|192|256|320)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex MetaTagPattern = new(
        @"<meta\b[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex JsonLdScriptPattern = new(
        @"<script\b(?=[^>]*\btype\s*=\s*(['""]?)application/ld\+json\1)[^>]*>(?<json>.*?)</script>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex VisibleTrackPattern = new(
        @"(?:now\s*playing|currently\s*playing|current\s*track|сейчас\s*играет)\s*[:\-–]\s*(?<title>[^<\r\n]{2,200})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex HtmlNameAttributePattern = new(
        @"\bname\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)')",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex HtmlPropertyAttributePattern = new(
        @"\bproperty\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)')",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex HtmlItempropAttributePattern = new(
        @"\bitemprop\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)')",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex HtmlContentAttributePattern = new(
        @"\bcontent\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)')",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex StreamTitlePattern = new(
        "StreamTitle\\s*=\\s*(?:(['\"])(.*?)\\1|([^;]*))",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex IcecastMountSectionPattern = new(
        @"Mount\s*Point\s*:?\s*(?<mount>/[^\s|]+)(?<section>.*?)(?=Mount\s*Point\s*:|$)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex IcecastCurrentSongPattern = new(
        @"Current\s*Song\s*:\s*\|?\s*(?<title>.*?)(?=\s*\|\s*(?:Stream\s+Title|Stream\s+Description|Content\s+Type|Mount\s+Start|Peak\s+Listeners|Stream\s+Genre|Stream\s+URL)\s*:|\s+Mount\s+Point\s*:|$)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex TrackTitlePropertyPattern = new(
        BuildTrackTitlePropertyPattern(),
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly HashSet<string> StreamFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".aac", ".aacp", ".mp3", ".m3u", ".m3u8", ".pls", ".ogg", ".opus", ".flac", ".wma", ".m4a", ".wav"
    };
    private static readonly SemaphoreSlim DfmStationDirectorySemaphore = new(1, 1);
    private static readonly SemaphoreSlim YouTubePlaylistThumbnailLoadLimit = new(3);
    private const int YouTubeThumbnailCacheLimit = 256;
    private const int YouTubePlaylistThumbnailCacheLimit = 128;
    private static readonly ConcurrentDictionary<string, BitmapImage> YouTubeThumbnailCache = new(StringComparer.Ordinal);
    private static IReadOnlyList<DfmStationInfo>? dfmStationDirectory;
    private sealed record DfmStationInfo(string Title, string Slug, string Url);
    private sealed record YouTubePlaylistTrack(string Id, string Title, string ThumbnailUrl);
    private sealed record YouTubeQueueItem(
        string Position,
        string Title,
        bool IsCurrent,
        int? PlaybackOrderIndex = null,
        Station? SearchStation = null);
    private static readonly YoutubeClient YouTube = new();
    private static readonly JsonSerializerOptions StateJsonOptions = new() { WriteIndented = true };
    private static readonly Regex AdvertisementPattern = new(
        @"(?:\badvert(?:s|ising|isements?)?\b|\bads?\b|\bad[\s_-]*(?:break|spot|vert)\b|\bcommercial(?:s)?\b|\bsponsor(?:ed|ship)?\b|\bpromo(?:tions?)?\b|\bjingles?\b|\bsweepers?\b|\bstation[\s_-]*id\b|\bwerbung\b|\bpublicit[eé]\b|\breklam\p{L}*|реклам\p{L}*|коммерческ\p{L}*|спонсор\p{L}*|джингл\p{L}*|промо\p{L}*|заставк\p{L}*|объявлени\p{L}*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private const int CatalogPageSize = 20;
    private const int YouTubePlaylistPageSize = 6;
    private const int YouTubeSongSearchPageSize = 10;
    private sealed record YouTubePlaylistGenre(string Id, string SearchQuery);
    private static readonly YouTubePlaylistGenre[] YouTubePlaylistGenres =
    [
        new("all", "music playlist mix"),
        new("pop", "pop music playlist"),
        new("rock", "rock music playlist"),
        new("electronic", "electronic dance music playlist"),
        new("hiphop", "hip hop rap music playlist"),
        new("jazz", "jazz music playlist"),
        new("classical", "classical music playlist")
    ];
    private const int CurrentStationCatalogVersion = 2;
    private const int WmHotkey = 0x0312;
    private const int PlayPauseHotkeyId = 1;
    private const int PreviousStationHotkeyId = 2;
    private const int NextStationHotkeyId = 3;
    private const int VolumeUpHotkeyId = 4;
    private const int VolumeDownHotkeyId = 5;
    private const uint NoRepeatHotkeyModifier = 0x4000;
    private static readonly HashSet<string> InitialStationUrls = new(StringComparer.OrdinalIgnoreCase)
    {
        "https://radiorecord.hostingradio.ru/rmx96.aacp",
        "https://radiorecord.hostingradio.ru/rus96.aacp",
        "https://radiorecord.hostingradio.ru/rr_main96.aacp",
        "https://radiorecord.hostingradio.ru/russianhits96.aacp",
        "https://radiorecord.hostingradio.ru/sd9096.aacp",
        "https://radiorecord.hostingradio.ru/tm96.aacp",
        "https://radiorecord.hostingradio.ru/mix96.aacp",
        "https://hls-01-dfm.hostingradio.ru/dfmremixes/playlist.m3u8"
    };
    private readonly ObservableCollection<Station> stations = new();
    private readonly List<Station> youtubePlaylists = [];
    private readonly List<Station> blacklistedStations = [];
    private readonly HashSet<string> blacklistedStationUrls = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> blacklistedStationIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Station> onlineStations = [];
    private readonly List<Station> youtubeSongSearchResults = [];
    private readonly List<Station> youtubePlaylistSearchResults = [];
    private readonly Dictionary<string, Task<BitmapSource?>> youtubePlaylistThumbnailTasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapSource> youtubePlaylistThumbnailCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> youtubePlaylistThumbnailCacheOrder = new();
    private HashSet<string>? knownYouTubePlaylistIds;
    private ItemsPanelTemplate? defaultStationListItemsPanel;
    private DataTemplate? defaultStationListItemTemplate;
    private Style? defaultStationListItemContainerStyle;
    private readonly Dictionary<string, int> stationHealthFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly string dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RadioTray", "stations.json");
    private readonly DispatcherTimer searchTimer;
    private readonly DispatcherTimer metadataTimer;
    private readonly DispatcherTimer stateSaveTimer;
    private readonly DispatcherTimer sleepTimer;
    private readonly DispatcherTimer stationHealthTimer;
    private readonly HashSet<int> registeredHotkeyIds = [];
    private HwndSource? hotkeySource;
    private IntPtr hotkeyHandle;
    private RadioTrayIcon? tray;
    private LibVLC? vlc;
    private MediaPlayer? player;
    private Media? currentMedia;
    private Task<(LibVLC Library, MediaPlayer Player)>? playerInitTask;
    private Task<IReadOnlyList<string>>? apiServersTask;
    private CancellationTokenSource? searchCancellation;
    private CancellationTokenSource? icyCancellation;
    private CancellationTokenSource? stationSwitchCancellation;
    private List<YouTubePlaylistTrack>? youtubePlaylistTracks;
    private CancellationTokenSource? youtubePlaylistCancellation;
    private Task? youtubePlaylistLoadingTask;
    private TaskCompletionSource<bool>? youtubePlaylistTracksChanged;
    private CancellationTokenSource? youtubeTrackLoadCancellation;
    private CancellationTokenSource? youtubeManifestPrefetchCancellation;
    private Task<StreamManifest>? youtubeManifestPrefetchTask;
    private string? youtubeManifestPrefetchTrackId;
    private CancellationTokenSource? youtubeThumbnailCancellation;
    private CancellationTokenSource? youtubeSongSearchCancellation;
    private string? currentYouTubeThumbnailTrackId;
    private List<int>? youtubePlaylistTrackOrder;
    private int youtubePlaylistTrackIndex = -1;
    private string? currentYouTubeTrackId;
    private Station? currentYouTubePlaylist;
    private bool isYouTubeQueueOpen;
    private bool isYouTubeShuffleEnabled;
    private bool isAdvancingYouTubePlaylist;
    private int youtubeQueueSelectionVersion;
    private int youtubePlaylistPlaybackVersion;
    private RadioPreferences preferences = new();
    private string? currentUrl;
    private bool isTryingAlternativeStationUrl;
    private int stationCatalogVersion;
    private bool exiting;
    private bool shutdownCleanupStarted;
    private bool shutdownCleanupCompleted;
    private bool isCheckingStationHealth;
    private CancellationTokenSource? stationHealthCheckCancellation;
    private bool stateLoadFailed;
    private bool stateSaveWarningShown;
    private bool isOnlineSearch;
    private bool isYouTubePlaylistView;
    private bool isYouTubeSongSearchMode;
    private bool isLoadingYouTubeSongs;
    private bool isLoadingYouTubeVideos;
    private int youtubeSongSearchVisibleCount = YouTubeSongSearchPageSize;
    private TaskCompletionSource<bool>? youtubeSongSearchNextPageSignal;
    private bool youtubeSongSearchFailed;
    private bool isShowingFavoriteYouTubePlaylists;
    private bool isCompactMode;
    private bool isSidebarOpen = true;
    private bool isSidebarTemporarilyHidden;
    private bool isSidebarLeftOfMain = true;
    private bool isPositioningSidebar;
    private bool hasWindowPosition;
    private double? savedMainWindowLeft;
    private double? savedMainWindowTop;
    private const double SidebarJoinOverlap = 8;
    private readonly SidebarWindow sidebarWindow;
    private bool rebuildingStationList;
    private bool hasNextCatalogPage;
    private bool isLoadingCatalogPage;
    private bool hasNextYouTubePlaylistPage;
    private bool isLoadingYouTubePlaylistPage;
    private bool youtubePlaylistDiscoveryFailed;
    private string selectedYouTubePlaylistGenreId = "all";
    private int youtubePlaylistDiscoveryVersion;
    private int youtubeSongSearchVersion;
    private CancellationTokenSource? youtubePlaylistDiscoveryCancellation;
    private IAsyncEnumerator<PlaylistSearchResult>? youtubePlaylistSearchEnumerator;
    private int catalogRequestVersion;
    private int catalogOffset;
    private Station? selectedStation;
    private Border? selectedYouTubeSearchCard;
    private string? currentStationName;
    private Station? lastPlayedStation;
    private string? lastTrackMetadata;
    private bool lastTrackMetadataFromPrimarySource;
    private string? lastAdMetadata;
    private long lastIcyMetadataTicks;
    private DateTime mediaMetadataHoldUntilUtc = DateTime.MinValue;
    private bool advertisementBreak;
    private bool advertisementBreakFromStream;
    private DateTime sleepTimerEndsAtUtc = DateTime.MinValue;


    public MainWindow()
    {
        InitializeComponent();
        defaultStationListItemsPanel = StationList.ItemsPanel;
        defaultStationListItemTemplate = StationList.ItemTemplate;
        defaultStationListItemContainerStyle = StationList.ItemContainerStyle;
        sidebarWindow = new SidebarWindow();
        sidebarWindow.SectionSelected += SetSidebarSection;
        sidebarWindow.LocationChanged += (_, _) => SidebarLocationChanged();
        LocationChanged += (_, _) => PositionSidebar();
        searchTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(450) };
        searchTimer.Tick += async (_, _) =>
        {
            searchTimer.Stop();
            if (isYouTubePlaylistView && isYouTubeSongSearchMode)
                await SearchYouTubeSongsAsync();
            else
                await SearchOnlineAsync();
        };
        metadataTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        metadataTimer.Tick += (_, _) =>
        {
            RefreshTrackMetadata(currentMedia);
            UpdateYouTubeTrackTime();
        };
        sleepTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        sleepTimer.Tick += SleepTimerTick;
        stationHealthTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) };
        stationHealthTimer.Tick += StationHealthTimerTick;
        stateSaveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        stateSaveTimer.Tick += (_, _) => { stateSaveTimer.Stop(); SaveState(); };
        LoadState();
        App.ApplyTheme(preferences.Theme);
        UpdateVolumeIcon(VolumeSlider.Value);
        tray = new RadioTrayIcon(this, () => preferences);
        BuildStationList();
        UpdateCatalogControls();

        var savedStation = stations.FirstOrDefault(x => x.Url == currentUrl) ?? (lastPlayedStation?.Url == currentUrl ? lastPlayedStation : null);
        if (savedStation != null)
        {
            selectedStation = savedStation;
            NowPlaying.Text = savedStation.Name;
            PlaybackStatus.Text = "ПОСЛЕДНЯЯ СТАНЦИЯ";
        }
        StationList.SelectedItem = null;

        SourceInitialized += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = savedMainWindowLeft.HasValue
                ? Math.Clamp(savedMainWindowLeft.Value, area.Left, Math.Max(area.Left, area.Right - Width))
                : Math.Max(area.Left, area.Right - Width - 20 - area.Width * 0.05);
            Top = savedMainWindowTop.HasValue
                ? Math.Clamp(savedMainWindowTop.Value, area.Top, Math.Max(area.Top, area.Bottom - Height))
                : area.Bottom - Height - 20;
            hasWindowPosition = true;
            PositionSidebar();
            hotkeyHandle = new WindowInteropHelper(this).Handle;
            hotkeySource = HwndSource.FromHwnd(hotkeyHandle);
            hotkeySource?.AddHook(GlobalHotkeyHook);
            if (!RegisterGlobalHotkeys())
                System.Diagnostics.Debug.WriteLine("Некоторые глобальные сочетания клавиш RadioTray уже заняты.");
        };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) HideToTray(); };
        Loaded += async (_, _) =>
        {
            sidebarWindow.Owner = this;
            if (isSidebarOpen) sidebarWindow.ShowSidebar();
            stationHealthTimer.Start();
            _ = AppUpdater.CheckForUpdatesAtStartupAsync();
            var args = Environment.GetCommandLineArgs().Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (args.Contains("--minimized")) HideToTray();
            var resumedPlayback = false;
            if (preferences.ResumeLastStation || args.Contains("--autoplay"))
            {
                var last = stations.FirstOrDefault(x => string.Equals(x.Url, currentUrl, StringComparison.OrdinalIgnoreCase))
                    ?? youtubePlaylists.FirstOrDefault(x => string.Equals(x.Url, currentUrl, StringComparison.OrdinalIgnoreCase))
                    ?? lastPlayedStation;
                var resumeYouTubePlaylist = last != null &&
                    string.Equals(last.Url, currentUrl, StringComparison.OrdinalIgnoreCase) &&
                    YouTubePlaylistLink.TryGetPlaylistId(last.Url, out _);
                if (last != null)
                {
                    resumedPlayback = true;
                    await PlayStationAsync(
                        last,
                        resumeYouTubeTrackId: resumeYouTubePlaylist
                            ? currentYouTubeTrackId ?? last.YouTubeLastTrackId
                            : null);
                }
            }

            if (!resumedPlayback)
                _ = Dispatcher.InvokeAsync(() => _ = WarmPlayerAsync(), DispatcherPriority.ApplicationIdle);
        };
    }

    private void PositionSidebar()
    {
        if (isPositioningSidebar) return;

        var area = SystemParameters.WorkArea;
        var canPlaceLeft = Left - sidebarWindow.Width + SidebarJoinOverlap >= area.Left;
        var canPlaceRight = Left + Width + sidebarWindow.Width - SidebarJoinOverlap <= area.Right;
        if (isSidebarLeftOfMain && !canPlaceLeft && canPlaceRight)
            isSidebarLeftOfMain = false;
        else if (!isSidebarLeftOfMain && !canPlaceRight && canPlaceLeft)
            isSidebarLeftOfMain = true;
        else if (!canPlaceLeft)
            isSidebarLeftOfMain = false;
        else if (!canPlaceRight)
            isSidebarLeftOfMain = true;

        var sidebarVisible = !isCompactMode && !isSidebarTemporarilyHidden && (isSidebarOpen || sidebarWindow.IsVisible);
        sidebarWindow.SetJoinedSide(isSidebarLeftOfMain);
        WindowBackgroundBorder.CornerRadius = !sidebarVisible
            ? new CornerRadius(16)
            : isSidebarLeftOfMain ? new CornerRadius(0, 16, 16, 0) : new CornerRadius(16, 0, 0, 16);
        WindowBackgroundBorder.BorderThickness = new Thickness(1);

        isPositioningSidebar = true;
        try
        {
            sidebarWindow.Left = isSidebarLeftOfMain
                ? Left - sidebarWindow.Width + SidebarJoinOverlap
                : Left + Width - SidebarJoinOverlap;
            sidebarWindow.Top = Top;
        }
        finally
        {
            isPositioningSidebar = false;
        }
    }

    private void SidebarLocationChanged()
    {
        if (isPositioningSidebar) return;

        isPositioningSidebar = true;
        try
        {
            Left = isSidebarLeftOfMain
                ? sidebarWindow.Left + sidebarWindow.Width - SidebarJoinOverlap
                : sidebarWindow.Left - Width + SidebarJoinOverlap;
            Top = sidebarWindow.Top;
        }
        finally
        {
            isPositioningSidebar = false;
        }

        PositionSidebar();
    }

    private static HttpClient CreateDirectoryClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RadioTray", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private static HttpClient CreateStationHealthClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RadioTray", "1.0"));
        return client;
    }

    private static Station CopyStation(Station station) => new()
    {
        Name = station.Name,
        Url = station.Url,
        AlternativeUrl = station.AlternativeUrl,
        Homepage = station.Homepage,
        Favorite = station.Favorite,
        Logo = station.Logo,
        Country = station.Country,
        CountryCode = station.CountryCode,
        Tags = station.Tags,
        Language = station.Language,
        StationUuid = station.StationUuid,
        Bitrate = station.Bitrate
    };

    private Station? FindBlacklistedStation(Station station) => blacklistedStations.FirstOrDefault(blocked =>
        blocked.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(station.StationUuid) &&
         station.StationUuid.Equals(blocked.StationUuid, StringComparison.OrdinalIgnoreCase)));

    private bool IsStationBlacklisted(Station station) => blacklistedStationUrls.Contains(station.Url) ||
        (!string.IsNullOrWhiteSpace(station.StationUuid) && blacklistedStationIds.Contains(station.StationUuid));

    private void AddToStationBlacklist(Station station)
    {
        if (string.IsNullOrWhiteSpace(station.Url) ||
            YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _) ||
            IsStationBlacklisted(station)) return;

        var blockedStation = CopyStation(station);
        blacklistedStations.Add(blockedStation);
        blacklistedStationUrls.Add(blockedStation.Url);
        if (!string.IsNullOrWhiteSpace(blockedStation.StationUuid))
            blacklistedStationIds.Add(blockedStation.StationUuid);
    }

    private void RemoveFromStationBlacklist(Station station)
    {
        if (!blacklistedStations.Remove(station)) return;

        blacklistedStationUrls.Remove(station.Url);
        if (!string.IsNullOrWhiteSpace(station.StationUuid))
            blacklistedStationIds.Remove(station.StationUuid);
    }

    private async void StationHealthTimerTick(object? sender, EventArgs e)
    {
        if (isCheckingStationHealth || shutdownCleanupStarted || stations.Count == 0) return;

        isCheckingStationHealth = true;
        stationHealthCheckCancellation = new CancellationTokenSource();
        var token = stationHealthCheckCancellation.Token;
        try
        {
            var snapshot = stations.Where(station => !IsCurrentlyPlaying(station)).ToArray();
            if (snapshot.Length == 0) return;
            using var concurrencyLimit = new SemaphoreSlim(4);
            var checks = await Task.WhenAll(snapshot.Select(async station =>
            {
                await concurrencyLimit.WaitAsync(token);
                try
                {
                    var isAvailable = await IsStationAvailableAsync(station.Url, token);
                    if (!isAvailable && !string.IsNullOrWhiteSpace(station.AlternativeUrl))
                        isAvailable = await IsStationAvailableAsync(station.AlternativeUrl, token);
                    return (Station: station, IsAvailable: isAvailable);
                }
                finally
                {
                    concurrencyLimit.Release();
                }
            }));

            token.ThrowIfCancellationRequested();
            var hasAvailableStation = checks.Any(check => check.IsAvailable || IsCurrentlyPlaying(check.Station));
            if (!hasAvailableStation && !await IsRadioBrowserReachableAsync(token))
            {
                System.Diagnostics.Debug.WriteLine("Проверка радиостанций пропущена: нет подтверждения интернет-соединения.");
                return;
            }

            var stationsByUrl = new Dictionary<string, Station>(StringComparer.OrdinalIgnoreCase);
            foreach (var savedStation in stations)
                stationsByUrl.TryAdd(savedStation.Url, savedStation);

            var blacklistChanged = false;
            foreach (var check in checks)
            {
                if (!stationsByUrl.TryGetValue(check.Station.Url, out var station) || IsStationBlacklisted(station)) continue;

                if (check.IsAvailable || IsCurrentlyPlaying(station))
                {
                    stationHealthFailures.Remove(station.Url);
                    continue;
                }

                stationHealthFailures.TryGetValue(station.Url, out var previousFailures);
                var failures = previousFailures + 1;
                stationHealthFailures[station.Url] = failures;
                if (failures < 2) continue;

                AddToStationBlacklist(station);
                stations.Remove(station);
                stationHealthFailures.Remove(station.Url);
                if (string.Equals(currentUrl, station.Url, StringComparison.OrdinalIgnoreCase))
                    StopUnavailableStation();
                blacklistChanged = true;
                System.Diagnostics.Debug.WriteLine($"Станция добавлена в чёрный список после {failures} неудачных проверок: {station.Name} ({station.Url})");
            }

            if (blacklistChanged)
            {
                onlineStations.RemoveAll(IsStationBlacklisted);
                SaveState();
                BuildStationList();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось проверить доступность радиостанций: {ex}");
        }
        finally
        {
            stationHealthCheckCancellation.Dispose();
            stationHealthCheckCancellation = null;
            isCheckingStationHealth = false;
        }
    }

    private bool IsCurrentlyPlaying(Station station) =>
        player?.IsPlaying == true && string.Equals(currentUrl, station.Url, StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> IsStationAvailableAsync(string stationUrl, CancellationToken token)
    {
        if (!Uri.TryCreate(stationUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return false;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var response = await StationHealthHttp.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return false;

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var firstByte = new byte[1];
            return await stream.ReadAsync(firstByte.AsMemory(0, 1), timeout.Token) > 0;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private async Task<bool> IsRadioBrowserReachableAsync(CancellationToken token)
    {
        var servers = await GetApiServersAsync(token);
        foreach (var host in servers.Take(3))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                using var response = await DirectoryHttp.GetAsync(
                    $"https://{host}/json/stats", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.IsSuccessStatusCode) return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Проверка соединения через {host} не удалась: {ex.Message}");
            }
        }

        return false;
    }

    private void StopUnavailableStation()
    {
        stationSwitchCancellation?.Cancel();
        metadataTimer.Stop();
        icyCancellation?.Cancel();
        player?.Stop();
        DisposeCurrentMedia();
        currentUrl = null;
        currentYouTubeTrackId = null;
        currentStationName = null;
        lastPlayedStation = null;
        lastTrackMetadata = null;
        lastTrackMetadataFromPrimarySource = false;
        NowPlaying.Text = "Выберите станцию";
        CurrentTrackText.Text = "Название песни появится здесь";
        PlaybackStatus.Text = "ГОТОВО К ВОСПРОИЗВЕДЕНИЮ";
        PlayButton.Content = "▶   Слушать";
    }

    private static void AddYouTubePlaylistIfMissing(List<Station> playlists, HashSet<string> knownPlaylistUrls, Station playlist)
    {
        if (!YouTubePlaylistLink.TryGetPlaylistId(playlist.Url, out _) ||
            !knownPlaylistUrls.Add(playlist.Url))
            return;

        playlists.Add(playlist);
    }

    private void LoadState()
    {
        var migratedYouTubePlaylists = false;
        var removedBlacklistedStations = false;
        var knownPlaylistUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(dataPath))
            {
                using var stateFile = File.OpenRead(dataPath);
                var state = JsonSerializer.Deserialize<SavedState>(stateFile);
                if (state?.BlacklistedStations != null)
                    foreach (var station in state.BlacklistedStations)
                        AddToStationBlacklist(station);
                if (state?.Stations != null)
                {
                    foreach (var station in state.Stations)
                    {
                        if (YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _))
                        {
                            AddYouTubePlaylistIfMissing(youtubePlaylists, knownPlaylistUrls, station);
                            migratedYouTubePlaylists = true;
                        }
                        else
                        {
                            if (IsStationBlacklisted(station)) removedBlacklistedStations = true;
                            else stations.Add(station);
                        }
                    }
                }
                if (state?.YouTubePlaylists != null)
                    foreach (var playlist in state.YouTubePlaylists)
                        AddYouTubePlaylistIfMissing(youtubePlaylists, knownPlaylistUrls, playlist);
                stationCatalogVersion = state?.StationCatalogVersion ?? 0;
                currentUrl = state?.CurrentUrl;
                currentYouTubeTrackId = state?.CurrentYouTubeTrackId;
                lastPlayedStation = state?.LastStation;
                isSidebarLeftOfMain = state?.SidebarOnLeft ?? true;
                savedMainWindowLeft = state?.MainWindowLeft;
                savedMainWindowTop = state?.MainWindowTop;
                preferences = state?.Preferences ?? new RadioPreferences { StartWithWindows = IsStartupEnabled() };
                if (state?.Preferences is { } oldTraySettings && oldTraySettings.TrayClickSettingsVersion < 3)
                {
                    if (oldTraySettings.TrayClickSettingsVersion == 0)
                        oldTraySettings.TrayRightClickAction = "Menu";
                    if (oldTraySettings.TrayClickSettingsVersion < 2)
                        oldTraySettings.TrayMiddleClickAction = "Menu";
                    oldTraySettings.TrayLeftClickAction = "HideWindow";
                    oldTraySettings.TrayClickSettingsVersion = 3;
                    preferences = oldTraySettings;
                }
                VolumeSlider.Value = Math.Clamp(state?.Volume ?? 10, 0, 100);
            }
        }
        catch (Exception ex)
        {
            stateLoadFailed = true;
            System.Diagnostics.Debug.WriteLine($"Не удалось загрузить сохранённое состояние из '{dataPath}': {ex}");
            AddPlaylistResultWindow.ShowMessage(this, "Не удалось загрузить данные", $"Сохранённые станции и настройки не изменены:\n{dataPath}\n\nОшибка: {ex.Message}\n\nИзменения не будут сохранены, чтобы не перезаписать данные.");
        }

        var stateChanged = migratedYouTubePlaylists || removedBlacklistedStations;
        if (stationCatalogVersion < CurrentStationCatalogVersion)
        {
            for (var index = stations.Count - 1; index >= 0; index--)
                if (InitialStationUrls.Contains(stations[index].Url))
                    stations.RemoveAt(index);
            stationCatalogVersion = CurrentStationCatalogVersion;
            stateChanged = true;
        }

        foreach (var station in stations)
        {
            if (!station.Favorite) continue;
            station.Favorite = false;
            stateChanged = true;
        }
        if (lastPlayedStation?.Favorite == true)
        {
            lastPlayedStation.Favorite = false;
            stateChanged = true;
        }
        if (lastPlayedStation != null && IsStationBlacklisted(lastPlayedStation))
        {
            lastPlayedStation = null;
            currentUrl = null;
            currentYouTubeTrackId = null;
            stateChanged = true;
        }
        else if (currentUrl != null && blacklistedStationUrls.Contains(currentUrl))
        {
            currentUrl = null;
            currentYouTubeTrackId = null;
            stateChanged = true;
        }
        if (stateChanged) SaveState();
    }

    private void SaveState()
    {
        if (stateLoadFailed) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);
            var state = new SavedState
            {
                Stations = stations.ToList(), YouTubePlaylists = youtubePlaylists.ToList(), BlacklistedStations = blacklistedStations.ToList(), CurrentUrl = currentUrl, CurrentYouTubeTrackId = currentYouTubeTrackId, Volume = (int)VolumeSlider.Value,
                Preferences = preferences, LastStation = lastPlayedStation, StationCatalogVersion = stationCatalogVersion,
                SidebarOnLeft = isSidebarLeftOfMain,
                MainWindowLeft = hasWindowPosition ? Left : savedMainWindowLeft,
                MainWindowTop = hasWindowPosition ? Top : savedMainWindowTop
            };
            using var stateFile = File.Create(dataPath);
            JsonSerializer.Serialize(stateFile, state, StateJsonOptions);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось сохранить состояние в '{dataPath}': {ex}");
            if (stateSaveWarningShown) return;
            stateSaveWarningShown = true;
            AddPlaylistResultWindow.ShowMessage(this, "Не удалось сохранить данные", $"Станции и настройки не сохранены в файл:\n{dataPath}\n\nОшибка: {ex.Message}");
        }
    }

    private void BuildStationList(bool preserveScroll = false)
    {
        var oldScrollOffset = preserveScroll ? FindVisualChild<ScrollViewer>(StationList)?.VerticalOffset : null;
        var preferredUrl = selectedStation?.Url ?? (isOnlineSearch ? null : currentUrl);
        var query = SearchBox?.Text?.Trim() ?? "";
        var isSearchingYouTubeSongs = isYouTubePlaylistView && query.Length > 0;
        IEnumerable<Station> source;
        Dictionary<string, Station>? savedByUrl = null;
        if (isOnlineSearch)
        {
            savedByUrl = new Dictionary<string, Station>(StringComparer.OrdinalIgnoreCase);
            foreach (var saved in stations)
                if (!string.IsNullOrWhiteSpace(saved.Url)) savedByUrl.TryAdd(saved.Url, saved);

            foreach (var online in onlineStations)
            {
                savedByUrl.TryGetValue(online.Url, out var saved);
                online.IsInLibrary = saved != null;
                online.Favorite = saved?.Favorite ?? false;
            }
            source = onlineStations.Where(online => !IsStationBlacklisted(online));
        }
        else if (isYouTubePlaylistView)
        {
            source = isSearchingYouTubeSongs
                ? youtubePlaylistSearchResults.Concat(youtubeSongSearchResults)
                : isShowingFavoriteYouTubePlaylists
                ? youtubePlaylists.Where(playlist => playlist.Favorite)
                : selectedYouTubePlaylistGenreId == "all"
                    ? youtubePlaylists
                    : youtubePlaylists.Where(playlist => playlist.PlaylistGenre == selectedYouTubePlaylistGenreId);
        }
        else
        {
            foreach (var saved in stations) saved.IsInLibrary = true;
            source = stations;
        }
        if (!isOnlineSearch && !isSearchingYouTubeSongs && query.Length > 0)
        {
            var terms = Station.NormalizeSearchText(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            source = source.Where(x => MatchesStationSearch(x, terms));
        }

        var visible = source.ToList();
        foreach (var station in visible)
        {
            station.ShowFavoriteAction = isOnlineSearch;
            station.ShowRemoveAction = !isOnlineSearch;
            station.IsYouTubePlaylistSearchResult = isSearchingYouTubeSongs && YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _);
        }
        rebuildingStationList = true;
        if (selectedYouTubeSearchCard != null)
        {
            selectedYouTubeSearchCard.Tag = false;
            selectedYouTubeSearchCard = null;
        }
        StationList.ItemsSource = visible;
        YouTubeSongResultsList.ItemsSource = youtubeSongSearchResults.Take(youtubeSongSearchVisibleCount).ToList();
        UpdateYouTubeQueueView();
        var canLoadMoreYouTubeSongs = isSearchingYouTubeSongs && isLoadingYouTubeVideos &&
                                      youtubeSongSearchResults.Count >= youtubeSongSearchVisibleCount;
        YouTubeSongResultsMoreButton.Visibility = canLoadMoreYouTubeSongs
            ? Visibility.Visible
            : Visibility.Collapsed;
        YouTubeSongResultsMoreButton.IsEnabled = canLoadMoreYouTubeSongs;
        YouTubePlaylistResultsList.ItemsSource = youtubePlaylistSearchResults.ToList();
        YouTubeSongResultsSection.Visibility = isSearchingYouTubeSongs &&
                                               (youtubeSongSearchResults.Count > 0 || isLoadingYouTubeVideos)
            ? Visibility.Visible
            : Visibility.Collapsed;
        YouTubeSongSearchLoadingText.Visibility = isLoadingYouTubeVideos && youtubeSongSearchResults.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        YouTubePlaylistResultsSection.Visibility = isSearchingYouTubeSongs && youtubePlaylistSearchResults.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        YouTubeSearchResultsPanel.Visibility = isSearchingYouTubeSongs && visible.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (isSearchingYouTubeSongs)
            StationList.Visibility = Visibility.Hidden;
        selectedStation = visible.FirstOrDefault(x => x.Url == preferredUrl);
        StationList.SelectedItem = selectedStation;
        rebuildingStationList = false;

        var favoritePlaylistCount = isYouTubePlaylistView
            ? youtubePlaylists.Count(playlist => playlist.Favorite)
            : 0;
        if (isYouTubePlaylistView)
            UpdateYouTubePlaylistGenreButtons(favoritePlaylistCount);
        StationCount.Text = isOnlineSearch
            ? $"{visible.Count} найдено"
            : isSearchingYouTubeSongs
                ? $"{visible.Count} результатов"
                : isYouTubePlaylistView ? $"{visible.Count} плейлистов" : StationCountLabel(visible.Count);
        CatalogStatus.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!isSearchingYouTubeSongs)
            StationList.Visibility = visible.Count == 0 ? Visibility.Hidden : Visibility.Visible;
        CatalogFooterText.Text = isSearchingYouTubeSongs
            ? isLoadingYouTubeSongs
                ? isLoadingYouTubeVideos && youtubeSongSearchResults.Count >= youtubeSongSearchVisibleCount
                    ? "Нажмите «Ещё», чтобы загрузить следующие песни"
                    : "Ищу песни и плейлисты на YouTube…"
                : "Нажмите на песню или плейлист, чтобы начать воспроизведение"
            : isYouTubePlaylistView && isShowingFavoriteYouTubePlaylists
            ? $"Выбрано плейлистов: {favoritePlaylistCount}"
            : isLoadingYouTubePlaylistPage
            ? "Ищу YouTube-плейлисты…"
            : isYouTubePlaylistView && youtubePlaylistDiscoveryFailed
                ? "Не удалось загрузить плейлисты. Нажмите, чтобы повторить"
                : isYouTubePlaylistView
                    ? hasNextYouTubePlaylistPage ? "Прокрутите вниз, чтобы загрузить ещё плейлисты" : "Новых плейлистов больше нет"
                    : isLoadingCatalogPage ? "Загружаю станции…" : hasNextCatalogPage ? "Прокрутите вниз, чтобы загрузить ещё" : "Все найденные станции загружены";
        CatalogFooterText.Cursor = isYouTubePlaylistView && !isSearchingYouTubeSongs && !isShowingFavoriteYouTubePlaylists && youtubePlaylistDiscoveryFailed
            ? System.Windows.Input.Cursors.Hand
            : System.Windows.Input.Cursors.Arrow;
        if (visible.Count == 0)
        {
            CatalogStatus.Text = isOnlineSearch
                ? "Введите название или выберите жанр"
                : isSearchingYouTubeSongs
                    ? string.IsNullOrWhiteSpace(SearchBox?.Text)
                        ? "Введите название песни или плейлиста для поиска на YouTube"
                        : isLoadingYouTubeSongs ? "Ищу песни и плейлисты на YouTube…" : youtubeSongSearchFailed ? "Не удалось выполнить поиск. Проверьте подключение к интернету." : "Ничего не найдено. Попробуйте другой запрос."
                : isYouTubePlaylistView
                    ? isShowingFavoriteYouTubePlaylists
                        ? favoritePlaylistCount == 0
                            ? "Вы ещё не отметили плейлисты. Нажмите звезду на карточке."
                            : "Ничего не найдено по этому поисковому запросу."
                        : isLoadingYouTubePlaylistPage ? "Ищу плейлисты этого жанра…" : youtubePlaylistDiscoveryFailed ? "Проверьте подключение к интернету и повторите загрузку." : "Пока нет плейлистов. Выберите другой жанр или добавьте свой через каталог."
                    : "Откройте каталог и дважды нажмите на станцию, чтобы добавить её";
        }
        if (oldScrollOffset is double offset)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => FindVisualChild<ScrollViewer>(StationList)?.ScrollToVerticalOffset(offset)));
    }

    private static bool MatchesStationSearch(Station station, string[] terms)
    {
        if (terms.Length == 0) return true;
        var searchable = station.NormalizedSearchText;
        return terms.All(term => searchable.Contains(term, StringComparison.Ordinal));
    }

    private static int GetStationSearchScore(Station station, string normalizedQuery, string[] terms)
    {
        if (normalizedQuery.Length == 0) return 0;
        var name = station.NormalizedName;
        if (name.Equals(normalizedQuery, StringComparison.Ordinal)) return 0;
        if (name.StartsWith(normalizedQuery, StringComparison.Ordinal)) return 1;
        if (name.Contains(normalizedQuery, StringComparison.Ordinal)) return 2;

        if (terms.All(term => name.Contains(term, StringComparison.Ordinal))) return 3;
        return MatchesStationSearch(station, terms) ? 4 : 5;
    }


    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private void StationListScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (isOnlineSearch)
        {
            if (!isLoadingCatalogPage && hasNextCatalogPage &&
                (e.ExtentHeight <= e.ViewportHeight || e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 80))
                _ = LoadMoreCatalogAsync();
            return;
        }

        if (isYouTubePlaylistView && !isYouTubeSongSearchMode && !isShowingFavoriteYouTubePlaylists && !isLoadingYouTubePlaylistPage && hasNextYouTubePlaylistPage &&
            e.ExtentHeight > e.ViewportHeight && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 80)
            _ = LoadMoreYouTubePlaylistsAsync();
    }

    private void StationListPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta >= 0 || !isYouTubePlaylistView || isYouTubeSongSearchMode || isShowingFavoriteYouTubePlaylists || isLoadingYouTubePlaylistPage || !hasNextYouTubePlaylistPage) return;
        var scrollViewer = FindVisualChild<ScrollViewer>(StationList);
        if (scrollViewer == null || scrollViewer.VerticalOffset + scrollViewer.ViewportHeight < scrollViewer.ExtentHeight - 80) return;
        _ = LoadMoreYouTubePlaylistsAsync();
    }

    private void YouTubeSearchResultsWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer) return;

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && scrollViewer.ScrollableWidth > 0)
        {
            scrollViewer.ScrollToHorizontalOffset(Math.Clamp(
                scrollViewer.HorizontalOffset - e.Delta,
                0,
                scrollViewer.ScrollableWidth));
            e.Handled = true;
            return;
        }

        if (YouTubeSearchResultsPanel.ScrollableHeight <= 0) return;
        YouTubeSearchResultsPanel.ScrollToVerticalOffset(Math.Clamp(
            YouTubeSearchResultsPanel.VerticalOffset - e.Delta,
            0,
            YouTubeSearchResultsPanel.ScrollableHeight));
        e.Handled = true;
    }

    private void YouTubePlaylistResultsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var scrollViewer = YouTubePlaylistResultsScrollViewer;
        var hasOverflow = scrollViewer.ScrollableWidth > 1;
        YouTubePlaylistScrollLeftButton.Visibility = hasOverflow ? Visibility.Visible : Visibility.Collapsed;
        YouTubePlaylistScrollRightButton.Visibility = hasOverflow ? Visibility.Visible : Visibility.Collapsed;
        YouTubePlaylistScrollLeftButton.IsEnabled = scrollViewer.HorizontalOffset > 1;
        YouTubePlaylistScrollRightButton.IsEnabled = scrollViewer.HorizontalOffset < scrollViewer.ScrollableWidth - 1;
    }

    private void YouTubePlaylistScrollClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        const double playlistCardStep = 124;
        var direction = Equals(button.Tag, "left") ? -1 : 1;
        var scrollViewer = YouTubePlaylistResultsScrollViewer;
        scrollViewer.ScrollToHorizontalOffset(Math.Clamp(
            scrollViewer.HorizontalOffset + direction * playlistCardStep,
            0,
            scrollViewer.ScrollableWidth));
    }

    private void ShowMoreYouTubeSongsClick(object sender, RoutedEventArgs e)
    {
        if (!isYouTubeSongSearchMode || !isLoadingYouTubeVideos ||
            youtubeSongSearchResults.Count < youtubeSongSearchVisibleCount) return;
        var scrollOffset = YouTubeSearchResultsPanel.VerticalOffset;
        youtubeSongSearchVisibleCount += YouTubeSongSearchPageSize;
        YouTubeSongResultsList.ItemsSource = youtubeSongSearchResults.Take(youtubeSongSearchVisibleCount).ToList();
        YouTubeSongResultsMoreButton.Visibility = Visibility.Collapsed;
        CatalogFooterText.Text = "Ищу следующие песни на YouTube…";
        youtubeSongSearchNextPageSignal?.TrySetResult(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => YouTubeSearchResultsPanel.ScrollToVerticalOffset(scrollOffset)));
    }

    private async Task LoadMoreYouTubePlaylistsAsync(int? pageSize = null)
    {
        if (!isYouTubePlaylistView || isYouTubeSongSearchMode || isShowingFavoriteYouTubePlaylists || isLoadingYouTubePlaylistPage || !hasNextYouTubePlaylistPage) return;

        var requestVersion = youtubePlaylistDiscoveryVersion;
        var genreId = selectedYouTubePlaylistGenreId;
        isLoadingYouTubePlaylistPage = true;
        youtubePlaylistDiscoveryFailed = false;
        BuildStationList(preserveScroll: true);
        var addedCount = 0;
        var requestedCount = Math.Max(1, pageSize ?? YouTubePlaylistPageSize);
        IAsyncEnumerator<PlaylistSearchResult>? enumerator = null;
        CancellationTokenSource? cancellation = null;
        var searchWasReset = false;
        try
        {
            EnsureYouTubePlaylistSearch();
            enumerator = youtubePlaylistSearchEnumerator;
            cancellation = youtubePlaylistDiscoveryCancellation;
            var knownPlaylistIds = GetKnownYouTubePlaylistIds();

            while (addedCount < requestedCount)
            {
                if (requestVersion != youtubePlaylistDiscoveryVersion) return;
                if (enumerator == null || !await enumerator.MoveNextAsync())
                {
                    if (requestVersion == youtubePlaylistDiscoveryVersion) hasNextYouTubePlaylistPage = false;
                    await ResetYouTubePlaylistSearchAsync(enumerator, cancellation);
                    searchWasReset = true;
                    break;
                }
                if (requestVersion != youtubePlaylistDiscoveryVersion) return;

                var result = enumerator.Current;
                var playlistId = result.Id.Value;
                if (string.IsNullOrWhiteSpace(playlistId) || !knownPlaylistIds.Add(playlistId)) continue;

                youtubePlaylists.Add(new Station
                {
                    Name = string.IsNullOrWhiteSpace(result.Title) ? $"YouTube-плейлист {playlistId}" : result.Title,
                    Url = $"https://www.youtube.com/playlist?list={Uri.EscapeDataString(playlistId)}",
                    Logo = SelectThumbnailUrl(result.Thumbnails, 96),
                    PlaylistGenre = genreId
                });
                addedCount++;
            }

            if (addedCount > 0) SaveState();
        }
        catch (OperationCanceledException)
        {
            if (requestVersion == youtubePlaylistDiscoveryVersion && shutdownCleanupStarted)
                hasNextYouTubePlaylistPage = false;
            await ResetYouTubePlaylistSearchAsync(enumerator, cancellation);
            searchWasReset = true;
        }
        catch (Exception ex)
        {
            if (requestVersion == youtubePlaylistDiscoveryVersion)
            {
                youtubePlaylistDiscoveryFailed = true;
                hasNextYouTubePlaylistPage = false;
                System.Diagnostics.Debug.WriteLine($"Не удалось найти YouTube-плейлисты: {ex}");
            }
            await ResetYouTubePlaylistSearchAsync(enumerator, cancellation);
            searchWasReset = true;
        }
        finally
        {
            if (requestVersion != youtubePlaylistDiscoveryVersion && !searchWasReset)
                await ResetYouTubePlaylistSearchAsync(enumerator, cancellation);
            if (requestVersion == youtubePlaylistDiscoveryVersion)
            {
                isLoadingYouTubePlaylistPage = false;
                if (isYouTubePlaylistView) BuildStationList(preserveScroll: true);
            }
        }
    }

    private void EnsureYouTubePlaylistSearch()
    {
        if (youtubePlaylistSearchEnumerator != null) return;
        youtubePlaylistDiscoveryCancellation?.Dispose();
        youtubePlaylistDiscoveryCancellation = new CancellationTokenSource();
        var searchQuery = YouTubePlaylistGenres.First(genre => genre.Id == selectedYouTubePlaylistGenreId).SearchQuery;
        youtubePlaylistSearchEnumerator = YouTube.Search
            .GetPlaylistsAsync(searchQuery)
            .GetAsyncEnumerator(youtubePlaylistDiscoveryCancellation.Token);
        hasNextYouTubePlaylistPage = true;
    }

    private HashSet<string> GetKnownYouTubePlaylistIds()
    {
        if (knownYouTubePlaylistIds != null) return knownYouTubePlaylistIds;

        var playlistIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var playlist in youtubePlaylists)
            if (YouTubePlaylistLink.TryGetPlaylistId(playlist.Url, out var playlistId))
                playlistIds.Add(playlistId);

        knownYouTubePlaylistIds = playlistIds;
        return playlistIds;
    }

    private async Task ResetYouTubePlaylistSearchAsync(
        IAsyncEnumerator<PlaylistSearchResult>? enumerator,
        CancellationTokenSource? cancellation)
    {
        if (ReferenceEquals(youtubePlaylistSearchEnumerator, enumerator))
            youtubePlaylistSearchEnumerator = null;
        if (ReferenceEquals(youtubePlaylistDiscoveryCancellation, cancellation))
            youtubePlaylistDiscoveryCancellation = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
        if (enumerator != null) await enumerator.DisposeAsync();
    }

    private void YouTubePlaylistGenreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string filterId }) return;
        if (filterId == "favorites")
        {
            isShowingFavoriteYouTubePlaylists = !isShowingFavoriteYouTubePlaylists;
            selectedStation = null;
            StationList.SelectedItem = null;
            BuildStationList();
            FindVisualChild<ScrollViewer>(StationList)?.ScrollToTop();
            return;
        }

        if (filterId == selectedYouTubePlaylistGenreId && !isShowingFavoriteYouTubePlaylists) return;
        var genreId = filterId;
        isShowingFavoriteYouTubePlaylists = false;

        var wasLoading = isLoadingYouTubePlaylistPage;
        var previousEnumerator = youtubePlaylistSearchEnumerator;
        var previousCancellation = youtubePlaylistDiscoveryCancellation;
        selectedYouTubePlaylistGenreId = genreId;
        youtubePlaylistDiscoveryVersion++;
        previousCancellation?.Cancel();
        youtubePlaylistSearchEnumerator = null;
        youtubePlaylistDiscoveryCancellation = null;
        isLoadingYouTubePlaylistPage = false;
        youtubePlaylistDiscoveryFailed = false;
        hasNextYouTubePlaylistPage = true;
        selectedStation = null;
        StationList.SelectedItem = null;
        BuildStationList();
        FindVisualChild<ScrollViewer>(StationList)?.ScrollToTop();
        if (!wasLoading)
            _ = ResetYouTubePlaylistSearchAsync(previousEnumerator, previousCancellation);

        var genrePlaylistCount = genreId == "all"
            ? youtubePlaylists.Count
            : youtubePlaylists.Count(playlist => playlist.PlaylistGenre == genreId);
        var countToFill = Math.Max(0, YouTubePlaylistPageSize - genrePlaylistCount);
        if (countToFill > 0)
            _ = LoadMoreYouTubePlaylistsAsync(countToFill);
    }

    private void YouTubePlaylistGenreWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer) return;
        scrollViewer.ScrollToHorizontalOffset(scrollViewer.HorizontalOffset - Math.Sign(e.Delta) * 80);
        e.Handled = true;
    }

    private void UpdateYouTubePlaylistGenreButtons(int? favoriteCount = null)
    {
        YouTubeFavoritesButton.Content = $"★ Выбрано: {favoriteCount ?? youtubePlaylists.Count(playlist => playlist.Favorite)}";
        foreach (var button in YouTubePlaylistGenreButtons.Children.OfType<Button>())
        {
            var isFavoritesButton = string.Equals(button.Tag as string, "favorites", StringComparison.Ordinal);
            var isSelected = isFavoritesButton
                ? isShowingFavoriteYouTubePlaylists
                : !isShowingFavoriteYouTubePlaylists && string.Equals(button.Tag as string, selectedYouTubePlaylistGenreId, StringComparison.Ordinal);
            button.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, isSelected ? "NavigationSelected" : "Raised");
            button.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, isSelected ? "Accent" : "Border");
            button.BorderThickness = new Thickness(1);
            button.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, isSelected ? "Accent" : "Muted");
        }
    }

    private void CatalogFooterClick(object sender, MouseButtonEventArgs e)
    {
        if (!isYouTubePlaylistView || isYouTubeSongSearchMode || isShowingFavoriteYouTubePlaylists || !youtubePlaylistDiscoveryFailed) return;
        youtubePlaylistDiscoveryFailed = false;
        hasNextYouTubePlaylistPage = true;
        var genrePlaylistCount = selectedYouTubePlaylistGenreId == "all"
            ? youtubePlaylists.Count
            : youtubePlaylists.Count(playlist => playlist.PlaylistGenre == selectedYouTubePlaylistGenreId);
        var countToFill = genrePlaylistCount < YouTubePlaylistPageSize
            ? YouTubePlaylistPageSize - genrePlaylistCount
            : YouTubePlaylistPageSize;
        _ = LoadMoreYouTubePlaylistsAsync(countToFill);
    }

    private async Task LoadMoreCatalogAsync()
    {
        if (!isOnlineSearch || isLoadingCatalogPage || !hasNextCatalogPage) return;
        await SearchOnlineAsync(append: true);
    }

    private void StationListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rebuildingStationList) return;
        selectedStation = StationList.SelectedItem as Station;
    }

    private async void StationRowClick(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) != null) return;
        if (sender is not FrameworkElement { DataContext: Station station }) return;
        e.Handled = true;
        if (selectedYouTubeSearchCard != null)
            selectedYouTubeSearchCard.Tag = false;
        selectedYouTubeSearchCard = sender as Border;
        if (selectedYouTubeSearchCard != null)
            selectedYouTubeSearchCard.Tag = true;
        selectedStation = station;
        StationList.SelectedItem = station;
        await PlayStationAsync(station);
    }

    private static T? FindVisualParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T match) return match;
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    private void FavoriteStationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Station station }) return;
        if (IsStationBlacklisted(station)) return;
        var saved = stations.FirstOrDefault(x => x.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase));
        if (saved == null)
        {
            saved = new Station { Name = station.Name, Url = station.Url, AlternativeUrl = station.AlternativeUrl, Homepage = station.Homepage, Logo = station.Logo, Country = station.Country, CountryCode = station.CountryCode, Tags = station.Tags, Language = station.Language, StationUuid = station.StationUuid, Bitrate = station.Bitrate };
            stations.Add(saved);
        }
        saved.Favorite = !saved.Favorite;
        station.Favorite = saved.Favorite;
        if (lastPlayedStation?.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase) == true) lastPlayedStation.Favorite = saved.Favorite;
        SaveState(); BuildStationList();
    }

    private void YouTubePlaylistSaveClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Station playlist }) return;
        var savedPlaylist = youtubePlaylists.FirstOrDefault(item =>
            item.Url.Equals(playlist.Url, StringComparison.OrdinalIgnoreCase));
        if (savedPlaylist == null)
        {
            if (!YouTubePlaylistLink.TryGetPlaylistId(playlist.Url, out var playlistId)) return;
            savedPlaylist = new Station
            {
                Name = playlist.Name,
                Url = playlist.Url,
                Logo = playlist.Logo
            };
            youtubePlaylists.Add(savedPlaylist);
            knownYouTubePlaylistIds?.Add(playlistId);
        }

        savedPlaylist.Favorite = !savedPlaylist.Favorite;
        playlist.Favorite = savedPlaylist.Favorite;
        SaveState();
        BuildStationList(preserveScroll: true);
    }

    private void RemoveStationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Station station }) return;
        ICollection<Station> collection = isYouTubePlaylistView ? youtubePlaylists : stations;
        var saved = collection.FirstOrDefault(x => x.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase));
        if (saved == null) return;
        collection.Remove(saved);
        if (isYouTubePlaylistView && YouTubePlaylistLink.TryGetPlaylistId(saved.Url, out var playlistId))
            knownYouTubePlaylistIds?.Remove(playlistId);
        if (currentUrl == saved.Url)
        {
            stationSwitchCancellation?.Cancel(); metadataTimer.Stop(); icyCancellation?.Cancel(); player?.Stop();
            CancelYouTubeManifestPrefetch();
            youtubePlaylistCancellation?.Cancel();
            youtubePlaylistCancellation?.Dispose();
            youtubePlaylistCancellation = null;
            youtubePlaylistTracks = null;
            youtubePlaylistTrackOrder = null;
            youtubePlaylistTrackIndex = -1;
            currentYouTubePlaylist = null;
            isYouTubeShuffleEnabled = false;
            UpdateYouTubeShuffleButton();
            UpdateYouTubeTrackTime();
            CancelYouTubeThumbnailLoad();
            DisposeCurrentMedia();
            currentUrl = null; currentStationName = null; lastPlayedStation = null; lastTrackMetadata = null; lastTrackMetadataFromPrimarySource = false; NowPlaying.Text = "Выберите станцию"; CurrentTrackText.Text = "Название песни появится здесь";
            currentYouTubeTrackId = null;
            PlaybackStatus.Text = "ГОТОВО К ВОСПРОИЗВЕДЕНИЮ"; PlayButton.Content = "▶   Слушать";
        }
        UpdateYouTubeQueueView();
        selectedStation = null;
        SaveState(); BuildStationList();
    }

    private static string StationCountLabel(int count)
    {
        var ending = count % 100 is >= 11 and <= 14 ? "станций" : (count % 10) switch { 1 => "станция", 2 or 3 or 4 => "станции", _ => "станций" };
        return $"{count} {ending}";
    }

    private async Task EnsurePlayerAsync()
    {
        if (shutdownCleanupStarted) throw new OperationCanceledException();
        if (player != null) return;
        playerInitTask ??= Task.Run(() =>
        {
            Core.Initialize();
            var library = new LibVLC("--no-video", "--quiet");
            library.SetUserAgent("RadioTray", "RadioTray/1.0");
            var mediaPlayer = new MediaPlayer(library);
            mediaPlayer.Playing += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                PlaybackStatus.Text = "В ЭФИРЕ";
                PlayButton.Content = "❚❚   Пауза";
                RefreshTrackMetadata(currentMedia);
                UpdateYouTubeTrackTime();
            });
            mediaPlayer.EncounteredError += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (!isTryingAlternativeStationUrl && lastPlayedStation is { AlternativeUrl: { Length: > 0 } alternativeUrl } station &&
                    Uri.TryCreate(alternativeUrl, UriKind.Absolute, out var alternativeUri) &&
                    alternativeUri.Scheme is "http" or "https")
                {
                    isTryingAlternativeStationUrl = true;
                    var fallbackStation = CopyStation(station);
                    fallbackStation.Url = alternativeUrl;
                    fallbackStation.AlternativeUrl = null;
                    PlaybackStatus.Text = "ПОВТОРНОЕ ПОДКЛЮЧЕНИЕ К ПОТОКУ";
                    _ = PlayStationAsync(fallbackStation);
                    return;
                }

                ApplyPlayerVolume();
                PlaybackStatus.Text = "Не удалось подключиться к потоку";
            });
            mediaPlayer.EndReached += (_, _) => Dispatcher.BeginInvoke(new Action(() => _ = AdvanceYouTubePlaylistAsync(1)));
            return (library, mediaPlayer);
        });
        try
        {
            var initialized = await playerInitTask;
            if (shutdownCleanupStarted) return;
            vlc = initialized.Library;
            player = initialized.Player;
            ApplyAudioProfile();
            ApplyPlayerVolume();
        }
        catch { playerInitTask = null; throw; }
    }

    private async Task WarmPlayerAsync()
    {
        try
        {
            await EnsurePlayerAsync();
        }
        catch (OperationCanceledException) when (shutdownCleanupStarted)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось заранее подготовить проигрыватель: {ex}");
        }
    }

    private void DisposeCurrentMedia()
    {
        if (currentMedia != null)
        {
            currentMedia.MetaChanged -= MediaMetaChanged;
            currentMedia.Dispose();
            currentMedia = null;
        }

    }

    private void UpdateYouTubeTrackTime()
    {
        if (youtubePlaylistTracks is not { Count: > 0 } || youtubePlaylistTrackIndex < 0 || player == null)
        {
            TrackTimeText.Visibility = Visibility.Collapsed;
            return;
        }

        var duration = player.Length;
        var position = Math.Max(0, player.Time);
        TrackTimeText.Text = $"{FormatTrackTime(position)} / {(duration > 0 ? FormatTrackTime(duration) : "--:--")}";
        TrackTimeText.Visibility = Visibility.Visible;
    }

    private static string FormatTrackTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private async Task<List<YouTubePlaylistTrack>> LoadYouTubePlaylistTracksAsync(string url, CancellationToken cancellationToken)
    {
        var tracks = new List<YouTubePlaylistTrack>();
        var seenTrackIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var video in YouTube.Playlists.GetVideosAsync(url).WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seenTrackIds.Add(video.Id.Value)) continue;

            tracks.Add(new YouTubePlaylistTrack(video.Id.Value, video.Title, SelectThumbnailUrl(video.Thumbnails, 96) ?? string.Empty));
        }
        return tracks;
    }

    private async Task LoadYouTubePlaylistTracksProgressivelyAsync(
        string url,
        List<YouTubePlaylistTrack> tracks,
        List<int> trackOrder,
        TaskCompletionSource<bool> firstTrackLoaded,
        CancellationToken cancellationToken)
    {
        var seenTrackIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            await foreach (var video in YouTube.Playlists.GetVideosAsync(url).WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ReferenceEquals(tracks, youtubePlaylistTracks) || !ReferenceEquals(trackOrder, youtubePlaylistTrackOrder))
                    throw new OperationCanceledException(cancellationToken);

                if (!seenTrackIds.Add(video.Id.Value)) continue;

                var track = new YouTubePlaylistTrack(video.Id.Value, video.Title, SelectThumbnailUrl(video.Thumbnails, 96) ?? string.Empty);
                var trackIndex = tracks.Count;
                tracks.Add(track);
                if (trackIndex == 0)
                    StartYouTubeManifestPrefetch(track.Id);
                var playedCount = Math.Clamp(youtubePlaylistTrackIndex + 1, 0, trackOrder.Count);
                if (isYouTubeShuffleEnabled)
                {
                    trackOrder.Add(trackIndex);
                    var randomIndex = Random.Shared.Next(playedCount, trackOrder.Count);
                    var displacedTrackIndex = trackOrder[randomIndex];
                    trackOrder[randomIndex] = trackOrder[^1];
                    trackOrder[^1] = displacedTrackIndex;
                }
                else
                    trackOrder.Add(trackIndex);

                firstTrackLoaded.TrySetResult(true);
                SignalYouTubePlaylistTracksChanged(tracks);
                PrefetchNextYouTubePlaylistManifest();
            }

            if (tracks.Count == 0)
                firstTrackLoaded.TrySetException(new InvalidOperationException("В плейлисте нет доступных видео."));
        }
        catch (OperationCanceledException)
        {
            firstTrackLoaded.TrySetCanceled(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            firstTrackLoaded.TrySetException(ex);
            System.Diagnostics.Debug.WriteLine($"Не удалось загрузить YouTube-плейлист: {ex}");
        }
        finally
        {
            SignalYouTubePlaylistTracksChanged(tracks);
        }
    }

    private void SignalYouTubePlaylistTracksChanged(List<YouTubePlaylistTrack> tracks)
    {
        if (!ReferenceEquals(tracks, youtubePlaylistTracks)) return;

        UpdateYouTubeQueueView();
        var previousSignal = youtubePlaylistTracksChanged;
        youtubePlaylistTracksChanged = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        previousSignal?.TrySetResult(true);
    }

    private void ToggleYouTubeQueueClick(object sender, RoutedEventArgs e)
    {
        if (YouTubeQueueButton.Visibility != Visibility.Visible) return;

        isYouTubeQueueOpen = !isYouTubeQueueOpen;
        UpdateYouTubeQueueView();
    }

    private void CloseYouTubeQueueClick(object sender, RoutedEventArgs e)
    {
        isYouTubeQueueOpen = false;
        UpdateYouTubeQueueView();
    }

    private async void YouTubeQueueItemClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left ||
            sender is not FrameworkElement { DataContext: YouTubeQueueItem item })
            return;

        e.Handled = true;
        if (item.PlaybackOrderIndex is { } playbackOrderIndex)
        {
            var trackOrder = youtubePlaylistTrackOrder;
            var playlistCancellation = youtubePlaylistCancellation;
            if (trackOrder == null || playbackOrderIndex < 0 || playbackOrderIndex >= trackOrder.Count || playlistCancellation == null)
                return;

            var selectionVersion = ++youtubeQueueSelectionVersion;
            youtubePlaylistPlaybackVersion++;
            youtubeTrackLoadCancellation?.Cancel();
            isAdvancingYouTubePlaylist = true;
            UpdateYouTubeShuffleButton();
            try
            {
                await PlayYouTubePlaylistTrackAsync(playbackOrderIndex, playlistCancellation.Token);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (selectionVersion == youtubeQueueSelectionVersion)
                {
                    isAdvancingYouTubePlaylist = false;
                    UpdateYouTubeShuffleButton();
                }
            }
            return;
        }

        if (item.SearchStation != null && YouTubePlaylistLink.TryGetVideoId(item.SearchStation.Url, out var videoId))
            await PlayStationAsync(item.SearchStation, resumeYouTubeTrackId: videoId);
    }

    private void UpdateYouTubeQueueView()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(UpdateYouTubeQueueView);
            return;
        }

        if (YouTubeQueueButton == null) return;

        var isCurrentYouTubeVideo = YouTubePlaylistLink.TryGetVideoId(currentUrl ?? string.Empty, out _) &&
                                    !YouTubePlaylistLink.TryGetPlaylistId(currentUrl ?? string.Empty, out _);
        var hasPlaybackQueue = currentYouTubePlaylist != null || isCurrentYouTubeVideo;
        var hasSearchQueue = isYouTubePlaylistView && isYouTubeSongSearchMode && youtubeSongSearchResults.Count > 0;
        var hasQueue = hasPlaybackQueue || hasSearchQueue;
        YouTubeQueueButton.Visibility = hasQueue && !isCompactMode ? Visibility.Visible : Visibility.Collapsed;
        YouTubeQueuePanel.Visibility = hasQueue && isYouTubeQueueOpen ? Visibility.Visible : Visibility.Collapsed;
        if (!hasQueue || !isYouTubeQueueOpen) return;

        var tracks = youtubePlaylistTracks;
        var trackOrder = youtubePlaylistTrackOrder;
        var queueItems = new List<YouTubeQueueItem>();
        if (hasPlaybackQueue && tracks != null && trackOrder != null)
        {
            var firstQueueIndex = Math.Clamp(youtubePlaylistTrackIndex, 0, trackOrder.Count);
            for (var orderIndex = firstQueueIndex; orderIndex < trackOrder.Count; orderIndex++)
            {
                var trackIndex = trackOrder[orderIndex];
                if (trackIndex < 0 || trackIndex >= tracks.Count) continue;

                var isCurrent = orderIndex == youtubePlaylistTrackIndex;
                var position = isCurrent
                    ? "▶"
                    : (queueItems.Count + 1).ToString(CultureInfo.InvariantCulture);
                queueItems.Add(new YouTubeQueueItem(position, tracks[trackIndex].Title, isCurrent, orderIndex));
            }
        }
        else if (hasSearchQueue)
        {
            foreach (var result in youtubeSongSearchResults)
            {
                var isCurrent = YouTubePlaylistLink.TryGetVideoId(result.Url, out var videoId) &&
                                string.Equals(videoId, currentYouTubeTrackId, StringComparison.OrdinalIgnoreCase);
                var position = isCurrent
                    ? "▶"
                    : (queueItems.Count + 1).ToString(CultureInfo.InvariantCulture);
                queueItems.Add(new YouTubeQueueItem(position, result.Name, isCurrent, SearchStation: result));
            }
        }

        YouTubeQueueList.ItemsSource = queueItems;
        YouTubeQueueCountText.Text = queueItems.Count == 1 ? "1 трек" : $"{queueItems.Count} треков";
        YouTubeQueueEmptyText.Text = youtubePlaylistLoadingTask is { IsCompleted: false } ||
                                     isYouTubeSongSearchMode && isLoadingYouTubeVideos && queueItems.Count == 0
            ? "Загружаю очередь песен…"
            : "В очереди пока нет песен";
        YouTubeQueueEmptyText.Visibility = queueItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void YouTubePlaylistThumbnailLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Image image && image.IsVisible)
            _ = LoadPlaylistThumbnailForImageAsync(image);
    }

    private void YouTubePlaylistThumbnailDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Image image || !image.IsLoaded || !isYouTubePlaylistView)
            return;

        image.Visibility = Visibility.Visible;
        if (image.IsVisible)
            _ = LoadPlaylistThumbnailForImageAsync(image);
    }

    private async Task LoadPlaylistThumbnailForImageAsync(System.Windows.Controls.Image image)
    {
        if (image.DataContext is not Station playlist ||
            !YouTubePlaylistLink.TryGetPlaylistId(playlist.Url, out _))
            return;

        var playlistUrl = playlist.Url;
        if (image.Tag as string == playlistUrl && image.Source != null) return;
        image.Tag = playlistUrl;
        image.Source = null;
        image.Visibility = Visibility.Visible;

        if (youtubePlaylistThumbnailCache.TryGetValue(playlistUrl, out var cachedThumbnail))
        {
            image.Source = cachedThumbnail;
            return;
        }

        if (!youtubePlaylistThumbnailTasks.TryGetValue(playlistUrl, out var thumbnailTask))
        {
            thumbnailTask = LoadYouTubePlaylistThumbnailWithRetryAsync(playlist, thumbnail =>
                ShowYouTubePlaylistThumbnail(image, playlist, playlistUrl, thumbnail));
            youtubePlaylistThumbnailTasks.Add(playlistUrl, thumbnailTask);
        }

        var thumbnail = await thumbnailTask;
        if (thumbnail == null)
        {
            if (youtubePlaylistThumbnailTasks.TryGetValue(playlistUrl, out var cachedTask) && ReferenceEquals(cachedTask, thumbnailTask))
                youtubePlaylistThumbnailTasks.Remove(playlistUrl);
            return;
        }

        if (!youtubePlaylistThumbnailCache.ContainsKey(playlistUrl))
        {
            youtubePlaylistThumbnailCache.Add(playlistUrl, thumbnail);
            youtubePlaylistThumbnailCacheOrder.Enqueue(playlistUrl);
            while (youtubePlaylistThumbnailCache.Count > YouTubePlaylistThumbnailCacheLimit)
                youtubePlaylistThumbnailCache.Remove(youtubePlaylistThumbnailCacheOrder.Dequeue());
        }
        if (youtubePlaylistThumbnailTasks.TryGetValue(playlistUrl, out var completedTask) && ReferenceEquals(completedTask, thumbnailTask))
            youtubePlaylistThumbnailTasks.Remove(playlistUrl);

        if (!image.IsLoaded || image.Tag as string != playlistUrl || !ReferenceEquals(image.DataContext, playlist))
            return;

        image.Source = thumbnail;
        image.Visibility = Visibility.Visible;
    }

    private static async Task<BitmapSource?> LoadYouTubePlaylistThumbnailWithRetryAsync(
        Station playlist,
        Action<BitmapSource>? previewLoaded)
    {
        var thumbnail = await LoadYouTubePlaylistThumbnailAsync(playlist, previewLoaded);
        if (thumbnail != null) return thumbnail;

        await Task.Delay(TimeSpan.FromMilliseconds(500));
        return await LoadYouTubePlaylistThumbnailAsync(playlist, previewLoaded);
    }

    private void ShowYouTubePlaylistThumbnail(
        System.Windows.Controls.Image image,
        Station playlist,
        string playlistUrl,
        BitmapSource thumbnail)
    {
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!image.IsLoaded || image.Tag as string != playlistUrl || !ReferenceEquals(image.DataContext, playlist))
                return;

            image.Source = thumbnail;
            image.Visibility = Visibility.Visible;
        }));
    }

    private static async Task<BitmapSource?> LoadYouTubePlaylistThumbnailAsync(
        Station playlist,
        Action<BitmapSource>? previewLoaded = null)
    {
        if (!string.IsNullOrWhiteSpace(playlist.Logo))
        {
            using var previewTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var preview = await LoadPlaylistVideoThumbnailAsync(playlist.Logo, previewTimeout.Token);
                if (preview != null)
                {
                    previewLoaded?.Invoke(preview);
                    return preview;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        using var queueTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var acquiredLoadSlot = false;
        try
        {
            await YouTubePlaylistThumbnailLoadLimit.WaitAsync(queueTimeout.Token);
            acquiredLoadSlot = true;
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var videosSeen = 0;
            await foreach (var video in YouTube.Playlists.GetVideosAsync(playlist.Url).WithCancellation(cancellation.Token))
            {
                var thumbnailUrl = SelectThumbnailUrl(video.Thumbnails, 96);
                if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                {
                    var thumbnail = await LoadPlaylistVideoThumbnailAsync(thumbnailUrl, cancellation.Token);
                    if (thumbnail != null)
                    {
                        previewLoaded?.Invoke(thumbnail);
                        return thumbnail;
                    }
                }
                if (++videosSeen >= 20) break;
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось загрузить обложку YouTube-плейлиста '{playlist.Url}': {ex.Message}");
            return null;
        }
        finally
        {
            if (acquiredLoadSlot) YouTubePlaylistThumbnailLoadLimit.Release();
        }
    }

    private static async Task<BitmapImage?> LoadPlaylistVideoThumbnailAsync(string thumbnailUrl, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(thumbnailUrl, UriKind.Absolute, out var thumbnailUri) || thumbnailUri.Scheme != Uri.UriSchemeHttps)
            return null;

        if (YouTubeThumbnailCache.TryGetValue(thumbnailUrl, out var cachedImage))
            return cachedImage;

        try
        {
            var imageBytes = await MetadataHttp.GetByteArrayAsync(thumbnailUri, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using var imageStream = new MemoryStream(imageBytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = imageStream;
            image.EndInit();
            image.Freeze();

            YouTubeThumbnailCache.TryAdd(thumbnailUrl, image);
            TrimYouTubeThumbnailCache();
            return YouTubeThumbnailCache.TryGetValue(thumbnailUrl, out cachedImage) ? cachedImage : image;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось загрузить миниатюру видео YouTube: {ex.Message}");
            return null;
        }
    }

    private static void TrimYouTubeThumbnailCache()
    {
        var excessCount = YouTubeThumbnailCache.Count - YouTubeThumbnailCacheLimit;
        if (excessCount <= 0) return;

        foreach (var thumbnailUrl in YouTubeThumbnailCache.Keys)
        {
            if (excessCount-- <= 0) break;
            YouTubeThumbnailCache.TryRemove(thumbnailUrl, out _);
        }
    }

    private static string? SelectThumbnailUrl(IEnumerable<Thumbnail> thumbnails, int minimumWidth)
    {
        string? selectedUrl = null;
        string? widestUrl = null;
        int? selectedWidth = null;
        int? widestWidth = null;

        foreach (var thumbnail in thumbnails)
        {
            var width = thumbnail.Resolution.Width;
            if (width >= minimumWidth && (selectedWidth == null || width < selectedWidth))
            {
                selectedUrl = thumbnail.Url;
                selectedWidth = width;
            }
            if (widestWidth == null || width > widestWidth)
            {
                widestUrl = thumbnail.Url;
                widestWidth = width;
            }
        }

        return selectedUrl ?? widestUrl;
    }

    private void StartYouTubeThumbnailLoad(YouTubePlaylistTrack track)
    {
        CancelYouTubeThumbnailLoad();
        currentYouTubeThumbnailTrackId = track.Id;
        if (!Uri.TryCreate(track.ThumbnailUrl, UriKind.Absolute, out var thumbnailUri) || thumbnailUri.Scheme != Uri.UriSchemeHttps)
            return;

        var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        youtubeThumbnailCancellation = cancellation;
        _ = LoadYouTubeThumbnailAsync(track.Id, thumbnailUri, cancellation.Token);
    }

    private async Task LoadYouTubeThumbnailAsync(string trackId, Uri thumbnailUri, CancellationToken cancellationToken)
    {
        try
        {
            var image = await LoadPlaylistVideoThumbnailAsync(thumbnailUri.ToString(), cancellationToken);
            if (image == null) return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested || currentYouTubeThumbnailTrackId != trackId)
                    return;

                YouTubeThumbnailImage.Source = image;
                YouTubeThumbnailImage.Visibility = Visibility.Visible;
                PlayerStationGlyph.Visibility = Visibility.Collapsed;
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось загрузить обложку YouTube ({trackId}): {ex}");
        }
    }

    private void CancelYouTubeThumbnailLoad()
    {
        youtubeThumbnailCancellation?.Cancel();
        youtubeThumbnailCancellation?.Dispose();
        youtubeThumbnailCancellation = null;
        currentYouTubeThumbnailTrackId = null;
        if (YouTubeThumbnailImage == null) return;
        YouTubeThumbnailImage.Source = null;
        YouTubeThumbnailImage.Visibility = Visibility.Collapsed;
        PlayerStationGlyph.Visibility = Visibility.Visible;
    }

    private void StartYouTubeManifestPrefetch(string trackId)
    {
        if (youtubePlaylistCancellation is not { } playlistCancellation ||
            string.Equals(youtubeManifestPrefetchTrackId, trackId, StringComparison.OrdinalIgnoreCase))
            return;

        CancelYouTubeManifestPrefetch();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(playlistCancellation.Token);
        youtubeManifestPrefetchCancellation = cancellation;
        youtubeManifestPrefetchTrackId = trackId;
        var manifestTask = YouTube.Videos.Streams.GetManifestAsync(trackId, cancellation.Token).AsTask();
        youtubeManifestPrefetchTask = manifestTask;
        _ = ObserveYouTubeManifestPrefetchAsync(manifestTask, trackId);
    }

    private async Task ObserveYouTubeManifestPrefetchAsync(Task<StreamManifest> manifestTask, string trackId)
    {
        try
        {
            await manifestTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось заранее подготовить видео ({trackId}): {ex}");
        }
    }

    private void PrefetchNextYouTubePlaylistManifest()
    {
        var tracks = youtubePlaylistTracks;
        var trackOrder = youtubePlaylistTrackOrder;
        var nextIndex = youtubePlaylistTrackIndex + 1;
        if (tracks == null || trackOrder == null || nextIndex < 0 || nextIndex >= trackOrder.Count ||
            trackOrder[nextIndex] < 0 || trackOrder[nextIndex] >= tracks.Count)
            return;

        StartYouTubeManifestPrefetch(tracks[trackOrder[nextIndex]].Id);
    }

    private void CancelYouTubeManifestPrefetch()
    {
        youtubeManifestPrefetchCancellation?.Cancel();
        youtubeManifestPrefetchCancellation?.Dispose();
        youtubeManifestPrefetchCancellation = null;
        youtubeManifestPrefetchTask = null;
        youtubeManifestPrefetchTrackId = null;
    }

    private async Task<bool> PlayYouTubePlaylistTrackAsync(int index, CancellationToken cancellationToken)
    {
        var tracks = youtubePlaylistTracks;
        var trackOrder = youtubePlaylistTrackOrder;
        if (tracks == null || trackOrder == null || index < 0 || index >= trackOrder.Count) return false;

        var track = tracks[trackOrder[index]];
        using var trackLoadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        youtubeTrackLoadCancellation?.Cancel();
        youtubeTrackLoadCancellation = trackLoadCancellation;
        var trackLoadToken = trackLoadCancellation.Token;
        CancellationTokenSource? consumedPrefetchCancellation = null;
        try
        {
            PlaybackStatus.Text = "ПОДКЛЮЧЕНИЕ К YOUTUBE";
            if (YouTubePlaylistLink.TryGetVideoId(currentUrl ?? string.Empty, out _) &&
                !YouTubePlaylistLink.TryGetPlaylistId(currentUrl ?? string.Empty, out _))
                NowPlaying.Text = track.Title;
            CurrentTrackText.Text = track.Title;
            TrackTimeText.Visibility = Visibility.Collapsed;
            StartYouTubeThumbnailLoad(track);
            Task<StreamManifest>? prefetchedManifestTask = null;
            if (string.Equals(youtubeManifestPrefetchTrackId, track.Id, StringComparison.OrdinalIgnoreCase))
            {
                prefetchedManifestTask = youtubeManifestPrefetchTask;
                consumedPrefetchCancellation = youtubeManifestPrefetchCancellation;
                youtubeManifestPrefetchTask = null;
                youtubeManifestPrefetchCancellation = null;
                youtubeManifestPrefetchTrackId = null;
            }
            else
            {
                CancelYouTubeManifestPrefetch();
            }

            var manifest = prefetchedManifestTask == null
                ? await YouTube.Videos.Streams.GetManifestAsync(track.Id, trackLoadToken)
                : await prefetchedManifestTask.WaitAsync(trackLoadToken);
            var audioStream = manifest.GetAudioOnlyStreams().GetWithHighestBitrate();
            trackLoadToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(tracks, youtubePlaylistTracks)) return false;

            player!.Stop();
            metadataTimer.Stop();
            icyCancellation?.Cancel();
            DisposeCurrentMedia();
            youtubePlaylistTrackIndex = index;
            UpdateYouTubeQueueView();
            currentYouTubeTrackId = track.Id;
            if (currentYouTubePlaylist != null)
                currentYouTubePlaylist.YouTubeLastTrackId = track.Id;
            SaveState();
            currentStationName = track.Title;
            lastTrackMetadata = null;
            lastTrackMetadataFromPrimarySource = false;
            lastAdMetadata = null;
            Interlocked.Exchange(ref lastIcyMetadataTicks, 0);
            mediaMetadataHoldUntilUtc = DateTime.MinValue;
            advertisementBreak = false;
            advertisementBreakFromStream = false;
            currentMedia = new Media(vlc!, new Uri(audioStream.Url));
            currentMedia.AddOption($":network-caching={preferences.NetworkBufferMs}");
            currentMedia.MetaChanged += MediaMetaChanged;
            ApplyPlayerVolume();
            PlaybackStatus.Text = "ПОДГОТОВКА ТРЕКА";
            player.Play(currentMedia);
            metadataTimer.Start();
            PrefetchNextYouTubePlaylistManifest();
            return true;
        }
        catch (OperationCanceledException) when (trackLoadToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"YouTube track failed ({track.Id}): {ex}");
            if (currentYouTubeThumbnailTrackId == track.Id)
                CancelYouTubeThumbnailLoad();
            PlaybackStatus.Text = "Не удалось загрузить видео из плейлиста";
            return false;
        }
        finally
        {
            consumedPrefetchCancellation?.Dispose();
            if (ReferenceEquals(youtubeTrackLoadCancellation, trackLoadCancellation))
                youtubeTrackLoadCancellation = null;
        }
    }

    private async Task AdvanceYouTubePlaylistAsync(int direction)
    {
        if (currentYouTubePlaylist == null)
        {
            if (YouTubePlaylistLink.TryGetVideoId(currentUrl ?? string.Empty, out _) &&
                !YouTubePlaylistLink.TryGetPlaylistId(currentUrl ?? string.Empty, out _))
            {
                TrackTimeText.Visibility = Visibility.Collapsed;
                PlaybackStatus.Text = "ПЕСНЯ ЗАВЕРШЕНА";
                PlayButton.Content = "▶   Слушать";
            }
            return;
        }

        if (isAdvancingYouTubePlaylist || youtubePlaylistTracks is not { Count: > 0 } ||
            youtubePlaylistTrackOrder is not { Count: > 0 } ||
            youtubePlaylistCancellation is not { } playlistCancellation)
            return;

        var playlistToken = playlistCancellation.Token;
        var playbackVersion = ++youtubePlaylistPlaybackVersion;
        isAdvancingYouTubePlaylist = true;
        UpdateYouTubeShuffleButton();
        try
        {
            var index = youtubePlaylistTrackIndex + direction;
            while (index >= 0)
            {
                if (playbackVersion != youtubePlaylistPlaybackVersion) return;
                playlistToken.ThrowIfCancellationRequested();
                var trackOrder = youtubePlaylistTrackOrder;
                if (trackOrder == null) break;
                if (index >= trackOrder.Count)
                {
                    if (direction <= 0) break;

                    if (youtubePlaylistLoadingTask is { IsCompleted: false })
                    {
                        var tracksChanged = youtubePlaylistTracksChanged;
                        if (tracksChanged == null) break;
                        await Task.WhenAny(tracksChanged.Task, youtubePlaylistLoadingTask);
                        if (playbackVersion != youtubePlaylistPlaybackVersion) return;
                        playlistToken.ThrowIfCancellationRequested();
                        continue;
                    }

                    break;
                }

                if (await PlayYouTubePlaylistTrackAsync(index, playlistToken)) return;
                if (playbackVersion != youtubePlaylistPlaybackVersion) return;
                index += direction;
            }

            if (direction > 0)
            {
                player?.Stop();
                TrackTimeText.Visibility = Visibility.Collapsed;
                PlaybackStatus.Text = youtubePlaylistTrackIndex >= 0
                    ? "ОЧЕРЕДЬ ЗАВЕРШЕНА"
                    : "НЕ УДАЛОСЬ ВОСПРОИЗВЕСТИ ОЧЕРЕДЬ";
                PlayButton.Content = "▶   Слушать";
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (playbackVersion == youtubePlaylistPlaybackVersion)
            {
                isAdvancingYouTubePlaylist = false;
                UpdateYouTubeShuffleButton();
            }
        }
    }

    private void ShuffleYouTubePlaylistClick(object sender, RoutedEventArgs e)
    {
        if (youtubePlaylistTracks is not { Count: > 0 } || youtubePlaylistTrackOrder == null || isAdvancingYouTubePlaylist)
            return;

        isYouTubeShuffleEnabled = !isYouTubeShuffleEnabled;
        if (currentYouTubePlaylist != null)
            currentYouTubePlaylist.YouTubeShuffleEnabled = isYouTubeShuffleEnabled;
        var playedCount = Math.Clamp(youtubePlaylistTrackIndex + 1, 0, youtubePlaylistTrackOrder.Count);
        if (isYouTubeShuffleEnabled)
            ShuffleYouTubeTracksFrom(youtubePlaylistTrackOrder, playedCount);
        else
            youtubePlaylistTrackOrder.Sort(playedCount, youtubePlaylistTrackOrder.Count - playedCount, Comparer<int>.Default);
        PrefetchNextYouTubePlaylistManifest();
        UpdateYouTubeShuffleButton();
        UpdateYouTubeQueueView();
        SaveState();
    }

    private static void ShuffleYouTubeTracks(List<int> tracks) => ShuffleYouTubeTracksFrom(tracks, 0);

    private static void ShuffleYouTubeTracksFrom(List<int> tracks, int startIndex)
    {
        for (var index = tracks.Count - 1; index > startIndex; index--)
        {
            var otherIndex = Random.Shared.Next(startIndex, index + 1);
            (tracks[index], tracks[otherIndex]) = (tracks[otherIndex], tracks[index]);
        }
    }

    private void UpdateYouTubeShuffleButton()
    {
        if (ShuffleYouTubePlaylistButton == null) return;

        var hasPlaylist = currentYouTubePlaylist != null && youtubePlaylistTracks is { Count: > 0 };
        ShuffleYouTubePlaylistButton.Visibility = hasPlaylist ? Visibility.Visible : Visibility.Collapsed;
        ShuffleYouTubePlaylistButton.IsEnabled = hasPlaylist && !isAdvancingYouTubePlaylist;
        ShuffleYouTubePlaylistButton.ToolTip = isYouTubeShuffleEnabled ? "Перемешивание включено" : "Включить перемешивание";
        ShuffleYouTubePlaylistButton.SetResourceReference(Button.ForegroundProperty, isYouTubeShuffleEnabled ? "ShuffleActiveBorder" : "Muted");
        ShuffleYouTubePlaylistButton.SetResourceReference(Button.BackgroundProperty, isYouTubeShuffleEnabled ? "ShuffleActiveBackground" : "ShuffleBackground");
        ShuffleYouTubePlaylistButton.SetResourceReference(Button.BorderBrushProperty, isYouTubeShuffleEnabled ? "ShuffleActiveBorder" : "ShuffleBorder");
    }

    private async Task PlayStationAsync(
        Station station,
        string? resumeYouTubeTrackId = null,
        bool retryYouTubePlaylistFromStart = false)
    {
        var isYouTubePlaylist = YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _);
        var isYouTubeVideo = YouTubePlaylistLink.TryGetVideoId(station.Url, out var videoId) && !isYouTubePlaylist;
        var previousYouTubeTrackId = (isYouTubePlaylist || isYouTubeVideo) &&
            string.Equals(currentUrl, station.Url, StringComparison.OrdinalIgnoreCase)
                ? currentYouTubeTrackId
                : null;
        currentYouTubePlaylist = isYouTubePlaylist
            ? youtubePlaylists.FirstOrDefault(playlist =>
                playlist.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase)) ?? station
            : null;
        isYouTubeQueueOpen = false;
        var effectiveResumeYouTubeTrackId = (isYouTubePlaylist || isYouTubeVideo) && !retryYouTubePlaylistFromStart
            ? resumeYouTubeTrackId ?? previousYouTubeTrackId ?? currentYouTubePlaylist?.YouTubeLastTrackId ?? (isYouTubeVideo ? videoId : null)
            : null;
        isYouTubeShuffleEnabled =
            currentYouTubePlaylist?.YouTubeShuffleEnabled ?? isYouTubePlaylist;
        CancelYouTubeThumbnailLoad();
        CancelYouTubeManifestPrefetch();
        youtubePlaylistCancellation?.Cancel();
        youtubePlaylistCancellation?.Dispose();
        youtubePlaylistCancellation = null;
        youtubePlaylistLoadingTask = null;
        youtubePlaylistTracksChanged = null;
        youtubePlaylistTracks = null;
        youtubePlaylistTrackOrder = null;
        youtubePlaylistTrackIndex = -1;
        UpdateYouTubeShuffleButton();
        UpdateYouTubeTrackTime();
        UpdateYouTubeQueueView();
        stationSwitchCancellation?.Cancel();
        var switchCancellation = new CancellationTokenSource();
        stationSwitchCancellation = switchCancellation;
        var cancellationToken = switchCancellation.Token;
        isTryingAlternativeStationUrl = false;
        if (isYouTubePlaylist || isYouTubeVideo)
            youtubePlaylistCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!string.IsNullOrWhiteSpace(effectiveResumeYouTubeTrackId))
            StartYouTubeManifestPrefetch(effectiveResumeYouTubeTrackId);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var savedStation = stations.FirstOrDefault(x => x.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase));
            lastPlayedStation = new Station { Name = station.Name, Url = station.Url, AlternativeUrl = station.AlternativeUrl, Homepage = station.Homepage, Favorite = savedStation?.Favorite ?? station.Favorite, Logo = station.Logo, Country = station.Country, CountryCode = station.CountryCode, Tags = station.Tags, Language = station.Language, StationUuid = station.StationUuid, Bitrate = station.Bitrate };
            selectedStation = savedStation ?? station;
            currentUrl = station.Url;
            currentYouTubeTrackId = effectiveResumeYouTubeTrackId;
            NowPlaying.Text = station.Name;
            var hideSeparateTrackTitle = isYouTubeVideo;
            TrackInfoRow.Visibility = hideSeparateTrackTitle ? Visibility.Collapsed : Visibility.Visible;
            PlayerCardLayout.RowDefinitions[1].Height = hideSeparateTrackTitle ? new GridLength(0) : new GridLength(19);
            CurrentTrackText.Text = "Ожидание названия песни…";
            PlaybackStatus.ToolTip = null;
            PlayButton.Content = "◌   Запуск…";
            PlaybackStatus.Text = "ПОДГОТОВКА ПРОИГРЫВАТЕЛЯ";
            SaveState();
            var playerInitialization = EnsurePlayerAsync();
            List<YouTubePlaylistTrack>? playlistTracks = null;
            var playlistLoadedProgressively = isYouTubePlaylist &&
                string.IsNullOrWhiteSpace(effectiveResumeYouTubeTrackId);
            if (isYouTubePlaylist)
            {
                PlaybackStatus.Text = "ЗАГРУЗКА YOUTUBE-ПЛЕЙЛИСТА";
                if (playlistLoadedProgressively)
                {
                    playlistTracks = [];
                    youtubePlaylistTracks = playlistTracks;
                    var trackOrder = new List<int>();
                    youtubePlaylistTrackOrder = trackOrder;
                    youtubePlaylistTracksChanged = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var firstTrackLoaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    youtubePlaylistLoadingTask = LoadYouTubePlaylistTracksProgressivelyAsync(
                        station.Url,
                        playlistTracks,
                        trackOrder,
                        firstTrackLoaded,
                        youtubePlaylistCancellation?.Token ?? cancellationToken);
                    await Task.WhenAll(playerInitialization, firstTrackLoaded.Task);
                }
                else
                {
                    var playlistLoading = LoadYouTubePlaylistTracksAsync(station.Url, cancellationToken);
                    await Task.WhenAll(playerInitialization, playlistLoading);
                    playlistTracks = await playlistLoading;
                }

                if (playlistTracks.Count == 0)
                    throw new InvalidOperationException("В плейлисте нет доступных видео.");
            }
            else if (isYouTubeVideo)
            {
                PlaybackStatus.Text = "ЗАГРУЗКА ПЕСНИ";
                var matchingSearchResults = youtubeSongSearchResults
                    .Select(result => YouTubePlaylistLink.TryGetVideoId(result.Url, out var resultId)
                        ? new YouTubePlaylistTrack(resultId, result.Name, result.Logo ?? "")
                        : null)
                    .Where(track => track != null)
                    .Cast<YouTubePlaylistTrack>()
                    .ToList();
                if (!matchingSearchResults.Any(track => track.Id.Equals(videoId, StringComparison.OrdinalIgnoreCase)))
                    matchingSearchResults.Insert(0, new YouTubePlaylistTrack(videoId, station.Name, station.Logo ?? ""));
                matchingSearchResults = matchingSearchResults
                    .DistinctBy(track => track.Id, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                playlistTracks = matchingSearchResults;
                await playerInitialization;
            }
            else
            {
                await playerInitialization;
            }
            cancellationToken.ThrowIfCancellationRequested();
            metadataTimer.Stop();
            icyCancellation?.Cancel();
            player!.Stop();
            DisposeCurrentMedia();
            lastTrackMetadata = null;
            lastTrackMetadataFromPrimarySource = false;
            lastAdMetadata = null;
            Interlocked.Exchange(ref lastIcyMetadataTicks, 0);
            mediaMetadataHoldUntilUtc = DateTime.MinValue;
            advertisementBreak = false;
            advertisementBreakFromStream = false;
            if (playlistTracks != null)
            {
                List<int> trackOrder;
                var resumeTrackIndex = -1;
                if (!playlistLoadedProgressively)
                {
                    youtubePlaylistTracks = playlistTracks;
                    trackOrder = Enumerable.Range(0, playlistTracks.Count).ToList();
                    youtubePlaylistTrackOrder = trackOrder;
                    resumeTrackIndex = string.IsNullOrWhiteSpace(effectiveResumeYouTubeTrackId)
                        ? -1
                        : playlistTracks.FindIndex(track => track.Id.Equals(effectiveResumeYouTubeTrackId, StringComparison.OrdinalIgnoreCase));
                    if (resumeTrackIndex < 0 && !string.IsNullOrWhiteSpace(effectiveResumeYouTubeTrackId))
                    {
                        try
                        {
                            var resumedVideo = await YouTube.Videos.GetAsync(effectiveResumeYouTubeTrackId, cancellationToken);
                            playlistTracks.Insert(0, new YouTubePlaylistTrack(
                                resumedVideo.Id.Value,
                                resumedVideo.Title,
                                SelectThumbnailUrl(resumedVideo.Thumbnails, 96) ?? string.Empty));
                            trackOrder = Enumerable.Range(0, playlistTracks.Count).ToList();
                            youtubePlaylistTrackOrder = trackOrder;
                            resumeTrackIndex = 0;
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Не удалось найти сохранённое видео в плейлисте ({effectiveResumeYouTubeTrackId}): {ex}");
                        }
                    }
                    if (isYouTubeShuffleEnabled)
                    {
                        if (resumeTrackIndex >= 0)
                        {
                            trackOrder.Remove(resumeTrackIndex);
                            trackOrder.Insert(0, resumeTrackIndex);
                            ShuffleYouTubeTracksFrom(trackOrder, 1);
                        }
                        else
                        {
                            ShuffleYouTubeTracks(trackOrder);
                        }
                    }
                }
                else
                {
                    trackOrder = youtubePlaylistTrackOrder ?? throw new InvalidOperationException("Не удалось подготовить очередь YouTube-плейлиста.");
                }
                isAdvancingYouTubePlaylist = true;
                UpdateYouTubeShuffleButton();
                try
                {
                    using var playlistStartCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken,
                        youtubePlaylistCancellation?.Token ?? cancellationToken);
                    var startIndex = resumeTrackIndex < 0
                        ? 0
                        : trackOrder.IndexOf(resumeTrackIndex);
                    var trackIndex = startIndex;
                    var wrappedToStart = false;
                    var trackStarted = false;
                    while (!trackStarted)
                    {
                        playlistStartCancellation.Token.ThrowIfCancellationRequested();
                        if (youtubePlaylistTrackOrder is not { } currentTrackOrder) break;

                        if (wrappedToStart && trackIndex >= startIndex) break;

                        if (trackIndex < currentTrackOrder.Count)
                        {
                            trackStarted = await PlayYouTubePlaylistTrackAsync(trackIndex, playlistStartCancellation.Token);
                            trackIndex++;
                            continue;
                        }

                        if (youtubePlaylistLoadingTask is not { IsCompleted: false }) break;
                        var tracksChanged = youtubePlaylistTracksChanged;
                        if (tracksChanged != null)
                        {
                            await Task.WhenAny(tracksChanged.Task, youtubePlaylistLoadingTask);
                            continue;
                        }

                        if (!playlistLoadedProgressively && !wrappedToStart && startIndex > 0)
                        {
                            wrappedToStart = true;
                            trackIndex = 0;
                            continue;
                        }

                        break;
                    }

                    if (!trackStarted)
                    {
                        PlaybackStatus.Text = "Не удалось загрузить видео из плейлиста";
                        PlayButton.Content = "▶   Повторить";
                    }
                }
                finally
                {
                    isAdvancingYouTubePlaylist = false;
                    UpdateYouTubeShuffleButton();
                }
                return;
            }

            currentStationName = station.Name;
            PlaybackStatus.Text = "ПОДКЛЮЧЕНИЕ К ЭФИРУ";
            currentMedia = new Media(vlc!, new Uri(station.Url));
            currentMedia.AddOption($":network-caching={preferences.NetworkBufferMs}");
            currentMedia.MetaChanged += MediaMetaChanged;
            ApplyPlayerVolume();
            player.Play(currentMedia);
            metadataTimer.Start();
            StartIcyMetadataMonitor(station);
            RefreshTrackMetadata(currentMedia);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (isYouTubePlaylist && !retryYouTubePlaylistFromStart && !cancellationToken.IsCancellationRequested)
            {
                System.Diagnostics.Debug.WriteLine($"Не удалось запустить YouTube-плейлист; повторяю запуск: {ex}");
                PlaybackStatus.Text = "ПОВТОРНЫЙ ЗАПУСК ПЛЕЙЛИСТА";
                CurrentTrackText.Text = "Запуск с начала плейлиста…";
                await PlayStationAsync(station, retryYouTubePlaylistFromStart: true);
                return;
            }

            ApplyPlayerVolume();
            PlaybackStatus.Text = "ОШИБКА ЗАПУСКА ПРОИГРЫВАТЕЛЯ";
            CurrentTrackText.Text = isYouTubePlaylist
                ? "Не удалось запустить YouTube-плейлист"
                : "Не удалось запустить воспроизведение";
            PlaybackStatus.ToolTip = ex.Message;
            PlayButton.Content = "▶   Повторить";
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            if (ReferenceEquals(stationSwitchCancellation, switchCancellation))
                stationSwitchCancellation = null;
            switchCancellation.Dispose();
        }
    }

    public async void TogglePlayback()
    {
        if (player?.State == VLCState.Paused)
        {
            player.Play();
            metadataTimer.Start();
            PlayButton.Content = "❚❚   Пауза";
            PlaybackStatus.Text = "В ЭФИРЕ";
            return;
        }

        if (player?.IsPlaying == true)
        {
            stationSwitchCancellation?.Cancel();
            if (isAdvancingYouTubePlaylist)
                youtubeTrackLoadCancellation?.Cancel();
            ApplyPlayerVolume();
            metadataTimer.Stop(); icyCancellation?.Cancel(); player.Pause(); PlayButton.Content = "▶   Продолжить"; PlaybackStatus.Text = "ПАУЗА"; return;
        }
        var station = selectedStation ?? (currentUrl != null ? stations.FirstOrDefault(x => x.Url == currentUrl) : stations.FirstOrDefault());
        if (station != null) await PlayStationAsync(station);
    }

    private void PlayPauseClick(object sender, RoutedEventArgs e) => TogglePlayback();

    public void StartSleepTimer(int minutes)
    {
        if (minutes <= 0) return;
        sleepTimerEndsAtUtc = DateTime.UtcNow.AddMinutes(minutes);
        sleepTimer.Stop();
        sleepTimer.Start();
        UpdateSleepTimerText();
    }

    public void CancelSleepTimer()
    {
        sleepTimer.Stop();
        sleepTimerEndsAtUtc = DateTime.MinValue;
        tray?.SetSleepTimerText(null);
    }

    private void SleepTimerTick(object? sender, EventArgs e)
    {
        var remaining = sleepTimerEndsAtUtc - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            FinishSleepTimer();
            return;
        }
        UpdateSleepTimerText();
    }

    private void FinishSleepTimer()
    {
        CancelSleepTimer();
        stationSwitchCancellation?.Cancel();
        metadataTimer.Stop();
        icyCancellation?.Cancel();
        player?.Stop();
        PlayButton.Content = "▶   Слушать";
        PlaybackStatus.Text = "ТАЙМЕР СНА · ЭФИР ОСТАНОВЛЕН";
    }

    private void ApplyPlayerVolume()
    {
        if (player == null) return;
        player.Volume = (int)Math.Round(VolumeSlider.Value);
    }

    private void ApplyAudioProfile()
    {
        if (player == null) return;
        var profileId = string.IsNullOrWhiteSpace(preferences.AudioProfileName)
            ? AudioEqualizerProfiles.GetLegacyId(preferences.AudioProfile)
            : preferences.AudioProfileName;
        if (profileId == "original")
        {
            player.UnsetEqualizer();
            return;
        }

        var preset = AudioEqualizerProfiles.Find(profileId);
        var customProfile = profileId.StartsWith("custom:", StringComparison.Ordinal)
            ? preferences.CustomAudioProfiles?.FirstOrDefault(profile => profile.Id == profileId[7..])
            : null;
        var gains = profileId == AudioEqualizerProfiles.ManualId
            ? preferences.AudioEqualizerGains
            : preset?.Gains ?? customProfile?.Gains;
        var preamp = profileId == AudioEqualizerProfiles.ManualId
            ? preferences.AudioEqualizerPreamp
            : preset?.Preamp ?? customProfile?.Preamp ?? 0f;
        if (gains == null)
        {
            player.UnsetEqualizer();
            return;
        }

        using var equalizer = new Equalizer();
        equalizer.SetPreamp(Math.Clamp(float.IsFinite(preamp) ? preamp : 0f, -12f, 0f));
        for (uint band = 0; band < Math.Min((uint)gains.Length, equalizer.BandCount); band++)
        {
            var gain = gains[band];
            equalizer.SetAmp(Math.Clamp(float.IsFinite(gain) ? gain : 0f, -12f, 12f), band);
        }
        player.SetEqualizer(equalizer);
    }

    private void UpdateSleepTimerText()
    {
        var remaining = sleepTimerEndsAtUtc - DateTime.UtcNow;
        tray?.SetSleepTimerText($"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}");
    }

    private void MediaMetaChanged(object? sender, MediaMetaChangedEventArgs e)
    {
        if (sender is not Media media) return;
        Dispatcher.BeginInvoke(() => RefreshTrackMetadata(media));
    }

    private void RefreshTrackMetadata(Media? media)
    {
        if (youtubePlaylistTracks != null) return;
        if (media == null || !ReferenceEquals(media, currentMedia) || player?.IsPlaying != true) return;
        try
        {
            var nowPlaying = NormalizeTrackTitle(media.Meta(MetadataType.NowPlaying));
            var title = NormalizeTrackTitle(media.Meta(MetadataType.Title));
            var artist = NormalizeTrackTitle(media.Meta(MetadataType.Artist));
            string? track = null;
            if (!IsUnusableTrackTitle(nowPlaying, currentStationName))
                track = nowPlaying;
            if (track == null && !string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(title))
            {
                var artistAndTitle = $"{artist} — {title}";
                if (!IsUnusableTrackTitle(artistAndTitle, currentStationName)) track = artistAndTitle;
            }
            if (track == null && !IsUnusableTrackTitle(title, currentStationName))
                track = title;
            PublishTrack(currentStationName, track, playerUpdate: true);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private void StartIcyMetadataMonitor(Station station)
    {
        icyCancellation?.Cancel();
        icyCancellation?.Dispose();
        icyCancellation = new CancellationTokenSource();
        if (TryGetMetadataPageUri(station.Homepage, out var homepage))
            _ = MonitorWebsiteMetadataAsync(station, homepage, icyCancellation.Token);
        _ = MonitorIcecastStatusAsync(station, icyCancellation.Token);
        _ = MonitorIcyMetadataAsync(station, icyCancellation.Token);
        if (IsDfmStation(station))
            _ = MonitorDfmMetadataAsync(station, icyCancellation.Token);
    }

    private static bool IsDfmStation(Station station)
    {
        if (Uri.TryCreate(station.Homepage, UriKind.Absolute, out var homepage) &&
            (homepage.Host.Equals("dfm.ru", StringComparison.OrdinalIgnoreCase) || homepage.Host.EndsWith(".dfm.ru", StringComparison.OrdinalIgnoreCase)))
            return true;

        return Uri.TryCreate(station.Url, UriKind.Absolute, out var streamUri) &&
            streamUri.Host.Contains("dfm", StringComparison.OrdinalIgnoreCase) &&
            streamUri.Host.EndsWith("hostingradio.ru", StringComparison.OrdinalIgnoreCase) &&
            NormalizeStationName(station.Name).Contains("dfm", StringComparison.Ordinal);
    }

    private async Task MonitorDfmMetadataAsync(Station station, CancellationToken token)
    {
        DfmStationInfo? dfmStation = null;
        while (!token.IsCancellationRequested && dfmStation == null)
        {
            var lookupFailed = false;
            try { dfmStation = await FindDfmStationSlugAsync(station, token); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                lookupFailed = true;
                System.Diagnostics.Debug.WriteLine($"DFM station lookup failed for {station.Name}: {ex.Message}");
            }

            if (!lookupFailed) break;
            try { await Task.Delay(TimeSpan.FromSeconds(30), token); }
            catch (OperationCanceledException) { return; }
        }

        if (dfmStation == null)
        {
            System.Diagnostics.Debug.WriteLine($"DFM station was not matched: {station.Name} ({station.Url})");
            return;
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                using var endpointTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                endpointTimeout.CancelAfter(TimeSpan.FromSeconds(8));
                var endpoint = $"https://dfm.ru/api/n/legend?slug={Uri.EscapeDataString(dfmStation.Slug)}&limit=1";
                using var response = await MetadataHttp.GetAsync(endpoint, endpointTimeout.Token);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(endpointTimeout.Token);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: endpointTimeout.Token);
                var root = document.RootElement;
                var tracks = TryGetPropertyIgnoreCase(root, "result", out var result) &&
                    TryGetPropertyIgnoreCase(result, "data", out var data) && data.ValueKind == JsonValueKind.Array
                    ? data.EnumerateArray().FirstOrDefault()
                    : default;
                if (tracks.ValueKind == JsonValueKind.Object)
                {
                    var artist = NormalizeTrackTitle(ReadStringProperty(tracks, "artist"));
                    var title = NormalizeTrackTitle(ReadStringProperty(tracks, "title"));
                    var metadata = NormalizeTrackTitle(ReadStringProperty(tracks, "metadata"));
                    var track = !string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(title) &&
                        !artist.Equals(title, StringComparison.OrdinalIgnoreCase)
                        ? $"{artist} — {title}"
                        : title ?? metadata;
                    if (!IsUnusableTrackTitle(track, station.Name) && !IsUnusableTrackTitle(track, dfmStation.Title))
                        PublishTrack(station.Name, track, streamUpdate: true, playerUpdate: true);
                }
            }
            catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"DFM metadata unavailable for {station.Name}: {ex.Message}"); }

            try { await Task.Delay(TimeSpan.FromSeconds(15), token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static async Task<DfmStationInfo?> FindDfmStationSlugAsync(Station station, CancellationToken token)
    {
        await DfmStationDirectorySemaphore.WaitAsync(token);
        try
        {
            if (dfmStationDirectory == null)
            {
                using var endpointTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                endpointTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await MetadataHttp.GetAsync("https://dfm.ru/api/n/stations?", endpointTimeout.Token);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(endpointTimeout.Token);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: endpointTimeout.Token);
                if (!TryGetPropertyIgnoreCase(document.RootElement, "result", out var result) ||
                    !TryGetPropertyIgnoreCase(result, "data", out var data) || data.ValueKind != JsonValueKind.Array)
                    return null;

                var directory = new List<DfmStationInfo>();
                foreach (var item in data.EnumerateArray())
                {
                    var title = ReadStringProperty(item, "title");
                    var slug = ReadStringProperty(item, "slug");
                    var url = ReadStringProperty(item, "url");
                    if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(slug) && !string.IsNullOrWhiteSpace(url))
                        directory.Add(new DfmStationInfo(title, slug, url));
                }
                dfmStationDirectory = directory;
            }
        }
        finally { DfmStationDirectorySemaphore.Release(); }

        var stationDirectory = dfmStationDirectory;
        if (stationDirectory == null) return null;
        var stationKeys = GetDfmStreamKeys(station.Url);
        var stationName = NormalizeDfmStationLabel(station.Name);
        DfmStationInfo? bestMatch = null;
        var bestScore = 0;
        foreach (var candidate in stationDirectory)
        {
            var score = 0;
            if (Uri.TryCreate(candidate.Url, UriKind.Absolute, out var candidateUri))
            {
                var sharedStreamKeys = stationKeys.Intersect(GetDfmStreamKeys(candidateUri.AbsoluteUri), StringComparer.OrdinalIgnoreCase);
                score = sharedStreamKeys.Select(key => 10_000 + key.Length).DefaultIfEmpty(0).Max();
            }

            var candidateName = NormalizeDfmStationLabel(candidate.Title);
            if (stationName.Length >= 3 && candidateName.Length >= 3)
            {
                if (stationName.Equals(candidateName, StringComparison.Ordinal))
                    score = Math.Max(score, 5_000 + stationName.Length);
                else if (stationName.Length >= 5 && candidateName.Length >= 5 &&
                    (stationName.Contains(candidateName, StringComparison.Ordinal) || candidateName.Contains(stationName, StringComparison.Ordinal)))
                    score = Math.Max(score, 1_000 + Math.Min(stationName.Length, candidateName.Length));
            }

            if (score <= bestScore) continue;
            bestScore = score;
            bestMatch = candidate;
        }

        return bestMatch;
    }

    private static HashSet<string> GetDfmStreamKeys(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeMountPath)
            .Where(key => key.Length >= 3 && key is not ("master" or "playlist" or "stream" or "live"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string NormalizeDfmStationLabel(string value)
    {
        var normalized = NormalizeStationName(value);
        return normalized.StartsWith("dfm", StringComparison.Ordinal) ? normalized[3..] : normalized;
    }

    private async Task MonitorWebsiteMetadataAsync(Station station, Uri homepage, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var endpointTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                endpointTimeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var response = await MetadataHttp.GetAsync(homepage, HttpCompletionOption.ResponseHeadersRead, endpointTimeout.Token);
                response.EnsureSuccessStatusCode();
                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType == null || mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
                    mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) || mediaType.Contains("javascript", StringComparison.OrdinalIgnoreCase))
                {
                    var page = await ReadLimitedTextAsync(response.Content, 1_048_576, endpointTimeout.Token);
                    var track = page == null ? null : ExtractWebsiteTrack(page);
                    if (!IsUnusableTrackTitle(track, station.Name))
                        PublishTrack(station.Name, track, fallbackUpdate: true);
                }
            }
            catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Website metadata unavailable for {station.Name}: {ex.Message}"); }

            try { await Task.Delay(TimeSpan.FromSeconds(30), token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static bool TryGetMetadataPageUri(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var candidate = value.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal)) candidate = $"https://{candidate}";
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)) return false;
        uri = parsed;
        return true;
    }

    private static async Task<string?> ReadLimitedTextAsync(HttpContent content, int maximumBytes, CancellationToken token)
    {
        await using var stream = await content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (buffer.Length <= maximumBytes)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), token);
            if (read == 0) break;
            if (buffer.Length + read > maximumBytes) return null;
            await buffer.WriteAsync(chunk.AsMemory(0, read), token);
        }

        var encoding = Encoding.UTF8;
        var charset = content.Headers.ContentType?.CharSet?.Trim('"');
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try { encoding = Encoding.GetEncoding(charset); }
            catch (ArgumentException) { }
        }
        return encoding.GetString(buffer.ToArray());
    }

    private static string? ExtractWebsiteTrack(string page)
    {
        foreach (Match tag in MetaTagPattern.Matches(page))
        {
            var key = ReadHtmlAttribute(tag.Value, "name") ?? ReadHtmlAttribute(tag.Value, "property") ?? ReadHtmlAttribute(tag.Value, "itemprop");
            if (!IsTrackTitleKey(key)) continue;
            var value = ReadHtmlAttribute(tag.Value, "content");
            if (!string.IsNullOrWhiteSpace(value)) return NormalizeTrackTitle(WebUtility.HtmlDecode(value));
        }

        foreach (Match script in JsonLdScriptPattern.Matches(page))
        {
            try
            {
                using var document = JsonDocument.Parse(WebUtility.HtmlDecode(script.Groups["json"].Value));
                var currentTrack = PreferredTrackTitleKeys.Select(key => FindStringProperty(document.RootElement, key))
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                if (!string.IsNullOrWhiteSpace(currentTrack)) return NormalizeTrackTitle(currentTrack);
                var artistAndTitle = FindArtistAndTitle(document.RootElement);
                if (!string.IsNullOrWhiteSpace(artistAndTitle)) return NormalizeTrackTitle(artistAndTitle);
            }
            catch (JsonException) { }
        }

        foreach (Match match in TrackTitlePropertyPattern.Matches(page))
        {
            if (!IsTrackTitleKey(match.Groups["key"].Value)) continue;
            var value = NormalizeTrackTitle(WebUtility.HtmlDecode(match.Groups["value"].Value));
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }

        var visibleTrack = VisibleTrackPattern.Match(WebUtility.HtmlDecode(page));
        return visibleTrack.Success ? NormalizeTrackTitle(visibleTrack.Groups["title"].Value) : null;
    }

    private static string? ReadHtmlAttribute(string tag, string name)
    {
        var pattern = name switch
        {
            "name" => HtmlNameAttributePattern,
            "property" => HtmlPropertyAttributePattern,
            "itemprop" => HtmlItempropAttributePattern,
            "content" => HtmlContentAttributePattern,
            _ => null
        };
        if (pattern == null) return null;
        var match = pattern.Match(tag);
        return match.Groups["double"].Success ? match.Groups["double"].Value : match.Groups["single"].Success ? match.Groups["single"].Value : null;
    }

    private static bool IsTrackTitleKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        return NormalizedTrackTitleKeys.Contains(NormalizeTrackTitleKey(key));
    }

    private static string BuildTrackTitlePropertyPattern()
    {
        var keyPattern = string.Join("|", SpecificTrackTitleKeys.Select(Regex.Escape));
        return $"(?<![\\w])(?<key>(?:data[-_])?(?:{keyPattern}))(?![\\w])\\s*[:=]\\s*['\"](?<value>[^'\"]{{2,200}})['\"]";
    }

    private static string NormalizeTrackTitleKey(string key) =>
        string.Concat(key.Where(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9'));

    private async Task MonitorIcyMetadataAsync(Station station, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, station.Url);
            request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
            request.Headers.TryAddWithoutValidation("User-Agent", "RadioTray/1.0");
            using var response = await MetadataHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (string.IsNullOrWhiteSpace(station.Homepage) && response.Headers.TryGetValues("icy-url", out var homepageValues) &&
                TryGetMetadataPageUri(homepageValues.FirstOrDefault(), out var streamHomepage))
                _ = MonitorWebsiteMetadataAsync(station, streamHomepage, token);
            var rawInterval = response.Headers.TryGetValues("icy-metaint", out var headerValues)
                ? headerValues.FirstOrDefault()
                : response.Content.Headers.TryGetValues("icy-metaint", out var contentValues) ? contentValues.FirstOrDefault() : null;
            if (!int.TryParse(rawInterval, out var interval) || interval <= 0 || interval > 1_048_576)
            {
                return;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(token);
            var audioBuffer = new byte[Math.Min(interval, 8192)];
            while (!token.IsCancellationRequested)
            {
                if (!await SkipBytesAsync(stream, interval, audioBuffer, token)) return;
                var lengthByte = new byte[1];
                if (!await ReadFullyAsync(stream, lengthByte, token)) return;
                var metadataLength = lengthByte[0] * 16;
                if (metadataLength == 0) continue;
                var metadata = new byte[metadataLength];
                if (!await ReadFullyAsync(stream, metadata, token)) return;
                var track = ParseIcyStreamTitle(metadata, station);
                if (track != null)
                {
                    PublishTrack(station.Name, track, streamUpdate: true, icyUpdate: !IsUnusableTrackTitle(track, station.Name));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"ICY metadata unavailable for {station.Name}: {ex.Message}"); }
    }

    private static async Task<bool> SkipBytesAsync(Stream stream, int count, byte[] buffer, CancellationToken token)
    {
        var remaining = count;
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), token);
            if (read == 0) return false;
            remaining -= read;
        }
        return true;
    }

    private static async Task<bool> ReadFullyAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), token);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }

    private static string? ParseIcyStreamTitle(byte[] bytes, Station station)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimEnd('\0', ' ', '\t', '\r', '\n');
        if (text.Contains('\uFFFD'))
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                var language = station.Language ?? "";
                var cyrillic = string.Equals(station.CountryCode, "RU", StringComparison.OrdinalIgnoreCase) ||
                    language.Contains("ru", StringComparison.OrdinalIgnoreCase) || language.Contains("russian", StringComparison.OrdinalIgnoreCase) || language.Contains("рус", StringComparison.OrdinalIgnoreCase);
                text = Encoding.GetEncoding(cyrillic ? 1251 : 1252).GetString(bytes).TrimEnd('\0', ' ', '\t', '\r', '\n');
            }
            catch { }
        }
        var match = StreamTitlePattern.Match(text);
        if (!match.Success) return null;
        var rawTitle = match.Groups[1].Success ? match.Groups[2].Value : match.Groups[3].Value;
        var title = NormalizeTrackTitle(rawTitle.Replace("\\'", "'", StringComparison.Ordinal).Replace("\\\"", "\"", StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(title)) return "";
        return LooksLikeStreamFile(title) ? null : title;
    }

    private static bool LooksLikeStreamFile(string value)
    {
        var candidate = value.Trim().Trim('"', '\'');
        if (candidate.Contains("://", StringComparison.Ordinal) || candidate.Contains('\\') || candidate.StartsWith("//", StringComparison.Ordinal)) return true;
        if (StreamIdentifierPattern.IsMatch(candidate)) return true;
        var path = candidate.Split('?', '#')[0];
        var extension = Path.GetExtension(path);
        return StreamFileExtensions.Contains(extension);
    }

    private static bool IsUnusableTrackTitle(string? track, string? stationName)
    {
        if (string.IsNullOrWhiteSpace(track) || LooksLikeStreamFile(track)) return true;
        var normalizedStationName = string.IsNullOrWhiteSpace(stationName) ? "" : NormalizeStationIdentity(stationName);
        var trimmedTrack = track.Trim();
        return track.Equals(stationName, StringComparison.OrdinalIgnoreCase) ||
            WebAddressPattern.IsMatch(trimmedTrack) ||
            PlaceholderTrackPattern.IsMatch(trimmedTrack) ||
            normalizedStationName.Length >= 3 && NormalizeStationIdentity(track).Equals(normalizedStationName, StringComparison.Ordinal);
    }

    private static string NormalizeStationIdentity(string value)
    {
        var normalized = NormalizeStationName(value);
        return StationAudioFormatPattern.Replace(normalized, "");
    }

    private async Task MonitorIcecastStatusAsync(Station station, CancellationToken token)
    {
        if (!Uri.TryCreate(station.Url, UriKind.Absolute, out var streamUri)) return;
        var root = new UriBuilder(streamUri.Scheme, streamUri.Host, streamUri.Port);
        var endpointBases = new List<Uri> { root.Uri };
        var lastSlash = streamUri.AbsolutePath.LastIndexOf('/');
        if (lastSlash > 0)
        {
            var directory = streamUri.AbsolutePath[..(lastSlash + 1)];
            endpointBases.Insert(0, new Uri(root.Uri, directory.TrimStart('/')));
        }
        var endpointPaths = new[] { "status-json.xsl", "status.xsl", "status2.xsl", "stats?sid=1&json=1", "currentsong?sid=1", "7.html" };
        var endpoints = endpointBases.SelectMany(endpointBase => endpointPaths.Select(path => new Uri(endpointBase, path))).Distinct().ToArray();
        var failures = 0;
        while (!token.IsCancellationRequested)
        {
            if (HasRecentIcyMetadata())
            {
                try { await Task.Delay(TimeSpan.FromSeconds(15), token); }
                catch (OperationCanceledException) { return; }
                continue;
            }

            var anyEndpointResponded = false;
            string? blankTrackUpdate = null;
            try
            {
                foreach (var endpoint in endpoints)
                {
                    try
                    {
                        using var endpointTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                        endpointTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                        using var response = await MetadataHttp.GetAsync(endpoint, endpointTimeout.Token);
                        if (!response.IsSuccessStatusCode) continue;
                        anyEndpointResponded = true;
                        string? track = null;
                        if (endpoint.AbsolutePath.EndsWith("status-json.xsl", StringComparison.OrdinalIgnoreCase))
                        {
                            await using var stream = await response.Content.ReadAsStreamAsync(endpointTimeout.Token);
                            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: endpointTimeout.Token);
                            track = ExtractIcecastTitle(document.RootElement, streamUri, station);
                        }
                        else
                        {
                            var body = await response.Content.ReadAsStringAsync(endpointTimeout.Token);
                            track = endpoint.AbsolutePath.EndsWith("7.html", StringComparison.OrdinalIgnoreCase)
                                ? ExtractShoutcast7HtmlTitle(body)
                                : endpoint.AbsolutePath.EndsWith("status.xsl", StringComparison.OrdinalIgnoreCase) || endpoint.AbsolutePath.EndsWith("status2.xsl", StringComparison.OrdinalIgnoreCase)
                                    ? ExtractStatusXslTitle(body, streamUri, station)
                                    : ExtractCurrentSongTitle(body);
                        }
                        if (track != null)
                        {
                            if (string.IsNullOrWhiteSpace(track))
                            {
                                blankTrackUpdate = track;
                                continue;
                            }
                            PublishTrack(station.Name, track, streamUpdate: true, fallbackUpdate: true);
                            blankTrackUpdate = null;
                            break;
                        }
                    }
                    catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Metadata endpoint {endpoint} failed: {ex.Message}"); }
                }
                if (blankTrackUpdate != null) PublishTrack(station.Name, blankTrackUpdate, streamUpdate: true, fallbackUpdate: true);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Station metadata unavailable for {station.Name}: {ex.Message}"); }
            failures = anyEndpointResponded ? 0 : Math.Min(failures + 1, 5);
            var delaySeconds = anyEndpointResponded ? 15 : 10 + failures * 10;
            try { await Task.Delay(TimeSpan.FromSeconds(delaySeconds), token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static string? ExtractCurrentSongTitle(string body)
    {
        if (body.TrimStart().StartsWith('{') || body.TrimStart().StartsWith('['))
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                return NormalizeTrackTitle(FindTrackTitle(document.RootElement));
            }
            catch (JsonException) { }
        }
        return NormalizeTrackTitle(HtmlTagPattern.Replace(body, " "));
    }

    private static string? FindTrackTitle(JsonElement element)
    {
        foreach (var key in PreferredTrackTitleKeys)
        {
            var title = FindStringProperty(element, key);
            if (!string.IsNullOrWhiteSpace(title)) return title;
        }
        var artistAndTitle = FindArtistAndTitle(element);
        if (!string.IsNullOrWhiteSpace(artistAndTitle)) return artistAndTitle;
        foreach (var key in FallbackTrackTitleKeys)
        {
            var title = FindStringProperty(element, key);
            if (!string.IsNullOrWhiteSpace(title)) return title;
        }
        return null;
    }

    private static string? FindStringProperty(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var directValue = ReadStringProperty(element, name);
            if (!string.IsNullOrWhiteSpace(directValue)) return directValue;
            foreach (var property in element.EnumerateObject())
            {
                var nested = FindStringProperty(property.Value, name);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindStringProperty(item, name);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }
        return null;
    }

    private static string? FindArtistAndTitle(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var artist = ReadStringProperty(element, "artist") ?? ReadStringProperty(element, "artist_name");
            var title = ReadStringProperty(element, "title") ?? ReadStringProperty(element, "track");
            if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(title)) return $"{artist.Trim()} — {title.Trim()}";
            foreach (var property in element.EnumerateObject())
            {
                var nested = FindArtistAndTitle(property.Value);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindArtistAndTitle(item);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }
        return null;
    }

    private static string? NormalizeTrackTitle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var title = WebUtility.HtmlDecode(HtmlTagPattern.Replace(value, " "));
        title = WhitespacePattern.Replace(title, " ").Trim(' ', '\t', '\r', '\n', '\0', '"', '\'', '\u200B');
        return string.IsNullOrWhiteSpace(title) || title.Equals("null", StringComparison.OrdinalIgnoreCase) ? null : title;
    }

    private static string? ExtractShoutcast7HtmlTitle(string body)
    {
        var text = HtmlTagPattern.Replace(body, "").Trim();
        var fields = text.Split(',');
        return fields.Length > 6 ? NormalizeTrackTitle(string.Join(',', fields.Skip(6))) : null;
    }

    private static string? ExtractStatusXslTitle(string body, Uri streamUri, Station station)
    {
        var plain = WebUtility.HtmlDecode(HtmlTagPattern.Replace(body, " "));
        plain = WhitespacePattern.Replace(plain, " ").Trim();
        var sections = IcecastMountSectionPattern.Matches(plain);
        var targetMount = NormalizeMountPath(streamUri.AbsolutePath);
        var targetName = NormalizeStationName(station.Name);
        Match? best = null;
        foreach (Match section in sections)
        {
            var mount = NormalizeMountPath(section.Groups["mount"].Value);
            var searchable = NormalizeStationName(section.Groups["section"].Value);
            if (mount == targetMount || (targetName.Length >= 5 && searchable.Contains(targetName, StringComparison.Ordinal)))
            {
                best = section;
                if (mount == targetMount) break;
            }
        }
        if (best == null) return null;
        var song = IcecastCurrentSongPattern.Match(best.Groups["section"].Value);
        var title = song.Success ? song.Groups["title"].Value.Trim(' ', '\t', '\r', '\n', '\0', '|') : "";
        return NormalizeTrackTitle(title);
    }

    private static string? ExtractIcecastTitle(JsonElement root, Uri streamUri, Station station)
    {
        if (!TryGetPropertyIgnoreCase(root, "icestats", out var stats) || !TryGetPropertyIgnoreCase(stats, "source", out var sourceElement)) return null;
        var sources = sourceElement.ValueKind == JsonValueKind.Array
            ? sourceElement.EnumerateArray().ToArray()
            : sourceElement.ValueKind == JsonValueKind.Object ? [sourceElement] : [];
        var source = sources.FirstOrDefault(x => SourceMatchesStream(x, streamUri));
        if (source.ValueKind == JsonValueKind.Undefined)
            source = sources.FirstOrDefault(x => SourceMatchesStation(x, station));
        if (source.ValueKind == JsonValueKind.Undefined && sources.Length == 1) source = sources[0];
        if (source.ValueKind != JsonValueKind.Object) return null;
        var title = ReadStringProperty(source, "title") ?? ReadStringProperty(source, "yp_currently_playing");
        title = title?.Trim();
        return string.IsNullOrWhiteSpace(title) ? "" : NormalizeTrackTitle(title);
    }

    private static bool SourceMatchesStation(JsonElement source, Station station)
    {
        var serverName = ReadStringProperty(source, "server_name") ?? ReadStringProperty(source, "name") ?? ReadStringProperty(source, "server_description");
        if (string.IsNullOrWhiteSpace(serverName)) return false;
        var stationKey = NormalizeStationName(station.Name);
        var serverKey = NormalizeStationName(serverName);
        return stationKey.Length >= 5 && serverKey.Length >= 5 &&
            (stationKey.Equals(serverKey, StringComparison.Ordinal) || stationKey.Contains(serverKey, StringComparison.Ordinal) || serverKey.Contains(stationKey, StringComparison.Ordinal));
    }

    private static string? ReadStringProperty(JsonElement element, string name) =>
        TryGetPropertyIgnoreCase(element, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string NormalizeStationName(string value)
    {
        var normalized = value.ToLowerInvariant()
            .Replace("radiorecord", "record", StringComparison.Ordinal)
            .Replace("радиорекорд", "record", StringComparison.Ordinal)
            .Replace("радио", " ", StringComparison.Ordinal)
            .Replace("radio", " ", StringComparison.Ordinal);
        normalized = StationBitratePattern.Replace(normalized, "");
        return new string(normalized.Where(char.IsLetterOrDigit).ToArray());
    }

    private static string NormalizeMountPath(string path)
    {
        var mount = Path.GetFileName(path.TrimEnd('/')).ToLowerInvariant();
        mount = MountAudioFormatPattern.Replace(mount, "");
        mount = MountBitratePattern.Replace(mount, "");
        return new string(mount.Where(char.IsLetterOrDigit).ToArray());
    }

    private static bool SourceMatchesStream(JsonElement source, Uri streamUri)
    {
        if (!TryGetPropertyIgnoreCase(source, "listenurl", out var listenUrlElement)) return false;
        var listenUrl = listenUrlElement.GetString();
        if (!Uri.TryCreate(listenUrl, UriKind.Absolute, out var listenUri)) return false;
        var listenMount = NormalizeMountPath(listenUri.AbsolutePath);
        var requestedMount = NormalizeMountPath(streamUri.AbsolutePath);
        return listenMount.Length > 0 && listenMount.Equals(requestedMount, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
            }
        }
        value = default;
        return false;
    }

    private bool HasRecentIcyMetadata()
    {
        var lastUpdate = Interlocked.Read(ref lastIcyMetadataTicks);
        return lastUpdate > 0 && DateTime.UtcNow.Ticks - lastUpdate < TimeSpan.FromSeconds(45).Ticks;
    }

    private void PublishTrack(string? stationName, string? track, bool streamUpdate = false, bool icyUpdate = false, bool fallbackUpdate = false, bool playerUpdate = false)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!string.Equals(currentStationName, stationName, StringComparison.OrdinalIgnoreCase)) return;
            if (icyUpdate) Interlocked.Exchange(ref lastIcyMetadataTicks, DateTime.UtcNow.Ticks);
            var isAd = !string.IsNullOrWhiteSpace(track) && AdvertisementPattern.IsMatch(track);
            if (fallbackUpdate && !isAd && HasRecentIcyMetadata()) return;
            if (fallbackUpdate && !isAd && lastTrackMetadataFromPrimarySource) return;
            if (string.IsNullOrWhiteSpace(track) && advertisementBreak && !string.IsNullOrWhiteSpace(lastAdMetadata)) return;
            if (string.IsNullOrWhiteSpace(track) || isAd)
            {
                if (streamUpdate || isAd)
                {
                    lastTrackMetadata = null;
                    lastTrackMetadataFromPrimarySource = false;
                    advertisementBreak = true;
                    advertisementBreakFromStream = streamUpdate && isAd;
                    lastAdMetadata = track;
                    if (streamUpdate && string.IsNullOrWhiteSpace(track)) mediaMetadataHoldUntilUtc = DateTime.UtcNow.AddSeconds(5);
                    CurrentTrackText.Text = isAd ? "Реклама" : "Ожидание названия песни…";
                }
                return;
            }
            if (!streamUpdate && DateTime.UtcNow < mediaMetadataHoldUntilUtc) return;
            if (IsUnusableTrackTitle(track, stationName)) return;
            if (advertisementBreak && advertisementBreakFromStream && !streamUpdate) return;
            if (advertisementBreak && !advertisementBreakFromStream && track.Equals(lastAdMetadata, StringComparison.OrdinalIgnoreCase)) return;
            advertisementBreak = false;
            advertisementBreakFromStream = false;
            lastAdMetadata = null;
            if (track.Equals(lastTrackMetadata, StringComparison.OrdinalIgnoreCase))
            {
                if (!fallbackUpdate && (playerUpdate || icyUpdate)) lastTrackMetadataFromPrimarySource = true;
                return;
            }
            lastTrackMetadata = track;
            lastTrackMetadataFromPrimarySource = !fallbackUpdate && (playerUpdate || icyUpdate);
            CurrentTrackText.Text = track;
        });
    }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateSearchPlaceholder();
        if (isYouTubePlaylistView)
        {
            var searchSongs = !string.IsNullOrWhiteSpace(SearchBox.Text);
            if (isYouTubeSongSearchMode != searchSongs)
            {
                SetYouTubeSongSearchMode(searchSongs);
                if (!searchSongs) return;
            }
            if (searchSongs)
                ScheduleYouTubeSongSearch();
            else
                BuildStationList();
            return;
        }
        if (!isOnlineSearch) { BuildStationList(); return; }
        ScheduleOnlineSearch();
    }

    private void SearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || (!isOnlineSearch && !(isYouTubePlaylistView && isYouTubeSongSearchMode))) return;
        e.Handled = true;
        searchTimer.Stop();
        if (isYouTubePlaylistView && isYouTubeSongSearchMode)
        {
            ScheduleYouTubeSongSearch();
            searchTimer.Stop();
            _ = SearchYouTubeSongsAsync();
        }
        else
        {
            ScheduleOnlineSearch();
            searchTimer.Stop();
            _ = SearchOnlineAsync();
        }
    }

    private void SetYouTubeSongSearchMode(bool enabled)
    {
        if (!isYouTubePlaylistView || isYouTubeSongSearchMode == enabled) return;

        isYouTubeSongSearchMode = enabled;
        searchTimer.Stop();
        CancelYouTubeSongSearch();
        youtubeSongSearchResults.Clear();
        youtubeSongSearchVisibleCount = YouTubeSongSearchPageSize;
        youtubePlaylistSearchResults.Clear();
        youtubeSongSearchFailed = false;
        selectedStation = null;
        StationList.SelectedItem = null;

        if (enabled)
        {
            var previousEnumerator = youtubePlaylistSearchEnumerator;
            var previousCancellation = youtubePlaylistDiscoveryCancellation;
            youtubePlaylistDiscoveryVersion++;
            previousCancellation?.Cancel();
            youtubePlaylistSearchEnumerator = null;
            youtubePlaylistDiscoveryCancellation = null;
            isLoadingYouTubePlaylistPage = false;
            hasNextYouTubePlaylistPage = false;
            if (previousEnumerator != null || previousCancellation != null)
                _ = ResetYouTubePlaylistSearchAsync(previousEnumerator, previousCancellation);
            CatalogStatus.Text = "Введите название песни или плейлиста для поиска на YouTube";
        }
        else
        {
            hasNextYouTubePlaylistPage = true;
            CatalogStatus.Text = "";
        }

        UpdateSearchPlaceholder();
        UpdateCatalogControls();
        BuildStationList();
        if (!enabled && !isShowingFavoriteYouTubePlaylists)
        {
            var genrePlaylistCount = selectedYouTubePlaylistGenreId == "all"
                ? youtubePlaylists.Count
                : youtubePlaylists.Count(playlist => playlist.PlaylistGenre == selectedYouTubePlaylistGenreId);
            var countToFill = Math.Max(0, YouTubePlaylistPageSize - genrePlaylistCount);
            if (countToFill > 0) _ = LoadMoreYouTubePlaylistsAsync(countToFill);
        }
    }

    private void ScheduleYouTubeSongSearch()
    {
        searchTimer.Stop();
        CancelYouTubeSongSearch();
        youtubeSongSearchResults.Clear();
        youtubePlaylistSearchResults.Clear();
        youtubeSongSearchFailed = false;
        var query = SearchBox.Text.Trim();
        if (query.Length > 0)
        {
            var terms = Station.NormalizeSearchText(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            youtubePlaylistSearchResults.AddRange(youtubePlaylists.Where(playlist => MatchesStationSearch(playlist, terms)));
        }
        if (query.Length < 2)
        {
            CatalogStatus.Text = query.Length == 0
                ? "Введите название песни или плейлиста для поиска на YouTube"
                : "Введите ещё символ для поиска";
            UpdateSearchPlaceholder();
            BuildStationList();
            return;
        }

        isLoadingYouTubeSongs = true;
        CatalogStatus.Text = "Ищу песни и плейлисты на YouTube…";
        BuildStationList();
        searchTimer.Start();
    }

    private async Task SearchYouTubeSongsAsync()
    {
        if (!isYouTubePlaylistView || !isYouTubeSongSearchMode) return;
        var query = SearchBox.Text.Trim();
        if (query.Length < 2) return;

        youtubeSongSearchCancellation?.Cancel();
        youtubeSongSearchCancellation?.Dispose();
        youtubeSongSearchNextPageSignal?.TrySetResult(false);
        youtubeSongSearchNextPageSignal = null;
        var cancellation = new CancellationTokenSource();
        youtubeSongSearchCancellation = cancellation;
        var requestVersion = ++youtubeSongSearchVersion;
        youtubeSongSearchResults.Clear();
        youtubeSongSearchVisibleCount = YouTubeSongSearchPageSize;
        youtubePlaylistSearchResults.Clear();
        var terms = Station.NormalizeSearchText(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        youtubePlaylistSearchResults.AddRange(youtubePlaylists.Where(playlist => MatchesStationSearch(playlist, terms)));
        isLoadingYouTubeSongs = true;
        isLoadingYouTubeVideos = true;
        youtubeSongSearchFailed = false;
        CatalogStatus.Text = "Ищу песни и плейлисты на YouTube…";
        BuildStationList();

        try
        {
            await Task.WhenAll(
                SearchYouTubeVideosAsync(query, requestVersion, cancellation.Token),
                SearchYouTubePlaylistsAsync(query, requestVersion, cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (requestVersion == youtubeSongSearchVersion)
                youtubeSongSearchFailed = true;
        }
        catch (Exception ex)
        {
            if (requestVersion == youtubeSongSearchVersion)
            {
                youtubeSongSearchFailed = true;
                System.Diagnostics.Debug.WriteLine($"Не удалось найти песни на YouTube: {ex}");
            }
        }
        finally
        {
            if (ReferenceEquals(youtubeSongSearchCancellation, cancellation))
            {
                youtubeSongSearchCancellation = null;
                isLoadingYouTubeSongs = false;
                cancellation.Dispose();
                BuildStationList();
            }
        }
    }

    private async Task SearchYouTubeVideosAsync(string query, int requestVersion, CancellationToken cancellationToken)
    {
        try
        {
            await using var enumerator = YouTube.Search.GetVideosAsync(query).GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (requestVersion != youtubeSongSearchVersion) return;
                if (youtubeSongSearchResults.Count >= youtubeSongSearchVisibleCount)
                {
                    var nextPageSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    youtubeSongSearchNextPageSignal = nextPageSignal;
                    try
                    {
                        await nextPageSignal.Task.WaitAsync(cancellationToken);
                    }
                    finally
                    {
                        if (ReferenceEquals(youtubeSongSearchNextPageSignal, nextPageSignal))
                            youtubeSongSearchNextPageSignal = null;
                    }
                }

                if (requestVersion != youtubeSongSearchVersion || !await enumerator.MoveNextAsync()) break;
                var video = enumerator.Current;
                if (!YouTubePlaylistLink.TryGetVideoId(video.Url, out var videoId)) continue;

                var duration = video.Duration?.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) ?? "YouTube";
                if (video.Duration is { TotalHours: < 1 } shortDuration)
                    duration = shortDuration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
                youtubeSongSearchResults.Add(new Station
                {
                    Name = video.Title,
                    Url = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}",
                    Logo = SelectThumbnailUrl(video.Thumbnails, 96),
                    Tags = duration
                });

                if (youtubeSongSearchResults.Count == 1 || youtubeSongSearchResults.Count % 4 == 0 ||
                    youtubeSongSearchResults.Count == youtubeSongSearchVisibleCount)
                    BuildStationList();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (requestVersion != youtubeSongSearchVersion) return;
            youtubeSongSearchFailed = true;
            System.Diagnostics.Debug.WriteLine($"Не удалось найти песни на YouTube: {ex}");
        }
        finally
        {
            if (requestVersion == youtubeSongSearchVersion)
            {
                isLoadingYouTubeVideos = false;
                BuildStationList();
            }
        }
    }

    private async Task SearchYouTubePlaylistsAsync(string query, int requestVersion, CancellationToken cancellationToken)
    {
        try
        {
            var knownPlaylistIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var playlist in youtubePlaylists)
                if (YouTubePlaylistLink.TryGetPlaylistId(playlist.Url, out var playlistId))
                    knownPlaylistIds.Add(playlistId);

            await foreach (var result in YouTube.Search.GetPlaylistsAsync(query).WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (requestVersion != youtubeSongSearchVersion) return;
                if (youtubePlaylistSearchResults.Count >= 18) break;

                var playlistId = result.Id.Value;
                if (string.IsNullOrWhiteSpace(playlistId) || !knownPlaylistIds.Add(playlistId)) continue;
                youtubePlaylistSearchResults.Add(new Station
                {
                    Name = string.IsNullOrWhiteSpace(result.Title) ? $"YouTube-плейлист {playlistId}" : result.Title,
                    Url = $"https://www.youtube.com/playlist?list={Uri.EscapeDataString(playlistId)}",
                    Logo = SelectThumbnailUrl(result.Thumbnails, 96)
                });

                if (youtubePlaylistSearchResults.Count == 1 || youtubePlaylistSearchResults.Count % 4 == 0)
                    BuildStationList();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (requestVersion != youtubeSongSearchVersion) return;
            youtubeSongSearchFailed = true;
            System.Diagnostics.Debug.WriteLine($"Не удалось найти плейлисты на YouTube: {ex}");
        }
    }

    private void CancelYouTubeSongSearch()
    {
        youtubeSongSearchVersion++;
        youtubeSongSearchCancellation?.Cancel();
        youtubeSongSearchCancellation?.Dispose();
        youtubeSongSearchCancellation = null;
        youtubeSongSearchNextPageSignal?.TrySetResult(false);
        youtubeSongSearchNextPageSignal = null;
        isLoadingYouTubeSongs = false;
        isLoadingYouTubeVideos = false;
    }

    private void UpdateSearchPlaceholder()
    {
        SearchPlaceholder.Text = isYouTubePlaylistView
            ? "Найти песню или плейлист на YouTube…"
            : "Поиск";
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 && isYouTubePlaylistView
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void CatalogQuickNavigationClick(object sender, RoutedEventArgs e) => SetSidebarSection(SidebarSection.Catalog);

    private void SetSidebarSection(SidebarSection section)
    {
        var showCatalog = section == SidebarSection.Catalog;
        var showYouTubePlaylists = section == SidebarSection.YouTubePlaylists;
        if (isOnlineSearch == showCatalog && isYouTubePlaylistView == showYouTubePlaylists) return;
        if (isYouTubeSongSearchMode && !showYouTubePlaylists)
        {
            isYouTubeSongSearchMode = false;
            CancelYouTubeSongSearch();
            youtubeSongSearchResults.Clear();
            youtubePlaylistSearchResults.Clear();
        }
        isOnlineSearch = showCatalog;
        isYouTubePlaylistView = showYouTubePlaylists;
        if (isYouTubePlaylistView)
            isYouTubeSongSearchMode = !string.IsNullOrWhiteSpace(SearchBox.Text);
        UpdateCatalogControls();
        if (isOnlineSearch)
        {
            selectedStation = null;
            StationList.SelectedItem = null;
            CatalogStatus.Text = "Ищу популярные станции…";
            ScheduleOnlineSearch();
        }
        else
        {
            searchTimer.Stop(); searchCancellation?.Cancel(); catalogRequestVersion++; isLoadingCatalogPage = false;
            hasNextCatalogPage = false; onlineStations.Clear(); CatalogStatus.Text = ""; BuildStationList();
            if (isYouTubePlaylistView)
            {
                selectedStation = null;
                StationList.SelectedItem = null;
                hasNextYouTubePlaylistPage = true;
                if (isYouTubeSongSearchMode)
                    ScheduleYouTubeSongSearch();
                else if (!isShowingFavoriteYouTubePlaylists)
                {
                    var genrePlaylistCount = selectedYouTubePlaylistGenreId == "all"
                        ? youtubePlaylists.Count
                        : youtubePlaylists.Count(playlist => playlist.PlaylistGenre == selectedYouTubePlaylistGenreId);
                    var countToFill = Math.Max(0, YouTubePlaylistPageSize - genrePlaylistCount);
                    if (countToFill > 0)
                        _ = LoadMoreYouTubePlaylistsAsync(countToFill);
                    else
                        BuildStationList();
                }
            }
        }
    }

    private async void AddStationToLibraryClick(object sender, RoutedEventArgs e)
    {
        var dialog = new AddStationWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var playlistUrls = dialog.YouTubePlaylistUrls;
        if (playlistUrls.Count == 0) return;

        var playlistsById = new Dictionary<string, Station>(StringComparer.OrdinalIgnoreCase);
        foreach (var existingPlaylist in youtubePlaylists)
            if (YouTubePlaylistLink.TryGetPlaylistId(existingPlaylist.Url, out var existingId))
                playlistsById.TryAdd(existingId, existingPlaylist);

        var addedPlaylists = new List<Station>();
        var newlyFavoritedPlaylists = new List<Station>();
        var duplicateCount = 0;

        foreach (var url in playlistUrls)
        {
            if (!YouTubePlaylistLink.TryGetPlaylistId(url, out var playlistId))
            {
                duplicateCount++;
                continue;
            }

            if (playlistsById.TryGetValue(playlistId, out var existingPlaylist))
            {
                if (existingPlaylist.Favorite)
                    duplicateCount++;
                else
                {
                    existingPlaylist.Favorite = true;
                    newlyFavoritedPlaylists.Add(existingPlaylist);
                }
                continue;
            }

            var name = playlistUrls.Count == 1 && dialog.StationName.Length > 0
                ? dialog.StationName
                : await GetYouTubePlaylistTitleAsync(playlistId);
            var playlist = new Station
            {
                Name = name,
                Url = $"https://www.youtube.com/playlist?list={Uri.EscapeDataString(playlistId)}",
                Favorite = true
            };
            youtubePlaylists.Add(playlist);
            knownYouTubePlaylistIds?.Add(playlistId);
            playlistsById.Add(playlistId, playlist);
            addedPlaylists.Add(playlist);
        }

        if (addedPlaylists.Count > 0 || newlyFavoritedPlaylists.Count > 0)
        {
            SaveState();
            searchTimer.Stop();
            searchCancellation?.Cancel();
            catalogRequestVersion++;
            isLoadingCatalogPage = false;
            hasNextCatalogPage = false;
            onlineStations.Clear();
            isOnlineSearch = false;
            isYouTubePlaylistView = true;
            isShowingFavoriteYouTubePlaylists = false;
            selectedYouTubePlaylistGenreId = "all";
            selectedStation = null;
            GenreBox.SelectedIndex = 0;
            CountryBox.SelectedIndex = 0;
            SearchBox.Clear();
            UpdateCatalogControls();
            BuildStationList();
            selectedStation = addedPlaylists.FirstOrDefault() ?? newlyFavoritedPlaylists[0];
            StationList.SelectedItem = selectedStation;
        }

        var result = addedPlaylists.Count == 0
            ? "Новые плейлисты не добавлены."
            : $"Добавлено плейлистов: {addedPlaylists.Count}. Они отмечены как избранные.";
        if (newlyFavoritedPlaylists.Count > 0)
            result += $" Уже сохранённые плейлисты отмечены избранными: {newlyFavoritedPlaylists.Count}.";
        if (duplicateCount > 0) result += $" Уже добавлено и пропущено: {duplicateCount}.";
        new AddPlaylistResultWindow(result) { Owner = this }.ShowDialog();
    }

    private void AddRadioStationClick(object sender, RoutedEventArgs e)
    {
        var dialog = new AddStationWindow(radioStationOnly: true) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var station = new Station { Name = dialog.StationName, Url = dialog.StationUrl };
        if (stations.Any(existing => existing.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase)))
        {
            AddPlaylistResultWindow.ShowMessage(this, "Радиостанция уже добавлена", "Радиостанция с таким адресом уже есть в библиотеке.");
            return;
        }

        if (FindBlacklistedStation(station) is { } blacklistedStation)
        {
            var restore = AddPlaylistResultWindow.ShowMessage(this, "Восстановить радиостанцию", "Эта станция находится в чёрном списке. Добавить её снова и убрать из списка блокировки?", MessageBoxButton.YesNo);
            if (restore != MessageBoxResult.Yes) return;
            RemoveFromStationBlacklist(blacklistedStation);
            stationHealthFailures.Remove(blacklistedStation.Url);
        }

        stations.Add(station);
        SaveState();
        SearchBox.Clear();
        SetSidebarSection(SidebarSection.Library);
        BuildStationList();
        StationList.SelectedItem = station;
        selectedStation = station;
    }

    private static async Task<string> GetYouTubePlaylistTitleAsync(string playlistId)
    {
        try
        {
            var playlist = await YouTube.Playlists.GetAsync(playlistId);
            return string.IsNullOrWhiteSpace(playlist.Title) ? $"YouTube-плейлист {playlistId}" : playlist.Title;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Не удалось получить название YouTube-плейлиста {playlistId}: {ex.Message}");
            return $"YouTube-плейлист {playlistId}";
        }
    }

    private void WindowDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed ||
            FindVisualParent<Button>(e.OriginalSource as DependencyObject) != null ||
            FindVisualParent<System.Windows.Controls.TextBox>(e.OriginalSource as DependencyObject) != null ||
            FindVisualParent<ComboBox>(e.OriginalSource as DependencyObject) != null ||
            FindVisualParent<Slider>(e.OriginalSource as DependencyObject) != null ||
            FindVisualParent<ListBoxItem>(e.OriginalSource as DependencyObject) != null ||
            FindVisualParent<ScrollViewer>(e.OriginalSource as DependencyObject) != null ||
            FindVisualParent<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource as DependencyObject) != null) return;
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }

    private async void PreviousStationClick(object sender, RoutedEventArgs e) => await SkipStationAsync(-1);

    private async void NextStationClick(object sender, RoutedEventArgs e) => await SkipStationAsync(1);

    public void SkipStationFromTray(int direction) => _ = SkipStationAsync(direction);

    private async Task SkipStationAsync(int direction)
    {
        if (youtubePlaylistTracks != null)
        {
            await AdvanceYouTubePlaylistAsync(direction);
            return;
        }

        var choices = StationList.Items.OfType<Station>().ToList();
        if (choices.Count == 0) choices = stations.ToList();
        if (choices.Count == 0) return;

        var index = choices.FindIndex(x => string.Equals(x.Url, currentUrl, StringComparison.OrdinalIgnoreCase));
        if (index < 0) index = direction > 0 ? -1 : 0;
        var target = choices[(index + direction + choices.Count) % choices.Count];
        StationList.SelectedItem = target;
        await PlayStationAsync(target);
    }

    private IntPtr GlobalHotkeyHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey) return IntPtr.Zero;
        switch (unchecked((int)wParam.ToInt64()))
        {
            case PlayPauseHotkeyId:
                TogglePlayback();
                break;
            case PreviousStationHotkeyId:
                _ = SkipStationAsync(-1);
                break;
            case NextStationHotkeyId:
                _ = SkipStationAsync(1);
                break;
            case VolumeUpHotkeyId:
                AdjustVolume(Math.Clamp(preferences.VolumeStepPercent, 1, 25));
                break;
            case VolumeDownHotkeyId:
                AdjustVolume(-Math.Clamp(preferences.VolumeStepPercent, 1, 25));
                break;
            default:
                return IntPtr.Zero;
        }
        handled = true;
        return IntPtr.Zero;
    }

    private void AdjustVolume(int amount)
    {
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + amount, VolumeSlider.Minimum, VolumeSlider.Maximum);
    }

    private bool RegisterGlobalHotkeys()
    {
        UnregisterGlobalHotkeys();
        if (!preferences.GlobalHotkeysEnabled || hotkeyHandle == IntPtr.Zero) return true;

        var allRegistered = true;
        var hotkeys = new (int Id, string Shortcut)[]
        {
            (PlayPauseHotkeyId, preferences.PlayPauseHotkey),
            (PreviousStationHotkeyId, preferences.PreviousStationHotkey),
            (NextStationHotkeyId, preferences.NextStationHotkey),
            (VolumeUpHotkeyId, preferences.VolumeUpHotkey),
            (VolumeDownHotkeyId, preferences.VolumeDownHotkey)
        };
        foreach (var (id, shortcut) in hotkeys)
        {
            if (!TryParseHotkey(shortcut, out var modifiers, out var key))
            {
                allRegistered = false;
                System.Diagnostics.Debug.WriteLine($"Некорректное сочетание клавиш: {shortcut}");
                continue;
            }

            if (RegisterHotKey(hotkeyHandle, id, modifiers | NoRepeatHotkeyModifier, key))
                registeredHotkeyIds.Add(id);
            else
            {
                allRegistered = false;
                System.Diagnostics.Debug.WriteLine($"Не удалось зарегистрировать горячую клавишу {shortcut}: {Marshal.GetLastWin32Error()}");
            }
        }
        return allRegistered;
    }

    private static bool TryParseHotkey(string? shortcut, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(shortcut)) return false;

        var parts = shortcut.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        var keyName = parts[^1];
        foreach (var modifier in parts[..^1])
        {
            var modifierMask = modifier.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => 0x0002,
                "ALT" => 0x0001,
                "SHIFT" => 0x0004,
                "WIN" or "WINDOWS" => 0x0008,
                _ => 0
            };
            if (modifierMask == 0) return false;
            modifiers |= (uint)modifierMask;
        }

        if (modifiers == 0 || !Enum.TryParse<Key>(keyName, true, out var key) || key is Key.None or Key.System)
            return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }

    private void UnregisterGlobalHotkeys()
    {
        foreach (var id in registeredHotkeyIds)
            UnregisterHotKey(hotkeyHandle, id);
        registeredHotkeyIds.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private void WindowMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void SidebarToggleClick(object sender, RoutedEventArgs e)
    {
        if (isCompactMode) return;
        SetSidebarOpen(!isSidebarOpen);
    }

    private void SetSidebarOpen(bool isOpen)
    {
        isSidebarOpen = isOpen;
        PositionSidebar();
        SaveState();
        if (isSidebarOpen && !isCompactMode)
            sidebarWindow.ShowSidebar();
        else
            sidebarWindow.HideSidebar(PositionSidebar);
        SidebarToggleButton.ToolTip = isSidebarOpen ? "Скрыть боковую панель" : "Показать боковую панель";
    }

    private void CompactModeClick(object sender, RoutedEventArgs e)
    {
        isCompactMode = !isCompactMode;
        UpdateYouTubeQueueView();
        Width = 360d;
        MainContentGrid.Margin = new Thickness(0);
        if (isCompactMode) sidebarWindow.HideImmediately();
        SidebarToggleButton.IsEnabled = !isCompactMode;
        SidebarToggleButton.ToolTip = isCompactMode
            ? "Боковая панель скрыта в компактном режиме"
            : isSidebarOpen ? "Скрыть боковую панель" : "Показать боковую панель";
        SearchPanel.Visibility = isCompactMode ? Visibility.Collapsed : Visibility.Visible;
        ModeFiltersRow.Visibility = !isCompactMode && isOnlineSearch ? Visibility.Visible : Visibility.Collapsed;
        YouTubePlaylistGenresPanel.Visibility = !isCompactMode && isYouTubePlaylistView ? Visibility.Visible : Visibility.Collapsed;
        StationArea.Visibility = isCompactMode ? Visibility.Collapsed : Visibility.Visible;
        VolumePanel.Visibility = isCompactMode ? Visibility.Collapsed : Visibility.Visible;
        CompactVolumePanel.Visibility = isCompactMode ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(PlayerInfoPanel, isCompactMode ? 1 : 2);
        Grid.SetColumnSpan(TrackInfoRow, isCompactMode ? 1 : 2);
        Grid.SetColumnSpan(PlayerControlsPanel, 2);

        SearchRowDefinition.Height = isCompactMode ? new GridLength(0) : new GridLength(38);
        HeaderRowDefinition.Height = new GridLength(48);
        ModeFiltersDefinition.Height = !isCompactMode && (isOnlineSearch || isYouTubePlaylistView) ? new GridLength(38) : new GridLength(0);
        StationsRowDefinition.Height = isCompactMode ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        VolumeRowDefinition.Height = isCompactMode ? new GridLength(0) : new GridLength(34);
        PlayerPanelRowDefinition.Height = new GridLength(116);
        Height = isCompactMode ? 188d : 500d;
        PositionSidebar();
        if (!isCompactMode && isSidebarOpen) sidebarWindow.ShowSidebar();
        CompactButtonGlyph.Data = System.Windows.Media.Geometry.Parse(isCompactMode
            ? "M 15,2 H 22 V 9 M 2,15 V 22 H 9"
            : "M 15,2 V 9 H 22 M 2,15 H 9 V 22");
    }

    private void WindowCloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateCatalogControls()
    {
        GenreBox.IsEnabled = isOnlineSearch;
        CountryBox.IsEnabled = isOnlineSearch;
        var isSearchingYouTubeSongs = isYouTubePlaylistView && !string.IsNullOrWhiteSpace(SearchBox.Text);
        StationList.ItemsPanel = isYouTubePlaylistView
            ? (ItemsPanelTemplate)FindResource(isSearchingYouTubeSongs ? "YouTubeSongSearchItemsPanel" : "YouTubePlaylistItemsPanel")
            : defaultStationListItemsPanel;
        StationList.ItemTemplate = isYouTubePlaylistView
            ? (DataTemplate)FindResource(isSearchingYouTubeSongs ? "YouTubeSongSearchItemTemplate" : "YouTubePlaylistItemTemplate")
            : defaultStationListItemTemplate;
        StationList.ItemContainerStyle = isYouTubePlaylistView
            ? (Style)FindResource(isSearchingYouTubeSongs ? "StationListItem" : "YouTubePlaylistListItem")
            : defaultStationListItemContainerStyle;
        var showCatalogFilters = isOnlineSearch;
        if (!isCompactMode) ModeFiltersDefinition.Height = showCatalogFilters || isYouTubePlaylistView ? new GridLength(38) : new GridLength(0);
        ModeFiltersRow.Height = showCatalogFilters ? 34 : 0;
        ModeFiltersRow.Visibility = showCatalogFilters && !isCompactMode ? Visibility.Visible : Visibility.Collapsed;
        YouTubePlaylistGenresPanel.Visibility = isYouTubePlaylistView && !isCompactMode ? Visibility.Visible : Visibility.Collapsed;
        YouTubePlaylistGenreScrollViewer.Visibility = isSearchingYouTubeSongs ? Visibility.Collapsed : Visibility.Visible;
        var showCatalogFooter = isOnlineSearch || isYouTubePlaylistView;
        CatalogActions.Visibility = showCatalogFooter ? Visibility.Visible : Visibility.Collapsed;
        ActionsRow.Height = showCatalogFooter ? new GridLength(26) : new GridLength(0);
        AddStationButton.Visibility = isYouTubePlaylistView && !isCompactMode ? Visibility.Visible : Visibility.Collapsed;
        AddRadioStationButton.Visibility = isOnlineSearch && !isCompactMode ? Visibility.Visible : Visibility.Collapsed;
        var showLibraryCatalogButton = !isOnlineSearch && !isYouTubePlaylistView;
        LibraryCatalogColumn.Width = showLibraryCatalogButton ? new GridLength(82) : new GridLength(0);
        LibraryCatalogButton.Visibility = showLibraryCatalogButton ? Visibility.Visible : Visibility.Collapsed;
        sidebarWindow.SetSelectedSection(isOnlineSearch
            ? SidebarSection.Catalog
            : isYouTubePlaylistView ? SidebarSection.YouTubePlaylists : SidebarSection.Library);
        GenreBox.Visibility = isOnlineSearch ? Visibility.Visible : Visibility.Collapsed;
        CountryBox.Visibility = isOnlineSearch ? Visibility.Visible : Visibility.Collapsed;
        UpdateSearchPlaceholder();
        UpdateYouTubePlaylistGenreButtons();
    }

    private void CatalogFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && isOnlineSearch) ScheduleOnlineSearch();
    }

    private void ScheduleOnlineSearch()
    {
        searchTimer.Stop();
        searchCancellation?.Cancel();
        catalogRequestVersion++;
        isLoadingCatalogPage = false;
        catalogOffset = 0;
        hasNextCatalogPage = false;
        onlineStations.Clear();
        var query = SearchBox.Text.Trim();
        var hasFilter = SelectedTag(GenreBox).Length > 0 || SelectedTag(CountryBox).Length > 0;
        if (query.Length == 1 && !hasFilter)
        {
            CatalogStatus.Text = "Введите ещё символ или выберите фильтр";
            BuildStationList();
            return;
        }
        CatalogStatus.Text = query.Length == 0 && !hasFilter ? "Ищу популярные станции…" : "Ищу станции в интернете…";
        BuildStationList();
        searchTimer.Start();
    }

    private async Task SearchOnlineAsync(bool append = false)
    {
        if (!isOnlineSearch || isLoadingCatalogPage || (append && !hasNextCatalogPage)) return;
        isLoadingCatalogPage = true;
        var requestVersion = ++catalogRequestVersion;
        var requestFailed = false;
        CatalogFooterText.Text = "Загружаю станции…";
        searchCancellation?.Cancel();
        searchCancellation?.Dispose();
        searchCancellation = new CancellationTokenSource();
        var token = searchCancellation.Token;
        var queryText = SearchBox.Text.Trim();
        var tag = SelectedTag(GenreBox);
        var country = SelectedTag(CountryBox);
        var normalizedQuery = Station.NormalizeSearchText(queryText);
        var searchTerms = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var parameters = new List<KeyValuePair<string, string>>
        {
            new("limit", CatalogPageSize.ToString()), new("offset", catalogOffset.ToString()), new("order", "clickcount"), new("reverse", "true"), new("hidebroken", "true")
        };
        if (queryText.Length > 0) parameters.Add(new("name", queryText));
        if (tag.Length > 0) parameters.Add(new("tag", tag));
        if (country.Length > 0) parameters.Add(new("countrycode", country));
        var query = string.Join("&", parameters.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));

        try
        {
            var servers = await GetApiServersAsync(token);
            Exception? lastError = null;
            foreach (var host in servers)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var url = $"https://{host}/json/stations/search?{query}";
                    using var response = await DirectoryHttp.GetAsync(url, token);
                    response.EnsureSuccessStatusCode();
                    await using var stream = await response.Content.ReadAsStreamAsync(token);
                    var found = await JsonSerializer.DeserializeAsync<List<RadioBrowserStation>>(stream, cancellationToken: token) ?? [];
                    if (!append) onlineStations.Clear();
                    var knownUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var knownStationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var existing in onlineStations)
                    {
                        knownUrls.Add(existing.Url);
                        if (!string.IsNullOrWhiteSpace(existing.StationUuid)) knownStationIds.Add(existing.StationUuid);
                    }
                    var candidates = found.Select(x => x.ToStation())
                        .Where(x => !string.IsNullOrWhiteSpace(x.Name) &&
                            Uri.TryCreate(x.Url, UriKind.Absolute, out var uri) &&
                            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                            !IsStationBlacklisted(x))
                        .ToList();
                    if (queryText.Length > 0)
                        candidates = candidates.OrderBy(x => GetStationSearchScore(x, normalizedQuery, searchTerms)).ToList();
                    foreach (var station in candidates)
                    {
                        if (knownUrls.Contains(station.Url) ||
                            (!string.IsNullOrWhiteSpace(station.StationUuid) && knownStationIds.Contains(station.StationUuid))) continue;
                        knownUrls.Add(station.Url);
                        if (!string.IsNullOrWhiteSpace(station.StationUuid)) knownStationIds.Add(station.StationUuid);
                        onlineStations.Add(station);
                    }
                    catalogOffset += found.Count;
                    hasNextCatalogPage = found.Count >= CatalogPageSize;
                    CatalogStatus.Text = onlineStations.Count == 0 ? "Ничего не найдено. Измените запрос или фильтр." : "";
                    BuildStationList(preserveScroll: append);
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { lastError = ex; }
            }
            throw lastError ?? new HttpRequestException("Радиокаталог недоступен.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            requestFailed = true;
            hasNextCatalogPage = false;
            CatalogStatus.Text = "Не удалось связаться с каталогом. Проверьте интернет и повторите поиск.";
            BuildStationList(preserveScroll: append);
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            if (requestVersion == catalogRequestVersion)
            {
                isLoadingCatalogPage = false;
                CatalogFooterText.Text = requestFailed ? "Не удалось загрузить ещё станции" : hasNextCatalogPage ? "Прокрутите вниз, чтобы загрузить ещё" : "Все найденные станции загружены";
                await Dispatcher.InvokeAsync(TryLoadMoreIfNeeded, DispatcherPriority.Background);
            }
        }
    }

    private void TryLoadMoreIfNeeded()
    {
        if (!isOnlineSearch || isLoadingCatalogPage || !hasNextCatalogPage) return;
        var viewer = FindVisualChild<ScrollViewer>(StationList);
        if (viewer == null || viewer.VerticalOffset + viewer.ViewportHeight >= viewer.ExtentHeight - 80 || viewer.ExtentHeight <= viewer.ViewportHeight)
            _ = LoadMoreCatalogAsync();
    }

    private async Task<IReadOnlyList<string>> GetApiServersAsync(CancellationToken token)
    {
        if (apiServersTask == null) apiServersTask = DiscoverApiServersAsync(token);
        try { return await apiServersTask; }
        catch { apiServersTask = null; return ApiFallbacks.OrderBy(_ => Random.Shared.Next()).ToArray(); }
    }

    private static async Task<IReadOnlyList<string>> DiscoverApiServersAsync(CancellationToken token)
    {
        try
        {
            var addresses = await Dns.GetHostAddressesAsync("all.api.radio-browser.info", token);
            var lookups = addresses.Take(12).Select(async address =>
            {
                try { return (await Dns.GetHostEntryAsync(address)).HostName.TrimEnd('.'); }
                catch { return ""; }
            });
            var names = await Task.WhenAll(lookups).WaitAsync(TimeSpan.FromSeconds(5), token);
            var servers = names.Where(x => x.EndsWith(".api.radio-browser.info", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (servers.Length > 0) return servers.OrderBy(_ => Random.Shared.Next()).ToArray();
        }
        catch { }
        return ApiFallbacks.OrderBy(_ => Random.Shared.Next()).ToArray();
    }

    private static string SelectedTag(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        UnregisterGlobalHotkeys();
        var dialog = new SettingsWindow(preferences) { Owner = this };
        var restoreSidebar = isSidebarOpen && !isCompactMode;
        if (!isCompactMode)
        {
            isSidebarTemporarilyHidden = true;
            sidebarWindow.HideImmediately();
            PositionSidebar();
        }

        bool? dialogResult;
        try
        {
            dialogResult = dialog.ShowDialog();
        }
        finally
        {
            isSidebarTemporarilyHidden = false;
            PositionSidebar();
            if (restoreSidebar && isSidebarOpen && !isCompactMode)
                sidebarWindow.ShowSidebar();
            SidebarToggleButton.ToolTip = isSidebarOpen ? "Скрыть боковую панель" : "Показать боковую панель";
        }

        if (dialogResult != true)
        {
            RegisterGlobalHotkeys();
            return;
        }
        preferences = dialog.Preferences;
        App.ApplyTheme(preferences.Theme);
        sidebarWindow.SetSelectedSection(isYouTubePlaylistView ? SidebarSection.YouTubePlaylists : isOnlineSearch ? SidebarSection.Catalog : SidebarSection.Library);
        ApplyAudioProfile();
        tray?.RefreshClickActions();
        if (!RegisterGlobalHotkeys() && preferences.GlobalHotkeysEnabled)
            AddPlaylistResultWindow.ShowMessage(this, "Горячие клавиши", "Некоторые сочетания уже используются другой программой, поэтому включить их не удалось.");
        UpdateStartupRegistration();
        SaveState();
    }

    private void UpdateStartupRegistration()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key == null) return;
            const string name = "RadioTray";
            if (!preferences.StartWithWindows) { key.DeleteValue(name, false); return; }
            var path = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "RadioTray.exe");
            var args = (preferences.StartMinimized ? " --minimized" : "") + (preferences.ResumeLastStation ? " --autoplay" : "");
            key.SetValue(name, $"\"{path}\"{args}");
        }
        catch (Exception ex) { AddPlaylistResultWindow.ShowMessage(this, "Не удалось включить автозапуск", ex.Message); }
    }

    private static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return key?.GetValue("RadioTray") != null;
        }
        catch { return false; }
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CompactVolumeSlider != null && CompactVolumeSlider.Value != VolumeSlider.Value)
            CompactVolumeSlider.Value = VolumeSlider.Value;
        UpdateVolumeIcon(VolumeSlider.Value);
        if (CompactVolumeLabel != null) CompactVolumeLabel.Text = $"{(int)VolumeSlider.Value}%";
        if (VolumeLabel != null) VolumeLabel.Text = $"{(int)VolumeSlider.Value}%";
        ApplyPlayerVolume();
        if (IsLoaded)
        {
            stateSaveTimer.Stop();
            stateSaveTimer.Start();
        }
    }

    private void UpdateVolumeIcon(double volume)
    {
        var isMuted = volume <= 0;
        var isLoud = volume > 50;
        var waveVisibility = isMuted ? Visibility.Collapsed : Visibility.Visible;

        if (VolumeSoundWave != null) VolumeSoundWave.Visibility = waveVisibility;
        if (VolumeSoundWaveHigh != null) VolumeSoundWaveHigh.Visibility = isLoud ? Visibility.Visible : Visibility.Collapsed;
        if (VolumeMuteGlyph != null) VolumeMuteGlyph.Visibility = isMuted ? Visibility.Visible : Visibility.Collapsed;
        if (CompactVolumeSoundWave != null) CompactVolumeSoundWave.Visibility = waveVisibility;
        if (CompactVolumeSoundWaveHigh != null) CompactVolumeSoundWaveHigh.Visibility = isLoud ? Visibility.Visible : Visibility.Collapsed;
        if (CompactVolumeMuteGlyph != null) CompactVolumeMuteGlyph.Visibility = isMuted ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CompactVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeSlider != null && VolumeSlider.Value != CompactVolumeSlider.Value)
            VolumeSlider.Value = CompactVolumeSlider.Value;
    }

    private void HideToTray() { Hide(); sidebarWindow.HideImmediately(); ShowInTaskbar = false; }

    public void HideFromTray() => HideToTray();

    public void ShowFromTray()
    {
        if (!IsVisible) Show();
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        PositionSidebar();
        if (isSidebarOpen && !isCompactMode) sidebarWindow.ShowSidebar();
        Activate();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!exiting && preferences.HideOnClose)
        {
            SaveState();
            e.Cancel = true;
            HideToTray();
            return;
        }

        if (shutdownCleanupCompleted)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (shutdownCleanupStarted) return;
        shutdownCleanupStarted = true;
        stateSaveTimer.Stop();
        SaveState();
        IsEnabled = false;
        Hide();
        foreach (Window ownedWindow in OwnedWindows.Cast<Window>().ToArray())
            ownedWindow.Close();
        searchTimer.Stop();
        stationHealthTimer.Stop();
        stationHealthCheckCancellation?.Cancel();
        metadataTimer.Stop();
        sleepTimer.Stop();
        stationSwitchCancellation?.Cancel();
        youtubePlaylistDiscoveryCancellation?.Cancel();
        CancelYouTubeManifestPrefetch();
        youtubePlaylistCancellation?.Cancel();
        youtubePlaylistCancellation?.Dispose();
        youtubePlaylistCancellation = null;
        youtubeTrackLoadCancellation?.Cancel();
        searchCancellation?.Cancel();
        icyCancellation?.Cancel();
        CancelYouTubeThumbnailLoad();
        tray?.Dispose();
        tray = null;
        hotkeySource?.RemoveHook(GlobalHotkeyHook);
        hotkeySource = null;
        UnregisterGlobalHotkeys();
        _ = CompleteShutdownAsync();
    }

    private async Task CompleteShutdownAsync()
    {
        try
        {
            var playerToDispose = player;
            var libraryToDispose = vlc;
            if (playerInitTask != null)
            {
                try
                {
                    var initialized = await playerInitTask;
                    playerToDispose ??= initialized.Player;
                    libraryToDispose ??= initialized.Library;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex);
                }
            }

            var mediaToDispose = currentMedia;
            if (mediaToDispose != null)
                mediaToDispose.MetaChanged -= MediaMetaChanged;
            currentMedia = null;
            player = null;
            vlc = null;

            await Task.Run(() =>
            {
                TryCleanup(() => playerToDispose?.Stop());
                TryCleanup(() => mediaToDispose?.Dispose());
                TryCleanup(() => playerToDispose?.Dispose());
                TryCleanup(() => libraryToDispose?.Dispose());
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            shutdownCleanupCompleted = true;
            Close();
            if (exiting)
                Application.Current.Shutdown();
        }
    }

    private static void TryCleanup(Action cleanup)
    {
        try { cleanup(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    public void ExitApplication()
    {
        exiting = true;
        Close();
    }
    private sealed class SavedState
    {
        public List<Station>? Stations { get; set; }
        public List<Station>? YouTubePlaylists { get; set; }
        public List<Station>? BlacklistedStations { get; set; }
        public Station? LastStation { get; set; }
        public string? CurrentUrl { get; set; }
        public string? CurrentYouTubeTrackId { get; set; }
        public int Volume { get; set; } = 10;
        public RadioPreferences? Preferences { get; set; }
        public int StationCatalogVersion { get; set; }
        public bool? SidebarOnLeft { get; set; }
        public double? MainWindowLeft { get; set; }
        public double? MainWindowTop { get; set; }
    }
}
