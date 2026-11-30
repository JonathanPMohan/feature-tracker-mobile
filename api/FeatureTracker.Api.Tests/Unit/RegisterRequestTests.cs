using FeatureTracker.Api.Auth;

namespace FeatureTracker.Api.Tests.Unit;

// U1's input rules (RegisterValidation.Validate): a pure function, like your
// old Zod schema tests. Each test changes one field from a valid request.
public class RegisterRequestTests
{
    private static RegisterRequest Valid() => new("ann@example.com", "correct horse", "Ann");

    // `with` copies a record and changes one property (primer, section 2).
    private static Dictionary<string, string[]> ErrorsFor(RegisterRequest request) =>
        RegisterValidation.Validate(request).Errors;

    [Fact]
    public void A_valid_request_passes_with_surrounding_spaces_trimmed()
    {
        var (input, errors) = RegisterValidation.Validate(
            new RegisterRequest("  ann@example.com ", "correct horse", "  Ann  "));

        Assert.Empty(errors);
        Assert.NotNull(input);
        Assert.Equal("ann@example.com", input.Email);
        Assert.Equal("Ann", input.DisplayName);
    }

    [Fact]
    public void The_password_is_not_trimmed()
    {
        // A space can be part of a password; trimming would change it.
        var (input, _) = RegisterValidation.Validate(Valid() with { Password = " correct horse " });

        Assert.Equal(" correct horse ", input!.Password);
    }

    // ---------- Email ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("ann@")]
    [InlineData("Ann <ann@example.com>")] // a "display name" form MailAddress would accept
    public void Invalid_emails_are_refused(string? email)
    {
        Assert.Contains("email", ErrorsFor(Valid() with { Email = email }).Keys);
    }

    // ---------- Password (counted the way Postgres counts) ----------

    [Theory]
    [InlineData("1234567", false)]  // 7: too short
    [InlineData("12345678", true)]  // 8: the minimum
    [InlineData("👍👍👍👍👍👍👍", false)] // 7 emoji. C#'s .Length says 14, which would wrongly pass
    [InlineData("👍👍👍👍👍👍👍👍", true)]  // 8 emoji
    public void Passwords_need_at_least_8_characters(string password, bool valid)
    {
        var hasError = ErrorsFor(Valid() with { Password = password }).ContainsKey("password");

        Assert.Equal(!valid, hasError);
    }

    [Fact]
    public void Passwords_longer_than_128_characters_are_refused()
    {
        Assert.Contains("password", ErrorsFor(Valid() with { Password = new string('a', 129) }).Keys);
        Assert.DoesNotContain("password", ErrorsFor(Valid() with { Password = new string('a', 128) }).Keys);
    }

    // ---------- Display name ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" ")]      // a non-breaking space
    [InlineData("​​")] // zero-width spaces: your old M4's "Known limits"
    public void A_display_name_with_nothing_visible_is_refused(string? name)
    {
        Assert.Contains("displayName", ErrorsFor(Valid() with { DisplayName = name }).Keys);
    }

    [Fact]
    public void A_display_name_can_have_50_characters_but_not_51()
    {
        Assert.DoesNotContain("displayName", ErrorsFor(Valid() with { DisplayName = new string('a', 50) }).Keys);
        Assert.Contains("displayName", ErrorsFor(Valid() with { DisplayName = new string('a', 51) }).Keys);
    }

    [Fact]
    public void Fifty_emoji_count_as_50_characters()
    {
        var fiftyEmoji = string.Concat(Enumerable.Repeat("👍", 50)); // .Length is 100

        Assert.DoesNotContain("displayName", ErrorsFor(Valid() with { DisplayName = fiftyEmoji }).Keys);
    }

    [Theory]
    [InlineData("Ann\nSmith")] // a line break
    [InlineData("Ann\tSmith")] // a tab
    public void A_display_name_must_be_one_line(string name)
    {
        Assert.Contains("displayName", ErrorsFor(Valid() with { DisplayName = name }).Keys);
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        // All three fields wrong: all three errors, so the app can show
        // them together instead of one per attempt.
        var errors = ErrorsFor(new RegisterRequest("nope", "short", ""));

        Assert.Equal(["displayName", "email", "password"], errors.Keys.Order().ToArray());
    }
}
