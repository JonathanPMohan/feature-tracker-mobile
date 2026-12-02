using FeatureTracker.Api.Requests;

namespace FeatureTracker.Api.Tests.Unit;

// S8: what a submitted request's title and description must be. A pure
// function, like RegisterRequestTests: each test changes one field.
public class RequestInputTests
{
    private static SubmitRequestRequest Valid() => new("Dark mode", "Please add a dark theme.");

    private static Dictionary<string, string[]> ErrorsFor(SubmitRequestRequest request) =>
        RequestInput.Validate(request).Errors;

    [Fact]
    public void A_valid_request_passes_trimmed()
    {
        var (input, errors) = RequestInput.Validate(new("  Dark mode ", "\n Please add it. \n"));

        Assert.Empty(errors);
        Assert.Equal("Dark mode", input!.Title);
        Assert.Equal("Please add it.", input.Description);
    }

    [Fact]
    public void A_windows_line_break_is_stored_and_counted_as_one() // your old S8
    {
        var (input, _) = RequestInput.Validate(Valid() with { Description = "Line one\r\nLine two" });

        Assert.Equal("Line one\nLine two", input!.Description);
    }

    [Fact]
    public void Line_breaks_count_once_against_the_limit()
    {
        // 2,500 "a\r\n" pairs: 7,500 UTF-16 units as sent, but 5,000
        // characters once \r\n is one line break. Exactly the limit.
        var description = string.Concat(Enumerable.Repeat("a\r\n", 2500)).TrimEnd() + "a";

        Assert.DoesNotContain("description", ErrorsFor(Valid() with { Description = description }).Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t")]
    [InlineData(" ")]       // non-breaking space: passes the database CHECK (M4's known limit)...
    [InlineData("​​")] // ...and so does a zero-width space. Validation catches both.
    public void A_title_with_nothing_visible_is_refused(string? title)
    {
        Assert.Contains("title", ErrorsFor(Valid() with { Title = title }).Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  \r\n  ")]
    [InlineData("​")]
    public void A_description_with_nothing_visible_is_refused(string? description)
    {
        Assert.Contains("description", ErrorsFor(Valid() with { Description = description }).Keys);
    }

    [Theory]
    [InlineData("title", 120)]
    [InlineData("description", 5000)]
    public void Text_can_be_exactly_the_limit_but_not_one_more(string field, int limit)
    {
        SubmitRequestRequest With(string text) => field == "title" ? Valid() with { Title = text } : Valid() with { Description = text };

        Assert.DoesNotContain(field, ErrorsFor(With(new string('a', limit))).Keys);
        Assert.Contains(field, ErrorsFor(With(new string('a', limit + 1))).Keys);
    }

    [Fact]
    public void Emoji_count_as_one_character_each() // counted the way Postgres counts
    {
        var title = string.Concat(Enumerable.Repeat("👍", 120)); // .Length is 240

        Assert.DoesNotContain("title", ErrorsFor(Valid() with { Title = title }).Keys);
    }

    [Fact]
    public void Both_problems_are_reported_at_once()
    {
        Assert.Equal(["description", "title"], ErrorsFor(new(" ", "")).Keys.Order().ToArray());
    }
}
