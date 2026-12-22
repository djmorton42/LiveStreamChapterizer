using System.Net;
using System.Text;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer.Tests;

/// <summary>
/// The YouTube lookups against canned responses (no network). The JSON is shaped like a videos.list reply, and the
/// watch page is a cut-down copy of the parts of a real page the client reads.
/// </summary>
public class YouTubeClientTests
{
    private const string VideoId = "40mnPDa_T3Y";
    private const string VideoUrl = "https://www.youtube.com/watch?v=" + VideoId;

    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-11-08T13:00:54Z");
    private static readonly DateTimeOffset End = DateTimeOffset.Parse("2026-11-08T21:10:17Z");

    private const string ApiReply = """
        {
          "kind": "youtube#videoListResponse",
          "items": [{
            "id": "40mnPDa_T3Y",
            "snippet": { "title": "Ontario Elite Circuit 2 - Cambridge 2026 - Day 2" },
            "contentDetails": { "duration": "PT8H8M14S" },
            "liveStreamingDetails": {
              "actualStartTime": "2026-11-08T13:00:54Z",
              "actualEndTime": "2026-11-08T21:10:17Z",
              "scheduledStartTime": "2026-11-08T12:45:00Z"
            }
          }]
        }
        """;

    private const string StillLiveApiReply = """
        { "items": [{ "snippet": { "title": "Live now" }, "contentDetails": { "duration": "P0D" },
          "liveStreamingDetails": { "actualStartTime": "2026-11-08T13:00:54Z" } }] }
        """;

    private const string BadKeyReply = """
        { "error": { "code": 400, "message": "API key not valid. Please pass a valid API key." } }
        """;

    // A related video's length comes before this video's own details, as on a real page.
    private const string WatchPage = """
        <html><head><meta name="title" content="Ontario Elite Circuit 2 - Cambridge 2026 - Day 2 &amp; more"></head><body>
        <script>var r = {"related":{"lengthSeconds":"600"}};</script>
        <script>var ytInitialPlayerResponse = {"videoDetails":{"videoId":"40mnPDa_T3Y","lengthSeconds":"29294","isLiveContent":true},
        "microformat":{"playerMicroformatRenderer":{"liveBroadcastDetails":{"isLiveNow":false,"startTimestamp":"2026-11-08T13:00:54+00:00","endTimestamp":"2026-11-08T21:10:17+00:00"}}}};</script>
        </body></html>
        """;

    private const string NotLivePage = """
        <html><head><meta name="title" content="A regular video"></head>
        <script>{"videoDetails":{"lengthSeconds":"300"}}</script></html>
        """;

