using System.Text;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer.Tests;

public class LifReaderTests
{
    [Fact]
    public void Reads_race_number_event_name_start_time_and_save_time()
    {
        using var folder = new TempFolder();
        var saved = new DateTime(2026, 11, 8, 14, 3, 0, DateTimeKind.Utc);
        var path = Lif.Write(folder.Path, "26A-1-01.lif", "26A,1,1,Open Women A 1500m Heat (2 + 4),,,,,,,9:00:47.0140", savedUtc: saved);

        var race = LifReader.TryRead(path, out var reason);

        Assert.NotNull(race);
        Assert.Equal("", reason);
        Assert.Equal("26A", race.RaceId);
        Assert.Equal("Open Women A 1500m Heat (2 + 4)", race.EventName);
        Assert.Equal(new TimeSpan(0, 9, 0, 47, 14), race.StartTimeOfDay);
        Assert.Equal(path, race.SourceFile);
        Assert.Equal(saved, race.FileWrittenUtc);
    }

    [Fact]
    public void Event_name_in_quotes_keeps_its_comma()
    {
        using var folder = new TempFolder();
        var path = Lif.Write(folder.Path, "36A-1-01.lif", "36A,1,1,\"Age 14+ Mixed Gender, 500 No Pts 111M Final\",,,,,,,12:41:07.0430");

        var race = LifReader.TryRead(path, out _);

        Assert.NotNull(race);
        Assert.Equal("Age 14+ Mixed Gender, 500 No Pts 111M Final", race.EventName);
        Assert.Equal(TimeSpan.Parse("12:41:07.043"), race.StartTimeOfDay);
    }

    [Fact]
    public void Afternoon_start_time_with_two_digit_hour()
    {
        using var folder = new TempFolder();
        var path = Lif.Write(folder.Path, "39E-1-01.lif", Lif.Header("39E", "3000m Combined Relay", "16:02:25.3685"));

        Assert.Equal(TimeSpan.Parse("16:02:25.3685"), LifReader.TryRead(path, out _)!.StartTimeOfDay);
    }

    [Fact]
    public void Windows_1252_event_name_is_read()
    {
        using var folder = new TempFolder();
        var path = Lif.Write(folder.Path, "5A-1-01.lif", Lif.Header("5A", "Épreuve 500 m", "9:00:00"), Encoding.Latin1);

        Assert.Equal("Épreuve 500 m", LifReader.TryRead(path, out _)!.EventName);
    }

    [Fact]
    public void Utf8_byte_order_mark_is_not_part_of_the_race_number()
    {
        using var folder = new TempFolder();
        var path = Lif.Write(folder.Path, "5A-1-01.lif", Lif.Header("5A", "Final", "9:00:00"), new UTF8Encoding(true));

        Assert.Equal("5A", LifReader.TryRead(path, out _)!.RaceId);
    }

    [Theory]
    [InlineData("5A,1,1,Final,,,,,,,", "no start time recorded")]
    [InlineData("5A,1,1,Final,,,,,,,not a time", "unreadable start time 'not a time'")]
    [InlineData("5A,1,1,Final", "header line has too few fields")]
    [InlineData("5A,1,1,Final,,,,,,", "header line has too few fields")]
    public void Race_without_a_usable_start_time_is_skipped_with_a_reason(string header, string expectedReason)
    {
        using var folder = new TempFolder();
        var path = Lif.Write(folder.Path, "5A-1-01.lif", header);

        Assert.Null(LifReader.TryRead(path, out var reason));
        Assert.Equal(expectedReason, reason);
    }

    [Fact]
    public void Empty_file_is_skipped()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "5A-1-01.lif");
        File.WriteAllText(path, "");

        Assert.Null(LifReader.TryRead(path, out var reason));
        Assert.Equal("file is empty", reason);
    }

    [Fact]
    public void Folder_reads_only_lif_files_and_reports_skipped_ones()
    {
        using var folder = new TempFolder();
        Lif.Write(folder.Path, "27A-1-01.lif", Lif.Header("27A", "Heat", "9:15:25.4703"));
        Lif.Write(folder.Path, "26A-1-01.lif", Lif.Header("26A", "Heat", "9:00:47.0140"));
        Lif.Write(folder.Path, "26B-1-01.lif", "26B,1,1,Heat,,,,,,,");
        File.WriteAllText(Path.Combine(folder.Path, "3000m Combined Relay (39A-1-1).evn"), "not a lif");
        File.WriteAllText(Path.Combine(folder.Path, "Lynx.evt"), "not a lif");

        var skipped = new List<string>();
        var races = LifReader.ReadFolder(folder.Path, skipped);

        Assert.Equal(["26A", "27A"], races.Select(r => r.RaceId));
        Assert.Equal(["26B-1-01.lif: no start time recorded"], skipped);
    }

    [Theory]
    [InlineData("a,b,c", new[] { "a", "b", "c" })]
    [InlineData("a,,c,", new[] { "a", "", "c", "" })]
    [InlineData("\"x, y\",z", new[] { "x, y", "z" })]
    [InlineData("\"say \"\"hi\"\"\",z", new[] { "say \"hi\"", "z" })]
    [InlineData("\"a\"\",b\",c", new[] { "a\",b", "c" })]
    [InlineData("x,\"end\"", new[] { "x", "end" })]
    [InlineData("\"\"\"x\"\"\"", new[] { "\"x\"" })]
    public void Csv_fields_are_split_with_quotes(string line, string[] expected) =>
        Assert.Equal(expected, LifReader.SplitCsv(line));
}
