using System.Globalization;
using System.Text;

namespace LiveStreamChapterizer.Core;

/// <summary>A single race start read from the header line of a .lif photo-finish file.</summary>
/// <param name="StartTimeOfDay">The start time of day; .lif files have no date.</param>
/// <param name="FileWrittenUtc">When the file was last saved. FinishLynx saves it just after the race, so this gives the race's date.</param>
public sealed record RaceStart(string RaceId, string EventName, TimeSpan StartTimeOfDay, string SourceFile, DateTime FileWrittenUtc);

public static class LifReader
{
    // Header line layout: event/race id, round, heat, event name, ..., start time of day (field 10).
    private const int RaceIdField = 0;
    private const int EventNameField = 3;
    private const int StartTimeField = 10;

    /// <summary>Reads every .lif file in the folder. Files without a usable start time are reported in <paramref name="skipped"/>.</summary>
    public static List<RaceStart> ReadFolder(string folder, List<string> skipped)
    {
        var races = new List<RaceStart>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.lif").Order(StringComparer.OrdinalIgnoreCase))
        {
            var race = TryRead(file, out var reason);
            if (race is null)
                skipped.Add($"{Path.GetFileName(file)}: {reason}");
            else
                races.Add(race);
        }
        return races;
    }

    public static RaceStart? TryRead(string file, out string reason)
    {
        var header = ReadFirstLine(file);
        if (string.IsNullOrWhiteSpace(header))
        {
            reason = "file is empty";
            return null;
        }

        var fields = SplitCsv(header);
        if (fields.Count <= StartTimeField)
        {
            reason = "header line has too few fields";
            return null;
        }

        var startText = fields[StartTimeField].Trim();
        if (!TimeSpan.TryParse(startText, CultureInfo.InvariantCulture, out var start))
        {
            reason = startText.Length == 0 ? "no start time recorded" : $"unreadable start time '{startText}'";
            return null;
        }

        reason = "";
        return new RaceStart(fields[RaceIdField].Trim(), fields[EventNameField].Trim(), start, file, File.GetLastWriteTimeUtc(file));
    }

    private static string? ReadFirstLine(string file)
    {
        var bytes = File.ReadAllBytes(file);
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // FinishLynx files from Windows machines are often in the ANSI code page.
            text = Encoding.Latin1.GetString(bytes);
        }
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        return reader.ReadLine();
    }

    internal static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else current.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        fields.Add(current.ToString());
        return fields;
    }
}
