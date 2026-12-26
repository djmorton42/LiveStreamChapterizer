using System.Text.Json;
using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer.Tests;

public class RecentVideosTests
{
    private const string Folder = "/Meet Data/Cambridge Elite 2 - 7-8 Nov-2026/Day 2";
    private static readonly DateTimeOffset Monday = DateTimeOffset.Parse("2026-11-09T12:00:00Z");

    private static LiveStreamInfo Stream(string id = "40mnPDa_T3Y", string title = "Ontario Elite Circuit 2 - Cambridge 2026 - Day 2",
        bool ended = true) =>
        new(id, title, DateTimeOffset.Parse("2026-11-08T13:00:54Z"), ended ? DateTimeOffset.Parse("2026-11-08T21:10:17Z") : null,
            ended ? TimeSpan.FromSeconds(29294) : null, StartTimeSource.YouTubeApi);

    private static RecentVideo Entry(string title, string folder = Folder, string zone = "America/Toronto", string start = "2026-11-08T13:00:54Z") =>
        new() { VideoId = "40mnPDa_T3Y", Title = title, ResultsFolder = folder, TimeZoneId = zone, WentLiveUtc = DateTimeOffset.Parse(start) };

    [Fact]
    public void First_use_adds_the_video_with_its_stream_and_settings()
    {
        var list = new List<RecentVideo>();

        var entry = RecentVideoList.Record(list, Stream(), Folder, "America/Toronto", 10, Monday);

        Assert.Same(entry, Assert.Single(list));
        Assert.Equal("40mnPDa_T3Y", entry.VideoId);
        Assert.Equal("Ontario Elite Circuit 2 - Cambridge 2026 - Day 2", entry.Title);
        Assert.Equal(DateTimeOffset.Parse("2026-11-08T13:00:54Z"), entry.WentLiveUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-11-08T21:10:17Z"), entry.EndedUtc);
        Assert.Equal(29294, entry.RecordingLengthSeconds);
        Assert.Equal(Folder, entry.ResultsFolder);
        Assert.Equal("America/Toronto", entry.TimeZoneId);
        Assert.Equal(10, entry.LeadInSeconds);
        Assert.Equal(Monday, entry.LastUsedUtc);
    }

    [Fact]
    public void Filter_on_a_video_without_a_start_time_matches_only_its_own_text()
    {
        var video = new RecentVideo { VideoId = "MU824Pfbf7Y" };

        Assert.True(video.Matches("MU824"));
        Assert.False(video.Matches("was"));
    }

    [Fact]
    public void A_null_folder_keeps_the_folder_already_remembered()
    {
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(), Folder, "America/Toronto", 10, Monday);

        var entry = RecentVideoList.Record(list, Stream(), null, "America/Toronto", 10, Monday.AddDays(1));

        Assert.Equal(Folder, entry.ResultsFolder);
        Assert.Equal(Monday.AddDays(1), entry.LastUsedUtc);
    }

    [Fact]
    public void A_null_folder_for_a_new_video_leaves_it_without_one()
    {
        var list = new List<RecentVideo>();

        var entry = RecentVideoList.Record(list, Stream(), null, "America/Toronto", 10, Monday);

        Assert.Equal("", entry.ResultsFolder);
    }

    [Fact]
    public void Using_a_video_again_updates_its_entry_instead_of_adding_one()
    {
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(ended: false), "/old", "America/Regina", 0, Monday);

        var later = Monday.AddDays(1);
        var entry = RecentVideoList.Record(list, Stream(), Folder, "America/Toronto", 10, later);

