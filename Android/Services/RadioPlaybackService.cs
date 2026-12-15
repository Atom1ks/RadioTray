using Android.App;
using Android.Content;
using Android.Media.Audiofx;
using Android.OS;
using Android.Runtime;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using RadioTray;

namespace RadioTray.Android.Services;

internal enum RadioPlaybackState
{
    Stopped,
    Preparing,
    Playing,
    Paused
}

[Service(
    Name = "com.atom1ks.radiotray.RadioPlaybackService",
    Exported = false,
    ForegroundServiceType = global::Android.Content.PM.ForegroundService.TypeMediaPlayback)]
internal sealed class RadioPlaybackService : Service
{
    private const int NotificationId = 24;
    private const int ExoPlayerStateReady = 3;
    private const int ExoPlayerStateEnded = 4;
    private const string PlaybackPreferencesName = "RadioPlayback";
    private const string PlaybackUrlKey = "url";
    private const string PlaybackAlternativeUrlKey = "alternativeUrl";
    private const string PlaybackTitleKey = "title";
    private const string PlaybackProfileKey = "profile";
    private const string ActionPlay = "RadioTray.Play";
    private const string ActionToggle = "RadioTray.Toggle";
    private const string ActionStop = "RadioTray.Stop";
    private const string ActionSettings = "RadioTray.Settings";
    private const string ExtraUrl = "url";
    private const string ExtraAlternativeUrl = "alternativeUrl";
    private const string ExtraTitle = "title";
    private const string ExtraProfile = "profile";
    private IExoPlayer? player;
    private IPlayerListener? playerListener;
    private Equalizer? equalizer;
    private string title = "RadioTray";
    private string equalizerProfile = "original";
    private string? fallbackUrl;
    private bool isPrepared;
    private bool isPlaying;
    private static string currentTitle = "RadioTray";
    private static RadioPlaybackState currentPlaybackState = RadioPlaybackState.Stopped;

    public static event Action<string, RadioPlaybackState>? PlaybackStateChanged;
    public static event Action<string>? PlaybackFailed;
    public static event Action? PlaybackCompleted;

    public static void SyncPlaybackState() => PlaybackStateChanged?.Invoke(currentTitle, currentPlaybackState);

    public static void Play(Context context, string url, string stationTitle, string profile, string? alternativeUrl = null)
    {
        var intent = CreateIntent(context, ActionPlay);
        intent.PutExtra(ExtraUrl, url);
        intent.PutExtra(ExtraAlternativeUrl, alternativeUrl);
        intent.PutExtra(ExtraTitle, stationTitle);
        intent.PutExtra(ExtraProfile, profile);
        Start(context, intent);
    }

    public static void Toggle(Context context) => context.StartService(CreateIntent(context, ActionToggle));

    public static void Stop(Context context) => context.StartService(CreateIntent(context, ActionStop));

