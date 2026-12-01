using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// Register, login, refresh and /me through the real endpoints: U1–U4, U11.
// (`using static` above lets these tests call AuthHelpers' methods without
// the class name: RegisterAsync(...) instead of AuthHelpers.RegisterAsync.)
[Collection(PostgresCollection.Name)]
public sealed class AuthTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    [Fact]
    public async Task Register_returns_tokens_and_creates_a_normal_user() // U1, U4
    {
        var email = UniqueEmail();

        var tokens = await RegisterAsync(_client, email, displayName: "Ann");

        // The bearer handler's response: a token pair the phone stores.
        Assert.Equal("Bearer", tokens.TokenType);
        Assert.False(string.IsNullOrEmpty(tokens.AccessToken));
        Assert.False(string.IsNullOrEmpty(tokens.RefreshToken));
        Assert.Equal(3600, tokens.ExpiresIn); // U6: one hour, in seconds

        // And the token works: /me knows who this is.
        using var me = await GetMeAsync(_client, tokens.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var json = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, json.GetProperty("email").GetString());
        Assert.Equal("Ann", json.GetProperty("displayName").GetString());
        Assert.Equal("user", json.GetProperty("role").GetString()); // a string, not 0
        Assert.False(json.GetProperty("isDemo").GetBoolean());
    }

    [Fact]
    public async Task Register_ignores_role_and_isDemo_in_the_body() // U11: mass assignment
    {
        // An attacker adds the fields by hand. RegisterRequest has no Role or
        // IsDemo, so the JSON has nowhere to put them.
        using var response = await _client.PostAsJsonAsync("/auth/register", new
        {
            email = UniqueEmail(),
            password = Password,
            displayName = "Mallory",
            role = "admin",
            isDemo = true,
        });
        response.EnsureSuccessStatusCode();
        var tokens = (await response.Content.ReadFromJsonAsync<AccessTokenResponse>())!;

        using var me = await GetMeAsync(_client, tokens.AccessToken);
        var json = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("user", json.GetProperty("role").GetString());
        Assert.False(json.GetProperty("isDemo").GetBoolean());
    }

    [Fact]
    public async Task The_same_email_in_any_case_is_refused() // U1
    {
        var email = UniqueEmail();
        await RegisterAsync(_client, email);

        // Same address, different capitals: still a duplicate.
        using var response = await _client.PostAsJsonAsync("/auth/register", new
        {
            email = email.ToUpperInvariant(),
            password = Password,
            displayName = "Twin",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.True(errors.TryGetProperty("email", out _), "Expected an error on the email field.");
    }

    [Theory]
    [InlineData("o'brien")] // an apostrophe: valid in emails, refused by Identity's default user-name rules
    [InlineData("jöhn")]    // a non-ASCII letter
    [InlineData("ann+news")] // plus addressing
    public async Task Valid_emails_with_unusual_characters_can_register(string localPart) // /code-review on PR #5
    {
        var email = $"{localPart}-{Guid.NewGuid():N}@example.com";

        using var response = await _client.PostAsJsonAsync("/auth/register", new
        {
            email,
            password = Password,
            displayName = "Unusual",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_input_is_refused_per_field_and_creates_nothing() // U1, U17
    {
        using var response = await _client.PostAsJsonAsync("/auth/register", new
        {
            email = "not-an-email",
            password = "short",
            displayName = "   ",
        });

        // 400 with one error per field: what the app shows next to each input.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("password", out _));
        Assert.True(errors.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task Login_with_the_right_password_returns_tokens() // U2
    {
        var email = UniqueEmail();
        await RegisterAsync(_client, email);

        using var response = await _client.PostAsJsonAsync("/auth/login", new { email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = (await response.Content.ReadFromJsonAsync<AccessTokenResponse>())!;
        using var me = await GetMeAsync(_client, tokens.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer() // U2
    {
        var email = UniqueEmail();
        await RegisterAsync(_client, email);

        using var wrongPassword = await _client.PostAsJsonAsync("/auth/login", new { email, password = "wrong password!" });
        using var unknownEmail = await _client.PostAsJsonAsync("/auth/login", new { email = UniqueEmail(), password = Password });

        // Same status, same message. If they differed, anyone could test
        // emails one by one to learn who has an account.
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(wrongPassword.StatusCode, unknownEmail.StatusCode);
        Assert.Equal(await ReadDetailAsync(wrongPassword), await ReadDetailAsync(unknownEmail));
    }

    [Fact]
    public async Task Refresh_swaps_a_refresh_token_for_new_tokens() // U3
    {
        var tokens = await RegisterAsync(_client);

        using var response = await _client.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fresh = (await response.Content.ReadFromJsonAsync<AccessTokenResponse>())!;
        using var me = await GetMeAsync(_client, fresh.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Theory]
    [InlineData("not-a-real-token")] // garbage
    [InlineData("")]                 // empty
    public async Task Refresh_refuses_a_token_that_isnt_one(string refreshToken) // U3
    {
        using var response = await _client.PostAsJsonAsync("/auth/refresh", new { refreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_refuses_an_access_token() // U3
    {
        // The two token kinds are encrypted with different "purposes", so an
        // access token can't be passed off as a refresh token.
        var tokens = await RegisterAsync(_client);

        using var response = await _client.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.AccessToken });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_without_a_valid_token_is_401() // U4
    {
        using var noToken = await _client.GetAsync("/me");
        using var badToken = await GetMeAsync(_client, "not-a-real-token");

        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, badToken.StatusCode);
    }

    [Fact]
    public async Task Me_returns_only_the_public_fields() // U4
    {
        var tokens = await RegisterAsync(_client);

        using var me = await GetMeAsync(_client, tokens.AccessToken);
        var json = await me.Content.ReadFromJsonAsync<JsonElement>();

        // An exact list, so adding PasswordHash (or anything else) to the
        // response by accident fails this test.
        var names = json.EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(["displayName", "email", "id", "isDemo", "role"], names);
    }

    // ---------- Reading error responses ----------

    // A 400 ValidationProblem body: { "title": …, "errors": { "email": [ … ] } }
    private static async Task<JsonElement> ReadErrorsAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("errors");
    }

    // A Problem body: { "title": …, "status": 401, "detail": "Invalid email or password." }
    private static async Task<string?> ReadDetailAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("detail").GetString();
    }
}
