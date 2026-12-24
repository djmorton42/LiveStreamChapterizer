using System.Text;

namespace LiveStreamChapterizer.Core;

public sealed record Chapter(TimeSpan Offset, string Title);

/// <summary>
/// Where the starting gun of a race actually is in the video. Time lost from the recording (a stream dropout and
/// reconnect) puts every later race later in real time than in the video; a correction shifts this race and every
/// later one by the difference, until the next correction.
/// </summary>
public sealed record TimingCorrection(string RaceId, TimeSpan GunInVideo);

/// <summary>A race that became a chapter.</summary>
/// <param name="PredictedGun">Where the gun would be in the video if no time were lost: race start minus stream start.</param>
/// <param name="Shift">The correction applied (negative when the recording lost time before this race).</param>
public sealed record PlacedRace(string RaceId, string Title, DateTimeOffset StartUtc, TimeSpan PredictedGun, TimeSpan Shift)
{
    public TimeSpan GunInVideo => PredictedGun + Shift;
}

public sealed class ChapterOptions
{
    /// <summary>Time zone the photo-finish computer's clock was in (i.e. where the meet was held).</summary>
    public TimeZoneInfo MeetTimeZone { get; init; } = TimeZoneInfo.Local;

    /// <summary>Start each chapter this long before the starting gun.</summary>
    public TimeSpan LeadIn { get; init; } = TimeSpan.Zero;

    public IReadOnlyList<TimingCorrection> Corrections { get; init; } = [];

    /// <summary>Title of the 0:00 chapter YouTube requires when the first race starts later.</summary>
    public string IntroTitle { get; init; } = "Stream start";
}

public sealed class ChapterResult
{
    public List<Chapter> Chapters { get; } = [];
    public List<string> Warnings { get; } = [];

    /// <summary>The races that became chapters, in start order.</summary>
    public List<PlacedRace> Races { get; } = [];
}

public static class ChapterBuilder
{
    // YouTube ignores chapter lists with fewer than 3 chapters or chapters shorter than 10 seconds.
    private const int MinChapters = 3;
    private static readonly TimeSpan MinChapterLength = TimeSpan.FromSeconds(10);

    /// <summary>A race file saved more than this long before the start time it holds is taken to be from the previous day.</summary>
    private static readonly TimeSpan SaveTolerance = TimeSpan.FromHours(1);
    private const int MaxListedIgnoredRaces = 20;

