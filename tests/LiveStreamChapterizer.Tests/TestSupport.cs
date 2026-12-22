using System.Globalization;
using System.Text;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer.Tests;

/// <summary>An empty temp folder, deleted on dispose.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("LiveStreamChapterizerTests-").FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>
/// Runs with the invariant culture until disposed. Messages format dates and numbers with the current culture,
/// so a test that compares message text sets one.
/// </summary>
internal sealed class InvariantCultureScope : IDisposable
{
    private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

    public InvariantCultureScope() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public void Dispose() => CultureInfo.CurrentCulture = _previous;
}

/// <summary>
/// A meet day modelled on Cambridge Elite 2, Day 2 (8 November 2026, Eastern Standard Time): the stream went live at
/// 08:00:54 and ended at 16:10:17. Tests use fixed times and an explicit time zone so they do not depend on the
/// computer they run on.
/// </summary>
internal static class Meet
{
    public static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    public static readonly DateTimeOffset StreamStart = DateTimeOffset.Parse("2026-11-08T13:00:54Z");
    public static readonly DateTimeOffset StreamEnd = DateTimeOffset.Parse("2026-11-08T21:10:17Z");

    public static readonly DateOnly Day2 = new(2026, 11, 8);
    public static readonly DateOnly Day1 = new(2026, 11, 7);

    public static ChapterOptions Options(int leadInSeconds = 0, params TimingCorrection[] corrections) => new()
    {
        MeetTimeZone = Toronto,
        LeadIn = TimeSpan.FromSeconds(leadInSeconds),
        Corrections = corrections,
    };

    /// <summary>A race that started at <paramref name="start"/> (local time of day) and whose file was saved two minutes later on <paramref name="day"/>.</summary>
    public static RaceStart Race(string raceId, string start, DateOnly? day = null, string? eventName = null)
    {
        var time = TimeSpan.Parse(start);
        var saved = (day ?? Day2).ToDateTime(TimeOnly.MinValue) + time + TimeSpan.FromMinutes(2);
        return Race(raceId, time, saved, eventName);
    }

    public static RaceStart Race(string raceId, TimeSpan start, DateTime savedLocal, string? eventName = null) =>
        new(raceId, eventName ?? $"Event {raceId}", start, $"{raceId}-1-01.lif",
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(savedLocal, DateTimeKind.Unspecified), Toronto));
}

internal static class Lif
{
    /// <summary>Writes a .lif file whose header line is <paramref name="header"/>, followed by one result line.</summary>
    public static string Write(string folder, string fileName, string header, Encoding? encoding = null, DateTime? savedUtc = null)
    {
        var path = Path.Combine(folder, fileName);
        var body = header + "\r\n" + "1,1346,6,Park,Elena,Newmarket,2:36.038,,2:36.038,,\"11.763 (11.763)\",9:00:47.014,,,,2:36.038,2:36.038,\r\n";
        File.WriteAllText(path, body, encoding ?? new UTF8Encoding(false));
        if (savedUtc is { } saved)
            File.SetLastWriteTimeUtc(path, saved);
        return path;
    }

    public static string Header(string raceId, string eventName, string start) =>
        $"{raceId},1,1,{eventName},,,,,,,{start}";
}
