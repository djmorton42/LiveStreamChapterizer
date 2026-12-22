using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiveStreamChapterizer.Core;

public sealed record LiveStreamInfo(string VideoId, string Title, DateTimeOffset ActualStartUtc);

public sealed partial class YouTubeClient(HttpClient http)
{
    /// <summary>
    /// Looks up the wall-clock time the live broadcast actually started, using the YouTube Data API v3
    /// (videos.list, part=liveStreamingDetails).
    /// </summary>
    public async Task<LiveStreamInfo> GetLiveStreamStartAsync(string videoUrlOrId, string apiKey, CancellationToken ct = default)
    {
        var videoId = ExtractVideoId(videoUrlOrId)
            ?? throw new ArgumentException($"Could not find a YouTube video id in '{videoUrlOrId}'.");
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("A YouTube Data API key is required.");

        var url = "https://www.googleapis.com/youtube/v3/videos?part=liveStreamingDetails,snippet"
                  + $"&id={Uri.EscapeDataString(videoId)}&key={Uri.EscapeDataString(apiKey.Trim())}";
        using var response = await http.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            var message = root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var m)
                ? m.GetString() : response.ReasonPhrase;
            throw new InvalidOperationException($"YouTube API error ({(int)response.StatusCode}): {message}");
        }

        if (!root.TryGetProperty("items", out var items) || items.GetArrayLength() == 0)
            throw new InvalidOperationException($"YouTube returned no video with id '{videoId}' (is it private?).");

        var item = items[0];
        var title = item.TryGetProperty("snippet", out var snippet) && snippet.TryGetProperty("title", out var t)
            ? t.GetString() ?? "" : "";

        if (!item.TryGetProperty("liveStreamingDetails", out var live))
            throw new InvalidOperationException("This video was not a livestream (it has no liveStreamingDetails).");
        if (!live.TryGetProperty("actualStartTime", out var start))
            throw new InvalidOperationException("The livestream has no actual start time yet (has it started?).");

        var startUtc = DateTimeOffset.Parse(start.GetString()!, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        return new LiveStreamInfo(videoId, title, startUtc);
    }

    public static string? ExtractVideoId(string input)
    {
        input = input.Trim();
        if (VideoIdRegex().IsMatch(input))
            return input;

        if (!Uri.TryCreate(input.Contains("://") ? input : "https://" + input, UriKind.Absolute, out var uri))
            return null;

        var host = uri.Host.ToLowerInvariant();
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (host.EndsWith("youtu.be") && segments.Length > 0)
            return Valid(segments[0]);

        if (host.EndsWith("youtube.com"))
        {
            var v = System.Web.HttpUtility.ParseQueryString(uri.Query)["v"];
            if (v is not null)
                return Valid(v);
            // /live/<id>, /embed/<id>, /shorts/<id>, /v/<id>
            if (segments.Length >= 2 && segments[0] is "live" or "embed" or "shorts" or "v")
                return Valid(segments[1]);
        }
        return null;

        static string? Valid(string id) => VideoIdRegex().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdRegex();
}
