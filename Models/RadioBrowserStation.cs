using System.Text.Json.Serialization;

namespace RadioTray;

internal sealed class RadioBrowserStation
{
    [JsonPropertyName("stationuuid")] public string? StationUuid { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("url_resolved")] public string? UrlResolved { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("homepage")] public string? Homepage { get; set; }
    [JsonPropertyName("favicon")] public string? Favicon { get; set; }
    [JsonPropertyName("country")] public string? Country { get; set; }
    [JsonPropertyName("countrycode")] public string? CountryCode { get; set; }
    [JsonPropertyName("tags")] public string? Tags { get; set; }
    [JsonPropertyName("language")] public string? Language { get; set; }
    [JsonPropertyName("bitrate")] public int Bitrate { get; set; }

    public Station ToStation() => new()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Без названия" : Name.Trim(),
        Url = !string.IsNullOrWhiteSpace(UrlResolved) ? UrlResolved : Url ?? "",
        AlternativeUrl = !string.IsNullOrWhiteSpace(UrlResolved) &&
            !string.Equals(UrlResolved, Url, StringComparison.OrdinalIgnoreCase) ? Url : null,
        Homepage = Homepage,
        Logo = Favicon,
        Country = Country,
        CountryCode = CountryCode,
        Tags = Tags,
        Language = Language,
        StationUuid = StationUuid,
        Bitrate = Bitrate
    };
}
