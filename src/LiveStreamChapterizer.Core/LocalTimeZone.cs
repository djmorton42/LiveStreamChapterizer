namespace LiveStreamChapterizer.Core;

/// <summary>
/// The IANA id of this computer's time zone. On macOS, .NET can report the wrong id: /usr/share/zoneinfo is a link
/// to /var/db/timezone/zoneinfo, so .NET fails to read the name from the /etc/localtime link and instead picks the
/// first zone file with the same bytes (e.g. America/Nipigon for America/Toronto), which may not be in the zone list.
/// Reading the link target ourselves gives the zone that is actually set.
/// </summary>
public static class LocalTimeZone
{
    private const string ZoneInfoMarker = "/zoneinfo/";

    public static string Id()
    {
        // An explicit TZ variable is what .NET (and every other program) honours first.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TZ")) && !OperatingSystem.IsWindows())
        {
            try
            {
                if (IdFromLocaltimeLink(new FileInfo("/etc/localtime").LinkTarget) is { } id)
                    return id;
            }
            catch (IOException)
            {
                // Not a link, or unreadable: use what .NET reports.
            }
        }
        return TimeZoneInfo.Local.Id;
    }

    /// <summary>The zone name in an /etc/localtime link target, e.g. America/Toronto, or null if it has none.</summary>
    public static string? IdFromLocaltimeLink(string? linkTarget)
    {
        var at = linkTarget?.LastIndexOf(ZoneInfoMarker, StringComparison.Ordinal) ?? -1;
        if (at < 0)
            return null;
        var id = linkTarget![(at + ZoneInfoMarker.Length)..];
        return id.Length > 0 ? id : null;
    }
}
