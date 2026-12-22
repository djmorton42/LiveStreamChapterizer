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
}
