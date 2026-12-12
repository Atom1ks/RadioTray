using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace RadioTray;
public sealed class Station
{
    private string name = "";
    private string url = "";
    private string? country;
    private string? tags;
    private string? language;
    private string? normalizedName;
    private string? normalizedSearchText;

    public string Name
    {
        get => name;
        set
        {
            if (name == value) return;
            name = value ?? "";
            InvalidateSearchText();
        }
    }

    public string Url
    {
        get => url;
        set
        {
            if (url == value) return;
            url = value ?? "";
            InvalidateSearchText();
        }
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AlternativeUrl { get; set; }
    public string? Homepage { get; set; }
    public bool Favorite { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? YouTubeShuffleEnabled { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? YouTubeLastTrackId { get; set; }
    public string? Logo { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaylistGenre { get; set; }

    public string? Country
    {
        get => country;
        set
        {
            if (country == value) return;
            country = value;
            InvalidateSearchText();
        }
    }

    public string? CountryCode { get; set; }

    public string? Tags
    {
        get => tags;
        set
        {
            if (tags == value) return;
            tags = value;
            InvalidateSearchText();
        }
    }

    public string? Language
    {
        get => language;
        set
        {
            if (language == value) return;
            language = value;
            InvalidateSearchText();
        }
    }

    public string? StationUuid { get; set; }
    public int Bitrate { get; set; }

    internal string NormalizedName => normalizedName ??= NormalizeSearchText(Name);
    internal string NormalizedSearchText => normalizedSearchText ??= NormalizeSearchText($"{Name} {Tags} {Country} {Language} {Url}");

    internal static string NormalizeSearchText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var normalized = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(character)) normalized.Append(char.ToLowerInvariant(character));
            else if (normalized.Length > 0 && normalized[^1] != ' ') normalized.Append(' ');
        }
        return normalized.ToString().Trim();
    }

    private void InvalidateSearchText()
    {
        normalizedName = null;
        normalizedSearchText = null;
    }

    [JsonIgnore]
    public bool IsInLibrary { get; set; }
    [JsonIgnore]
    public bool ShowFavoriteAction { get; set; }
    [JsonIgnore]
    public bool ShowRemoveAction { get; set; }
    [JsonIgnore]
    public bool IsYouTubePlaylistSearchResult { get; set; }
}
