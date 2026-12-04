using FeatureTracker.Api.Comments;

namespace FeatureTracker.Api.Tests.Unit;

// C5 and C11: what a comment must look like before it's saved. A pure
// function, so no database: these run in the pre-commit hook. The text rules
// are M5's (RequestInputTests covers them in depth); these check that the
// comment body uses them with its own limit, and the submission key.
public class CommentInputTests
{
    private const string AKey = "6f1c2b9e-3d4a-4f5b-8c7d-9e0f1a2b3c4d";

    [Fact]
    public void A_valid_comment_passes_trimmed_with_its_key()
    {
        var (input, errors) = CommentInput.Validate(new AddCommentRequest("  Thanks!\r\nWorks for me.  ", AKey));

        Assert.Empty(errors);
        Assert.Equal("Thanks!\nWorks for me.", input!.Body); // trimmed, \r\n stored as \n (C5)
        Assert.Equal(Guid.Parse(AKey), input.SubmissionKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n\t ")]
    [InlineData(" ​")] // a non-breaking and a zero-width space: nothing visible (M5)
    public void A_comment_with_nothing_visible_is_refused(string? body) // C5
    {
        var (input, errors) = CommentInput.Validate(new AddCommentRequest(body, AKey));

        Assert.Null(input);
        Assert.Equal(["Write a comment."], errors["body"]);
    }

    [Fact]
    public void A_comment_can_be_exactly_2000_characters_but_not_2001() // C5, the column's limit (M4, D3)
    {
        var (atLimit, _) = CommentInput.Validate(new AddCommentRequest(new string('a', 2000), AKey));
        var (overLimit, errors) = CommentInput.Validate(new AddCommentRequest(new string('a', 2001), AKey));

        Assert.NotNull(atLimit);
        Assert.Null(overLimit);
        Assert.Equal(["Use at most 2,000 characters."], errors["body"]);
    }

    [Fact]
    public void Emoji_count_once_and_line_breaks_once() // C5: counted the way Postgres counts
    {
        // 1,000 emoji + 1,000 letters: 3,000 UTF-16 units in C#, but 2,000
        // characters to Postgres. 999 lines of "a\r\n" plus "b": 2,998
        // characters as sent, 1,999 once \r\n is stored as \n. Both fit.
        var emoji = string.Concat(Enumerable.Repeat("👍", 1000)) + new string('a', 1000);
        var lines = string.Concat(Enumerable.Repeat("a\r\n", 999)) + "b";

        Assert.NotNull(CommentInput.Validate(new AddCommentRequest(emoji, AKey)).Input);
        Assert.NotNull(CommentInput.Validate(new AddCommentRequest(lines, AKey)).Input);
    }

    [Theory]
    [InlineData(null)]                                   // missing
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")] // all zeros: M4's /code-review
    public void A_missing_or_unusable_key_is_refused(string? key) // C11
    {
        var (input, errors) = CommentInput.Validate(new AddCommentRequest("A fine comment", key));

        Assert.Null(input);
        Assert.True(errors.ContainsKey("submissionKey"));
    }

    [Fact]
    public void No_body_at_all_reports_both_fields() // C5 + C11, and the endpoint's optional body
    {
        var (input, errors) = CommentInput.Validate(null);

        Assert.Null(input);
        Assert.Equal(["body", "submissionKey"], errors.Keys.Order());
    }
}
