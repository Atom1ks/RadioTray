using System.Text.Json;
using RadioTray;

namespace RadioTray.Android;

internal sealed class AndroidSavedState
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private string filePath = "";

    public List<Station> Stations { get; set; } = [];
    public List<Station> YouTubePlaylists { get; set; } = [];
    public Station? LastStation { get; set; }
    public string? CurrentUrl { get; set; }
    public string? CurrentYouTubeTrackId { get; set; }
    public bool ShuffleEnabled { get; set; } = true;
    public RadioPreferences Preferences { get; set; } = new();

    public AndroidSavedState()
    {
    }

    public AndroidSavedState(string filesDirectory)
    {
        filePath = Path.Combine(filesDirectory, "radiotray-state.json");
    }

    public void Load()
    {
        if (!File.Exists(filePath)) return;

        var saved = JsonSerializer.Deserialize<AndroidSavedState>(File.ReadAllText(filePath), JsonOptions);
        if (saved == null) return;

        YouTubePlaylists = saved.YouTubePlaylists ?? [];
        Stations = saved.Stations ?? [];
        var knownPlaylistUrls = YouTubePlaylists
            .Select(playlist => playlist.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Stations.RemoveAll(station =>
        {
            if (!YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _)) return false;
            if (knownPlaylistUrls.Add(station.Url)) YouTubePlaylists.Add(station);
            return true;
        });
        LastStation = saved.LastStation;
        CurrentUrl = saved.CurrentUrl;
        CurrentYouTubeTrackId = saved.CurrentYouTubeTrackId;
        ShuffleEnabled = saved.ShuffleEnabled;
        Preferences = saved.Preferences ?? new RadioPreferences();
    }

    public void Save()
    {
        var temporaryPath = filePath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporaryPath, filePath, true);
    }
}