        Assert.Same(entry, Assert.Single(list));
        Assert.Equal(Folder, entry.ResultsFolder);
        Assert.Equal("America/Toronto", entry.TimeZoneId);
        Assert.Equal(10, entry.LeadInSeconds);
        Assert.Equal(later, entry.LastUsedUtc);
        Assert.NotNull(entry.EndedUtc);
    }

    [Fact]
    public void Lookup_without_a_title_keeps_the_saved_title()
    {
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(), Folder, "America/Toronto", 0, Monday);

        var entry = RecentVideoList.Record(list, Stream(title: ""), Folder, "America/Toronto", 0, Monday);

        Assert.Equal("Ontario Elite Circuit 2 - Cambridge 2026 - Day 2", entry.Title);
    }

    [Fact]
    public void Video_ids_are_matched_exactly()
    {
        // YouTube ids are case-sensitive: these are two different videos.
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(id: "40mnPDa_T3Y"), Folder, "America/Toronto", 0, Monday);
        RecentVideoList.Record(list, Stream(id: "40MNPDA_T3Y"), Folder, "America/Toronto", 0, Monday);

        Assert.Equal(2, list.Count);
        Assert.Null(RecentVideoList.Find(list, "40mnpda_t3y"));
    }

    [Fact]
    public void Newest_lists_the_most_recently_used_first()
    {
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(id: "aaaaaaaaaaa", title: "Day 1"), Folder, "America/Toronto", 0, Monday);
        RecentVideoList.Record(list, Stream(id: "bbbbbbbbbbb", title: "Day 2"), Folder, "America/Toronto", 0, Monday.AddHours(1));
        RecentVideoList.Record(list, Stream(id: "aaaaaaaaaaa", title: "Day 1"), Folder, "America/Toronto", 0, Monday.AddHours(2));

        Assert.Equal(["Day 1", "Day 2"], RecentVideoList.Newest(list).Select(v => v.Title));
    }

    [Fact]
    public void Ended_stream_is_saved_so_it_opens_without_a_lookup()
    {
        var list = new List<RecentVideo>();
        var entry = RecentVideoList.Record(list, Stream(), Folder, "America/Toronto", 0, Monday);

        var saved = entry.SavedStream();

        Assert.NotNull(saved);
        Assert.Equal(StartTimeSource.Saved, saved.Source);
        Assert.Equal(Stream() with { Source = StartTimeSource.Saved }, saved);
        Assert.Equal(TimeSpan.FromSeconds(69), saved.LostTime);
    }

    [Fact]
    public void Stream_saved_while_live_is_looked_up_again()
    {
        var list = new List<RecentVideo>();
        var entry = RecentVideoList.Record(list, Stream(ended: false), Folder, "America/Toronto", 0, Monday);

        Assert.Null(entry.SavedStream());
    }

    [Fact]
    public void Ended_stream_without_a_recording_length_is_still_saved()
    {
        var entry = new RecentVideo
        {
            VideoId = "40mnPDa_T3Y",
            WentLiveUtc = DateTimeOffset.Parse("2026-11-08T13:00:54Z"),
            EndedUtc = DateTimeOffset.Parse("2026-11-08T21:10:17Z"),
        };

        var saved = entry.SavedStream();

        Assert.NotNull(saved);
        Assert.Null(saved.RecordingLength);
    }

    [Fact]
    public void Videos_with_corrections_from_before_the_list_are_added_once_with_only_their_id()
    {
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(id: "40mnPDa_T3Y"), Folder, "America/Toronto", 0, Monday);

        RecentVideoList.AddMissing(list, ["40mnPDa_T3Y", "MU824Pfbf7Y"]);
        RecentVideoList.AddMissing(list, ["MU824Pfbf7Y"]);

        Assert.Equal(["40mnPDa_T3Y", "MU824Pfbf7Y"], list.Select(v => v.VideoId));
        var added = list[1];
        Assert.Equal("", added.Title);
        Assert.Equal("", added.ResultsFolder);
        Assert.Equal("", added.TimeZoneId);
        Assert.Null(added.SavedStream());
        Assert.Equal("", added.WentLiveDay());
    }

    [Fact]
    public void Day_is_the_day_the_stream_went_live_in_the_meet_time_zone()
    {
        using var _ = new InvariantCultureScope();

        // 02:30 UTC on the 9th is still the evening of the 8th in Toronto.
        Assert.Equal("Sun 8 Nov 2026", Entry("Late", start: "2026-11-09T02:30:00Z").WentLiveDay());
        Assert.Equal("Mon 9 Nov 2026", Entry("Late", zone: "Europe/London", start: "2026-11-09T02:30:00Z").WentLiveDay());
    }

    [Theory]
    [InlineData("/Meet Data/Cambridge/Day 2", "Day 2")]
    [InlineData("/Meet Data/Cambridge/Day 2/", "Day 2")]
    [InlineData(@"C:\Meet Data\Cambridge\Day 1\", "Day 1")]
    public void Folder_name_is_the_last_part_of_the_path(string folder, string expected)
    {
        if (folder.Contains('\\') && !OperatingSystem.IsWindows())
            folder = folder.Replace('\\', '/');

        Assert.Equal(expected, Entry("x", folder: folder).FolderName());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("cambridge")]
    [InlineData("Cambridge DAY 2")]
    [InlineData("Elite 7-8 Nov-2026")]
    [InlineData("40mnPDa")]
    [InlineData("Sun 8 Nov")]
    [InlineData("November")]
    public void Filter_matches_every_word_against_title_id_folder_and_date(string? filter)
    {
        using var _ = new InvariantCultureScope();

        Assert.True(Entry("Ontario Elite Circuit 2 - Cambridge 2026 - Day 2").Matches(filter));
    }

    [Theory]
    [InlineData("Oval")]
    [InlineData("Cambridge Oval")]
    [InlineData("December")]
    [InlineData("240mnPDa")] // "Day 2" and the id "40mnPDa_T3Y" are separate words
    public void Filter_rejects_a_video_missing_any_word(string filter)
    {
        using var _ = new InvariantCultureScope();

        Assert.False(Entry("Ontario Elite Circuit 2 - Cambridge 2026 - Day 2").Matches(filter));
    }

    [Fact]
    public void Newest_with_a_filter_lists_only_matching_videos()
    {
        var list = new List<RecentVideo>();
        RecentVideoList.Record(list, Stream(id: "aaaaaaaaaaa", title: "Cambridge Day 1"), "/m/Day 1", "America/Toronto", 0, Monday);
        RecentVideoList.Record(list, Stream(id: "bbbbbbbbbbb", title: "Cambridge Day 2"), "/m/Day 2", "America/Toronto", 0, Monday.AddHours(1));
        RecentVideoList.Record(list, Stream(id: "ccccccccccc", title: "Oval Day 1"), "/o/Day 1", "America/Toronto", 0, Monday.AddHours(2));

        Assert.Equal(["Cambridge Day 2", "Cambridge Day 1"], RecentVideoList.Newest(list, "cambridge").Select(v => v.Title));
    }

    [Fact]
    public void Entry_survives_a_round_trip_through_the_settings_file_format()
    {
        var list = new List<RecentVideo>();
        var entry = RecentVideoList.Record(list, Stream(), Folder, "America/Toronto", 10, Monday);

        var copy = JsonSerializer.Deserialize<RecentVideo>(JsonSerializer.Serialize(entry))!;

        Assert.Equal(entry.SavedStream(), copy.SavedStream());
        Assert.Equal(JsonSerializer.Serialize(entry), JsonSerializer.Serialize(copy));
    }

    [Fact]
    public void Entry_saved_by_an_older_version_reads_with_empty_defaults()
    {
        var entry = JsonSerializer.Deserialize<RecentVideo>("{}")!;

        Assert.Equal("", entry.VideoId);
        Assert.Equal("", entry.Title);
        Assert.Equal("", entry.ResultsFolder);
        Assert.Equal("", entry.TimeZoneId);
        Assert.Null(entry.SavedStream());
    }
}
