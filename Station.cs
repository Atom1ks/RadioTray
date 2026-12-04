using System.Text.Json.Serialization;

namespace RadioTray;
public sealed class Station
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Homepage { get; set; }
    public bool Favorite { get; set; }
    public string? Logo { get; set; }
    public string? Country { get; set; }
    public string? CountryCode { get; set; }
    public string? Tags { get; set; }
    public string? Language { get; set; }
    public string? StationUuid { get; set; }
    public int Bitrate { get; set; }
    [JsonIgnore]
    public bool IsInLibrary { get; set; }
    [JsonIgnore]
    public bool ShowFavoriteAction { get; set; }
    [JsonIgnore]
    public bool ShowRemoveAction { get; set; }
}
