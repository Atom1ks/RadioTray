using RadioTray;
using System.Runtime.CompilerServices;
using YoutubeExplode;
using YoutubeExplode.Videos.Streams;

namespace RadioTray.Android.Services;

internal sealed record YouTubeTrack(string Id, string Title)
{
    public string ThumbnailUrl => $"https://i.ytimg.com/vi/{Uri.EscapeDataString(Id)}/hqdefault.jpg";
}

internal sealed class YouTubePlaylistPager(IAsyncEnumerable<Station> source, CancellationToken cancellationToken) : IAsyncDisposable
{
    private readonly IAsyncEnumerator<Station> enumerator = source.GetAsyncEnumerator(cancellationToken);

    public bool HasMore { get; private set; } = true;

    public async Task<IReadOnlyList<Station>> LoadNextAsync(int count, CancellationToken cancellationToken)
    {
        var results = new List<Station>(count);
        while (results.Count < count && HasMore)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await enumerator.MoveNextAsync())
            {
                HasMore = false;
                break;
            }

            results.Add(enumerator.Current);
        }

        return results;
    }

    public ValueTask DisposeAsync() => enumerator.DisposeAsync();
}

internal sealed class YouTubeContentClient
{

    static YouTubeContentClient()
    {
        Environment.SetEnvironmentVariable("SLAVA_UKRAINI", "1");
    }

    private readonly YoutubeClient youtube = new();

    public YouTubePlaylistPager CreatePlaylistPager(string query, CancellationToken cancellationToken)
    {
        return new YouTubePlaylistPager(SearchPlaylistResultsAsync(query), cancellationToken);
    }

    public YouTubePlaylistPager CreateVideoPager(string query, CancellationToken cancellationToken)
    {
        return new YouTubePlaylistPager(SearchVideoResultsAsync(query), cancellationToken);
    }

    private async IAsyncEnumerable<Station> SearchPlaylistResultsAsync(
        string query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in youtube.Search.GetPlaylistsAsync(query).WithCancellation(cancellationToken))
        {
            var id = item.Id.Value;
            if (string.IsNullOrWhiteSpace(id)) continue;

            yield return new Station
            {
                Name = string.IsNullOrWhiteSpace(item.Title) ? $"YouTube-плейлист {id}" : item.Title,
                Url = $"https://www.youtube.com/playlist?list={Uri.EscapeDataString(id)}",
                Logo = SelectThumbnail(item.Thumbnails, 96)
            };
        }
    }

    private async IAsyncEnumerable<Station> SearchVideoResultsAsync(
        string query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in youtube.Search.GetVideosAsync(query).WithCancellation(cancellationToken))
        {
            var id = item.Id.Value;
            if (string.IsNullOrWhiteSpace(id)) continue;

            yield return new Station
            {
                Name = string.IsNullOrWhiteSpace(item.Title) ? $"YouTube-видео {id}" : item.Title,
                Url = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(id)}",
                Logo = SelectThumbnail(item.Thumbnails, 96)
            };
        }
    }


    public async IAsyncEnumerable<YouTubeTrack> GetPlaylistTracksAsync(
        string playlistUrl,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var knownIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var video in youtube.Playlists.GetVideosAsync(playlistUrl).WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = video.Id.Value;
            if (knownIds.Add(id)) yield return new YouTubeTrack(id, video.Title);
        }
    }

    public async Task<string> GetAudioUrlAsync(string videoId, CancellationToken cancellationToken)
    {
        var manifest = await youtube.Videos.Streams.GetManifestAsync(videoId, cancellationToken);
        var audioStream = manifest.GetAudioOnlyStreams().GetWithHighestBitrate();
        return audioStream.Url;
    }

    private static string? SelectThumbnail(IEnumerable<YoutubeExplode.Common.Thumbnail> thumbnails, int minimumWidth)
    {
        string? selectedUrl = null;
        string? widestUrl = null;
        var selectedWidth = int.MaxValue;
        var widestWidth = -1;

        foreach (var thumbnail in thumbnails)
        {
            var width = thumbnail.Resolution.Width;
            if (width >= minimumWidth && width < selectedWidth)
            {
                selectedUrl = thumbnail.Url;
                selectedWidth = width;
            }
            if (width > widestWidth)
            {
                widestUrl = thumbnail.Url;
                widestWidth = width;
            }
        }

        return selectedUrl ?? widestUrl;
    }
}