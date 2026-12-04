using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// GET and POST /requests/{id}/comments through the real endpoints (C1,
// C4, C7–C12, decision D). Steps 1, 2 and 4 of the POST are Jonathan's:
// until they're written, the POST tests fail with "M7: Jonathan's…".
[Collection(PostgresCollection.Name)]
public sealed class CommentEndpointTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();
    private string Db => fixture.ConnectionString;

    // ---------- Building blocks ----------

    // A signed-in user: their access token and id.
    private async Task<(string Token, string Id)> SignedInUserAsync(string displayName = "Test User")
    {
        var tokens = await RegisterAsync(_client, displayName: displayName);
        using var me = await GetMeAsync(_client, tokens.AccessToken);
        var id = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        return (tokens.AccessToken, id);
    }

    private async Task<string> DemoTokenAsync()
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);
        using var response = await _client.PostAsync("/auth/demo", null);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    private async Task<int> CreateRequestAsync(string status = "open")
    {
        var (_, authorId) = await SignedInUserAsync();
        return await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, status, author_id)
            VALUES ('Comment target', 'd', '{status}', '{authorId}') RETURNING id
            """);
    }

    // POST, with or without a token. `body: null` sends no JSON at all.
    private async Task<HttpResponseMessage> PostAsync(string requestId, object? body, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/requests/{requestId}/comments");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostAsync(int requestId, object? body, string? token) =>
        PostAsync(requestId.ToString(System.Globalization.CultureInfo.InvariantCulture), body, token);

    private static object Comment(string text, Guid? key = null) =>
        new { body = text, submissionKey = (key ?? Guid.NewGuid()).ToString() };

    private Task<long> CommentsAsync(int requestId) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM comments WHERE request_id = {requestId}");

    private Task<long> QuotaUsedAsync(string userId) =>
        Sql.ScalarAsync<long>(Db,
            $"SELECT coalesce(max(count), 0)::bigint FROM rate_limit_counters WHERE subject = 'user:{userId}' AND action = 'comment'");

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    // ---------- C1, C8: reading ----------

    [Fact]
    public async Task Anyone_can_read_a_requests_comments() // C1
    {
        var requestId = await CreateRequestAsync();
        var (_, ann) = await SignedInUserAsync("Ann");
        await Sql.ExecuteAsync(Db, $"INSERT INTO comments (request_id, author_id, body) VALUES ({requestId}, '{ann}', 'Hello')");

        using var response = await _client.GetAsync($"/requests/{requestId}/comments"); // no token
        var item = (await JsonAsync(response)).GetProperty("items").EnumerateArray().Single();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Hello", item.GetProperty("body").GetString());
        Assert.Equal("Ann", item.GetProperty("authorName").GetString());
        // The exact fields: nothing else, so never an email (C1).
        Assert.Equal(["authorName", "body", "createdAt", "id"],
            item.EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task Reading_ignores_a_bad_token() // the spec: GET is the same for everyone, so no V2b 401
    {
        var requestId = await CreateRequestAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, $"/requests/{requestId}/comments");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("2147483000")] // no such request
    [InlineData("0")]
    [InlineData("abc")]        // not a number: the route doesn't match
    [InlineData("2147483648")] // too big for int: the route doesn't match
    public async Task Reading_an_odd_id_is_404(string id) // C8
    {
        using var response = await _client.GetAsync($"/requests/{id}/comments");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- C3, C4, C9: who may comment ----------

    [Fact]
    public async Task A_user_adds_a_comment_and_gets_it_back() // C3: 201 with the comment
    {
        var requestId = await CreateRequestAsync();
        var (token, _) = await SignedInUserAsync("Ann");

        using var response = await PostAsync(requestId, Comment("  Nice idea  "), token);
        var comment = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location); // no URL of its own to point at (PR #10 review, finding 5)
        Assert.Equal("Nice idea", comment.GetProperty("body").GetString()); // trimmed (C5)
        Assert.Equal("Ann", comment.GetProperty("authorName").GetString());
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task A_visitor_is_refused_and_nothing_changes() // C4
    {
        var requestId = await CreateRequestAsync();

        using var response = await PostAsync(requestId, Comment("Hello"), token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task A_visitor_is_told_to_sign_in_before_anything_else() // C9
    {
        // No body at all, on a request that doesn't exist: still 401,
        // because "who is this" comes first. A 400 or 404 here would tell a
        // stranger about the API before they've signed in. (The body is
        // optional on purpose, so ASP.NET Core doesn't refuse it first.)
        using var response = await PostAsync(2147483000, body: null, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_demo_is_refused_with_a_reason_and_uses_no_quota() // C10, decision B
    {
        var requestId = await CreateRequestAsync();
        var token = await DemoTokenAsync();

        using var response = await PostAsync(requestId, Comment("Hi from the demo"), token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace((await JsonAsync(response)).GetProperty("detail").GetString()));
        Assert.Equal(0, await CommentsAsync(requestId));
    }

    [Theory]
    [InlineData("shipped")]
    [InlineData("declined")]
    public async Task Decided_requests_still_take_comments(string status) // decision A
    {
        var requestId = await CreateRequestAsync(status);
        var (token, _) = await SignedInUserAsync();

        using var response = await PostAsync(requestId, Comment("Which version shipped it?"), token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_missing_request_is_404_for_a_signed_in_user() // C8, step 2
    {
        var (token, userId) = await SignedInUserAsync();

        using var response = await PostAsync(2147483000, Comment("Into the void"), token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await QuotaUsedAsync(userId));
    }

    // ---------- C5, C11: the input ----------

    [Fact]
    public async Task A_blank_comment_is_400_on_its_field_and_uses_no_quota() // C5
    {
        var requestId = await CreateRequestAsync();
        var (token, userId) = await SignedInUserAsync();

        using var response = await PostAsync(requestId, Comment("   \r\n  "), token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await JsonAsync(response)).GetProperty("errors").TryGetProperty("body", out _));
        Assert.Equal(0, await QuotaUsedAsync(userId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")] // M4's /code-review
    [InlineData("not-a-uuid")]
    public async Task A_missing_or_unusable_key_is_400_and_saves_nothing(string? key) // C11
    {
        var requestId = await CreateRequestAsync();
        var (token, userId) = await SignedInUserAsync();

        using var response = await PostAsync(requestId, new { body = "Hello", submissionKey = key }, token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await JsonAsync(response)).GetProperty("errors").TryGetProperty("submissionKey", out _));
        Assert.Equal(0, await CommentsAsync(requestId));
        Assert.Equal(0, await QuotaUsedAsync(userId));
    }

    // ---------- C12, decision D: the same key again ----------

    [Fact]
    public async Task A_retry_with_the_same_key_and_text_gets_200_and_the_same_comment() // C12, D
    {
        var requestId = await CreateRequestAsync();
        var (token, _) = await SignedInUserAsync();
        var key = Guid.NewGuid();

        using var first = await PostAsync(requestId, Comment("Nice idea", key), token);
        using var retry = await PostAsync(requestId, Comment("Nice idea", key), token);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode); // "it worked", not "it worked again"
        Assert.Equal((await JsonAsync(first)).GetProperty("id").GetInt32(), (await JsonAsync(retry)).GetProperty("id").GetInt32());
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task The_same_key_with_edited_text_gets_409_and_the_first_stands() // C12, D
    {
        var requestId = await CreateRequestAsync();
        var (token, _) = await SignedInUserAsync();
        var key = Guid.NewGuid();
        using var first = await PostAsync(requestId, Comment("Nice idea", key), token);

        using var edited = await PostAsync(requestId, Comment("Nice idea, but…", key), token);

        Assert.Equal(HttpStatusCode.Conflict, edited.StatusCode);
        Assert.Equal("Your earlier version of this comment was already posted.",
            (await JsonAsync(edited)).GetProperty("detail").GetString());
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task A_retry_with_cr_lf_line_breaks_is_still_the_same_text() // C12: compared after C5's cleaning
    {
        // A phone might send "\r\n" one time and "\n" the next. Both clean
        // to the same text, so the second is a retry, not an edit.
        var requestId = await CreateRequestAsync();
        var (token, _) = await SignedInUserAsync();
        var key = Guid.NewGuid();
        using var first = await PostAsync(requestId, Comment("Line one\r\nLine two", key), token);

        using var retry = await PostAsync(requestId, Comment("Line one\nLine two  ", key), token);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    // ---------- C7: the rate limit ----------

    [Fact]
    public async Task The_21st_comment_in_10_minutes_is_429() // C7
    {
        var requestId = await CreateRequestAsync();
        var (token, _) = await SignedInUserAsync();
        for (var i = 0; i < 20; i++)
        {
            using var allowed = await PostAsync(requestId, Comment($"Comment {i}"), token);
            Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        }

        using var response = await PostAsync(requestId, Comment("One too many"), token);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Matches(@"^Try again in \d+ minutes?\.$", (await JsonAsync(response)).GetProperty("detail").GetString());
        Assert.Equal(20, await CommentsAsync(requestId)); // the 21st saved nothing
    }
}
