using LiveStreamChapterizer.Core;

namespace LiveStreamChapterizer.Tests;

public class DescriptionTests
{
    /// <summary>Chapter lines totalling exactly <paramref name="length"/> characters as a description.</summary>
    private static string ChapterText(int length, string newline = "\n")
    {
        const string line = "1:05:49 26B Open Women A 1500m Heat (2 + 4)"; // 43 characters
        var lines = new List<string>();
        var total = 0;
        while (total + line.Length + (lines.Count > 0 ? 1 : 0) <= length)
        {
            total += line.Length + (lines.Count > 0 ? 1 : 0);
            lines.Add(line);
        }
        var rest = length - total - (lines.Count > 0 ? 1 : 0);
        if (rest > 0)
            lines.Add(new string('x', rest));
        return string.Join(newline, lines) + newline;
    }

    [Theory]
    [InlineData(43)]
    [InlineData(3083)]
    [InlineData(5000)]
    public void Length_counts_each_character_and_line_break_once(int length) =>
        Assert.Equal(length, ChapterBuilder.DescriptionLength(ChapterText(length)));

    [Fact]
    public void Windows_line_breaks_count_as_one_character()
    {
        Assert.Equal(
            ChapterBuilder.DescriptionLength(ChapterText(3083)),
            ChapterBuilder.DescriptionLength(ChapterText(3083, "\r\n")));
    }

    [Theory]
    [InlineData("0:00 Épreuve")]            // é as one character
    [InlineData("0:00 E\u0301preuve")]      // e followed by a combining accent
    public void Accented_letter_counts_as_one_character(string text) =>
        Assert.Equal(12, ChapterBuilder.DescriptionLength(text));

    [Theory]
    [InlineData(3083)]
    [InlineData(4500)]
    public void List_well_within_the_limit_has_no_warning(int length) =>
        Assert.Empty(ChapterBuilder.DescriptionWarnings(ChapterText(length)));

    [Theory]
    [InlineData(4501, 499)]
    [InlineData(5000, 0)]
    public void List_near_the_limit_says_how_much_room_is_left(int length, int left)
    {
        using var culture = new InvariantCultureScope();

        var warning = Assert.Single(ChapterBuilder.DescriptionWarnings(ChapterText(length)));

        Assert.Equal($"The chapter list is {length:N0} characters, leaving only {left:N0} of YouTube's 5,000 for the rest of the description.", warning);
    }

    [Fact]
    public void List_over_the_limit_must_be_shortened()
    {
        using var culture = new InvariantCultureScope();

        var warning = Assert.Single(ChapterBuilder.DescriptionWarnings(ChapterText(5001)));

        Assert.Equal("The chapter list is 5,001 characters; YouTube descriptions are limited to 5,000. Shorten it before pasting.", warning);
    }

    [Theory]
    [InlineData("0:00 U<12 Final\n")]
    [InlineData("0:00 Age 14> Final\n")]
    [InlineData("<b>0:00 Final</b>\n")]
    public void Angle_brackets_are_not_allowed(string text) =>
        Assert.Equal(
            "A chapter title contains < or >, which YouTube does not allow in descriptions.",
            Assert.Single(ChapterBuilder.DescriptionWarnings(text)));
}
