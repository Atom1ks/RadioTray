using System.Net;
using System.Net.Http;
using System.Text.Json;
using RadioTray;

namespace RadioTray.Android.Services;

internal sealed class RadioBrowserClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly string[] Servers =
    [
        "de1.api.radio-browser.info",
        "de2.api.radio-browser.info",
        "nl1.api.radio-browser.info"
    ];

    public async Task<IReadOnlyList<Station>> SearchAsync(
        string query,
        string? tag,
        string? countryCode,
        CancellationToken cancellationToken)
    {
        var parameters = new List<KeyValuePair<string, string>>
        {
            new("limit", "40"),
            new("order", "clickcount"),
            new("reverse", "true"),
            new("hidebroken", "true")
        };
        if (!string.IsNullOrWhiteSpace(query)) parameters.Add(new("name", query.Trim()));
        if (!string.IsNullOrWhiteSpace(tag)) parameters.Add(new("tag", tag.Trim()));
        if (!string.IsNullOrWhiteSpace(countryCode)) parameters.Add(new("countrycode", countryCode.Trim()));

        var queryString = string.Join("&", parameters.Select(parameter =>
            $"{Uri.EscapeDataString(parameter.Key)}={Uri.EscapeDataString(parameter.Value)}"));
        Exception? lastError = null;

        foreach (var server in Servers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var response = await Http.GetAsync(
                    $"https://{server}/json/stations/search?{queryString}", cancellationToken);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                var results = await JsonSerializer.DeserializeAsync<List<RadioBrowserStation>>(
                    stream, cancellationToken: cancellationToken) ?? [];
                return results
                    .Select(station => station.ToStation())
                    .Where(station => !string.IsNullOrWhiteSpace(station.Name) && IsHttpUrl(station.Url))
                    .ToList();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastError = exception;
            }
        }

        throw new HttpRequestException("Радиокаталог временно недоступен.", lastError);
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}