    /// <param name="streamEndUtc">When the stream ended, or null if it is still live. Races outside the stream are ignored.</param>
    public static ChapterResult Build(DateTimeOffset streamStartUtc, DateTimeOffset? streamEndUtc, IEnumerable<RaceStart> races, ChapterOptions options)
    {
        var result = new ChapterResult();
        var tz = options.MeetTimeZone;

        var included = new List<(RaceStart Race, DateTimeOffset StartUtc)>();
        var ignored = new List<RaceStart>();
        foreach (var race in races)
        {
            var raceUtc = RaceStartUtc(race, tz);
            if (raceUtc < streamStartUtc || raceUtc > streamEndUtc)
                ignored.Add(race);
            else
                included.Add((race, raceUtc));
        }
        included.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));

        // Each correction applies from its race on, until the next one.
        var steps = new List<(DateTimeOffset FromUtc, TimeSpan Shift)>();
        var corrected = new HashSet<int>();
        foreach (var correction in options.Corrections)
        {
            var match = included.FindIndex(r => string.Equals(r.Race.RaceId, correction.RaceId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match < 0)
            {
                result.Warnings.Add($"Timing correction for race {correction.RaceId} ignored: no such race in this stream.");
                continue;
            }
            if (!corrected.Add(match))
            {
                result.Warnings.Add($"Race {correction.RaceId} has more than one timing correction; only the first is used.");
                continue;
            }
            var (_, startUtc) = included[match];
            steps.Add((startUtc, correction.GunInVideo - (startUtc - streamStartUtc)));
        }
        steps.Sort((a, b) => a.FromUtc.CompareTo(b.FromUtc));

        var raceChapters = new List<Chapter>();
        foreach (var (race, raceUtc) in included)
        {
            var shift = steps.LastOrDefault(s => s.FromUtc <= raceUtc).Shift;
            // Heats share an event name, so the race number (e.g. "26A") keeps the titles distinct.
            var title = race.RaceId.Length > 0 ? $"{race.RaceId} {race.EventName}" : race.EventName;
            var placed = new PlacedRace(race.RaceId, title, raceUtc, raceUtc - streamStartUtc, shift);
            result.Races.Add(placed);

            var offset = placed.GunInVideo - options.LeadIn;
            raceChapters.Add(new Chapter(offset < TimeSpan.Zero ? TimeSpan.Zero : offset, title));
        }

        if (ignored.Count > 0)
        {
            var start = TimeZoneInfo.ConvertTime(streamStartUtc, tz);
            var window = streamEndUtc is { } endUtc
                ? $"{start:ddd d MMM HH:mm} to {TimeZoneInfo.ConvertTime(endUtc, tz):ddd d MMM HH:mm}"
                : $"from {start:ddd d MMM HH:mm}";
            var ids = ignored.Select(r => r.RaceId).Take(MaxListedIgnoredRaces).ToList();
            var more = ignored.Count > ids.Count ? $" and {ignored.Count - ids.Count} more" : "";
            result.Warnings.Add($"Ignored {ignored.Count} race(s) that did not start during the livestream ({window}): {string.Join(", ", ids)}{more}.");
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

    /// <summary>
    /// When the race started. A .lif file holds only a time of day, so the date is the day the file was saved, in the
    /// meet's time zone: FinishLynx saves it just after the race. A start time well after the save time means the race
    /// ran just before midnight and the file was saved the next day.
    /// </summary>
    public static DateTimeOffset RaceStartUtc(RaceStart race, TimeZoneInfo tz)
    {
        var saved = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(race.FileWrittenUtc, DateTimeKind.Utc), tz);
        var local = saved.Date + race.StartTimeOfDay;
        if (local > saved + SaveTolerance)
            local = local.AddDays(-1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz));
    }

    /// <summary>The most characters YouTube allows in a video description, where the chapter list goes.</summary>
    public const int YouTubeDescriptionLimit = 5000;

    /// <summary>Warn when the list leaves less room than this for the rest of the description.</summary>
    public const int DescriptionNearLimit = 4500;

    /// <summary>The length the chapter list takes in a description: line breaks count as one character.</summary>
    public static int DescriptionLength(string chapterText) =>
        new System.Globalization.StringInfo(chapterText.Replace("\r\n", "\n").TrimEnd()).LengthInTextElements;

    /// <summary>Problems YouTube would have with the chapter list as (part of) a video description.</summary>
    public static List<string> DescriptionWarnings(string chapterText)
    {
        var warnings = new List<string>();
        var length = DescriptionLength(chapterText);
        if (length > YouTubeDescriptionLimit)
            warnings.Add($"The chapter list is {length:N0} characters; YouTube descriptions are limited to {YouTubeDescriptionLimit:N0}. Shorten it before pasting.");
        else if (length > DescriptionNearLimit)
            warnings.Add($"The chapter list is {length:N0} characters, leaving only {YouTubeDescriptionLimit - length:N0} of YouTube's {YouTubeDescriptionLimit:N0} for the rest of the description.");
        if (chapterText.IndexOfAny(['<', '>']) >= 0)
            warnings.Add("A chapter title contains < or >, which YouTube does not allow in descriptions.");
        return warnings;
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

    /// <summary>
    /// Reads a time in the video: "1:23:45", "23:45" or "45" (seconds), or a YouTube link with a t parameter, such as
    /// one from "Copy video URL at current time" (t=5025, t=5025s or t=1h23m45s).
    /// </summary>
    public static bool TryParseVideoTime(string? text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        if (text.Contains("youtu", StringComparison.OrdinalIgnoreCase) || text.Contains("t=", StringComparison.Ordinal))
        {
            var t = System.Text.RegularExpressions.Regex.Match(text, @"[?&#]t=(?:(\d+)h)?(?:(\d+)m)?(?:(\d+)s?)?(?:&|$)");
            if (!t.Success || !(t.Groups[1].Success || t.Groups[2].Success || t.Groups[3].Success))
                return false;
            int Part(int i) => t.Groups[i].Success ? int.Parse(t.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            time = new TimeSpan(Part(1), Part(2), Part(3));
            return true;
        }

        var parts = text.Split(':');
        if (parts.Length > 3)
            return false;
        double total = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var value))
                return false;
            total = total * 60 + value;
        }
        time = TimeSpan.FromSeconds(total);
        return true;
    }

    public static string FormatShift(TimeSpan shift)
    {
        var seconds = (int)Math.Round(shift.TotalSeconds);
        return seconds switch
        {
            0 => "0 s",
            > 0 => $"+{seconds} s",
            _ => $"−{-seconds} s",
        };
    }

    public static string FormatOffset(TimeSpan t)
    {
        var whole = TimeSpan.FromSeconds(Math.Floor(t.TotalSeconds));
        return whole.TotalHours >= 1
            ? $"{(int)whole.TotalHours}:{whole.Minutes:00}:{whole.Seconds:00}"
            : $"{whole.Minutes}:{whole.Seconds:00}";
    }
}
