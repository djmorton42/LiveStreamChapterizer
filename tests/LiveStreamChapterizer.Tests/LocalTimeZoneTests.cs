using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer.Tests;

public class LocalTimeZoneTests
{
    [Theory]
    // macOS: /usr/share/zoneinfo is itself a link, so /etc/localtime points into /var/db/timezone/zoneinfo.
    [InlineData("/var/db/timezone/zoneinfo/America/Toronto", "America/Toronto")]
    [InlineData("/usr/share/zoneinfo/America/Toronto", "America/Toronto")]
    [InlineData("/usr/share/zoneinfo/America/Argentina/Buenos_Aires", "America/Argentina/Buenos_Aires")]
    [InlineData("../usr/share/zoneinfo/Europe/London", "Europe/London")]
    [InlineData("/usr/share/zoneinfo/UTC", "UTC")]
    [InlineData("/zoneinfo/America/Toronto", "America/Toronto")]
    public void Zone_name_is_the_part_of_the_link_after_zoneinfo(string target, string expected) =>
        Assert.Equal(expected, LocalTimeZone.IdFromLocaltimeLink(target));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/etc/timezone-file")]
    [InlineData("/usr/share/zoneinfo/")]
    public void Link_without_a_zone_name_gives_none(string? target) =>
        Assert.Null(LocalTimeZone.IdFromLocaltimeLink(target));

    [Fact]
    public void Local_zone_is_one_the_app_can_list()
    {
        var id = LocalTimeZone.Id();

        Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(id, out _), $"'{id}' is not a known time zone.");
    }

    // These two read and set the TZ variable, so they stay in this class, whose tests run one at a time.

    [Fact]
    public void Without_tz_the_zone_comes_from_the_etc_localtime_link()
    {
        if (OperatingSystem.IsWindows() || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TZ")))
            Assert.Skip("Needs a Mac or Linux computer with no TZ variable.");
        var expected = LocalTimeZone.IdFromLocaltimeLink(new FileInfo("/etc/localtime").LinkTarget);
        if (expected is null)
            Assert.Skip("/etc/localtime is not a link into a zoneinfo folder.");

        Assert.Equal(expected, LocalTimeZone.Id());
    }

    [Fact]
    public void With_tz_set_the_zone_is_the_one_dotnet_reports()
    {
        var previous = Environment.GetEnvironmentVariable("TZ");
        Environment.SetEnvironmentVariable("TZ", "America/Regina");
        try
        {
            Assert.Equal(TimeZoneInfo.Local.Id, LocalTimeZone.Id());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TZ", previous);
        }
    }
}
