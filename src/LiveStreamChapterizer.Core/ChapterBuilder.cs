using System.Text;

namespace LiveStreamChapterizer.Core;

public sealed record Chapter(TimeSpan Offset, string Title);

public sealed class ChapterOptions
{
    /// <summary>Time zone the photo-finish computer's clock was in (i.e. where the meet was held).</summary>
    public TimeZoneInfo MeetTimeZone { get; init; } = TimeZoneInfo.Local;

    /// <summary>Start each chapter this long before the starting gun.</summary>
    public TimeSpan LeadIn { get; init; } = TimeSpan.Zero;

    /// <summary>Title of the 0:00 chapter YouTube requires when the first race starts later.</summary>
    public string IntroTitle { get; init; } = "Stream start";
}

public sealed class ChapterResult
{
    public List<Chapter> Chapters { get; } = [];
    public List<string> Warnings { get; } = [];
}

public static class ChapterBuilder
{
    // YouTube ignores chapter lists with fewer than 3 chapters or chapters shorter than 10 seconds.
    private const int MinChapters = 3;
    private static readonly TimeSpan MinChapterLength = TimeSpan.FromSeconds(10);

    public static ChapterResult Build(DateTimeOffset streamStartUtc, IEnumerable<RaceStart> races, ChapterOptions options)
    {
        var result = new ChapterResult();
        var tz = options.MeetTimeZone;

        // The .lif files only hold a time of day; take the date from the stream start in the meet's time zone.
        var streamStartLocal = TimeZoneInfo.ConvertTime(streamStartUtc, tz);
        var meetDate = streamStartLocal.Date;

        var raceChapters = new List<Chapter>();
        foreach (var race in races)
        {
            var localStart = DateTime.SpecifyKind(meetDate + race.StartTimeOfDay, DateTimeKind.Unspecified);
            var raceUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, tz));
            var offset = raceUtc - streamStartUtc - options.LeadIn;

            // Heats share an event name, so the race number (e.g. "26A") keeps the titles distinct.
            var title = race.RaceId.Length > 0 ? $"{race.RaceId} {race.EventName}" : race.EventName;

            if (raceUtc < streamStartUtc)
            {
                result.Warnings.Add($"Skipped {race.RaceId} ({race.StartTimeOfDay:hh\\:mm\\:ss}): started before the stream went live.");
                continue;
            }
            raceChapters.Add(new Chapter(offset < TimeSpan.Zero ? TimeSpan.Zero : offset, title));
        }

        raceChapters.Sort((a, b) => a.Offset.CompareTo(b.Offset));

        // A race starting within the first few seconds becomes the 0:00 chapter itself.
        if (raceChapters.Count > 0 && raceChapters[0].Offset < MinChapterLength)
            raceChapters[0] = raceChapters[0] with { Offset = TimeSpan.Zero };

        if (raceChapters.Count == 0 || raceChapters[0].Offset > TimeSpan.Zero)
            result.Chapters.Add(new Chapter(TimeSpan.Zero, options.IntroTitle));
        result.Chapters.AddRange(raceChapters);

        for (var i = 1; i < result.Chapters.Count; i++)
        {
            var gap = result.Chapters[i].Offset - result.Chapters[i - 1].Offset;
            if (gap < MinChapterLength)
                result.Warnings.Add($"'{result.Chapters[i - 1].Title}' is only {gap.TotalSeconds:0}s long; YouTube requires chapters of at least 10s.");
        }
        if (result.Chapters.Count < MinChapters)
            result.Warnings.Add($"Only {result.Chapters.Count} chapter(s); YouTube needs at least {MinChapters} to show chapters.");

        return result;
    }

    public static string Format(IEnumerable<Chapter> chapters)
    {
        var sb = new StringBuilder();
        foreach (var c in chapters)
            sb.Append(FormatOffset(c.Offset)).Append(' ').AppendLine(c.Title);
        return sb.ToString();
    }

    /// <summary>One line per chapter: its offset, title and a link that opens the video at that point.</summary>
    public static string FormatLinks(IEnumerable<Chapter> chapters, string videoId)
    {
        var sb = new StringBuilder();
        foreach (var c in chapters)
            sb.Append(FormatOffset(c.Offset)).Append(' ').Append(c.Title).Append(' ').AppendLine(ChapterLink(videoId, c.Offset));
        return sb.ToString();
    }

    public static string ChapterLink(string videoId, TimeSpan offset) =>
        $"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}&t={(long)Math.Floor(offset.TotalSeconds)}s";

    /// <summary>The links file sits next to the chapter file: chapters.txt → chapters-links.txt.</summary>
    public static string LinksFilePath(string chapterFile)
    {
        var dir = Path.GetDirectoryName(chapterFile) ?? "";
        var name = Path.GetFileNameWithoutExtension(chapterFile) + "-links";
        var ext = Path.GetExtension(chapterFile);
        return Path.Combine(dir, name + (ext.Length > 0 ? ext : ".txt"));
    }

    public static string FormatOffset(TimeSpan t)
    {
        var whole = TimeSpan.FromSeconds(Math.Floor(t.TotalSeconds));
        return whole.TotalHours >= 1
            ? $"{(int)whole.TotalHours}:{whole.Minutes:00}:{whole.Seconds:00}"
            : $"{whole.Minutes}:{whole.Seconds:00}";
    }
}