    public static void UpdateSettings(Context context, string profile)
    {
        var intent = CreateIntent(context, ActionSettings);
        intent.PutExtra(ExtraProfile, profile);
        context.StartService(intent);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        switch (intent?.Action)
        {
            case null:
                if (!RestorePlayback())
                {
                    StopSelf(startId);
                    return StartCommandResult.NotSticky;
                }
                break;
            case ActionPlay:
                title = intent.GetStringExtra(ExtraTitle) ?? "RadioTray";
                equalizerProfile = intent.GetStringExtra(ExtraProfile) ?? "original";
                var url = intent.GetStringExtra(ExtraUrl);
                var alternativeUrl = intent.GetStringExtra(ExtraAlternativeUrl);
                SavePlaybackState(url, alternativeUrl);
                StartForeground(NotificationId, BuildNotification());
                StartPlayback(url, alternativeUrl);
                break;
            case ActionToggle:
                TogglePlayback();
                break;
            case ActionStop:
                StopPlayback();
                break;
            case ActionSettings:
                equalizerProfile = intent.GetStringExtra(ExtraProfile) ?? "original";
                ApplyEqualizer();
                if (player == null) StopSelf(startId);
                break;
        }

        return StartCommandResult.Sticky;
    }

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        StopPlayback();
        base.OnTaskRemoved(rootIntent);
    }

    public override void OnDestroy()
    {
        ReleasePlayer();
        base.OnDestroy();
    }

    private static Intent CreateIntent(Context context, string action) =>
        new Intent(context, typeof(RadioPlaybackService)).SetAction(action);

    private static void Start(Context context, Intent intent)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    private void StartPlayback(string? url, string? alternativeUrl = null)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            StopPlayback();
            return;
        }

        ReleasePlayer();
        fallbackUrl = IsAlternativeUrl(url, alternativeUrl) ? alternativeUrl : null;
        PublishState(RadioPlaybackState.Preparing);
        var playerBuilder = new ExoPlayerBuilder(this);
        playerBuilder.SetWakeMode(C.WakeModeNetwork);
        var nextPlayer = playerBuilder.Build()!;
        player = nextPlayer;
        playerListener = new PlaybackListener(
            state => HandlePlaybackStateChanged(nextPlayer, state),
            playing => HandleIsPlayingChanged(nextPlayer, playing),
            () => HandlePlayerError(nextPlayer));
        nextPlayer.AddListener(playerListener);

        try
        {
            nextPlayer.SetMediaItem(MediaItem.FromUri(url));
            nextPlayer.PlayWhenReady = true;
            nextPlayer.Prepare();
        }
        catch
        {
            if (TryStartFallback(nextPlayer)) return;

            StopPlayback();
            PlaybackFailed?.Invoke("Не удалось подключиться к радиостанции. Проверьте ссылку или выберите другую станцию.");
        }
    }

    private void HandlePlaybackStateChanged(IExoPlayer activePlayer, int playbackState)
    {
        if (!ReferenceEquals(player, activePlayer)) return;

        if (playbackState == ExoPlayerStateReady)
        {
            isPrepared = true;
            isPlaying = activePlayer.IsPlaying;
            ApplyEqualizer();
            UpdateNotification();
            PublishState(isPlaying ? RadioPlaybackState.Playing : RadioPlaybackState.Paused);
        }
        else if (playbackState == ExoPlayerStateEnded)
        {
            isPrepared = false;
            isPlaying = false;
            ClearPlaybackState();
            PublishState(RadioPlaybackState.Stopped);
            PlaybackCompleted?.Invoke();
        }
    }

    private void HandleIsPlayingChanged(IExoPlayer activePlayer, bool playing)
    {
        if (!ReferenceEquals(player, activePlayer)) return;

        isPlaying = playing;
        if (!isPrepared) return;
        UpdateNotification();
        PublishState(playing ? RadioPlaybackState.Playing : RadioPlaybackState.Paused);
    }

    private void HandlePlayerError(IExoPlayer failedPlayer)
    {
        if (!ReferenceEquals(player, failedPlayer) || TryStartFallback(failedPlayer)) return;

        isPrepared = false;
        isPlaying = false;
        ClearPlaybackState();
        PublishState(RadioPlaybackState.Stopped);
        StopForegroundCompat();
        StopSelf();
        PlaybackFailed?.Invoke("Не удалось подключиться к радиостанции. Проверьте ссылку или выберите другую станцию.");
    }

    private bool TryStartFallback(IExoPlayer failedPlayer)
    {
        if (!ReferenceEquals(player, failedPlayer) || string.IsNullOrWhiteSpace(fallbackUrl)) return false;

        var alternativeUrl = fallbackUrl;
        fallbackUrl = null;
        StartPlayback(alternativeUrl);
        return true;
    }

    private static bool IsAlternativeUrl(string? url, string? alternativeUrl) =>
        !string.IsNullOrWhiteSpace(alternativeUrl) &&
        !string.Equals(url, alternativeUrl, StringComparison.OrdinalIgnoreCase) &&
        Uri.TryCreate(alternativeUrl, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private void TogglePlayback()
    {
        if (player == null || !isPrepared) return;
        try
        {
            if (isPlaying) player.Pause();
            else
                player.Play();
        }
        catch (Java.Lang.IllegalStateException)
        {
            StopPlayback();
        }
    }

    private void StopPlayback()
    {
        isPrepared = false;
        isPlaying = false;
        ClearPlaybackState();
        ReleasePlayer();
        StopForegroundCompat();
        StopSelf();
        PublishState(RadioPlaybackState.Stopped);
    }

    private void SavePlaybackState(string? url, string? alternativeUrl)
    {
        var editor = GetSharedPreferences(PlaybackPreferencesName, FileCreationMode.Private)?.Edit();
        editor?.PutString(PlaybackUrlKey, url);
        editor?.PutString(PlaybackAlternativeUrlKey, alternativeUrl);
        editor?.PutString(PlaybackTitleKey, title);
        editor?.PutString(PlaybackProfileKey, equalizerProfile);
        editor?.Apply();
    }

    private bool HasSavedPlayback() => !string.IsNullOrWhiteSpace(
        GetSharedPreferences(PlaybackPreferencesName, FileCreationMode.Private)?.GetString(PlaybackUrlKey, null));

    private bool RestorePlayback()
    {
        var preferences = GetSharedPreferences(PlaybackPreferencesName, FileCreationMode.Private);
        var restoredUrl = preferences?.GetString(PlaybackUrlKey, null);
        if (string.IsNullOrWhiteSpace(restoredUrl)) return false;
        var restoredAlternativeUrl = preferences?.GetString(PlaybackAlternativeUrlKey, null);

        title = preferences?.GetString(PlaybackTitleKey, "RadioTray") ?? "RadioTray";
        equalizerProfile = preferences?.GetString(PlaybackProfileKey, "original") ?? "original";
        StartForeground(NotificationId, BuildNotification());
        StartPlayback(restoredUrl, restoredAlternativeUrl);
        return true;
    }

    private void ClearPlaybackState()
    {
        GetSharedPreferences(PlaybackPreferencesName, FileCreationMode.Private)?.Edit()
            ?.Remove(PlaybackUrlKey)
            ?.Remove(PlaybackAlternativeUrlKey)
            ?.Apply();
    }

    private void ApplyEqualizer()
    {
        if (player == null) return;
        player.Volume = 1f;

        try
        {
            equalizer?.Release();
            equalizer = new Equalizer(0, player.AudioSessionId);
            var profile = AudioEqualizerProfiles.Find(equalizerProfile);
            if (profile == null || profile.Id == "original")
            {
                equalizer.SetEnabled(false);
                return;
            }

            var bandCount = (int)equalizer.NumberOfBands;
            var range = equalizer.GetBandLevelRange();
            if (range == null || range.Length < 2)
            {
                equalizer.SetEnabled(false);
                return;
            }
            for (short band = 0; band < bandCount; band++)
            {
                var sourceIndex = bandCount <= 1
                    ? 0
                    : (int)Math.Round(band * (profile.Gains.Length - 1d) / (bandCount - 1));
                var level = (short)Math.Clamp(profile.Gains[sourceIndex] * 100, range[0], range[1]);
                equalizer.SetBandLevel(band, level);
            }
            equalizer.SetEnabled(true);
            if (profile.Preamp < 0)
            {
                var preamp = Math.Pow(10, profile.Preamp / 20d);
                player.Volume = (float)preamp;
            }
        }
        catch (Exception)
        {
            equalizer?.Release();
            equalizer = null;
        }
    }

    private void ReleasePlayer()
    {
        isPrepared = false;
        equalizer?.Release();
        equalizer = null;
        if (player == null) return;
        if (playerListener != null)
            player.RemoveListener(playerListener);
        player.Release();
        player.Dispose();
        player = null;
        playerListener = null;
    }

    private sealed class PlaybackListener(
        Action<int> playbackStateChanged,
        Action<bool> isPlayingChanged,
        Action playerError) : Java.Lang.Object, IPlayerListener
    {
        public void OnPlaybackStateChanged(int playbackState) => playbackStateChanged(playbackState);

        public void OnIsPlayingChanged(bool isPlaying) => isPlayingChanged(isPlaying);

        public void OnPlayerError(PlaybackException? error) => playerError();

        public void OnPositionDiscontinuity(
            PlayerPositionInfo? oldPosition,
            PlayerPositionInfo? newPosition,
            int reason)
        {
        }

        public void OnSeekProcessed()
        {
        }
    }

    private Notification BuildNotification()
    {
        var openAppIntent = new Intent(this, typeof(MainActivity));
        var pendingIntent = PendingIntent.GetActivity(
            this,
            0,
            openAppIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(this, MainApplication.PlaybackChannelId)
            : new Notification.Builder(this);
        return builder
            .SetSmallIcon(global::Android.Resource.Drawable.IcMediaPlay)
            .SetContentTitle(title)
            .SetContentText(isPlaying ? "Воспроизведение" : "Пауза")
            .SetContentIntent(pendingIntent)
            .SetOnlyAlertOnce(true)
            .SetOngoing(true)
            .Build();
    }

    private void UpdateNotification()
    {
        StartForeground(NotificationId, BuildNotification());
    }

    private void StopForegroundCompat()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            StopForeground(StopForegroundFlags.Remove);
        else
            StopForeground(true);
    }

    private void PublishState(RadioPlaybackState state)
    {
        currentTitle = title;
        currentPlaybackState = state;
        PlaybackStateChanged?.Invoke(currentTitle, currentPlaybackState);
    }
}