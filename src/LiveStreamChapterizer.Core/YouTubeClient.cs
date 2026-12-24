using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiveStreamChapterizer.Core;

/// <summary>Where the stream's times came from. Saved: from the recent-videos list, looked up earlier.</summary>
public enum StartTimeSource { YouTubeApi, PublicWatchPage, Saved }

/// <param name="ActualEndUtc">When the stream ended, or null while it is still live.</param>
/// <param name="RecordingLength">The length of the recorded video, when YouTube reports it.</param>
/// <param name="ApiError">When the public page was used because the API failed, why the API failed.</param>
public sealed record LiveStreamInfo(
    string VideoId, string Title, DateTimeOffset ActualStartUtc, DateTimeOffset? ActualEndUtc, TimeSpan? RecordingLength,
    StartTimeSource Source, string? ApiError = null)
{
    /// <summary>
    /// How much shorter the recording is than the time the stream was live: time a dropout and reconnect cut out.
    /// Null when the stream has not ended or the length is unknown.
    /// </summary>
    public TimeSpan? LostTime => ActualEndUtc is { } end && RecordingLength is { } length ? end - ActualStartUtc - length : null;
}

public sealed partial class YouTubeClient(HttpClient http)
{
    /// <summary>
    /// Finds the wall-clock time the live broadcast actually started. Uses the YouTube Data API v3
    /// (videos.list, part=liveStreamingDetails) when there is a key; without a key, or if the API call fails,
    /// it reads the same time from the video's public watch page.
    /// </summary>
    public async Task<LiveStreamInfo> GetLiveStreamStartAsync(string videoUrlOrId, string? apiKey, CancellationToken ct = default)
    {
        var videoId = ExtractVideoId(videoUrlOrId)
            ?? throw new ArgumentException($"Could not find a YouTube video id in '{videoUrlOrId}'.");

        string? apiError = null;
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                return await FromApiAsync(videoId, apiKey.Trim(), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                apiError = ex.Message;
            }
        }

        try
        {
            return await FromWatchPageAsync(videoId, ct) with { ApiError = apiError };
        }
        catch (Exception ex) when (apiError is not null && (ex is not OperationCanceledException || !ct.IsCancellationRequested))
        {
            throw new InvalidOperationException($"{apiError} The public watch page did not work either: {ex.Message}", ex);
        }
    }

    private async Task<LiveStreamInfo> FromApiAsync(string videoId, string apiKey, CancellationToken ct)
    {
        var url = "https://www.googleapis.com/youtube/v3/videos?part=liveStreamingDetails,snippet,contentDetails"
                  + $"&id={Uri.EscapeDataString(videoId)}&key={Uri.EscapeDataString(apiKey)}";
        using var response = await http.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            var message = root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var m)
                ? m.GetString() : response.ReasonPhrase;
            throw new InvalidOperationException($"YouTube API error ({(int)response.StatusCode}): {StripTags(message)}");
        }

        if (!root.TryGetProperty("items", out var items) || items.GetArrayLength() == 0)
            throw new InvalidOperationException($"YouTube API returned no video with id '{videoId}' (is it private?).");

        var item = items[0];
        var title = item.TryGetProperty("snippet", out var snippet) && snippet.TryGetProperty("title", out var t)
            ? t.GetString() ?? "" : "";

        if (!item.TryGetProperty("liveStreamingDetails", out var live))
            throw new InvalidOperationException("YouTube API: this video was not a livestream.");
        if (!live.TryGetProperty("actualStartTime", out var start))
            throw new InvalidOperationException("YouTube API: the livestream has no actual start time yet (has it started?).");

        DateTimeOffset? end = live.TryGetProperty("actualEndTime", out var e) ? ParseUtc(e.GetString()!) : null;
        // ISO 8601, e.g. PT8H8M14S; P0D while the stream is still live.
        TimeSpan? length = item.TryGetProperty("contentDetails", out var cd) && cd.TryGetProperty("duration", out var d)
            ? System.Xml.XmlConvert.ToTimeSpan(d.GetString()!) : null;
        if (length == TimeSpan.Zero) length = null;
        return new LiveStreamInfo(videoId, title, ParseUtc(start.GetString()!), end, length, StartTimeSource.YouTubeApi);
    }

    /// <summary>
    /// Reads <c>liveBroadcastDetails.startTimestamp</c> from the public watch page. This is not an official API:
    /// YouTube can change the page at any time, which is why the Data API is tried first.
    /// </summary>
    private async Task<LiveStreamInfo> FromWatchPageAsync(string videoId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko)");
        request.Headers.TryAddWithoutValidation("Accept-Language", "en");
        // Skips the cookie-consent page served to visitors in some countries.
        request.Headers.TryAddWithoutValidation("Cookie", "CONSENT=YES+");
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"YouTube watch page returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        var html = await response.Content.ReadAsStringAsync(ct);

        var details = LiveBroadcastDetailsRegex().Match(html);
        if (!details.Success)
            throw new InvalidOperationException("The video's public page has no livestream details (was it a livestream, and is it public or unlisted?).");
        var start = StartTimestampRegex().Match(details.Value);
        if (!start.Success)
            throw new InvalidOperationException("The video's public page has no livestream start time (has the stream started?).");

        var titleMatch = TitleMetaRegex().Match(html);
        var title = titleMatch.Success ? System.Net.WebUtility.HtmlDecode(titleMatch.Groups[1].Value) : "";
        var endMatch = EndTimestampRegex().Match(details.Value);
        DateTimeOffset? end = endMatch.Success ? ParseUtc(endMatch.Groups[1].Value) : null;
        // The video's own length is in its videoDetails; related videos have lengthSeconds too.
        var detailsAt = html.IndexOf("\"videoDetails\"", StringComparison.Ordinal);
        var lengthMatch = LengthSecondsRegex().Match(html, Math.Max(detailsAt, 0));
        TimeSpan? length = lengthMatch.Success && long.TryParse(lengthMatch.Groups[1].Value, out var secs) && secs > 0
            ? TimeSpan.FromSeconds(secs) : null;
        return new LiveStreamInfo(videoId, title, ParseUtc(start.Groups[1].Value), end, length, StartTimeSource.PublicWatchPage);
    }

    private static DateTimeOffset ParseUtc(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static string? StripTags(string? s) => s is null ? null : Regex.Replace(s, "<[^>]+>", "");

    [GeneratedRegex("\"liveBroadcastDetails\"\\s*:\\s*\\{[^}]*\\}")]
    private static partial Regex LiveBroadcastDetailsRegex();

    [GeneratedRegex("\"startTimestamp\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex StartTimestampRegex();

    [GeneratedRegex("\"endTimestamp\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex EndTimestampRegex();

    [GeneratedRegex("\"lengthSeconds\"\\s*:\\s*\"(\\d+)\"")]
    private static partial Regex LengthSecondsRegex();

    [GeneratedRegex("<meta\\s+name=\"title\"\\s+content=\"([^\"]*)\"")]
    private static partial Regex TitleMetaRegex();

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
