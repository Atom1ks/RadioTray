namespace RadioTray;

public static class YouTubePlaylistLink
{
    private static readonly HashSet<string> YouTubeHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be", "www.youtu.be"
    };

    public static bool TryGetPlaylistId(string? url, out string playlistId)
    {
        playlistId = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !YouTubeHosts.Contains(uri.IdnHost))
            return false;

        foreach (var parameter in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = parameter.Split('=', 2);
            if (!Uri.UnescapeDataString(parts[0]).Equals("list", StringComparison.OrdinalIgnoreCase) || parts.Length != 2)
                continue;

            var value = Uri.UnescapeDataString(parts[1]);
            if (value.Length == 0 || value.Any(character => !char.IsLetterOrDigit(character) && character is not ('_' or '-')))
                return false;

            playlistId = value;
            return true;
        }

        return false;
    }

    public static bool IsYouTubeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && YouTubeHosts.Contains(uri.IdnHost);
}