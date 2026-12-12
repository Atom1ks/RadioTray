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
        foreach (var playlist in Stations.Where(station => YouTubePlaylistLink.TryGetPlaylistId(station.Url, out _)).ToArray())
        {
            if (!YouTubePlaylists.Any(savedPlaylist =>
                    savedPlaylist.Url.Equals(playlist.Url, StringComparison.OrdinalIgnoreCase)))
                YouTubePlaylists.Add(playlist);
            Stations.Remove(playlist);
        }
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