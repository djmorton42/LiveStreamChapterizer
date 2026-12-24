using LiveStreamChapterizer.Core;
using static LiveStreamChapterizer.Tests.Meet;

namespace LiveStreamChapterizer.Tests;

public class ChapterBuilderTests
{
    private static ChapterResult Build(IEnumerable<RaceStart> races, ChapterOptions? options = null, DateTimeOffset? end = null) =>
        ChapterBuilder.Build(StreamStart, end ?? StreamEnd, races, options ?? Options());

    private static string[] Lines(ChapterResult result) =>
        ChapterBuilder.Format(result.Chapters).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Chapters_are_race_start_minus_stream_start_titled_with_race_number_and_event()
    {
        var result = Build([
            Race("26A", "9:00:47.0140", eventName: "Open Women A 1500m Heat (2 + 4)"),
            Race("26B", "9:06:43.2543", eventName: "Open Women A 1500m Heat (2 + 4)"),
            Race("39E", "16:02:25.3685", eventName: "3000m Combined Relay"),
        ]);

        Assert.Equal([
            "0:00 Stream start",
            "59:53 26A Open Women A 1500m Heat (2 + 4)",
            "1:05:49 26B Open Women A 1500m Heat (2 + 4)",
            "8:01:31 39E 3000m Combined Relay",
        ], Lines(result));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Chapters_are_in_start_order_whatever_the_file_order()
    {
        var result = Build([Race("28A", "9:31:14"), Race("26A", "9:00:47"), Race("27A", "9:15:25")]);

        Assert.Equal(["26A", "27A", "28A"], result.Races.Select(r => r.RaceId));
        Assert.Equal(["Stream start", "26A Event 26A", "27A Event 27A", "28A Event 28A"], result.Chapters.Select(c => c.Title));
    }

    [Fact]
    public void Race_without_a_race_number_is_titled_with_the_event_only()
    {
        var result = Build([Race("", "9:00:47", eventName: "Exhibition"), Race("1A", "9:10:00"), Race("1B", "9:20:00")]);

        Assert.Contains(result.Chapters, c => c.Title == "Exhibition");
    }

    [Fact]
    public void Lead_in_starts_each_chapter_before_the_gun()
    {
        var result = Build([Race("26A", "9:00:47.0140"), Race("26B", "9:06:43.2543")], Options(leadInSeconds: 10));

        Assert.Equal(["0:00 Stream start", "59:43 26A Event 26A", "1:05:39 26B Event 26B"], Lines(result));
    }

    [Fact]
    public void Lead_in_never_puts_a_chapter_before_the_start_of_the_video()
    {
        var result = Build([Race("1A", "8:01:00"), Race("1B", "8:10:00"), Race("1C", "8:20:00")], Options(leadInSeconds: 30));

        Assert.Equal(TimeSpan.Zero, result.Chapters[0].Offset);
        Assert.Equal("1A Event 1A", result.Chapters[0].Title);
    }

    [Fact]
    public void Race_in_the_first_ten_seconds_becomes_the_0_00_chapter_instead_of_stream_start()
    {
        var result = Build([Race("1A", "8:01:00"), Race("1B", "8:10:00"), Race("1C", "8:20:00")]);

        Assert.Equal(["0:00 1A Event 1A", "9:06 1B Event 1B", "19:06 1C Event 1C"], Lines(result));
    }

    [Fact]
    public void Race_ten_seconds_or_more_in_gets_a_stream_start_chapter_before_it()
    {
        var result = Build([Race("1A", "8:01:04"), Race("1B", "8:10:00"), Race("1C", "8:20:00")]);

        Assert.Equal("0:00 Stream start", Lines(result)[0]);
        Assert.Equal("0:10 1A Event 1A", Lines(result)[1]);
    }

    [Fact]
    public void Placed_race_reports_predicted_gun_and_shift()
    {
        var race = Assert.Single(Build([Race("26A", "9:00:47")]).Races);

        Assert.Equal("26A", race.RaceId);
        Assert.Equal(TimeSpan.Parse("00:59:53"), race.PredictedGun);
        Assert.Equal(TimeSpan.Zero, race.Shift);
        Assert.Equal(race.PredictedGun, race.GunInVideo);
        Assert.Equal(DateTimeOffset.Parse("2026-11-08T14:00:47Z"), race.StartUtc);
    }

    // ===== Races outside the stream (multi-day folders) =====

    [Fact]
    public void Race_before_the_stream_went_live_is_ignored_with_a_warning()
    {
        using var culture = new InvariantCultureScope();
        var result = Build([Race("25Z", "7:55:00"), Race("26A", "9:00:47"), Race("26B", "9:06:43"), Race("27A", "9:15:25")]);

        Assert.DoesNotContain(result.Races, r => r.RaceId == "25Z");
        Assert.Equal(
            "Ignored 1 race(s) that did not start during the livestream (Sun 8 Nov 08:00 to Sun 8 Nov 16:10): 25Z.",
            Assert.Single(result.Warnings));
    }

    [Fact]
    public void Race_after_the_stream_ended_is_ignored()
    {
        var result = Build([Race("26A", "9:00:47"), Race("26B", "9:06:43"), Race("27A", "9:15:25"), Race("40A", "16:30:00")]);

        Assert.DoesNotContain(result.Races, r => r.RaceId == "40A");
        Assert.Contains("40A", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Stream_still_live_has_no_end_limit()
    {
        var result = ChapterBuilder.Build(StreamStart, null, [Race("26A", "9:00:47"), Race("40A", "23:00:00")], Options());

        Assert.Equal(["26A", "40A"], result.Races.Select(r => r.RaceId));
        Assert.DoesNotContain(result.Warnings, w => w.StartsWith("Ignored"));
    }

    [Fact]
    public void Previous_day_race_at_a_time_inside_todays_stream_is_ignored()
    {
        // Day 1's 1A ran at 9:01, which is also inside Day 2's stream: only its file's save date tells them apart.
        var result = Build([
            Race("1A", "9:01:25", Day1), Race("1B", "9:04:48", Day1),
            Race("26A", "9:00:47", Day2), Race("26B", "9:06:43", Day2), Race("27A", "9:15:25", Day2),
        ]);

        Assert.Equal(["26A", "26B", "27A"], result.Races.Select(r => r.RaceId));
        Assert.Contains("Ignored 2 race(s)", Assert.Single(result.Warnings));
        Assert.Contains(": 1A, 1B.", result.Warnings[0]);
    }

    [Fact]
    public void Ignored_race_list_names_twenty_and_counts_the_rest()
    {
        var day1 = Enumerable.Range(1, 25).Select(i => Race($"{i}A", "10:00:00", Day1));

        var warning = Assert.Single(Build([.. day1, Race("26A", "9:00:47"), Race("26B", "9:06:43"), Race("27A", "9:15:25")]).Warnings);

        Assert.StartsWith("Ignored 25 race(s)", warning);
        Assert.Contains("20A and 5 more.", warning);
        Assert.DoesNotContain("21A", warning);
    }

    [Fact]
    public void Race_just_before_midnight_saved_after_midnight_belongs_to_the_previous_day()
    {
        var race = Race("99A", new TimeSpan(23, 50, 0), new DateTime(2026, 11, 9, 0, 5, 0));

        var start = TimeZoneInfo.ConvertTime(ChapterBuilder.RaceStartUtc(race, Toronto), Toronto);

        Assert.Equal(new DateTime(2026, 11, 8, 23, 50, 0), start.DateTime);
    }

    [Fact]
    public void Result_saved_a_little_before_the_start_time_stays_on_the_same_day()
    {
        // The FinishLynx clock can be a few minutes ahead of the computer that saves the file.
        var race = Race("26A", new TimeSpan(9, 5, 0), new DateTime(2026, 11, 8, 9, 0, 0));

        var start = TimeZoneInfo.ConvertTime(ChapterBuilder.RaceStartUtc(race, Toronto), Toronto);

        Assert.Equal(new DateTime(2026, 11, 8, 9, 5, 0), start.DateTime);
    }

    [Fact]
    public void Start_times_use_the_utc_offset_of_their_own_date_across_a_daylight_saving_change()
    {
        // Daylight saving time ended in Toronto at 02:00 on 1 November 2026: 09:00 that day is UTC-5, not UTC-4.
        var streamStart = DateTimeOffset.Parse("2026-11-01T13:00:00Z"); // 08:00 EST
        var race = Race("1A", new TimeSpan(9, 0, 0), new DateTime(2026, 11, 1, 9, 2, 0));

        var result = ChapterBuilder.Build(streamStart, null, [race], Options());

        Assert.Equal(TimeSpan.FromHours(1), Assert.Single(result.Races).PredictedGun);
    }

    [Fact]
    public void Meet_time_zone_decides_when_a_start_time_was()
    {
        // Saskatchewan: UTC-6 all year. (A zone with stable rules: Vancouver's, for one, have changed.)
        var regina = TimeZoneInfo.FindSystemTimeZoneById("America/Regina");
        var streamStart = DateTimeOffset.Parse("2026-11-08T14:00:00Z"); // 08:00 in Regina
        var race = new RaceStart("1A", "Final", new TimeSpan(9, 0, 0), "1A.lif", new DateTime(2026, 11, 8, 15, 2, 0, DateTimeKind.Utc));

        var inRegina = ChapterBuilder.Build(streamStart, null, [race], new ChapterOptions { MeetTimeZone = regina });
        var inToronto = ChapterBuilder.Build(streamStart, null, [race], new ChapterOptions { MeetTimeZone = Toronto });

        Assert.Equal(TimeSpan.FromHours(1), Assert.Single(inRegina.Races).PredictedGun);
        // 09:00 in Toronto is 14:00 UTC, the moment the stream started.
        Assert.Equal(TimeSpan.Zero, Assert.Single(inToronto.Races).PredictedGun);
    }

    // ===== YouTube's chapter rules =====

    [Fact]
    public void Fewer_than_three_chapters_is_warned_about()
    {
        var result = Build([Race("1A", "8:01:00")]);

        Assert.Single(result.Chapters);
        Assert.Contains("Only 1 chapter(s); YouTube needs at least 3", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Chapter_shorter_than_ten_seconds_is_warned_about()
    {
        var result = Build([Race("26A", "9:00:47"), Race("26B", "9:00:52"), Race("27A", "9:15:25")]);

        Assert.Equal("'26A Event 26A' is only 5s long; YouTube requires chapters of at least 10s.", Assert.Single(result.Warnings));
    }

    // ===== Timing corrections =====

    private static readonly RaceStart[] Day2Races =
    [
        Race("26A", "9:00:47"), Race("32C", "11:18:55"), Race("33A", "11:24:22"),
        Race("38Q", "14:53:32"), Race("39A", "15:28:21"), Race("39E", "16:02:25"),
    ];

    private static TimeSpan Gun(ChapterResult result, string raceId) => result.Races.Single(r => r.RaceId == raceId).GunInVideo;

    [Fact]
    public void Correction_shifts_its_race_and_every_later_race()
    {
        // 33A was expected at 3:23:28 but its gun is at 3:22:40: the recording lost 48 s before it.
        var result = Build(Day2Races, Options(corrections: new TimingCorrection("33A", TimeSpan.Parse("3:22:40"))));

        Assert.Equal(TimeSpan.Parse("0:59:53"), Gun(result, "26A"));
        Assert.Equal(TimeSpan.Parse("3:18:01"), Gun(result, "32C"));
        Assert.Equal(TimeSpan.Parse("3:22:40"), Gun(result, "33A"));
        Assert.Equal(TimeSpan.Parse("8:00:43"), Gun(result, "39E"));
        Assert.Equal(TimeSpan.FromSeconds(-48), result.Races.Single(r => r.RaceId == "39E").Shift);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Each_correction_applies_until_the_next_one_whatever_the_order_they_are_listed(bool laterFirst)
    {
        TimingCorrection[] corrections =
        [
            new("33A", TimeSpan.Parse("3:22:40")),
            new("39A", TimeSpan.Parse("7:26:30")),
        ];
        if (laterFirst)
            Array.Reverse(corrections);

        var result = Build(Day2Races, Options(corrections: corrections));

        Assert.Equal(TimeSpan.Zero, result.Races.Single(r => r.RaceId == "32C").Shift);
        Assert.Equal(TimeSpan.FromSeconds(-48), result.Races.Single(r => r.RaceId == "33A").Shift);
        Assert.Equal(TimeSpan.FromSeconds(-48), result.Races.Single(r => r.RaceId == "38Q").Shift);
        Assert.Equal(TimeSpan.FromSeconds(-57), result.Races.Single(r => r.RaceId == "39A").Shift);
        Assert.Equal(TimeSpan.FromSeconds(-57), result.Races.Single(r => r.RaceId == "39E").Shift);
    }

    [Fact]
    public void Corrected_chapter_includes_the_lead_in()
    {
        var result = Build(Day2Races, Options(10, new TimingCorrection("33A", TimeSpan.Parse("3:22:40"))));

        Assert.Contains("3:22:30 33A Event 33A", Lines(result));
    }

    [Fact]
    public void Correction_race_number_ignores_case_and_spaces()
    {
        var result = Build(Day2Races, Options(corrections: new TimingCorrection(" 33a ", TimeSpan.Parse("3:22:40"))));

        Assert.Equal(TimeSpan.Parse("3:22:40"), Gun(result, "33A"));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Correction_for_a_race_not_in_the_stream_is_ignored_with_a_warning()
    {
        var result = Build(Day2Races, Options(corrections: new TimingCorrection("99Z", TimeSpan.Parse("3:00:00"))));

        Assert.All(result.Races, r => Assert.Equal(TimeSpan.Zero, r.Shift));
        Assert.Equal("Timing correction for race 99Z ignored: no such race in this stream.", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Correction_for_an_ignored_previous_day_race_is_ignored()
    {
        var result = Build([.. Day2Races, Race("1A", "9:01:25", Day1)],
            Options(corrections: new TimingCorrection("1A", TimeSpan.Parse("1:00:00"))));

        Assert.Contains("Timing correction for race 1A ignored: no such race in this stream.", result.Warnings);
    }

    // ===== Formatting =====

    [Theory]
    [InlineData("00:00:00", "0:00")]
    [InlineData("00:00:09.999", "0:09")]
    [InlineData("00:59:53.014", "59:53")]
    [InlineData("01:00:00", "1:00:00")]
    [InlineData("01:05:49.254", "1:05:49")]
    [InlineData("10:02:03", "10:02:03")]
    public void Offsets_are_formatted_as_youtube_timestamps(string offset, string expected) =>
        Assert.Equal(expected, ChapterBuilder.FormatOffset(TimeSpan.Parse(offset)));

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(12, "+12 s")]
    [InlineData(-48, "−48 s")]
    [InlineData(-47.6, "−48 s")]
    public void Shifts_are_formatted_with_a_sign(double seconds, string expected) =>
        Assert.Equal(expected, ChapterBuilder.FormatShift(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Links_open_the_video_at_each_chapter_in_whole_seconds()
    {
        var chapters = new[] { new Chapter(TimeSpan.Zero, "Stream start"), new Chapter(TimeSpan.Parse("00:59:53.9"), "26A Heat") };

        var lines = ChapterBuilder.FormatLinks(chapters, "40mnPDa_T3Y").Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal([
            "0:00 Stream start https://www.youtube.com/watch?v=40mnPDa_T3Y&t=0s",
            "59:53 26A Heat https://www.youtube.com/watch?v=40mnPDa_T3Y&t=3593s",
        ], lines);
    }

    // ===== Video times typed or pasted for corrections =====

    [Theory]
    [InlineData("3:22:40", "03:22:40")]
    [InlineData(" 3:22:40 ", "03:22:40")]
    [InlineData("22:40", "00:22:40")]
    [InlineData("45", "00:00:45")]
    [InlineData("1:02:03.5", "01:02:03.5")]
    [InlineData("https://youtu.be/40mnPDa_T3Y?t=12160", "03:22:40")]
    [InlineData("https://www.youtube.com/watch?v=40mnPDa_T3Y&t=12160s", "03:22:40")]
    [InlineData("https://www.youtube.com/watch?v=40mnPDa_T3Y&t=12160s&list=x", "03:22:40")]
    [InlineData("https://youtu.be/40mnPDa_T3Y?t=3h22m40s", "03:22:40")]
    [InlineData("https://youtu.be/40mnPDa_T3Y?t=22m", "00:22:00")]
    [InlineData("?t=12160", "03:22:40")]
    [InlineData("&t=3h22m40s", "03:22:40")]
    public void Video_time_is_read_from_a_time_or_a_youtube_link(string text, string expected)
    {
        Assert.True(ChapterBuilder.TryParseVideoTime(text, out var time));
        Assert.Equal(TimeSpan.Parse(expected), time);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("1:2:3:4")]
    [InlineData("https://youtu.be/40mnPDa_T3Y")]
    [InlineData("https://youtu.be/40mnPDa_T3Y?t=")]
    public void Unreadable_video_time_is_rejected(string? text) =>
        Assert.False(ChapterBuilder.TryParseVideoTime(text, out _));

    // ===== Edge cases found by mutation testing =====

    [Fact]
    public void Race_at_the_exact_moment_the_stream_ended_is_included()
    {
        var result = Build([Race("1A", "9:00:00"), Race("1B", "9:10:00"), Race("1C", "9:20:00")],
            end: DateTimeOffset.Parse("2026-11-08T14:20:00Z"));

        Assert.Equal(["1A", "1B", "1C"], result.Races.Select(r => r.RaceId));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Ignored_race_warning_for_a_stream_still_live_gives_only_its_start()
    {
        using var _ = new InvariantCultureScope();
        var result = ChapterBuilder.Build(StreamStart, null,
            [Race("1A", "7:30:00"), Race("2A", "9:00:00"), Race("2B", "9:10:00")], Options());

        Assert.Equal(["Ignored 1 race(s) that did not start during the livestream (from Sun 8 Nov 08:00): 1A."], result.Warnings);
    }

    [Fact]
    public void Correction_on_the_first_race_of_the_stream_is_applied()
    {
        // 26A is predicted at 59:53; the gun is really at 1:00:30.
        var result = Build(Day2Races, Options(corrections: new TimingCorrection("26A", new TimeSpan(1, 0, 30))));

        Assert.Equal(new TimeSpan(1, 0, 30), Gun(result, "26A"));
        Assert.Equal(TimeSpan.FromSeconds(37), result.Races.Single(r => r.RaceId == "39E").Shift);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Correction_that_moves_a_race_before_the_one_ahead_of_it_keeps_chapters_in_order()
    {
        // 1B's gun was predicted 30 s after 1A's, but the correction puts it 66 s before.
        var result = Build([Race("1A", "9:00:00"), Race("1B", "9:00:30"), Race("1C", "9:20:00")],
            Options(corrections: new TimingCorrection("1B", new TimeSpan(0, 58, 0))));

        Assert.Equal(result.Chapters.Select(c => c.Offset).Order(), result.Chapters.Select(c => c.Offset));
        Assert.Equal(["Stream start", "1B Event 1B", "1A Event 1A", "1C Event 1C"], result.Chapters.Select(c => c.Title));
    }

    [Fact]
    public void Several_races_inside_the_lead_in_all_start_at_0_00()
    {
        // Guns at 0:11 and 0:26, with a 30 s lead-in.
        var result = Build([Race("1A", "8:01:05"), Race("1B", "8:01:20"), Race("1C", "8:20:00")], Options(leadInSeconds: 30));

        Assert.All(result.Chapters, c => Assert.True(c.Offset >= TimeSpan.Zero, $"{c.Title} is at {c.Offset}"));
        Assert.Equal(TimeSpan.Zero, result.Chapters[1].Offset);
    }

    [Fact]
    public void No_races_gives_only_the_stream_start_chapter_and_a_warning()
    {
        using var _ = new InvariantCultureScope();
        var result = Build([]);

        Assert.Equal(["0:00 Stream start"], Lines(result));
        Assert.Equal(["Only 1 chapter(s); YouTube needs at least 3 to show chapters."], result.Warnings);
    }

    [Fact]
    public void Exactly_three_chapters_exactly_ten_seconds_apart_meet_youtubes_rules()
    {
        // Stream start at 0:00, then guns at 0:10 and 0:20.
        var result = Build([Race("1A", "8:01:04"), Race("1B", "8:01:14")]);

        Assert.Equal(["0:00 Stream start", "0:10 1A Event 1A", "0:20 1B Event 1B"], Lines(result));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Start_time_exactly_an_hour_after_the_save_time_stays_on_the_same_day()
    {
        var race = Race("1A", new TimeSpan(10, 0, 0), new DateTime(2026, 11, 8, 9, 0, 0));

        Assert.Equal(DateTimeOffset.Parse("2026-11-08T15:00:00Z"), ChapterBuilder.RaceStartUtc(race, Toronto));
    }

    [Fact]
    public void Second_correction_for_the_same_race_is_ignored_with_a_warning()
    {
        var result = Build(Day2Races, Options(corrections:
        [
            new TimingCorrection("33A", new TimeSpan(3, 22, 40)),
            new TimingCorrection("33a", new TimeSpan(3, 20, 0)),
        ]));

        Assert.Equal(new TimeSpan(3, 22, 40), Gun(result, "33A"));
        Assert.Equal(["Race 33a has more than one timing correction; only the first is used."], result.Warnings);
    }
}
