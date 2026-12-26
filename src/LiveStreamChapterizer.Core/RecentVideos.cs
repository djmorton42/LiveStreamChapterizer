using System.Globalization;

namespace LiveStreamChapterizer.Core;

/// <summary>A video worked on before: what the app needs to open it again.</summary>
public sealed class RecentVideo
{
    public string VideoId { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>The stream's times as YouTube reported them. Null for entries from before these were saved.</summary>
    public DateTimeOffset? WentLiveUtc { get; set; }
    public DateTimeOffset? EndedUtc { get; set; }
    public double? RecordingLengthSeconds { get; set; }

    public string ResultsFolder { get; set; } = "";
    public string TimeZoneId { get; set; } = "";
    public int LeadInSeconds { get; set; }
    public DateTimeOffset LastUsedUtc { get; set; }

    /// <summary>
    /// The stream as it was looked up, if it had ended then. YouTube does not change an ended stream's times, so
    /// opening the video again needs no lookup. Null while the stream was still live, or if it was never looked up.
    /// </summary>
    public LiveStreamInfo? SavedStream() =>
        WentLiveUtc is { } start && EndedUtc is { } end
            ? new LiveStreamInfo(VideoId, Title, start, end,
                RecordingLengthSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null, StartTimeSource.Saved)
            : null;

    /// <summary>The day the stream went live, in the meet's time zone, e.g. "Sun 8 Nov 2026"; empty if unknown.</summary>
    public string WentLiveDay()
    {
        if (WentLiveUtc is not { } start)
            return "";
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out var tz) ? tz : TimeZoneInfo.Local;
        return TimeZoneInfo.ConvertTime(start, zone).ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture);
    }

    /// <summary>The results folder's own name, e.g. "Day 2".</summary>
    public string FolderName() => Path.GetFileName(ResultsFolder.TrimEnd('/', '\\'));

    /// <summary>True if every word of <paramref name="filter"/> is in the title, video id, folder or date.</summary>
    public bool Matches(string? filter)
    {
        var haystack = string.Join(" ", Title, VideoId, ResultsFolder, WentLiveDay(),
            WentLiveUtc is { } start ? start.ToString("MMMM", CultureInfo.CurrentCulture) : "");
        return (filter ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => haystack.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }
}

/// <summary>The list of recent videos. Entries stay until they are removed.</summary>
public static class RecentVideoList
{
    /// <summary>
    /// Adds the video, or updates it if it is already in the list, and marks it as just used. A null
    /// <paramref name="resultsFolder"/> keeps the folder already remembered: pass null when the folder had no races in
    /// the stream, so a wrong folder doesn't replace the right one.
    /// </summary>
    public static RecentVideo Record(List<RecentVideo> list, LiveStreamInfo stream, string? resultsFolder, string timeZoneId,
        int leadInSeconds, DateTimeOffset now)
    {
        var entry = Find(list, stream.VideoId);
        if (entry is null)
        {
            entry = new RecentVideo { VideoId = stream.VideoId };
            list.Add(entry);
        }
        if (stream.Title.Length > 0)
            entry.Title = stream.Title;
        entry.WentLiveUtc = stream.ActualStartUtc;
        entry.EndedUtc = stream.ActualEndUtc;
        entry.RecordingLengthSeconds = stream.RecordingLength?.TotalSeconds;
        if (resultsFolder is not null)
            entry.ResultsFolder = resultsFolder;
        entry.TimeZoneId = timeZoneId;
        entry.LeadInSeconds = leadInSeconds;
        entry.LastUsedUtc = now;
        return entry;
    }

    public static RecentVideo? Find(IEnumerable<RecentVideo> list, string videoId) =>
        list.FirstOrDefault(v => string.Equals(v.VideoId, videoId, StringComparison.Ordinal));

    /// <summary>The entries that match <paramref name="filter"/>, most recently used first.</summary>
    public static List<RecentVideo> Newest(IEnumerable<RecentVideo> list, string? filter = null) =>
        list.Where(v => v.Matches(filter)).OrderByDescending(v => v.LastUsedUtc).ToList();

    /// <summary>
    /// Adds an entry for each video that has saved corrections but no entry: corrections were saved before the list
    /// existed. The entry has only the id until the video is next opened.
    /// </summary>
    public static void AddMissing(List<RecentVideo> list, IEnumerable<string> videoIds)
    {
        foreach (var id in videoIds)
            if (Find(list, id) is null)
                list.Add(new RecentVideo { VideoId = id });
    }
}