    /// <summary>Answers each request with the reply for its host, and records the requests.</summary>
    private sealed class FakeYouTube(Func<Uri, HttpResponseMessage>? api = null, Func<Uri, HttpResponseMessage>? page = null)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var uri = request.RequestUri!;
            var reply = uri.Host == "www.googleapis.com" ? api : page;
            if (reply is null)
                throw new InvalidOperationException($"Unexpected request to {uri}");
            return Task.FromResult(reply(uri));
        }
    }

    private static Func<Uri, HttpResponseMessage> Reply(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        _ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };

    private static YouTubeClient Client(FakeYouTube fake) => new(new HttpClient(fake));

    // ===== The YouTube Data API =====

    [Fact]
    public async Task Api_gives_start_end_title_and_recording_length()
    {
        var fake = new FakeYouTube(api: Reply(ApiReply));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal(VideoId, info.VideoId);
        Assert.Equal("Ontario Elite Circuit 2 - Cambridge 2026 - Day 2", info.Title);
        Assert.Equal(Start, info.ActualStartUtc);
        Assert.Equal(End, info.ActualEndUtc);
        Assert.Equal(new TimeSpan(8, 8, 14), info.RecordingLength);
        Assert.Equal(StartTimeSource.YouTubeApi, info.Source);
        Assert.Null(info.ApiError);
    }

    [Fact]
    public async Task Api_request_names_the_video_the_parts_and_the_key()
    {
        var fake = new FakeYouTube(api: Reply(ApiReply));

        await Client(fake).GetLiveStreamStartAsync(VideoUrl, "  my key ", TestContext.Current.CancellationToken);

        var query = System.Web.HttpUtility.ParseQueryString(Assert.Single(fake.Requests).RequestUri!.Query);
        Assert.Equal(VideoId, query["id"]);
        Assert.Equal("my key", query["key"]);
        Assert.Equal(["liveStreamingDetails", "snippet", "contentDetails"], query["part"]!.Split(','));
    }

    [Fact]
    public async Task Stream_still_live_has_no_end_and_no_recording_length()
    {
        var fake = new FakeYouTube(api: Reply(StillLiveApiReply));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Null(info.ActualEndUtc);
        Assert.Null(info.RecordingLength);
        Assert.Null(info.LostTime);
    }

    [Fact]
    public void Lost_time_is_live_time_minus_recording_length()
    {
        var info = new LiveStreamInfo(VideoId, "", Start, End, new TimeSpan(8, 8, 14), StartTimeSource.YouTubeApi);

        Assert.Equal(TimeSpan.FromSeconds(69), info.LostTime);
    }

    // ===== Falling back to the public watch page =====

    [Fact]
    public async Task Without_a_key_the_watch_page_is_read_and_the_api_is_not_called()
    {
        var fake = new FakeYouTube(page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "", TestContext.Current.CancellationToken);

        Assert.Equal(StartTimeSource.PublicWatchPage, info.Source);
        Assert.Null(info.ApiError);
        Assert.Equal("www.youtube.com", Assert.Single(fake.Requests).RequestUri!.Host);
    }

    [Fact]
    public async Task Watch_page_gives_start_end_title_and_this_videos_length()
    {
        var fake = new FakeYouTube(page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, null, TestContext.Current.CancellationToken);

        Assert.Equal(Start, info.ActualStartUtc);
        Assert.Equal(End, info.ActualEndUtc);
        Assert.Equal("Ontario Elite Circuit 2 - Cambridge 2026 - Day 2 & more", info.Title);
        Assert.Equal(TimeSpan.FromSeconds(29294), info.RecordingLength);
        Assert.Equal(TimeSpan.FromSeconds(69), info.LostTime);
    }

    [Fact]
    public async Task Failed_api_call_falls_back_to_the_watch_page_and_says_why()
    {
        var fake = new FakeYouTube(api: Reply(BadKeyReply, HttpStatusCode.BadRequest), page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "bad-key", TestContext.Current.CancellationToken);

        Assert.Equal(StartTimeSource.PublicWatchPage, info.Source);
        Assert.Equal(Start, info.ActualStartUtc);
        Assert.Equal("YouTube API error (400): API key not valid. Please pass a valid API key.", info.ApiError);
    }

    [Fact]
    public async Task Unreachable_api_falls_back_to_the_watch_page()
    {
        var fake = new FakeYouTube(api: _ => throw new HttpRequestException("No route to host"), page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal(StartTimeSource.PublicWatchPage, info.Source);
        Assert.Equal("No route to host", info.ApiError);
    }

    [Fact]
    public async Task When_both_fail_the_error_gives_both_reasons()
    {
        var fake = new FakeYouTube(api: Reply("""{ "items": [] }"""), page: Reply(NotLivePage));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken));

        Assert.Contains("YouTube API returned no video with id '40mnPDa_T3Y'", error.Message);
        Assert.Contains("The public watch page did not work either", error.Message);
        Assert.Contains("no livestream details", error.Message);
    }

    [Fact]
    public async Task Video_that_was_not_a_livestream_is_an_error()
    {
        var fake = new FakeYouTube(page: Reply(NotLivePage));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "", TestContext.Current.CancellationToken));

        Assert.Contains("no livestream details", error.Message);
    }

    [Fact]
    public async Task Api_reply_without_live_details_is_reported()
    {
        var fake = new FakeYouTube(api: Reply("""{ "items": [{ "snippet": { "title": "Not live" } }] }"""), page: Reply(NotLivePage));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken));

        Assert.StartsWith("YouTube API: this video was not a livestream.", error.Message);
    }

    [Fact]
    public async Task Link_without_a_video_id_is_rejected_before_any_request()
    {
        var fake = new FakeYouTube();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Client(fake).GetLiveStreamStartAsync("https://example.com/watch", "my-key", TestContext.Current.CancellationToken));
        Assert.Empty(fake.Requests);
    }

    // ===== Video ids =====

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=40mnPDa_T3Y")]
    [InlineData("https://www.youtube.com/watch?v=40mnPDa_T3Y&t=3593s")]
    [InlineData("https://www.youtube.com/watch?feature=share&v=40mnPDa_T3Y")]
    [InlineData("https://m.youtube.com/watch?v=40mnPDa_T3Y")]
    [InlineData("www.youtube.com/watch?v=40mnPDa_T3Y")]
    [InlineData("https://youtu.be/40mnPDa_T3Y")]
    [InlineData("https://youtu.be/40mnPDa_T3Y?t=3593")]
    [InlineData("https://www.youtube.com/live/40mnPDa_T3Y")]
    [InlineData("https://www.youtube.com/live/40mnPDa_T3Y?si=abc")]
    [InlineData("https://www.youtube.com/embed/40mnPDa_T3Y")]
    [InlineData("https://www.youtube.com/shorts/40mnPDa_T3Y")]
    [InlineData("40mnPDa_T3Y")]
    [InlineData("  40mnPDa_T3Y  ")]
    [InlineData("https://www.youtube.com/v/40mnPDa_T3Y")]
    public void Video_id_is_found_in_every_kind_of_youtube_link(string link) =>
        Assert.Equal(VideoId, YouTubeClient.ExtractVideoId(link));

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/watch?v=40mnPDa_T3Y")]
    [InlineData("https://www.youtube.com/watch?v=tooShort")]
    [InlineData("https://www.youtube.com/@channel")]
    [InlineData("not a link")]
    [InlineData("https://youtu.be/")]
    [InlineData("https://www.youtube.com/live")]
    [InlineData("https://www.youtube.com/c/40mnPDa_T3Y")]
    public void Link_without_a_video_id_gives_none(string link) =>
        Assert.Null(YouTubeClient.ExtractVideoId(link));

    // ===== Edge cases found by mutation testing =====

    [Fact]
    public async Task Link_error_names_the_link()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            Client(new FakeYouTube()).GetLiveStreamStartAsync("https://example.com/watch", null, TestContext.Current.CancellationToken));

        Assert.Equal("Could not find a YouTube video id in 'https://example.com/watch'.", error.Message);
    }

    [Fact]
    public async Task Watch_page_request_looks_like_an_english_browser_past_the_consent_page()
    {
        var fake = new FakeYouTube(page: Reply(WatchPage));

        await Client(fake).GetLiveStreamStartAsync(VideoUrl, null, TestContext.Current.CancellationToken);

        var headers = Assert.Single(fake.Requests).Headers;
        Assert.StartsWith("Mozilla/5.0", string.Join(" ", headers.GetValues("User-Agent")));
        Assert.Equal(["en"], headers.GetValues("Accept-Language"));
        Assert.Equal(["CONSENT=YES+"], headers.GetValues("Cookie"));
    }

    [Fact]
    public async Task Watch_page_error_without_a_key_is_the_pages_own_message()
    {
        var fake = new FakeYouTube(page: Reply(NotLivePage));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, null, TestContext.Current.CancellationToken));

        Assert.Equal("The video's public page has no livestream details (was it a livestream, and is it public or unlisted?).", error.Message);
    }

    [Fact]
    public async Task Watch_page_http_error_is_reported()
    {
        var fake = new FakeYouTube(page: Reply("", HttpStatusCode.NotFound));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, null, TestContext.Current.CancellationToken));

        Assert.Equal("YouTube watch page returned 404 Not Found.", error.Message);
    }

    [Fact]
    public async Task Stream_that_has_not_started_is_reported_by_both_the_api_and_the_page()
    {
        var api = """{ "items": [{ "liveStreamingDetails": { "scheduledStartTime": "2026-11-08T12:45:00Z" } }] }""";
        var page = """<script>{"liveBroadcastDetails":{"isLiveNow":false}}</script>""";
        var fake = new FakeYouTube(api: Reply(api), page: Reply(page));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken));

        Assert.Equal("YouTube API: the livestream has no actual start time yet (has it started?). " +
                     "The public watch page did not work either: " +
                     "The video's public page has no livestream start time (has the stream started?).", error.Message);
    }

    [Fact]
    public async Task Api_reply_without_a_title_gives_an_empty_title()
    {
        var api = """{ "items": [{ "liveStreamingDetails": { "actualStartTime": "2026-11-08T13:00:54Z" } }] }""";
        var fake = new FakeYouTube(api: Reply(api));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal("", info.Title);
        Assert.Equal(Start, info.ActualStartUtc);
    }

    [Fact]
    public async Task Api_error_message_has_its_html_links_removed()
    {
        var reply = """{ "error": { "message": "Access denied. <a href=\"https://console.cloud.google.com\">Enable the API</a> first." } }""";
        var fake = new FakeYouTube(api: Reply(reply, HttpStatusCode.Forbidden), page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal("YouTube API error (403): Access denied. Enable the API first.", info.ApiError);
    }

    [Fact]
    public async Task Api_error_without_a_message_gives_the_http_reason()
    {
        var fake = new FakeYouTube(api: Reply("{}", HttpStatusCode.BadRequest), page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal("YouTube API error (400): Bad Request", info.ApiError);
    }

    [Fact]
    public async Task Api_reply_with_a_null_title_gives_an_empty_title()
    {
        var api = """{ "items": [{ "snippet": { "title": null }, "liveStreamingDetails": { "actualStartTime": "2026-11-08T13:00:54Z" } }] }""";

        var info = await Client(new FakeYouTube(api: Reply(api))).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal("", info.Title);
    }

    [Fact]
    public async Task Live_page_without_title_end_or_length_gives_just_the_start_in_utc()
    {
        // While live, the page has no end time and a length of 0; its times carry YouTube's Pacific offset.
        var page = """<script>{"videoDetails":{"lengthSeconds":"0"},"liveBroadcastDetails":{"isLiveNow":true,"startTimestamp":"2026-11-08T05:00:54-08:00"}}</script>""";
        var fake = new FakeYouTube(page: Reply(page));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, null, TestContext.Current.CancellationToken);

        Assert.Equal("", info.Title);
        Assert.Null(info.ActualEndUtc);
        Assert.Null(info.RecordingLength);
        Assert.Equal(Start, info.ActualStartUtc);
        Assert.Equal(TimeSpan.Zero, info.ActualStartUtc.Offset);
    }

    [Fact]
    public async Task Api_timeout_falls_back_to_the_watch_page()
    {
        // HttpClient reports its own timeout as a cancellation, though the caller did not cancel.
        var fake = new FakeYouTube(api: _ => throw new TaskCanceledException("The request timed out."), page: Reply(WatchPage));

        var info = await Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken);

        Assert.Equal(StartTimeSource.PublicWatchPage, info.Source);
        Assert.Equal("The request timed out.", info.ApiError);
    }

    [Fact]
    public async Task Cancelling_during_the_api_call_stops_without_reading_the_page()
    {
        using var cts = new CancellationTokenSource();
        var fake = new FakeYouTube(
            api: _ => { cts.Cancel(); throw new TaskCanceledException("Cancelled.", null, cts.Token); },
            page: Reply(WatchPage));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", cts.Token));
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task Page_timeout_after_an_api_failure_gives_both_reasons()
    {
        var fake = new FakeYouTube(
            api: _ => throw new HttpRequestException("No route to host"),
            page: _ => throw new TaskCanceledException("The request timed out."));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", TestContext.Current.CancellationToken));

        Assert.Equal("No route to host The public watch page did not work either: The request timed out.", error.Message);
    }

    [Fact]
    public async Task Cancelling_while_reading_the_page_after_an_api_failure_is_a_cancellation_not_an_error()
    {
        using var cts = new CancellationTokenSource();
        var fake = new FakeYouTube(
            api: _ => throw new HttpRequestException("No route to host"),
            page: _ => { cts.Cancel(); throw new TaskCanceledException("Cancelled.", null, cts.Token); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(fake).GetLiveStreamStartAsync(VideoUrl, "my-key", cts.Token));
    }
}
