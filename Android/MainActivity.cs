using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using RadioTray;
using RadioTray.Android.Services;
using Stream = Android.Media.Stream;

namespace RadioTray.Android;

[Activity(Label = "RadioTray", MainLauncher = true, Exported = true)]
public sealed class MainActivity : Activity
{
    private const int YouTubePlaylistPageSize = 12;
    private const int PlaylistResumeSearchLimit = 25;
    private static readonly (string Label, string Tag)[] CatalogGenres =
    [
        ("Все жанры", ""),
        ("Танцевальное", "dance"),
        ("Поп", "pop"),
        ("Рок", "rock"),
        ("Джаз", "jazz"),
        ("Новости", "news"),
        ("Классика", "classical"),
        ("Электронное", "electronic")
    ];
    private static readonly (string Id, string Label, string Query)[] YouTubePlaylistGenres =
    [
        ("all", "Все", "music playlist mix"),
        ("pop", "Поп", "pop music playlist"),
        ("rock", "Рок", "rock music playlist"),
        ("electronic", "Электро", "electronic dance music playlist"),
        ("hiphop", "Хип-хоп", "hip hop rap music playlist"),
        ("jazz", "Джаз", "jazz music playlist"),
        ("classical", "Классика", "classical music playlist")
    ];
    private static readonly HttpClient YouTubeThumbnailClient = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly (string Label, string Code)[] catalogCountries =
    [
        ("Все страны", ""),
        ("Россия", "RU"),
        ("Латвия", "LV")
    ];
    private static readonly Dictionary<string, string[]> ThemePalettes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mint"] = ["#101216", "#191C23", "#8DE2C1", "#F4F6F8", "#9198A5"],
        ["Ocean"] = ["#101827", "#182235", "#59BDEA", "#F2F7FC", "#9EACC1"],
        ["Light"] = ["#F2F4F7", "#FFFFFF", "#138776", "#18222D", "#667383"],
        ["Amber"] = ["#151311", "#211C18", "#FFB454", "#FFF5E8", "#B7A58F"]
    };

    private RadioBrowserClient? radioBrowser;
    private YouTubeContentClient? youTube;
    private RadioBrowserClient RadioBrowser => radioBrowser ??= new();
    private YouTubeContentClient YouTube => youTube ??= new();
    private readonly List<YouTubeTrack> youTubeQueue = [];
    private readonly List<YouTubeTrack> originalYouTubeQueue = [];
    private readonly List<Station> youTubeCatalogResults = [];
    private readonly SemaphoreSlim youTubeCatalogGate = new(1, 1);
    private YouTubePlaylistPager? youTubeCatalogPager;
    private AndroidSavedState savedState = null!;
    private FrameLayout root = null!;
    private LinearLayout pageContent = null!;
    private ScrollView? mainScrollView;
    private readonly List<(LinearLayout Item, TextView Icon, TextView Label, string Page)> navigationItems = [];
    private readonly List<(View Cell, LinearLayout Tile, Station Station, bool IsPlaylist, LinearLayout GridRow)> libraryRows = [];
    private TextView nowPlaying = null!;
    private TextView playbackStatus = null!;
    private TextView queueBadge = null!;
    private LinearLayout queueDropdown = null!;
    private LinearLayout queueTrackList = null!;
    private ScrollView queueDropdownScroll = null!;
    private ImageView playerCover = null!;
    private TextView? libraryEmptyMessage;
    private Button? libraryFavoritesButton;
    private Button playPauseButton = null!;
    private FrameLayout shuffleButton = null!;
    private ImageView shuffleIcon = null!;
    private Button previousTrackButton = null!;
    private Button nextTrackButton = null!;
    private EditText? catalogSearchInput;
    private EditText? youTubeSearchInput;
    private EditText? librarySearchInput;
    private string catalogQuery = "";
    private string catalogTag = "";
    private string catalogCountry = "";
    private bool hasSearchedCatalog;
    private string youTubeQuery = "";
    private bool youTubeUsingSearch;
    private bool youTubeSearchTracks;
    private string youTubeGenreId = "all";
    private bool isLoadingYouTubeCatalog;
    private bool youTubeCatalogHasError;
    private string youTubeCatalogMessage = "";
    private int youTubeCatalogGeneration;
    private string libraryQuery = "";
    private string libraryTab = "stations";
    private string statusMessage = "";
    private string currentPage = "library";
    private string settingsTab = "theme";
    private bool showFavoritesOnly;
    private bool isCheckingAndroidUpdates;
    private string androidUpdateMessage = "";
    private bool wideLayout;
    private float uiScale = 1f;
    private RadioPlaybackState playbackState = RadioPlaybackState.Stopped;
    private bool canSaveState = true;
    private CancellationTokenSource? catalogCancellation;
    private CancellationTokenSource? youTubeCatalogCancellation;
    private CancellationTokenSource? playbackCancellation;
    private CancellationTokenSource? playlistTracksCancellation;
    private CancellationTokenSource? sleepCancellation;
    private TaskCompletionSource playlistQueueChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool isLoadingPlaylistTracks;
    private int queueIndex = -1;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        savedState = new AndroidSavedState(FilesDir!.AbsolutePath);
        try
        {
            savedState.Load();
        }
        catch (Exception exception)
        {
            canSaveState = false;
            statusMessage = $"Не удалось загрузить сохранённые данные: {exception.Message}";
        }

        VolumeControlStream = Stream.Music;

        BuildShell();
        ApplyTheme();
        RenderPage();
        RadioPlaybackService.PlaybackStateChanged += PlaybackStateChanged;
        RadioPlaybackService.PlaybackFailed += PlaybackFailed;
        RadioPlaybackService.PlaybackCompleted += PlaybackCompleted;
        RadioPlaybackService.SyncPlaybackState();

        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([Manifest.Permission.PostNotifications], 1);

        if (savedState.Preferences.ResumeLastStation && savedState.LastStation != null)
            _ = StartPlaybackAsync(savedState.LastStation);

        AndroidAppUpdater.HandleInstallIntent(this, Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent == null) return;

        AndroidAppUpdater.HandleInstallIntent(this, intent);
    }

    protected override void OnDestroy()
    {
        RadioPlaybackService.PlaybackStateChanged -= PlaybackStateChanged;
        RadioPlaybackService.PlaybackFailed -= PlaybackFailed;
        RadioPlaybackService.PlaybackCompleted -= PlaybackCompleted;
        catalogCancellation?.Cancel();
        youTubeCatalogCancellation?.Cancel();
        playbackCancellation?.Cancel();
        playlistTracksCancellation?.Cancel();
        sleepCancellation?.Cancel();
        if (IsFinishing)
            RadioPlaybackService.Stop(this);
        SaveState();
        base.OnDestroy();
    }

    private void BuildShell()
    {
        navigationItems.Clear();
        var configuration = Resources!.Configuration!;
        var screenWidthDp = configuration.ScreenWidthDp;
        var screenHeightDp = configuration.ScreenHeightDp;
        var displayMetrics = Resources.DisplayMetrics!;
        if (screenWidthDp <= 0) screenWidthDp = (int)(displayMetrics.WidthPixels / displayMetrics.Density);
        if (screenHeightDp <= 0) screenHeightDp = (int)(displayMetrics.HeightPixels / displayMetrics.Density);
        wideLayout = screenWidthDp >= 720;
        uiScale = Math.Clamp(Math.Min(screenWidthDp / 320f, screenHeightDp / 600f), 1f, 1.3f);
        root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.SetPadding(Dp(wideLayout ? 4 : 8), Dp(4), Dp(wideLayout ? 4 : 8), Dp(4));
        var shell = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.AddView(shell, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var pages = new[]
        {
            ("Библиотека", "library"),
            ("Каталог", "catalog"),
            ("YouTube", "youtube"),
            ("Настройки", "settings")
        };
        var mainContent = new LinearLayout(this) { Orientation = Orientation.Vertical };
        shell.AddView(mainContent, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));

        var scroll = new ScrollView(this);
        mainScrollView = scroll;
        scroll.ScrollChange += (_, _) => LoadMoreYouTubeWhenNearBottom();
        pageContent = new LinearLayout(this) { Orientation = Orientation.Vertical };
        pageContent.SetPadding(Dp(wideLayout ? 2 : 4), Dp(6), Dp(wideLayout ? 2 : 4), Dp(8));
        scroll.AddView(pageContent);
        mainContent.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));

        var playerPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        playerPanel.SetPadding(Dp(10), Dp(8), Dp(10), Dp(6));
        var playerSurface = ThemePalettes.TryGetValue(savedState.Preferences.Theme ?? "Mint", out var colors)
            ? colors[1]
            : ThemePalettes["Mint"][1];
        var playerBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        playerBackground.SetColor(Color.ParseColor(playerSurface));
        playerBackground.SetCornerRadius(Dp(14));
        playerBackground.SetStroke(Dp(1), Color.ParseColor(ThemeBorderColor));
        playerPanel.Background = playerBackground;

        var playerDetails = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        playerDetails.SetGravity(GravityFlags.CenterVertical);
        playerCover = new ImageView(this);
        playerCover.SetImageResource(Resource.Drawable.song_note);
        playerCover.SetColorFilter(Color.ParseColor(AccentColorHex));
        playerCover.SetScaleType(ImageView.ScaleType.CenterCrop);
        playerCover.SetPadding(Dp(8), Dp(8), Dp(8), Dp(8));
        var coverBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        coverBackground.SetColor(Color.ParseColor(CurrentThemePalette[0]));
        coverBackground.SetCornerRadius(Dp(8));
        playerCover.Background = coverBackground;
        playerDetails.AddView(playerCover, new LinearLayout.LayoutParams(Dp(38), Dp(38)));

        var trackDetails = new LinearLayout(this) { Orientation = Orientation.Vertical };
        trackDetails.SetPadding(Dp(8), 0, Dp(6), 0);
        trackDetails.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
        nowPlaying = CreateText("Выберите станцию", 14, true);
        nowPlaying.SetSingleLine(true);
        nowPlaying.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        playbackStatus = CreateText("Готово к воспроизведению", 10);
        playbackStatus.SetTextColor(MutedTextColor);
        trackDetails.AddView(nowPlaying);
        trackDetails.AddView(playbackStatus);
        playerDetails.AddView(trackDetails);

        queueBadge = CreateText("РАДИО", 9, true);
        queueBadge.SetTextColor(Color.ParseColor(AccentColorHex));
        queueBadge.Clickable = true;
        queueBadge.Click += (_, _) => ToggleYouTubeQueueDropdown();
        playerDetails.AddView(queueBadge);
        playerPanel.AddView(playerDetails);

        queueDropdown = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        queueDropdown.SetPadding(Dp(8), Dp(6), Dp(8), Dp(6));
        queueDropdown.Background = CreateRoundedBackground(CurrentThemePalette[0], ThemeBorderColor, 10);
        var queueHeader = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        queueHeader.SetGravity(GravityFlags.CenterVertical);
        var queueTitle = CreateText("ПЕСНИ В ОЧЕРЕДИ", 9, true);
        queueTitle.SetTextColor(Color.ParseColor(AccentColorHex));
        queueHeader.AddView(queueTitle, new LinearLayout.LayoutParams(0, Dp(28), 1));
        var collapseQueueButton = CreatePlayerButton("Свернуть", "Свернуть очередь", ToggleYouTubeQueueDropdown);
        collapseQueueButton.TextSize = Sp(10);
        collapseQueueButton.SetPadding(Dp(8), 0, Dp(8), 0);
        collapseQueueButton.Background = null;
        queueHeader.AddView(collapseQueueButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, Dp(28)));
        queueDropdown.AddView(queueHeader);
        queueDropdownScroll = new ScrollView(this) { FillViewport = false };
        queueTrackList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        queueDropdownScroll.AddView(queueTrackList, new ScrollView.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        queueDropdown.AddView(queueDropdownScroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(216)));
        var queueDropdownLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        queueDropdownLayout.SetMargins(0, Dp(6), 0, 0);
        playerPanel.AddView(queueDropdown, queueDropdownLayout);

        var controls = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        controls.SetGravity(GravityFlags.CenterVertical);
        controls.SetPadding(0, Dp(6), 0, 0);
        shuffleButton = new FrameLayout(this) { Clickable = true, Focusable = true };
        shuffleButton.ContentDescription = "Перемешивание";
        shuffleButton.Click += (_, _) => ShufflePlayback();
        shuffleIcon = new ImageView(this);
        shuffleIcon.SetImageResource(Resource.Drawable.shuffle);
        shuffleIcon.SetScaleType(ImageView.ScaleType.FitCenter);
        shuffleButton.AddView(shuffleIcon, new FrameLayout.LayoutParams(
            Dp(22), Dp(22), GravityFlags.Center));
        AddPlayerControl(controls, shuffleButton, Dp(42));
        previousTrackButton = CreatePlayerButton("‹", "Предыдущий трек", () => _ = PlayQueueTrackAsync(queueIndex - 1));
        AddPlayerControl(controls, previousTrackButton, Dp(38));
        playPauseButton = CreatePlayerButton("Слушать", "Слушать или поставить на паузу", TogglePlayback, primary: true);
        var playLayout = new LinearLayout.LayoutParams(0, Dp(40), 1);
        playLayout.SetMargins(Dp(4), 0, Dp(4), 0);
        controls.AddView(playPauseButton, playLayout);
        nextTrackButton = CreatePlayerButton("›", "Следующий трек", () => _ = AdvanceYouTubeQueueAsync());
        AddPlayerControl(controls, nextTrackButton, Dp(38));
        var stopButton = CreatePlayerButton("■", "Остановить воспроизведение", () => RadioPlaybackService.Stop(this));
        AddPlayerControl(controls, stopButton, Dp(38));
        playerPanel.AddView(controls);
        mainContent.AddView(playerPanel, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        mainContent.AddView(CreateNavigationBar(pages));
        SetContentView(root);
        UpdatePlaybackControls(playbackState);
        UpdatePlayerQueueDetails();
    }

    private void NavigateTo(string page)
    {
        currentPage = page;
        UpdateNavigationSelection();
        RenderPage();
        if (page == "catalog" && !hasSearchedCatalog) _ = SearchCatalogAsync();
        if (page == "youtube") _ = LoadYouTubeCatalogAsync();
    }

    private LinearLayout CreateNavigationBar((string Label, string Page)[] pages)
    {
        var navigation = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        navigation.SetPadding(Dp(3), Dp(3), Dp(3), Dp(3));
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(CurrentThemePalette[1]));
        background.SetCornerRadius(Dp(12));
        navigation.Background = background;

        foreach (var (_, page) in pages)
        {
            var (icon, label) = page switch
            {
                "library" => ("♫", "Библиотека"),
                "catalog" => ("⌕", "Каталог"),
                "youtube" => ("▶", "YouTube"),
                _ => ("⚙", "Настройки")
            };
            var item = new LinearLayout(this) { Orientation = Orientation.Vertical };
            item.SetGravity(GravityFlags.Center);
            item.SetPadding(Dp(2), Dp(2), Dp(2), Dp(2));
            item.Click += (_, _) => NavigateTo(page);
            var iconView = CreateText(icon, 17, true);
            iconView.Gravity = GravityFlags.Center;
            var labelView = CreateText(label, 9, true);
            labelView.Gravity = GravityFlags.Center;
            labelView.SetSingleLine(true);
            labelView.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            item.AddView(iconView);
            item.AddView(labelView);
            navigation.AddView(item, new LinearLayout.LayoutParams(0, Dp(46), 1));
            navigationItems.Add((item, iconView, labelView, page));
        }

        UpdateNavigationSelection();
        var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(52));
        layout.SetMargins(0, Dp(4), 0, Dp(5));
        navigation.LayoutParameters = layout;
        return navigation;
    }

    private void UpdateNavigationSelection()
    {
        foreach (var (item, icon, label, page) in navigationItems)
        {
            var selected = page == currentPage;
            var background = new global::Android.Graphics.Drawables.GradientDrawable();
            background.SetColor(Color.ParseColor(selected ? ThemeSelectedSurfaceColor : CurrentThemePalette[1]));
            background.SetCornerRadius(Dp(9));
            item.Background = background;
            var color = Color.ParseColor(selected ? AccentColorHex : TextColorHex);
            icon.SetTextColor(color);
            label.SetTextColor(color);
        }
    }

    private void RenderPage()
    {
        pageContent.RemoveAllViews();
        switch (currentPage)
        {
            case "catalog":
                RenderCatalog();
                break;
            case "youtube":
                RenderYouTube();
                break;
            case "settings":
                RenderSettings();
                break;
            default:
                RenderLibrary();
                break;
        }
    }

    private void RenderLibrary()
    {
        libraryRows.Clear();
        AddLibraryToolbar();
        AddLibraryTabs();
        var isPlaylistTab = libraryTab == "playlists";
        var items = isPlaylistTab ? savedState.YouTubePlaylists : savedState.Stations;
        var columns = wideLayout ? 3 : 2;
        for (var start = 0; start < items.Count; start += columns)
        {
            var gridRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            for (var column = 0; column < columns; column++)
            {
                var index = start + column;
                var cell = new FrameLayout(this);
                if (index < items.Count)
                {
                    var station = items[index];
                    var tile = (LinearLayout)CreateLibraryTile(station, isPlaylistTab);
                    cell.AddView(tile, new FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                    libraryRows.Add((cell, tile, station, isPlaylistTab, gridRow));
                }

                var cellLayout = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
                cellLayout.SetMargins(Dp(3), Dp(3), Dp(3), Dp(3));
                gridRow.AddView(cell, cellLayout);
            }

            pageContent.AddView(gridRow, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        libraryEmptyMessage = CreateText("", 13);
        libraryEmptyMessage.SetPadding(Dp(8), Dp(16), Dp(8), Dp(8));
        pageContent.AddView(libraryEmptyMessage);
        UpdateLibraryPlaybackHighlight();
        UpdateLibraryFilter();
        if (!string.IsNullOrWhiteSpace(statusMessage) && statusMessage != "Добавлено в библиотеку.")
            AddText(pageContent, statusMessage, 13);
    }

    private void AddLibraryTabs()
    {
        var tabs = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tabs.SetPadding(0, Dp(6), 0, Dp(6));
        var stationsTab = CreateCatalogFilterButton(
            $"Радиостанции ({savedState.Stations.Count})", "Показать радиостанции",
            () => SelectLibraryTab("stations"), primary: libraryTab == "stations");
        var playlistsTab = CreateCatalogFilterButton(
            $"Плейлисты ({savedState.YouTubePlaylists.Count})", "Показать плейлисты",
            () => SelectLibraryTab("playlists"), primary: libraryTab == "playlists");

        var tabLayout = new LinearLayout.LayoutParams(0, Dp(38), 1);
        tabLayout.SetMargins(0, 0, Dp(5), 0);
        tabs.AddView(stationsTab, tabLayout);
        var lastTabLayout = new LinearLayout.LayoutParams(0, Dp(38), 1);
        tabs.AddView(playlistsTab, lastTabLayout);
        pageContent.AddView(tabs);
    }

    private void SelectLibraryTab(string tab)
    {
        if (libraryTab == tab) return;
        libraryTab = tab;
        RenderPage();
    }

    private void AddLibraryToolbar()
    {
        var toolbar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        toolbar.SetGravity(GravityFlags.CenterVertical);

        var searchShell = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        searchShell.SetGravity(GravityFlags.CenterVertical);
        searchShell.SetPadding(Dp(7), 0, Dp(4), 0);
        var searchBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        searchBackground.SetColor(Color.ParseColor(CurrentThemePalette[1]));
        searchBackground.SetCornerRadius(Dp(11));
        searchBackground.SetStroke(Dp(1), Color.ParseColor(ThemeBorderColor));
        searchShell.Background = searchBackground;
        searchShell.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(38), 1);

        var searchIcon = CreateText("⌕", 21);
        searchIcon.SetTextColor(MutedTextColor);
        searchShell.AddView(searchIcon, new LinearLayout.LayoutParams(Dp(24), ViewGroup.LayoutParams.WrapContent));
        librarySearchInput = new EditText(this)
        {
            Hint = libraryTab == "playlists" ? "Поиск по плейлистам" : "Поиск по радиостанциям",
            Text = libraryQuery,
            TextSize = Sp(13),
            InputType = global::Android.Text.InputTypes.ClassText
        };
        librarySearchInput.SetSingleLine(true);
        librarySearchInput.SetTextColor(TextColor);
        librarySearchInput.SetHintTextColor(MutedTextColor);
        librarySearchInput.SetPadding(Dp(2), 0, Dp(2), 0);
        librarySearchInput.SetBackgroundColor(Color.Transparent);
        librarySearchInput.TextChanged += (_, _) =>
        {
            libraryQuery = librarySearchInput.Text ?? "";
            UpdateLibraryFilter();
        };
        searchShell.AddView(librarySearchInput, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1));

        libraryFavoritesButton = CreatePlayerButton(showFavoritesOnly ? "★" : "☆", "Показать только избранное", () =>
        {
            showFavoritesOnly = !showFavoritesOnly;
            UpdateLibraryFavoritesButton();
            UpdateLibraryFilter();
        });
        libraryFavoritesButton.TextSize = Sp(20);
        searchShell.AddView(libraryFavoritesButton, new LinearLayout.LayoutParams(Dp(34), Dp(32)));
        UpdateLibraryFavoritesButton();
        toolbar.AddView(searchShell);
        pageContent.AddView(toolbar);
    }

    private void UpdateLibraryFavoritesButton()
    {
        if (libraryFavoritesButton == null) return;

        libraryFavoritesButton.Text = showFavoritesOnly ? "★" : "☆";
        libraryFavoritesButton.ContentDescription = showFavoritesOnly
            ? "Показать все станции"
            : "Показать только избранное";
        libraryFavoritesButton.SetTextColor(showFavoritesOnly ? Color.ParseColor(AccentColorHex) : MutedTextColor);
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(showFavoritesOnly ? ThemeSelectedSurfaceColor : CurrentThemePalette[1]));
        background.SetCornerRadius(Dp(9));
        libraryFavoritesButton.Background = background;
    }

    private void UpdateLibraryFilter()
    {
        var visibleCount = 0;
        var visibleGridRows = new HashSet<LinearLayout>();
        foreach (var (cell, _, station, isPlaylist, gridRow) in libraryRows)
        {
            var searchText = string.Join(" ", station.Name, station.Url, station.Country, station.Tags,
                isPlaylist ? "youtube плейлист" : "радиостанция");
            var matches = (!showFavoritesOnly || station.Favorite) &&
                          (string.IsNullOrWhiteSpace(libraryQuery) ||
                           searchText.Contains(libraryQuery.Trim(), StringComparison.OrdinalIgnoreCase));
            cell.Visibility = matches ? ViewStates.Visible : ViewStates.Gone;
            if (!matches) continue;
            visibleCount++;
            visibleGridRows.Add(gridRow);
        }

        foreach (var gridRow in libraryRows.Select(item => item.GridRow).Distinct())
            gridRow.Visibility = visibleGridRows.Contains(gridRow) ? ViewStates.Visible : ViewStates.Gone;

        if (libraryEmptyMessage == null) return;
        libraryEmptyMessage.Text = libraryRows.Count == 0
            ? libraryTab == "playlists"
                ? "Плейлистов пока нет. Добавьте ссылку на YouTube."
                : "Радиостанций пока нет. Добавьте станцию или найдите её в каталоге."
            : showFavoritesOnly && string.IsNullOrWhiteSpace(libraryQuery)
                ? libraryTab == "playlists" ? "Избранных плейлистов пока нет." : "Избранных радиостанций пока нет."
                : "По этому запросу ничего не найдено.";
        libraryEmptyMessage.Visibility = visibleCount == 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void UpdateLibraryPlaybackHighlight()
    {
        foreach (var (_, tile, station, isPlaylist, _) in libraryRows)
        {
            var isPlaying = IsLibraryItemPlaying(station, isPlaylist);
            tile.Background = CreateRoundedBackground(
                isPlaying ? ThemeSelectedSurfaceColor : CurrentThemePalette[1],
                isPlaying ? AccentColorHex : ThemeBorderColor, 9);
            if (tile.GetChildAt(1) is TextView name)
                name.SetTextColor(Color.ParseColor(isPlaying ? AccentColorHex : TextColorHex));
        }
    }

    private bool IsLibraryItemPlaying(Station station, bool isPlaylist)
    {
        if (playbackState != RadioPlaybackState.Playing || string.IsNullOrWhiteSpace(savedState.CurrentUrl))
            return false;

        if (savedState.CurrentUrl.Equals(station.Url, StringComparison.OrdinalIgnoreCase))
            return true;

        return isPlaylist &&
               YouTubePlaylistLink.TryGetPlaylistId(savedState.CurrentUrl, out var currentPlaylistId) &&
               YouTubePlaylistLink.TryGetPlaylistId(station.Url, out var playlistId) &&
               currentPlaylistId.Equals(playlistId, StringComparison.OrdinalIgnoreCase);
    }

    private void RenderCatalog()
    {
        AddText(pageContent, "Каталог", 20, true);
        catalogSearchInput = AddSearchRow(pageContent, "Поиск радиостанций", catalogQuery,
            value => catalogQuery = value, () => _ = SearchCatalogAsync(), "Искать радиостанции",
            ShowAddStationDialog, "Добавить радиостанцию");

        var filters = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        filters.SetGravity(GravityFlags.CenterVertical);
        var selectedGenre = CatalogGenres.FirstOrDefault(item => item.Tag == catalogTag).Label;
        var genreLabel = string.IsNullOrEmpty(selectedGenre) ? catalogTag : selectedGenre;
        Button genreButton = null!;
        genreButton = CreateCatalogFilterButton($"{genreLabel}  ⌄", "Выбрать жанр", () => ShowCatalogFilterMenu(genreButton, genre: true));
        var genreLayout = new LinearLayout.LayoutParams(0, Dp(36), 1);
        genreLayout.SetMargins(0, 0, Dp(6), 0);
        filters.AddView(genreButton, genreLayout);

        var selectedCountry = GetCatalogCountries().FirstOrDefault(country => country.Code == catalogCountry).Label;
        var countryLabel = string.IsNullOrEmpty(selectedCountry) ? "Все страны" : selectedCountry;
        Button countryButton = null!;
        countryButton = CreateCatalogFilterButton($"{countryLabel}  ⌄", "Выбрать страну", () => ShowCatalogFilterMenu(countryButton, genre: false));
        filters.AddView(countryButton, new LinearLayout.LayoutParams(0, Dp(36), 1));
        var filtersLayout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(36));
        filtersLayout.SetMargins(0, Dp(4), 0, Dp(4));
        pageContent.AddView(filters, filtersLayout);

        if (!string.IsNullOrWhiteSpace(statusMessage)) AddText(pageContent, statusMessage, 13);
        foreach (var station in catalogResults)
        {
            pageContent.AddView(CreateCatalogRow(station));
        }
    }

    private void ShowCatalogFilterMenu(View anchor, bool genre)
    {
        var options = genre
            ? CatalogGenres.Select(item => (item.Label, Value: item.Tag)).ToArray()
            : GetCatalogCountries().Select(item => (item.Label, Value: item.Code)).ToArray();
        var selectedValue = genre ? catalogTag : catalogCountry;
        PopupWindow popup = null!;
        var menu = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foreach (var option in options)
        {
            var isSelected = option.Value == selectedValue;
            var item = CreateText(option.Label, 13, isSelected);
            item.Gravity = GravityFlags.CenterVertical;
            item.SetPadding(Dp(12), 0, Dp(12), 0);
            item.SetTextColor(Color.ParseColor(isSelected ? AccentColorHex : TextColorHex));
            item.Clickable = true;
            item.SetBackgroundColor(Color.ParseColor(isSelected ? ThemeSelectedSurfaceColor : CurrentThemePalette[1]));
            item.Click += (_, _) =>
            {
                if (genre) catalogTag = option.Value;
                else catalogCountry = option.Value;
                popup.Dismiss();
                _ = SearchCatalogAsync();
            };
            menu.AddView(item, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(36)));
        }

        var scrollView = new ScrollView(this);
        scrollView.AddView(menu);
        var popupBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        popupBackground.SetColor(Color.ParseColor(CurrentThemePalette[1]));
        popupBackground.SetCornerRadius(Dp(10));
        popupBackground.SetStroke(Dp(1), Color.ParseColor(ThemeBorderColor));
        var popupHeight = Math.Min(options.Length * Dp(36), Dp(288));
        popup = new PopupWindow(scrollView, Dp(genre ? 184 : 232), popupHeight, true)
        {
            OutsideTouchable = true,
            ClippingEnabled = true
        };
        popup.SetBackgroundDrawable(popupBackground);
        popup.ShowAsDropDown(anchor, 0, Dp(2));
    }

    private static (string Label, string Code)[] GetCatalogCountries()
    {
        return catalogCountries;
    }

    private Button CreateCatalogFilterButton(string text, string description, Action action, bool primary = false)
    {
        var button = new Button(this) { Text = text, TextSize = Sp(12) };
        button.SetAllCaps(false);
        button.ContentDescription = description;
        button.SetSingleLine(true);
        button.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        button.SetPadding(Dp(4), 0, Dp(4), 0);
        button.SetMinWidth(0);
        button.SetMinimumHeight(0);
        button.SetTextColor(Color.ParseColor(primary ? AccentColorHex : TextColorHex));
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(primary ? ThemeSelectedSurfaceColor : CurrentThemePalette[1]));
        background.SetCornerRadius(Dp(10));
        background.SetStroke(Dp(1), Color.ParseColor(ThemeBorderColor));
        button.Background = background;
        button.Click += (_, _) => action();
        return button;
    }

    private void RenderYouTube()
    {
        AddText(pageContent, "YouTube", 20, true);
        var searchHint = youTubeSearchTracks ? "Найти песню или исполнителя" : "Найти плейлист YouTube";
        youTubeSearchInput = AddSearchRow(pageContent, searchHint, youTubeQuery,
            value => youTubeQuery = value, () => _ = SearchYouTubeAsync(), "Искать на YouTube",
            ShowAddStationDialog, "Добавить ссылку YouTube");

        var searchModes = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        searchModes.SetPadding(0, Dp(4), 0, 0);
        foreach (var (label, tracks) in new[] { ("Плейлисты", false), ("Песни", true) })
        {
            var button = CreateCatalogFilterButton(label, $"Искать {label.ToLowerInvariant()}",
                () => SelectYouTubeSearchMode(tracks), primary: youTubeSearchTracks == tracks);
            var layout = new LinearLayout.LayoutParams(0, Dp(34), 1);
            layout.SetMargins(0, 0, Dp(4), 0);
            searchModes.AddView(button, layout);
        }
        pageContent.AddView(searchModes);

        if (!youTubeSearchTracks)
        {
            var genreScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
            var genres = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            foreach (var genre in YouTubePlaylistGenres)
            {
                var selected = !youTubeUsingSearch && youTubeGenreId == genre.Id;
                var button = CreateCatalogFilterButton(genre.Label, $"Плейлисты: {genre.Label}",
                    () => SelectYouTubePlaylistGenre(genre.Id), primary: selected);
                var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(34));
                layout.SetMargins(0, 0, Dp(4), 0);
                genres.AddView(button, layout);
            }
            genreScroll.AddView(genres);
            var genreLayout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(38));
            genreLayout.SetMargins(0, Dp(5), 0, Dp(3));
            pageContent.AddView(genreScroll, genreLayout);
        }

        if (!string.IsNullOrWhiteSpace(statusMessage) && statusMessage != "Добавлено в библиотеку.")
            AddText(pageContent, statusMessage, 13);

        var catalogTitle = youTubeUsingSearch
            ? $"{(youTubeSearchTracks ? "Песни" : "Результаты")}: {youTubeQuery}"
            : youTubeSearchTracks
                ? "Поиск песен"
                : youTubeGenreId == "favorites"
                    ? "Избранные плейлисты"
                    : $"Плейлисты · {YouTubePlaylistGenres.First(genre => genre.Id == youTubeGenreId).Label}";
        AddText(pageContent, catalogTitle, 15, true);
        if (isLoadingYouTubeCatalog)
            AddText(pageContent, youTubeCatalogMessage, 12);
        var catalogPlaylists = !youTubeSearchTracks && !youTubeUsingSearch && youTubeGenreId == "favorites"
            ? savedState.YouTubePlaylists.Where(playlist => playlist.Favorite).ToList()
            : youTubeCatalogResults;
        if (catalogPlaylists.Count > 0)
        {
            if (youTubeSearchTracks)
                AddYouTubeTrackResults(pageContent, catalogPlaylists);
            else
                AddYouTubePlaylistGrid(pageContent, catalogPlaylists);
        }
        if (!string.IsNullOrWhiteSpace(youTubeCatalogMessage) && !isLoadingYouTubeCatalog)
        {
            AddText(pageContent, youTubeCatalogMessage, 12);
            if (youTubeCatalogHasError)
                AddButton(pageContent, "Повторить", () => _ = LoadYouTubeCatalogAsync(restart: true), primary: true);
        }
        else if (catalogPlaylists.Count == 0 && !isLoadingYouTubeCatalog)
            AddText(pageContent, string.IsNullOrWhiteSpace(youTubeCatalogMessage)
                ? youTubeSearchTracks
                    ? "Введите название песни или исполнителя и нажмите поиск."
                    : "Плейлистов пока нет. Выберите жанр или попробуйте обновить каталог."
                : youTubeCatalogMessage, 12);

    }

    private void AddYouTubeTrackResults(LinearLayout parent, IReadOnlyList<Station> tracks)
    {
        foreach (var track in tracks)
        {
            var row = CreateSurfaceRow();
            row.SetPadding(Dp(5), Dp(4), Dp(8), Dp(4));
            row.ContentDescription = $"Воспроизвести песню: {track.Name}";
            row.Click += (_, _) => _ = StartPlaybackAsync(track);

            var cover = new FrameLayout(this);
            var image = new ImageView(this);
            image.SetScaleType(ImageView.ScaleType.CenterCrop);
            image.SetBackgroundColor(Color.ParseColor(CurrentThemePalette[0]));
            image.Tag = track.Logo ?? "";
            cover.AddView(image, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            if (!string.IsNullOrWhiteSpace(track.Logo)) _ = LoadYouTubeThumbnailAsync(image, track.Logo);
            row.AddView(cover, new LinearLayout.LayoutParams(Dp(52), Dp(40)));

            var details = new LinearLayout(this) { Orientation = Orientation.Vertical };
            details.SetPadding(Dp(9), 0, 0, 0);
            details.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
            var title = CreateText(track.Name, 13, true);
            title.SetSingleLine(true);
            title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            var subtitle = CreateText("YouTube · Песня", 10);
            subtitle.SetTextColor(MutedTextColor);
            details.AddView(title);
            details.AddView(subtitle);
            row.AddView(details);

            var playIcon = CreateText("▶", 14, true);
            playIcon.SetTextColor(Color.ParseColor(AccentColorHex));
            row.AddView(playIcon, new LinearLayout.LayoutParams(Dp(30), Dp(34)));
            parent.AddView(row);
        }
    }


    private void AddYouTubePlaylistGrid(LinearLayout parent, IReadOnlyList<Station> playlists)
    {
        var columns = wideLayout ? 4 : 3;
        for (var start = 0; start < playlists.Count; start += columns)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            for (var column = 0; column < columns; column++)
            {
                var index = start + column;
                var card = index < playlists.Count ? CreateYouTubePlaylistCard(playlists[index]) : new View(this);
                var cardLayout = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
                cardLayout.SetMargins(0, 0, Dp(5), Dp(5));
                row.AddView(card, cardLayout);
            }
            parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
    }

    private View CreateYouTubePlaylistCard(Station playlist)
    {
        var savedPlaylist = savedState.YouTubePlaylists.FirstOrDefault(saved =>
            saved.Url.Equals(playlist.Url, StringComparison.OrdinalIgnoreCase));
        playlist.Favorite = savedPlaylist?.Favorite ?? false;

        var card = new LinearLayout(this) { Orientation = Orientation.Vertical, Clickable = true, Focusable = true };
        card.SetPadding(Dp(4), Dp(4), Dp(4), Dp(4));
        card.Background = CreateRoundedBackground(CurrentThemePalette[1], ThemeBorderColor, 8);
        card.ContentDescription = $"Воспроизвести плейлист: {playlist.Name}";
        card.Click += (_, _) => _ = StartPlaybackAsync(playlist);

        var cover = new FrameLayout(this);
        var placeholder = CreateText("▶", 20, true);
        placeholder.Gravity = GravityFlags.Center;
        placeholder.SetTextColor(Color.ParseColor(AccentColorHex));
        cover.AddView(placeholder, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        var image = new ImageView(this);
        image.SetScaleType(ImageView.ScaleType.CenterCrop);
        image.SetBackgroundColor(Color.ParseColor(CurrentThemePalette[1]));
        image.Tag = playlist.Logo ?? "";
        cover.AddView(image, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        if (!string.IsNullOrWhiteSpace(playlist.Logo)) _ = LoadYouTubeThumbnailAsync(image, playlist.Logo);

        var favoriteButton = CreatePlayerButton(playlist.Favorite ? "★" : "☆", "Сохранить в избранное",
            () => ToggleYouTubePlaylistFavorite(playlist));
        favoriteButton.TextSize = Sp(15);
        favoriteButton.SetPadding(0, 0, 0, 0);
        var favoriteLayout = new FrameLayout.LayoutParams(Dp(28), Dp(28), GravityFlags.Top | GravityFlags.Right);
        favoriteLayout.SetMargins(0, Dp(2), Dp(2), 0);
        cover.AddView(favoriteButton, favoriteLayout);
        card.AddView(cover, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(78)));

        var name = CreateText(playlist.Name, 11, true);
        name.SetMaxLines(2);
        name.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        name.SetPadding(Dp(2), Dp(4), Dp(2), 0);
        card.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(38)));
        return card;
    }

    private async Task LoadYouTubeThumbnailAsync(ImageView image, string url)
    {
        try
        {
            var bytes = await YouTubeThumbnailClient.GetByteArrayAsync(url);
            var bitmap = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
            if (bitmap == null) return;

            RunOnUiThread(() =>
            {
                if (string.Equals(image.Tag?.ToString(), url, StringComparison.Ordinal))
                {
                    image.ClearColorFilter();
                    image.SetImageBitmap(bitmap);
                }
                else
                    bitmap.Dispose();
            });
        }
        catch (Exception)
        {
        }
    }

    private void ToggleYouTubePlaylistFavorite(Station playlist, bool removeFromLibraryWhenUnfavoriting = false)
    {
        var savedPlaylist = savedState.YouTubePlaylists.FirstOrDefault(saved =>
            saved.Url.Equals(playlist.Url, StringComparison.OrdinalIgnoreCase));
        if (savedPlaylist == null)
        {
            AddToLibrary(playlist, favorite: true);
            return;
        }

        if (removeFromLibraryWhenUnfavoriting && savedPlaylist.Favorite)
        {
            savedState.YouTubePlaylists.Remove(savedPlaylist);
            playlist.Favorite = false;
        }
        else
        {
            savedPlaylist.Favorite = !savedPlaylist.Favorite;
            playlist.Favorite = savedPlaylist.Favorite;
        }

        SaveState();
        RenderPage();
    }

    private void SelectYouTubePlaylistGenre(string genreId)
    {
        youTubeSearchTracks = false;
        youTubeGenreId = genreId;
        youTubeUsingSearch = false;
        youTubeQuery = "";
        if (youTubeSearchInput != null) youTubeSearchInput.Text = "";
        _ = LoadYouTubeCatalogAsync(restart: true);
    }

    private void SelectYouTubeSearchMode(bool searchTracks)
    {
        if (youTubeSearchTracks == searchTracks) return;

        youTubeSearchTracks = searchTracks;
        youTubeQuery = youTubeSearchInput?.Text?.Trim() ?? youTubeQuery;
        youTubeUsingSearch = !string.IsNullOrWhiteSpace(youTubeQuery);
        _ = LoadYouTubeCatalogAsync(restart: true);
    }

    private async Task LoadYouTubeCatalogAsync(bool restart = false)
    {
        if (!restart && (isLoadingYouTubeCatalog || youTubeCatalogPager != null ||
                         youTubeCatalogResults.Count > 0 || (!youTubeUsingSearch && youTubeGenreId == "favorites")))
            return;

        var cancellation = new CancellationTokenSource();
        var previousCancellation = youTubeCatalogCancellation;
        var generation = ++youTubeCatalogGeneration;
        previousCancellation?.Cancel();
        youTubeCatalogCancellation = cancellation;
        youTubeCatalogResults.Clear();
        isLoadingYouTubeCatalog = true;
        youTubeCatalogHasError = false;
        var resultType = youTubeSearchTracks ? "песни" : "плейлисты";
        youTubeCatalogMessage = !youTubeUsingSearch && youTubeSearchTracks
            ? "Введите название песни или исполнителя и нажмите поиск."
            : !youTubeUsingSearch && youTubeGenreId == "favorites"
                ? ""
                : $"Загружаю {resultType}…";
        if (currentPage == "youtube") RenderPage();

        var gateHeld = false;
        try
        {
            await youTubeCatalogGate.WaitAsync();
            gateHeld = true;
            if (generation != youTubeCatalogGeneration) return;

            if (youTubeCatalogPager != null)
            {
                await youTubeCatalogPager.DisposeAsync();
                youTubeCatalogPager = null;
            }
            previousCancellation?.Dispose();

            if (youTubeUsingSearch || (!youTubeSearchTracks && youTubeGenreId != "favorites"))
            {
                var query = youTubeUsingSearch
                    ? youTubeQuery
                    : YouTubePlaylistGenres.First(item => item.Id == youTubeGenreId).Query;
                if (youTubeSearchTracks)
                {
                    youTubeCatalogPager = YouTube.CreateVideoPager(query, cancellation.Token);
                    await LoadNextYouTubeCatalogPageCoreAsync(cancellation.Token);
                }
                else if (YouTubePlaylistLink.TryGetPlaylistId(query, out var playlistId))
                {
                    youTubeCatalogResults.Add(new Station
                    {
                        Name = $"YouTube-плейлист {playlistId}",
                        Url = $"https://www.youtube.com/playlist?list={Uri.EscapeDataString(playlistId)}"
                    });
                    youTubeCatalogMessage = "";
                }
                else
                {
                    youTubeCatalogPager = YouTube.CreatePlaylistPager(query, cancellation.Token);
                    await LoadNextYouTubeCatalogPageCoreAsync(cancellation.Token);
                }
            }

            if (youTubeCatalogResults.Count == 0 && youTubeCatalogPager?.HasMore == false)
                youTubeCatalogMessage = $"{char.ToUpperInvariant(resultType[0])}{resultType[1..]} не найдены.";
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (generation == youTubeCatalogGeneration)
            {
                youTubeCatalogHasError = true;
                youTubeCatalogMessage = $"Не удалось загрузить {resultType}: {exception.GetBaseException().Message}";
            }
        }
        finally
        {
            if (gateHeld) youTubeCatalogGate.Release();
            if (generation == youTubeCatalogGeneration)
            {
                isLoadingYouTubeCatalog = false;
                if (currentPage == "youtube")
                {
                    RenderPage();
                    mainScrollView?.Post(LoadMoreYouTubeWhenNearBottom);
                }
            }
            else
                cancellation.Dispose();
        }
    }

    private async Task LoadNextYouTubeCatalogPageCoreAsync(CancellationToken cancellationToken)
    {
        if (youTubeCatalogPager == null) return;
        var results = await youTubeCatalogPager.LoadNextAsync(YouTubePlaylistPageSize, cancellationToken);
        foreach (var playlist in results)
        {
            if (youTubeCatalogResults.Any(existing =>
                    existing.Url.Equals(playlist.Url, StringComparison.OrdinalIgnoreCase)))
                continue;

            playlist.Favorite = savedState.YouTubePlaylists.FirstOrDefault(saved =>
                saved.Url.Equals(playlist.Url, StringComparison.OrdinalIgnoreCase))?.Favorite ?? false;
            youTubeCatalogResults.Add(playlist);
        }

        if (youTubeCatalogResults.Count == 0 && !youTubeCatalogPager.HasMore)
            youTubeCatalogMessage = $"{(youTubeSearchTracks ? "Песни" : "Плейлисты")} не найдены.";
        else
            youTubeCatalogMessage = "";
    }

    private async Task LoadMoreYouTubeCatalogAsync()
    {
        if (currentPage != "youtube" || (!youTubeUsingSearch && youTubeGenreId == "favorites") || isLoadingYouTubeCatalog ||
            youTubeCatalogHasError || youTubeCatalogPager is not { HasMore: true } || youTubeCatalogCancellation == null)
            return;

        var generation = youTubeCatalogGeneration;
        var cancellation = youTubeCatalogCancellation;
        isLoadingYouTubeCatalog = true;
        youTubeCatalogMessage = $"Загружаю ещё {(youTubeSearchTracks ? "песни" : "плейлисты")}…";
        var gateHeld = false;
        try
        {
            await youTubeCatalogGate.WaitAsync(cancellation.Token);
            gateHeld = true;
            if (generation == youTubeCatalogGeneration)
                await LoadNextYouTubeCatalogPageCoreAsync(cancellation.Token);
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (generation == youTubeCatalogGeneration)
            {
                youTubeCatalogHasError = true;
                youTubeCatalogMessage = $"Не удалось загрузить {(youTubeSearchTracks ? "песни" : "плейлисты")}: {exception.GetBaseException().Message}";
            }
        }
        finally
        {
            if (gateHeld) youTubeCatalogGate.Release();
            if (generation == youTubeCatalogGeneration)
            {
                isLoadingYouTubeCatalog = false;
                if (currentPage == "youtube")
                {
                    RenderPage();
                    mainScrollView?.Post(LoadMoreYouTubeWhenNearBottom);
                }
            }
        }
    }

    private void LoadMoreYouTubeWhenNearBottom()
    {
        if (mainScrollView?.GetChildAt(0) is not View content || currentPage != "youtube") return;
        if (mainScrollView.ScrollY + mainScrollView.Height >= content.Height - Dp(180))
            _ = LoadMoreYouTubeCatalogAsync();
    }

    private void RenderSettings()
    {
        var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        var title = CreateText("Настройки", 18, true);
        title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
        titleRow.AddView(title);
        pageContent.AddView(titleRow);

        var tabsScroll = new HorizontalScrollView(this)
        {
            HorizontalScrollBarEnabled = false,
            FillViewport = true
        };
        tabsScroll.SetPadding(0, Dp(2), 0, Dp(2));
        tabsScroll.Background = CreateRoundedBackground(CurrentThemePalette[1], CurrentThemePalette[1], 12);
        var tabs = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tabs.SetGravity(GravityFlags.CenterVertical);
        tabs.SetPadding(Dp(3), 0, Dp(3), 0);
        tabs.LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(36));
        foreach (var (label, key) in new[]
                 {
                     ("Поведение", "behavior"), ("Звук", "sound"),
                     ("Обновл.", "updates"), ("Тема", "theme")
                 })
        {
            var tab = CreateSettingsTab(label, key);
            tab.SetSingleLine(true);
            tab.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            var tabLayout = new LinearLayout.LayoutParams(0, Dp(32), 1);
            tabLayout.SetMargins(Dp(2), 0, Dp(2), 0);
            tabs.AddView(tab, tabLayout);
        }
        tabsScroll.AddView(tabs);
        var tabsLayout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40));
        tabsLayout.SetMargins(0, 0, 0, Dp(4));
        pageContent.AddView(tabsScroll, tabsLayout);

        switch (settingsTab)
        {
            case "sound":
                RenderSoundSettings();
                break;
            case "updates":
                AddSettingsSectionLabel("ОБНОВЛЕНИЯ");
                AddSettingsInfoCard("Установленная версия", AndroidAppUpdater.GetInstalledVersion(this).ToString());
                AddText(pageContent, string.IsNullOrWhiteSpace(androidUpdateMessage)
                    ? "Проверьте GitHub, чтобы скачать и установить обновление."
                    : androidUpdateMessage, 12);
                var updateCard = CreateSettingsCard();
                var updateButton = CreateSettingsActionButton(
                    isCheckingAndroidUpdates ? "Проверка…" : "Проверить обновления",
                    () => _ = CheckForAndroidUpdatesAsync());
                updateButton.Enabled = !isCheckingAndroidUpdates;
                updateCard.AddView(updateButton, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, Dp(44)));
                pageContent.AddView(updateCard, CreateSettingsCardLayout());
                break;
            case "theme":
                RenderThemeSettings();
                break;
            default:
                RenderBehaviorSettings();
                break;
        }

        if (!string.IsNullOrWhiteSpace(statusMessage)) AddText(pageContent, statusMessage, 13);
    }

    private async Task CheckForAndroidUpdatesAsync()
    {
        if (isCheckingAndroidUpdates) return;

        isCheckingAndroidUpdates = true;
        androidUpdateMessage = "Проверяю наличие новой версии…";
        RenderPage();
        try
        {
            var currentVersion = AndroidAppUpdater.GetInstalledVersion(this);
            var release = await AndroidAppUpdater.CheckForUpdateAsync(currentVersion);
            if (release == null)
            {
                androidUpdateMessage = $"Обновлений нет. Установлена версия {currentVersion}.";
                return;
            }

            androidUpdateMessage = $"Найдена версия {release.Version}. Скачиваю APK…";
            RenderPage();
            var lastReportedPercent = -5;
            var downloading = true;
            var progress = new Progress<AndroidUpdateDownloadProgress>(downloadProgress =>
            {
                if (!downloading) return;
                var percent = downloadProgress.TotalBytes is > 0
                    ? (int)(downloadProgress.BytesReceived * 100 / downloadProgress.TotalBytes.Value)
                    : -1;
                if (percent >= 0 && percent < 100 && percent < lastReportedPercent + 5) return;
                lastReportedPercent = percent;
                androidUpdateMessage = percent >= 0
                    ? $"Скачивание обновления: {percent}%."
                    : "Скачиваю обновление…";
                if (currentPage == "settings" && settingsTab == "updates") RenderPage();
            });
            var apkPath = await AndroidAppUpdater.DownloadApkAsync(this, release, progress);
            downloading = false;
            var installationStarted = await AndroidAppUpdater.TryInstallApkAsync(this, apkPath);
            androidUpdateMessage = installationStarted
                ? "Откройте системное окно Android и подтвердите установку обновления."
                : "Разрешите RadioTray устанавливать приложения в настройках Android, затем проверьте обновления ещё раз.";
        }
        catch (Exception exception)
        {
            androidUpdateMessage = $"Не удалось обновить приложение: {exception.GetBaseException().Message}";
        }
        finally
        {
            isCheckingAndroidUpdates = false;
            if (currentPage == "settings" && settingsTab == "updates") RenderPage();
        }
    }

    private void RenderBehaviorSettings()
    {
        AddSettingsSectionLabel("ЗАПУСК И ВОСПРОИЗВЕДЕНИЕ");
        var card = CreateSettingsCard();
        var resumeCheckBox = new CheckBox(this)
        {
            Text = "Продолжать последнюю станцию или плейлист",
            Checked = savedState.Preferences.ResumeLastStation
        };
        resumeCheckBox.SetTextColor(TextColor);
        resumeCheckBox.TextSize = Sp(14);
        resumeCheckBox.CheckedChange += (_, args) =>
        {
            savedState.Preferences.ResumeLastStation = args.IsChecked;
            SaveState();
        };
        card.AddView(resumeCheckBox);
        pageContent.AddView(card, CreateSettingsCardLayout());

        AddSettingsSectionLabel("ТАЙМЕР СНА");
        var timerCard = CreateSettingsCard();
        var timerButtons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var (label, minutes) in new[] { ("15 мин", 15), ("30 мин", 30), ("60 мин", 60), ("Отмена", 0) })
        {
            var button = CreateSettingsActionButton(label, () => SetSleepTimer(minutes));
            var layout = new LinearLayout.LayoutParams(0, Dp(42), 1);
            layout.SetMargins(Dp(2), 0, Dp(2), 0);
            timerButtons.AddView(button, layout);
        }
        timerCard.AddView(timerButtons);
        pageContent.AddView(timerCard, CreateSettingsCardLayout());

        AddText(pageContent, "Воспроизведение продолжится в фоне через системное уведомление.", 12);
    }

    private void RenderSoundSettings()
    {
        AddSettingsSectionLabel("ЗВУК");
        var profile = GetEqualizerProfile();
        AddSettingsActionCard("Эквалайзер", profile.Name, ShowEqualizerPicker);
    }

    private void RenderThemeSettings()
    {
        AddSettingsSectionLabel("ЦВЕТОВАЯ ТЕМА");
        var description = CreateText("Цвета фона, текста и акцентов меняются сразу.", 11);
        description.SetTextColor(MutedTextColor);
        description.SetPadding(Dp(2), 0, Dp(2), Dp(7));
        pageContent.AddView(description);

        var selectedTheme = string.IsNullOrWhiteSpace(savedState.Preferences.Theme)
            ? "Mint"
            : savedState.Preferences.Theme;
        foreach (var (theme, label, details) in new[]
                 {
                     ("Mint", "Мятная", "Исходная графитово-мятная палитра"),
                     ("Amber", "Янтарная", "Тёплый графит и медовый акцент"),
                     ("Ocean", "Океан", "Холодные синие оттенки"),
                     ("Light", "Светлая", "Светлый фон и контрастный текст")
                 })
        {
            var palette = ThemePalettes[theme];
            var selected = string.Equals(selectedTheme, theme, StringComparison.OrdinalIgnoreCase);
            var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            card.SetGravity(GravityFlags.CenterVertical);
            card.SetPadding(Dp(8), Dp(5), Dp(8), Dp(5));
            card.Background = CreateRoundedBackground(palette[1], selected ? palette[2] : BlendHex(palette[1], palette[3], 0.22), 10);
            card.Clickable = true;
            card.Focusable = true;
            card.ContentDescription = $"Цветовая тема: {label}";
            card.Click += (_, _) => SelectTheme(theme);

            var swatches = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            swatches.SetGravity(GravityFlags.CenterVertical);
            for (var index = 0; index < 4; index++)
            {
                var swatch = new View(this)
                {
                    Background = CreateRoundedBackground(palette[index], palette[index], 3)
                };
                var swatchLayout = new LinearLayout.LayoutParams(Dp(14), Dp(24));
                swatchLayout.SetMargins(0, 0, Dp(3), 0);
                swatches.AddView(swatch, swatchLayout);
            }
            var swatchesLayout = new LinearLayout.LayoutParams(Dp(78), ViewGroup.LayoutParams.MatchParent);
            swatchesLayout.SetMargins(Dp(1), 0, Dp(6), 0);
            card.AddView(swatches, swatchesLayout);

            var detailsLayout = new LinearLayout(this) { Orientation = Orientation.Vertical };
            detailsLayout.SetGravity(GravityFlags.CenterVertical);
            var name = CreateText(label, 12, true);
            name.SetTextColor(Color.ParseColor(palette[3]));
            var explanation = CreateText(details, 10);
            explanation.SetTextColor(Color.ParseColor(palette[4]));
            explanation.SetSingleLine(true);
            explanation.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            detailsLayout.AddView(name);
            detailsLayout.AddView(explanation);
            card.AddView(detailsLayout, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));

            var cardLayout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(48));
            cardLayout.SetMargins(0, 0, 0, Dp(6));
            pageContent.AddView(card, cardLayout);
        }
    }

    private TextView CreateSettingsTab(string label, string key)
    {
        var selected = settingsTab == key;
        var tab = CreateText(label, 11, selected);
        tab.Gravity = GravityFlags.Center;
        tab.SetPadding(Dp(2), 0, Dp(2), 0);
        tab.SetTextColor(Color.ParseColor(selected ? AccentColorHex : TextColorHex));
        tab.Clickable = true;
        var palette = CurrentThemePalette;
        var tabFill = selected ? BlendHex(palette[1], palette[2], 0.2) : palette[1];
        tab.Background = CreateRoundedBackground(tabFill, selected ? palette[2] : palette[1], 9);
        tab.Click += (_, _) =>
        {
            settingsTab = key;
            RenderPage();
        };
        return tab;
    }

    private void AddSettingsSectionLabel(string text)
    {
        var label = CreateText(text, 10, true);
        label.SetTextColor(MutedTextColor);
        label.SetPadding(Dp(2), Dp(12), 0, Dp(6));
        pageContent.AddView(label);
    }

    private LinearLayout CreateSettingsCard()
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
        var palette = CurrentThemePalette;
        card.Background = CreateRoundedBackground(palette[1], BlendHex(palette[1], palette[3], 0.2), 12);
        return card;
    }

    private LinearLayout.LayoutParams CreateSettingsCardLayout()
    {
        var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        layout.SetMargins(0, 0, 0, Dp(6));
        return layout;
    }

    private void AddSettingsActionCard(string title, string value, Action action)
    {
        var card = CreateSettingsCard();
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var details = new LinearLayout(this) { Orientation = Orientation.Vertical };
        details.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
        details.AddView(CreateText(title, 14, true));
        details.AddView(CreateText(value, 12));
        row.AddView(details);
        row.AddView(CreateSettingsActionButton("Изменить", action));
        card.AddView(row);
        pageContent.AddView(card, CreateSettingsCardLayout());
    }

    private void AddSettingsInfoCard(string title, string description)
    {
        var card = CreateSettingsCard();
        card.AddView(CreateText(title, 14, true));
        var details = CreateText(description, 12);
        details.SetPadding(0, Dp(4), 0, 0);
        card.AddView(details);
        pageContent.AddView(card, CreateSettingsCardLayout());
    }

    private Button CreateSettingsActionButton(string text, Action action)
    {
        var button = new Button(this) { Text = text, TextSize = Sp(12) };
        button.SetAllCaps(false);
        button.SetTextColor(Color.ParseColor(AccentColorHex));
        button.SetPadding(Dp(8), 0, Dp(8), 0);
        button.SetMinimumHeight(0);
        button.SetMinimumWidth(0);
        var palette = CurrentThemePalette;
        button.Background = CreateRoundedBackground(palette[1], BlendHex(palette[1], palette[2], 0.3), 8);
        button.Click += (_, _) => action();
        return button;
    }

    private global::Android.Graphics.Drawables.GradientDrawable CreateRoundedBackground(string fill, string stroke, int radius)
    {
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(fill));
        background.SetCornerRadius(Dp(radius));
        if (fill != stroke) background.SetStroke(Dp(1), Color.ParseColor(stroke));
        return background;
    }

    private static string BlendHex(string background, string foreground, double amount)
    {
        var red = BlendHexChannel(background, foreground, 1, amount);
        var green = BlendHexChannel(background, foreground, 3, amount);
        var blue = BlendHexChannel(background, foreground, 5, amount);
        return $"#{red:X2}{green:X2}{blue:X2}";
    }

    private static int BlendHexChannel(string background, string foreground, int offset, double amount)
    {
        var baseValue = Convert.ToInt32(background.Substring(offset, 2), 16);
        var overlayValue = Convert.ToInt32(foreground.Substring(offset, 2), 16);
        return (int)Math.Round(baseValue + (overlayValue - baseValue) * amount);
    }

    private View CreateLibraryTile(Station station, bool isPlaylist)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical, Clickable = true, Focusable = true };
        card.SetPadding(Dp(8), Dp(8), Dp(8), Dp(6));
        card.Background = CreateRoundedBackground(CurrentThemePalette[1], ThemeBorderColor, 9);
        card.ContentDescription = $"Воспроизвести: {station.Name}";
        card.Click += (_, _) => _ = StartPlaybackAsync(station);

        var artwork = new FrameLayout(this);
        artwork.Background = CreateRoundedBackground(CurrentThemePalette[0], ThemeBorderColor, 8);
        if (isPlaylist)
        {
            var placeholder = CreateText("▶", 22, true);
            placeholder.Gravity = GravityFlags.Center;
            placeholder.SetTextColor(Color.ParseColor(AccentColorHex));
            artwork.AddView(placeholder, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            var image = new ImageView(this);
            image.SetScaleType(ImageView.ScaleType.CenterCrop);
            image.Tag = station.Logo ?? "";
            artwork.AddView(image, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            if (!string.IsNullOrWhiteSpace(station.Logo)) _ = LoadYouTubeThumbnailAsync(image, station.Logo);
        }
        else
        {
            AddStationArtwork(artwork, station);
        }
        card.AddView(artwork, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(82)));

        var name = CreateText(station.Name, 12, true);
        name.SetMaxLines(2);
        name.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        name.SetPadding(Dp(2), Dp(5), Dp(2), 0);
        card.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40)));

        var subtitle = CreateText(isPlaylist ? "YouTube · Плейлист" : station.Country ?? station.Url, 10);
        subtitle.SetSingleLine(true);
        subtitle.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        subtitle.SetTextColor(MutedTextColor);
        subtitle.SetPadding(Dp(2), 0, Dp(2), 0);
        card.AddView(subtitle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(22)));

        var actions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        actions.SetGravity(GravityFlags.Right | GravityFlags.CenterVertical);
        var actionButton = CreatePlayerButton(station.Favorite ? "★" : "☆",
            station.Favorite ? "Убрать из избранного" : "Добавить в избранное",
            () =>
            {
                if (isPlaylist)
                    ToggleYouTubePlaylistFavorite(station, removeFromLibraryWhenUnfavoriting: true);
                else
                    ToggleCatalogFavorite(station);
            });
        actionButton.TextSize = Sp(20);
        actionButton.SetTextColor(station.Favorite
            ? Color.ParseColor(AccentColorHex)
            : MutedTextColor);
        actionButton.SetPadding(0, 0, 0, 0);
        actionButton.Background = null;
        actions.AddView(actionButton, new LinearLayout.LayoutParams(Dp(34), Dp(32)));
        card.AddView(actions, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(34)));
        return card;
    }

    private View CreateCatalogRow(Station station)
    {
        var savedStation = savedState.Stations.FirstOrDefault(saved =>
            saved.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase));
        station.Favorite = savedStation?.Favorite ?? false;
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(3), Dp(1), Dp(2), Dp(1));
        row.SetMinimumHeight(Dp(40));
        row.ContentDescription = $"Воспроизвести: {station.Name}";
        row.Click += (_, _) => _ = StartPlaybackAsync(station);
        var isCurrentStation = savedState.CurrentUrl?.Equals(station.Url, StringComparison.OrdinalIgnoreCase) == true;
        var rowBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        rowBackground.SetColor(Color.ParseColor(isCurrentStation ? ThemeSelectedSurfaceColor : CurrentThemePalette[0]));
        rowBackground.SetCornerRadius(Dp(9));
        row.Background = rowBackground;
        var rowLayout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40));
        rowLayout.SetMargins(0, Dp(1), 0, Dp(1));
        row.LayoutParameters = rowLayout;

        var artwork = new FrameLayout(this);
        AddStationArtwork(artwork, station);
        row.AddView(artwork, new LinearLayout.LayoutParams(Dp(30), Dp(32)));
        var name = CreateText(station.Name, 13, isCurrentStation);
        name.SetSingleLine(true);
        name.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        name.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
        row.AddView(name);
        var favoriteButton = CreatePlayerButton(station.Favorite ? "★" : "☆",
            station.Favorite ? "Убрать из избранного" : "Добавить в избранное",
            () => ToggleCatalogFavorite(station));
        favoriteButton.TextSize = Sp(16);
        favoriteButton.SetTextColor(station.Favorite ? Color.ParseColor(AccentColorHex) : MutedTextColor);
        row.AddView(favoriteButton, new LinearLayout.LayoutParams(Dp(32), Dp(32)));
        return row;
    }

    private void AddStationArtwork(FrameLayout artwork, Station station)
    {
        var waveform = CreateWaveformIcon();
        artwork.AddView(waveform, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent, GravityFlags.Center));
        if (string.IsNullOrWhiteSpace(station.Logo)) return;

        var image = new ImageView(this);
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        image.Tag = station.Logo;
        artwork.AddView(image, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _ = LoadYouTubeThumbnailAsync(image, station.Logo);
    }

    private void ToggleCatalogFavorite(Station station)
    {
        var savedStation = savedState.Stations.FirstOrDefault(saved =>
            saved.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase));
        if (savedStation == null)
        {
            AddToLibrary(station, favorite: true);
            return;
        }

        if (savedStation.Favorite)
        {
            savedState.Stations.Remove(savedStation);
            station.Favorite = false;
        }
        else
        {
            savedStation.Favorite = true;
            station.Favorite = true;
        }

        SaveState();
        RenderPage();
    }


    private async Task SearchCatalogAsync()
    {
        catalogQuery = catalogSearchInput?.Text ?? catalogQuery;
        hasSearchedCatalog = true;
        catalogCancellation?.Cancel();
        catalogCancellation = new CancellationTokenSource();
        statusMessage = "Ищу станции…";
        RenderPage();
        try
        {
            catalogResults = (await RadioBrowser.SearchAsync(
                catalogQuery,
                catalogTag,
                catalogCountry,
                catalogCancellation.Token)).ToList();
            statusMessage = catalogResults.Count == 0 ? "Станции не найдены." : "";
        }
        catch (System.OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            statusMessage = $"Не удалось загрузить каталог: {exception.Message}";
        }
        if (currentPage == "catalog") RenderPage();
    }

    private Task SearchYouTubeAsync()
    {
        youTubeQuery = youTubeSearchInput?.Text?.Trim() ?? youTubeQuery;
        youTubeUsingSearch = !string.IsNullOrWhiteSpace(youTubeQuery);
        statusMessage = "";
        if (youTubeSearchInput != null)
        {
            var inputMethodManager = GetSystemService(global::Android.Content.Context.InputMethodService)
                as global::Android.Views.InputMethods.InputMethodManager;
            inputMethodManager?.HideSoftInputFromWindow(youTubeSearchInput.WindowToken,
                global::Android.Views.InputMethods.HideSoftInputFlags.None);
            youTubeSearchInput.ClearFocus();
        }
        return LoadYouTubeCatalogAsync(restart: true);
    }

    private async Task StartPlaybackAsync(Station station)
    {
        playlistTracksCancellation?.Cancel();
        playlistTracksCancellation?.Dispose();
        playlistTracksCancellation = null;
        isLoadingPlaylistTracks = false;
        SignalPlaylistQueueChanged();
        playbackCancellation?.Cancel();
        playbackCancellation = new CancellationTokenSource();
        var cancellationToken = playbackCancellation.Token;
        var resumeTrackId = string.Equals(savedState.CurrentUrl, station.Url, StringComparison.OrdinalIgnoreCase)
            ? savedState.CurrentYouTubeTrackId
            : null;
        savedState.CurrentUrl = station.Url;
        savedState.LastStation = station;
        savedState.CurrentYouTubeTrackId = resumeTrackId;
        SaveState();
        UpdatePlaybackControls(RadioPlaybackState.Preparing, station.Name);

        try
        {
            if (YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _))
            {
                youTubeQueue.Clear();
                originalYouTubeQueue.Clear();
                queueIndex = -1;
                playlistTracksCancellation = new CancellationTokenSource();
                var playlistToken = playlistTracksCancellation.Token;
                IAsyncEnumerator<YouTubeTrack>? trackEnumerator =
                    YouTube.GetPlaylistTracksAsync(station.Url, playlistToken).GetAsyncEnumerator(playlistToken);
                try
                {
                    var resumeTrackFound = string.IsNullOrWhiteSpace(resumeTrackId);
                    var startupTrackLimit = resumeTrackFound ? 1 : PlaylistResumeSearchLimit;
                    var hasMoreTracks = true;
                    while (hasMoreTracks && youTubeQueue.Count < startupTrackLimit)
                    {
                        hasMoreTracks = await trackEnumerator.MoveNextAsync();
                        if (!hasMoreTracks) break;

                        var track = trackEnumerator.Current;
                        youTubeQueue.Add(track);
                        originalYouTubeQueue.Add(track);
                        if (resumeTrackFound || track.Id.Equals(resumeTrackId, StringComparison.OrdinalIgnoreCase))
                        {
                            resumeTrackFound = true;
                            break;
                        }
                    }

                    if (youTubeQueue.Count == 0)
                        throw new InvalidOperationException("В плейлисте нет доступных видео.");

                    queueIndex = resumeTrackFound ? FindResumeTrackIndex(resumeTrackId) : 0;
                    if (savedState.ShuffleEnabled)
                    {
                        ApplyShuffleToQueue(youTubeQueue[queueIndex].Id);
                        queueIndex = 0;
                    }

                    if (hasMoreTracks)
                    {
                        isLoadingPlaylistTracks = true;
                        var remainingTracks = trackEnumerator;
                        trackEnumerator = null;
                        SignalPlaylistQueueChanged();
                        _ = LoadRemainingPlaylistTracksAsync(remainingTracks, playlistToken);
                    }
                    else
                    {
                        await trackEnumerator.DisposeAsync();
                        trackEnumerator = null;
                    }
                }
                finally
                {
                    if (trackEnumerator != null) await trackEnumerator.DisposeAsync();
                }

                if (youTubeQueue.Count == 0) throw new InvalidOperationException("В плейлисте нет доступных видео.");
                UpdatePlayerQueueDetails();
                await PlayYouTubeTrackAsync(queueIndex, cancellationToken);
                return;
            }

            if (YouTubePlaylistLink.TryGetVideoId(station.Url, out var videoId))
            {
                youTubeQueue.Clear();
                originalYouTubeQueue.Clear();
                queueIndex = -1;
                UpdatePlayerQueueDetails();
                var audioUrl = await YouTube.GetAudioUrlAsync(videoId, cancellationToken);
                RadioPlaybackService.Play(this, audioUrl, station.Name, GetEqualizerProfileId());
                return;
            }

            youTubeQueue.Clear();
            originalYouTubeQueue.Clear();
            queueIndex = -1;
            UpdatePlayerQueueDetails();
            RadioPlaybackService.Play(this, station.Url, station.Name, GetEqualizerProfileId(), station.AlternativeUrl);
        }
        catch (System.OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            statusMessage = $"Не удалось начать воспроизведение: {FormatPlaybackError(exception)}";
            UpdatePlaybackControls(RadioPlaybackState.Stopped, station.Name);
            playbackStatus.Text = statusMessage;
        }
    }

    private async Task LoadRemainingPlaylistTracksAsync(
        IAsyncEnumerator<YouTubeTrack> trackEnumerator,
        CancellationToken cancellationToken)
    {
        try
        {
            await using (trackEnumerator)
            {
                var tracksSinceUiUpdate = 0;
                while (await trackEnumerator.MoveNextAsync())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var track = trackEnumerator.Current;
                    originalYouTubeQueue.Add(track);
                    youTubeQueue.Add(track);
                    tracksSinceUiUpdate++;
                    SignalPlaylistQueueChanged();
                    if (tracksSinceUiUpdate >= 8)
                    {
                        UpdatePlayerQueueDetails();
                        tracksSinceUiUpdate = 0;
                    }
                }
            }

            if (savedState.ShuffleEnabled) ShuffleUpcomingTracks();
        }
        catch (System.OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (playlistTracksCancellation?.Token == cancellationToken)
                playbackStatus.Text = $"Плейлист загружен частично: {FormatPlaybackError(exception)}";
        }
        finally
        {
            if (playlistTracksCancellation?.Token == cancellationToken)
            {
                isLoadingPlaylistTracks = false;
                UpdatePlayerQueueDetails();
                SignalPlaylistQueueChanged();
            }
        }
    }

    private void ShuffleUpcomingTracks()
    {
        var firstUpcomingIndex = Math.Max(0, queueIndex + 1);
        for (var index = youTubeQueue.Count - 1; index > firstUpcomingIndex; index--)
        {
            var otherIndex = Random.Shared.Next(firstUpcomingIndex, index + 1);
            (youTubeQueue[index], youTubeQueue[otherIndex]) =
                (youTubeQueue[otherIndex], youTubeQueue[index]);
        }
    }

    private int FindResumeTrackIndex(string? savedId)
    {
        if (string.IsNullOrWhiteSpace(savedId)) return 0;
        var index = youTubeQueue.FindIndex(track => track.Id.Equals(savedId, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : 0;
    }

    private async Task PlayYouTubeTrackAsync(int index, CancellationToken cancellationToken)
    {
        if (index < 0 || index >= youTubeQueue.Count) return;
        var skippedForbiddenTracks = 0;
        while (index < youTubeQueue.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            queueIndex = index;
            UpdatePlayerQueueDetails();
            var track = youTubeQueue[index];
            playbackStatus.Text = "";
            savedState.CurrentYouTubeTrackId = track.Id;
            SaveState();

            try
            {
                var audioUrl = await YouTube.GetAudioUrlAsync(track.Id, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                RadioPlaybackService.Play(this, audioUrl, track.Title, GetEqualizerProfileId());
                return;
            }
            catch (System.Net.Http.HttpRequestException exception) when
                   (exception.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                skippedForbiddenTracks++;
                playbackStatus.Text = $"Трек недоступен (403), пропускаю ({skippedForbiddenTracks}): {track.Title}";
                if (!await WaitForPlaylistTrackAsync(index, cancellationToken))
                {
                    throw new YouTubePlaybackUnavailableException(track.Id, skippedForbiddenTracks);
                }

                index++;
            }
        }
    }

    private async Task AdvanceYouTubeQueueAsync()
    {
        if (youTubeQueue.Count == 0)
        {
            return;
        }

        var cancellationToken = playbackCancellation?.Token ?? CancellationToken.None;
        if (!await WaitForPlaylistTrackAsync(queueIndex, cancellationToken))
        {
            playbackStatus.Text = "Плейлист завершён";
            return;
        }

        await PlayQueueTrackAsync(queueIndex + 1);
    }

    private async Task<bool> WaitForPlaylistTrackAsync(int currentIndex, CancellationToken cancellationToken)
    {
        while (currentIndex + 1 >= youTubeQueue.Count && isLoadingPlaylistTracks)
        {
            var changed = playlistQueueChanged.Task;
            if (currentIndex + 1 < youTubeQueue.Count || !isLoadingPlaylistTracks) break;
            await changed.WaitAsync(cancellationToken);
        }

        return currentIndex + 1 < youTubeQueue.Count;
    }

    private void SignalPlaylistQueueChanged()
    {
        var previousSignal = playlistQueueChanged;
        playlistQueueChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previousSignal.TrySetResult();
    }

    private async Task PlayQueueTrackAsync(int index)
    {
        if (index < 0 || index >= youTubeQueue.Count) return;
        playbackCancellation?.Cancel();
        playbackCancellation = new CancellationTokenSource();
        try
        {
            await PlayYouTubeTrackAsync(index, playbackCancellation.Token);
        }
        catch (System.OperationCanceledException) when (playbackCancellation.IsCancellationRequested)
        {
        }
        catch (YouTubePlaybackUnavailableException exception)
        {
            playbackStatus.Text = exception.Message;
            var track = youTubeQueue.FirstOrDefault(item =>
                item.Id.Equals(exception.TrackId, StringComparison.OrdinalIgnoreCase));
            if (track != null) ShowYouTubeUnavailableDialog(track);
        }
        catch (Exception exception)
        {
            playbackStatus.Text = $"Не удалось переключить трек: {FormatPlaybackError(exception)}";
        }
    }

    private void ShowYouTubeUnavailableDialog(YouTubeTrack track)
    {
        var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("YouTube ограничил воспроизведение");
        dialog.SetMessage(
            $"RadioTray не получила аудиопоток для «{track.Title}» (HTTP 403). Попробуйте открыть видео через YouTube или повторить позже.");
        dialog.SetPositiveButton("Открыть в YouTube", (_, _) =>
        {
            var videoUrl = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(track.Id)}";
            try
            {
                StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(videoUrl)));
            }
            catch (ActivityNotFoundException)
            {
                playbackStatus.Text = "Не найдено приложение для открытия видео YouTube.";
            }
        });
        dialog.SetNegativeButton("Закрыть", (_, _) => { });
        dialog.Show();
    }

    private void ShufflePlayback()
    {
        savedState.ShuffleEnabled = !savedState.ShuffleEnabled;
        if (youTubeQueue.Count > 0 && queueIndex >= 0 && originalYouTubeQueue.Count == youTubeQueue.Count)
        {
            var currentTrackId = youTubeQueue[queueIndex].Id;
            if (savedState.ShuffleEnabled)
                ApplyShuffleToQueue(currentTrackId);
            else
                RestoreOriginalQueue();
            queueIndex = FindResumeTrackIndex(currentTrackId);
        }

        SaveState();
        UpdatePlayerQueueDetails();
    }

    private void ApplyShuffleToQueue(string? currentTrackId)
    {
        youTubeQueue.Clear();
        youTubeQueue.AddRange(originalYouTubeQueue);
        for (var index = youTubeQueue.Count - 1; index > 0; index--)
        {
            var otherIndex = Random.Shared.Next(index + 1);
            (youTubeQueue[index], youTubeQueue[otherIndex]) = (youTubeQueue[otherIndex], youTubeQueue[index]);
        }

        var currentIndex = youTubeQueue.FindIndex(track => track.Id.Equals(currentTrackId, StringComparison.OrdinalIgnoreCase));
        if (currentIndex > 0)
            (youTubeQueue[0], youTubeQueue[currentIndex]) = (youTubeQueue[currentIndex], youTubeQueue[0]);
    }

    private void RestoreOriginalQueue()
    {
        youTubeQueue.Clear();
        youTubeQueue.AddRange(originalYouTubeQueue);
    }

    private void PlaybackStateChanged(string title, RadioPlaybackState state)
    {
        RunOnUiThread(() =>
        {
            UpdatePlaybackControls(state, title);
            UpdatePlayerQueueDetails();
        });
    }

    private void PlaybackFailed(string message)
    {
        RunOnUiThread(() => playbackStatus.Text = message);
    }

    private void TogglePlayback()
    {
        if (playbackState == RadioPlaybackState.Preparing) return;
        if (playbackState is RadioPlaybackState.Playing or RadioPlaybackState.Paused)
        {
            RadioPlaybackService.Toggle(this);
            return;
        }

        if (savedState.LastStation != null)
            _ = StartPlaybackAsync(savedState.LastStation);
        else
            playbackStatus.Text = "Сначала выберите станцию";
    }

    private void UpdatePlaybackControls(RadioPlaybackState state, string? title = null)
    {
        playbackState = state;
        if (!string.IsNullOrWhiteSpace(title)) nowPlaying.Text = title;

        switch (state)
        {
            case RadioPlaybackState.Preparing:
                playbackStatus.Text = "Подключаюсь…";
                playPauseButton.Text = "Слушать";
                playPauseButton.Enabled = false;
                break;
            case RadioPlaybackState.Playing:
                playbackStatus.Text = "В эфире";
                playPauseButton.Text = "Пауза";
                playPauseButton.Enabled = true;
                break;
            case RadioPlaybackState.Paused:
                playbackStatus.Text = "Пауза";
                playPauseButton.Text = "Слушать";
                playPauseButton.Enabled = true;
                break;
            default:
                playbackStatus.Text = savedState.LastStation == null ? "Готово к воспроизведению" : "Остановлено";
                playPauseButton.Text = "Слушать";
                playPauseButton.Enabled = savedState.LastStation != null;
                break;
        }

        UpdateLibraryPlaybackHighlight();
    }

    private void UpdatePlayerQueueDetails()
    {
        if (queueBadge == null) return;
        var currentTrack = queueIndex >= 0 && queueIndex < youTubeQueue.Count
            ? youTubeQueue[queueIndex]
            : null;
        if (currentTrack != null)
        {
            if (!string.Equals(playerCover.Tag?.ToString(), currentTrack.ThumbnailUrl, StringComparison.Ordinal))
            {
                playerCover.Tag = currentTrack.ThumbnailUrl;
                playerCover.SetImageResource(Resource.Drawable.song_note);
                playerCover.SetColorFilter(Color.ParseColor(AccentColorHex));
                _ = LoadYouTubeThumbnailAsync(playerCover, currentTrack.ThumbnailUrl);
            }
        }
        else if (!string.IsNullOrEmpty(playerCover.Tag?.ToString()))
        {
            playerCover.Tag = null;
            playerCover.SetImageResource(Resource.Drawable.song_note);
            playerCover.SetColorFilter(Color.ParseColor(AccentColorHex));
        }

        queueBadge.Text = youTubeQueue.Count > 0 && queueIndex >= 0
            ? string.Format("ОЧЕРЕДЬ {0}/{1}{2}", queueIndex + 1, youTubeQueue.Count, isLoadingPlaylistTracks ? "+" : "")
            : "РАДИО";
        queueBadge.ContentDescription = youTubeQueue.Count > 0
            ? $"Показать очередь, {youTubeQueue.Count} песен"
            : "Очередь пуста";
        queueBadge.Enabled = youTubeQueue.Count > 0;
        if (youTubeQueue.Count == 0)
            queueDropdown.Visibility = ViewStates.Gone;
        else if (queueDropdown.Visibility == ViewStates.Visible)
            RenderYouTubeQueueDropdown();
        shuffleButton.Visibility = youTubeQueue.Count > 0 && queueIndex >= 0
            ? ViewStates.Visible
            : ViewStates.Gone;
        var shuffleBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        shuffleBackground.SetColor(Color.ParseColor(savedState.ShuffleEnabled ? AccentColorHex : CurrentThemePalette[1]));
        shuffleBackground.SetCornerRadius(Dp(9));
        shuffleButton.Background = shuffleBackground;
        shuffleIcon.SetColorFilter(Color.ParseColor(savedState.ShuffleEnabled ? CurrentThemePalette[0] : TextColorHex));
        shuffleButton.ContentDescription = savedState.ShuffleEnabled ? "Перемешивание включено" : "Перемешивание выключено";
        previousTrackButton.Enabled = youTubeQueue.Count > 0 && queueIndex > 0;
        nextTrackButton.Enabled = youTubeQueue.Count > 0 &&
                                  (queueIndex + 1 < youTubeQueue.Count || isLoadingPlaylistTracks);
        previousTrackButton.Alpha = previousTrackButton.Enabled ? 1f : 0.45f;
        nextTrackButton.Alpha = nextTrackButton.Enabled ? 1f : 0.45f;
    }

    private static string FormatPlaybackError(Exception exception) =>
        exception is System.Net.Http.HttpRequestException
            { StatusCode: System.Net.HttpStatusCode.Forbidden }
            ? "YouTube запретил доступ к аудиопотоку (HTTP 403). Попробуйте другой трек."
            : exception.Message;

    private void ToggleYouTubeQueueDropdown()
    {
        if (youTubeQueue.Count == 0) return;

        queueDropdown.Visibility = queueDropdown.Visibility == ViewStates.Visible
            ? ViewStates.Gone
            : ViewStates.Visible;
        if (queueDropdown.Visibility == ViewStates.Visible)
            RenderYouTubeQueueDropdown();
    }

    private void RenderYouTubeQueueDropdown()
    {
        queueTrackList.RemoveAllViews();
        View? currentTrackView = null;
        for (var index = 0; index < youTubeQueue.Count; index++)
        {
            var trackIndex = index;
            var isCurrent = index == queueIndex;
            var row = CreateYouTubeQueueRow(youTubeQueue[index], index, isCurrent);
            row.Click += (_, _) => _ = PlayQueueTrackAsync(trackIndex);
            queueTrackList.AddView(row);
            if (isCurrent) currentTrackView = row;
        }

        if (currentTrackView != null)
            queueDropdownScroll.Post(() => queueDropdownScroll.SmoothScrollTo(
                0, Math.Max(0, currentTrackView.Top - Dp(48))));
    }

    private View CreateYouTubeQueueRow(YouTubeTrack track, int index, bool isCurrent)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
        row.Background = CreateRoundedBackground(
            isCurrent ? ThemeSelectedSurfaceColor : CurrentThemePalette[1],
            isCurrent ? AccentColorHex : ThemeBorderColor, 11);
        row.ContentDescription = $"{(isCurrent ? "Сейчас играет. " : "Включить. ")}{index + 1}. {track.Title}";
        var rowLayout = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        rowLayout.SetMargins(0, Dp(3), 0, Dp(3));
        row.LayoutParameters = rowLayout;

        var number = CreateText((index + 1).ToString("00"), 12, isCurrent);
        number.Gravity = GravityFlags.Center;
        number.SetTextColor(Color.ParseColor(isCurrent ? AccentColorHex : CurrentThemePalette[4]));
        row.AddView(number, new LinearLayout.LayoutParams(Dp(36), Dp(34)));

        var details = new LinearLayout(this) { Orientation = Orientation.Vertical };
        details.SetPadding(Dp(8), 0, Dp(4), 0);
        if (isCurrent)
        {
            var status = CreateText("СЕЙЧАС ИГРАЕТ", 9, true);
            status.SetTextColor(Color.ParseColor(AccentColorHex));
            status.SetPadding(0, 0, 0, Dp(2));
            details.AddView(status);
        }

        var title = CreateText(track.Title, 13, isCurrent);
        title.SetMaxLines(2);
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        details.AddView(title);
        row.AddView(details, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));

        var thumbnail = new ImageView(this);
        thumbnail.SetScaleType(ImageView.ScaleType.CenterCrop);
        thumbnail.SetImageResource(Resource.Drawable.song_note);
        thumbnail.SetColorFilter(Color.ParseColor(isCurrent ? AccentColorHex : CurrentThemePalette[4]));
        thumbnail.Tag = track.ThumbnailUrl;
        thumbnail.Background = CreateRoundedBackground(
            isCurrent ? ThemeSelectedSurfaceColor : CurrentThemePalette[0], ThemeBorderColor, 9);
        row.AddView(thumbnail, new LinearLayout.LayoutParams(Dp(58), Dp(40)));
        _ = LoadYouTubeThumbnailAsync(thumbnail, track.ThumbnailUrl);

        return row;
    }

    private void PlaybackCompleted()
    {
        RunOnUiThread(() => _ = AdvanceYouTubeQueueAsync());
    }

    private void ShowAddStationDialog()
    {
        var form = new LinearLayout(this) { Orientation = Orientation.Vertical };
        form.SetPadding(Dp(20), Dp(4), Dp(20), 0);
        var nameInput = AddEditText(form, "Название", "");
        var urlInput = AddEditText(form, "Ссылка на радио или YouTube", "");

        var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("Добавить в RadioTray");
        dialog.SetView(form);
        dialog.SetPositiveButton("Добавить", (_, _) =>
            {
                var name = nameInput.Text?.Trim() ?? "";
                var url = urlInput.Text?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(name) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https"))
                {
                    statusMessage = "Укажите название и корректную ссылку http/https.";
                    RenderPage();
                    return;
                }

                AddToLibrary(new Station { Name = name, Url = url });
            });
        dialog.SetNegativeButton("Отмена", (_, _) => { });
        dialog.Show();
    }

    private void AddToLibrary(Station station, bool favorite = false)
    {
        var isPlaylist = YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _);
        var target = isPlaylist ? savedState.YouTubePlaylists : savedState.Stations;
        var existing = target.FirstOrDefault(item => item.Url.Equals(station.Url, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Favorite |= favorite;
            statusMessage = "Эта ссылка уже есть в библиотеке.";
        }
        else
        {
            var copy = new Station
            {
                Name = station.Name,
                Url = station.Url,
                AlternativeUrl = station.AlternativeUrl,
                Homepage = station.Homepage,
                Favorite = favorite,
                Logo = station.Logo,
                Country = station.Country,
                CountryCode = station.CountryCode,
                Tags = station.Tags,
                Language = station.Language,
                StationUuid = station.StationUuid,
                Bitrate = station.Bitrate,
                PlaylistGenre = station.PlaylistGenre
            };
            target.Add(copy);
            statusMessage = "";
        }
        SaveState();
        RenderPage();
    }

    private void SelectTheme(string theme)
    {
        if (string.Equals(savedState.Preferences.Theme, theme, StringComparison.OrdinalIgnoreCase)) return;
        savedState.Preferences.Theme = theme;
        SaveState();
        BuildShell();
        ApplyTheme();
        RenderPage();
    }

    private void ShowEqualizerPicker()
    {
        var profiles = AudioEqualizerProfiles.BuiltIn.ToArray();
        var names = profiles.Select(profile => profile.Name).ToArray();
        var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("Профиль эквалайзера");
        dialog.SetItems(names, (_, args) =>
            {
                savedState.Preferences.AudioProfileName = profiles[args.Which].Id;
                SaveState();
                RadioPlaybackService.UpdateSettings(this, GetEqualizerProfileId());
                RenderPage();
            });
        dialog.Show();
    }

    private AudioEqualizerPreset GetEqualizerProfile()
    {
        var profileId = GetEqualizerProfileId();
        return AudioEqualizerProfiles.Find(profileId) ?? AudioEqualizerProfiles.BuiltIn[0];
    }

    private string GetEqualizerProfileId() =>
        string.IsNullOrWhiteSpace(savedState.Preferences.AudioProfileName)
            ? AudioEqualizerProfiles.GetLegacyId(savedState.Preferences.AudioProfile)
            : savedState.Preferences.AudioProfileName;

    private void SetSleepTimer(int minutes)
    {
        sleepCancellation?.Cancel();
        sleepCancellation?.Dispose();
        sleepCancellation = null;
        if (minutes == 0)
        {
            statusMessage = "Таймер сна отменён.";
            RenderPage();
            return;
        }

        var cancellation = new CancellationTokenSource();
        sleepCancellation = cancellation;
        statusMessage = $"Таймер сна: {minutes} мин.";
        RenderPage();
        _ = Task.Delay(TimeSpan.FromMinutes(minutes), cancellation.Token).ContinueWith(task =>
        {
            if (task.IsCanceled) return;
            RunOnUiThread(() =>
            {
                RadioPlaybackService.Stop(this);
                statusMessage = "Таймер сна остановил воспроизведение.";
                RenderPage();
            });
        }, TaskScheduler.Default);
    }

    private void SaveState()
    {
        if (!canSaveState) return;
        try
        {
            savedState.Save();
        }
        catch (Exception exception)
        {
            statusMessage = $"Не удалось сохранить данные: {exception.Message}";
        }
    }

    private void ApplyTheme()
    {
        var palette = ThemePalettes.TryGetValue(savedState.Preferences.Theme ?? "Mint", out var colors)
            ? colors
            : ThemePalettes["Mint"];
        var background = Color.ParseColor(palette[0]);
        var rootBackground = new global::Android.Graphics.Drawables.GradientDrawable();
        rootBackground.SetColor(background);
        rootBackground.SetCornerRadius(Dp(12));
        root.Background = rootBackground;
    }

    private LinearLayout CreateSurfaceRow()
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(8), Dp(6), Dp(4), Dp(6));
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(CurrentThemePalette[1]));
        background.SetCornerRadius(Dp(9));
        row.Background = background;
        var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        layout.SetMargins(0, Dp(2), 0, Dp(2));
        row.LayoutParameters = layout;
        return row;
    }

    private EditText AddSearchRow(LinearLayout parent, string hint, string value, Action<string> changed,
        Action search, string searchDescription, Action addAction, string addDescription)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(8), 0, Dp(4), 0);
        row.Background = CreateRoundedBackground(CurrentThemePalette[1], ThemeBorderColor, 10);

        var searchIcon = CreateText("⌕", 20);
        searchIcon.SetTextColor(MutedTextColor);
        searchIcon.Gravity = GravityFlags.Center;
        searchIcon.Clickable = true;
        searchIcon.ContentDescription = searchDescription;
        searchIcon.Click += (_, _) => search();
        row.AddView(searchIcon, new LinearLayout.LayoutParams(Dp(28), Dp(38)));

        var input = new EditText(this)
        {
            Hint = hint,
            Text = value,
            TextSize = Sp(14),
            InputType = global::Android.Text.InputTypes.ClassText,
            ImeOptions = global::Android.Views.InputMethods.ImeAction.Search
        };
        input.SetSingleLine(true);
        input.SetTextColor(TextColor);
        input.SetHintTextColor(MutedTextColor);
        input.SetPadding(Dp(2), 0, Dp(2), 0);
        input.SetBackgroundColor(Color.Transparent);
        input.TextChanged += (_, _) => changed(input.Text ?? "");
        input.EditorAction += (_, args) =>
        {
            if (args.ActionId is not (global::Android.Views.InputMethods.ImeAction.Search or
                global::Android.Views.InputMethods.ImeAction.Go or global::Android.Views.InputMethods.ImeAction.Done))
                return;
            args.Handled = true;
            search();
        };
        row.AddView(input, new LinearLayout.LayoutParams(0, Dp(38), 1));

        var addButton = CreatePlayerButton("＋", addDescription, addAction, primary: true);
        var addLayout = new LinearLayout.LayoutParams(Dp(34), Dp(32));
        addLayout.SetMargins(Dp(2), 0, 0, 0);
        row.AddView(addButton, addLayout);
        parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(38)));
        return input;
    }

    private EditText AddEditText(LinearLayout parent, string hint, string value, Action<string>? changed = null, float weight = 0)
    {
        var input = new EditText(this)
        {
            Hint = hint,
            Text = value,
            TextSize = Sp(14),
            InputType = global::Android.Text.InputTypes.ClassText
        };
        input.SetSingleLine(true);
        input.SetTextColor(TextColor);
        input.SetHintTextColor(MutedTextColor);
        input.SetPadding(Dp(10), Dp(4), Dp(10), Dp(4));
        if (changed != null) input.TextChanged += (_, _) => changed(input.Text ?? "");
        parent.AddView(input, weight > 0
            ? new LinearLayout.LayoutParams(0, Dp(48), weight)
            : new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(48)));
        return input;
    }

    private void AddText(LinearLayout parent, string text, int size, bool bold = false)
    {
        var view = CreateText(text, size, bold);
        view.SetPadding(0, Dp(8), 0, Dp(4));
        parent.AddView(view);
    }

    private View CreateWaveformIcon()
    {
        var waveform = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        waveform.SetGravity(GravityFlags.Center);
        waveform.LayoutParameters = new LinearLayout.LayoutParams(Dp(24), Dp(32));
        foreach (var height in new[] { 7, 14, 20, 12, 6 })
        {
            var bar = new View(this);
            var layout = new LinearLayout.LayoutParams(Dp(2), Dp(height));
            layout.SetMargins(Dp(1), 0, Dp(1), 0);
            bar.LayoutParameters = layout;
            bar.SetBackgroundColor(Color.ParseColor(AccentColorHex));
            waveform.AddView(bar);
        }
        return waveform;
    }

    private void AddHeaderButton(LinearLayout parent, string text, string description, Action action)
    {
        var button = CreateButton(text, action);
        button.ContentDescription = description;
        button.TextSize = Sp(17);
        button.SetPadding(0, 0, 0, 0);
        button.SetMinimumWidth(0);
        button.SetMinimumHeight(0);
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(CurrentThemePalette[1]));
        background.SetCornerRadius(Dp(8));
        button.Background = background;
        var layout = new LinearLayout.LayoutParams(Dp(36), Dp(36));
        layout.SetMargins(Dp(3), 0, Dp(3), 0);
        parent.AddView(button, layout);
    }

    private TextView CreateText(string text, int size, bool bold = false)
    {
        var view = new TextView(this) { Text = text, TextSize = Sp(size) };
        view.SetTextColor(TextColor);
        if (bold) view.SetTypeface(null, TypefaceStyle.Bold);
        return view;
    }

    private Button CreateButton(string text, Action action, bool primary = false)
    {
        var button = new Button(this) { Text = text };
        button.SetAllCaps(false);
        button.SetTextColor(Color.ParseColor(primary ? CurrentThemePalette[0] : TextColorHex));
        button.SetBackgroundColor(Color.ParseColor(primary ? AccentColorHex : CurrentThemePalette[1]));
        button.Click += (_, _) => action();
        return button;
    }

    private Button CreatePlayerButton(string text, string description, Action action, bool primary = false)
    {
        var button = new Button(this) { Text = text, TextSize = Sp(primary ? 14 : 19) };
        button.SetAllCaps(false);
        button.ContentDescription = description;
        button.SetTextColor(Color.ParseColor(primary ? CurrentThemePalette[0] : TextColorHex));
        button.SetPadding(Dp(4), 0, Dp(4), 0);
        button.SetMinimumWidth(0);
        button.SetMinimumHeight(0);
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetColor(Color.ParseColor(primary ? AccentColorHex : CurrentThemePalette[1]));
        background.SetCornerRadius(Dp(9));
        button.Background = background;
        button.Click += (_, _) => action();
        return button;
    }

    private void AddPlayerControl(LinearLayout parent, View button, int width)
    {
        var layout = new LinearLayout.LayoutParams(width, Dp(40));
        layout.SetMargins(Dp(3), 0, Dp(3), 0);
        parent.AddView(button, layout);
    }

    private void AddButton(
        LinearLayout parent,
        string text,
        Action action,
        bool primary = false,
        bool compact = false)
    {
        var button = CreateButton(text, action, primary);
        if (compact) button.SetPadding(Dp(8), 0, Dp(8), 0);
        parent.AddView(button, new LinearLayout.LayoutParams(
            compact ? Dp(48) : ViewGroup.LayoutParams.WrapContent,
            Dp(compact ? 44 : 48)));
    }

    private void AddButton(LinearLayout parent, string text, Action action, float weight)
    {
        var button = CreateButton(text, action);
        parent.AddView(button, new LinearLayout.LayoutParams(0, Dp(48), weight));
    }

    private int Dp(int value) => (int)(value * uiScale * Resources!.DisplayMetrics!.Density + 0.5f);

    private int DpUnscaled(int value) => (int)(value * Resources!.DisplayMetrics!.Density + 0.5f);

    private float Sp(float value) => value * uiScale;

    private string[] CurrentThemePalette => ThemePalettes.TryGetValue(savedState.Preferences.Theme ?? "Mint", out var palette)
        ? palette
        : ThemePalettes["Mint"];

    private string ThemeBorderColor => BlendHex(CurrentThemePalette[1], CurrentThemePalette[3], 0.2);

    private string ThemeSelectedSurfaceColor => BlendHex(CurrentThemePalette[1], CurrentThemePalette[2], 0.22);

    private Color TextColor => Color.ParseColor(CurrentThemePalette[3]);

    private string TextColorHex => CurrentThemePalette[3];

    private Color MutedTextColor => Color.ParseColor(CurrentThemePalette[4]);

    private string AccentColorHex => CurrentThemePalette[2];

    private List<Station> catalogResults = [];

    private sealed class YouTubePlaybackUnavailableException(string trackId, int skippedCount)
        : InvalidOperationException(
            $"YouTube отклонил доступ к {skippedCount} видео (HTTP 403). В очереди больше нет доступных треков.")
    {
        public string TrackId { get; } = trackId;
    }
}