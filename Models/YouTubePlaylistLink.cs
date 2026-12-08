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

    public static bool TryGetVideoId(string? url, out string videoId)
    {
        videoId = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !YouTubeHosts.Contains(uri.IdnHost))
            return false;

        var host = uri.IdnHost;
        string? candidate = null;
        if (host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("www.youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            candidate = uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault();
        }
        else
        {
            foreach (var parameter in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = parameter.Split('=', 2);
                if (parts.Length == 2 && Uri.UnescapeDataString(parts[0]).Equals("v", StringComparison.OrdinalIgnoreCase))
                {
                    candidate = Uri.UnescapeDataString(parts[1]);
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(candidate))
            {
                var path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (path.Length >= 2 &&
                    (path[0].Equals("shorts", StringComparison.OrdinalIgnoreCase) ||
                     path[0].Equals("embed", StringComparison.OrdinalIgnoreCase) ||
                     path[0].Equals("live", StringComparison.OrdinalIgnoreCase)))
                    candidate = path[1];
            }
        }

        if (candidate == null || candidate.Length != 11 ||
            candidate.Any(character => !char.IsLetterOrDigit(character) && character is not ('_' or '-')))
            return false;

        videoId = candidate;
        return true;
    }
}