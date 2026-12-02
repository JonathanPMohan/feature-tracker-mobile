using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// POST /requests through the real endpoint (S7, S10–S12, S14, S15).
// Steps 1, 2 and 4 are Jonathan's: until they're written, these fail with
// "M5: Jonathan's steps…".
[Collection(PostgresCollection.Name)]
public sealed class SubmitRequestTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();
    private string Db => fixture.ConnectionString;

    // A unique title per call, so a test can look for exactly its own rows.
    private static string NewTitle() => $"Request {Guid.NewGuid():N}";

    private static async Task<HttpResponseMessage> SubmitAsync(
        HttpClient client, string? accessToken, string? title, string? description = "A description")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/requests")
        {
            Content = JsonContent.Create(new { title, description }),
        };
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await client.SendAsync(request);
    }

    // How far the feature_requests id sequence has counted (0 if unused).
    private Task<long> IdsUsedAsync() =>
        Sql.ScalarAsync<long>(Db,
            "SELECT coalesce(last_value, 0) FROM pg_sequences WHERE sequencename = 'feature_requests_id_seq'");

    private Task<long> RequestsTitledAsync(string title) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM feature_requests WHERE title = '{title}'");

    // The user's id, from GET /me, to look up their rate-limit counter.
    private async Task<string> UserIdAsync(string accessToken)
    {
        using var me = await GetMeAsync(_client, accessToken);
        return (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private Task<long> SubmitCountAsync(string userId) =>
        Sql.ScalarAsync<long>(Db,
            $"SELECT coalesce(max(count), 0)::bigint FROM rate_limit_counters WHERE subject = 'user:{userId}' AND action = 'submit'");

    // ---------- Visitors (S7, S15) ----------

    [Fact]
    public async Task A_visitor_is_refused_and_nothing_is_saved() // S7
    {
        var title = NewTitle();

        using var response = await SubmitAsync(_client, accessToken: null, title);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await RequestsTitledAsync(title));
    }

    [Fact]
    public async Task A_visitor_is_told_to_sign_in_even_with_invalid_input() // S15: who → allowed → valid
    {
        // Your old M5's /code-review finding 7: being told to fix a form you
        // can't submit anyway is the wrong answer. 401 before 400.
        using var response = await SubmitAsync(_client, accessToken: null, title: "", description: "");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------- Submitting (S10, S11) ----------

    [Fact]
    public async Task Submitting_creates_an_open_request_with_the_authors_vote() // S10
    {
        var tokens = await RegisterAsync(_client);
        var title = NewTitle();

        using var response = await SubmitAsync(_client, tokens.AccessToken, title, "Line one\r\nLine two");

        // 201 Created, with where to find it: the app opens it (S11).
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal($"/requests/{id}", response.Headers.Location?.OriginalString);

        var created = await _client.GetFromJsonAsync<JsonElement>($"/requests/{id}");
        Assert.Equal(title, created.GetProperty("title").GetString());
        Assert.Equal("Line one\nLine two", created.GetProperty("description").GetString()); // \r\n stored as \n (S8)
        Assert.Equal("open", created.GetProperty("status").GetString());
        Assert.Equal(1, created.GetProperty("voteCount").GetInt32()); // starts at 1 (S10)

        // ...and that one vote is the author's.
        var userId = await UserIdAsync(tokens.AccessToken);
        Assert.Equal(1, await Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM votes WHERE request_id = {id} AND user_id = '{userId}'"));
    }

    [Fact]
    public async Task The_demo_account_can_submit() // CanSubmitRequest's demo row
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);
        using var demo = await _client.PostAsync("/auth/demo", null);
        var tokens = (await demo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();

        using var response = await SubmitAsync(_client, tokens, NewTitle());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task If_the_vote_cant_be_saved_the_request_isnt_either() // S10: one transaction
    {
        var tokens = await RegisterAsync(_client);
        var title = NewTitle();
        var idsUsedBefore = await IdsUsedAsync();

        // Make every vote insert fail, with a temporary database trigger: the
        // only way to break the SECOND insert of a submit on purpose.
        await Sql.ExecuteAsync(Db, """
            CREATE FUNCTION test_fail_vote() RETURNS trigger LANGUAGE plpgsql
                AS $$ BEGIN RAISE EXCEPTION 'test: the vote insert fails'; END $$;
            CREATE TRIGGER test_fail_vote BEFORE INSERT ON votes
                FOR EACH ROW EXECUTE FUNCTION test_fail_vote();
            """);
        try
        {
            // The endpoint fails with a server error. Record.ExceptionAsync
            // catches it whether it arrives as a 500 or as an exception.
            await Record.ExceptionAsync(async () =>
            {
                using var response = await SubmitAsync(_client, tokens.AccessToken, title);
            });

            // The request WAS inserted: its id sequence moved on. Sequences are
            // never rolled back, so this proves the insert happened, and the
            // test isn't passing just because nothing ran. (Before the
            // endpoint's steps existed, this test passed for the wrong reason;
            // this line is what fixed that.)
            Assert.True(await IdsUsedAsync() > idsUsedBefore, "The request insert never ran.");

            // ...and then rolled back with the vote: no request with this title.
            Assert.Equal(0, await RequestsTitledAsync(title));
        }
        finally
        {
            await Sql.ExecuteAsync(Db, "DROP TRIGGER test_fail_vote ON votes; DROP FUNCTION test_fail_vote();");
        }
    }

    // ---------- Validation (S8, S14, S15) ----------

    [Fact]
    public async Task Invalid_input_is_400_per_field_and_uses_no_quota() // S8, S14
    {
        var tokens = await RegisterAsync(_client);

        using var response = await SubmitAsync(_client, tokens.AccessToken, title: "   ", description: "​");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("title", out _));
        Assert.True(errors.TryGetProperty("description", out _));
        Assert.Equal(0, await SubmitCountAsync(await UserIdAsync(tokens.AccessToken)));
    }

    // ---------- The rate limit (S12, S14, S15) ----------

    [Fact]
    public async Task The_11th_submit_in_an_hour_is_429_and_saves_nothing() // S12
    {
        var tokens = await RegisterAsync(_client);
        for (var i = 1; i <= 10; i++)
        {
            using var allowed = await SubmitAsync(_client, tokens.AccessToken, NewTitle());
            Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        }

        var title = NewTitle();
        using var response = await SubmitAsync(_client, tokens.AccessToken, title);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        // Retry-After: the standard header, in seconds (just under an hour here).
        Assert.InRange(response.Headers.RetryAfter?.Delta?.TotalMinutes ?? 0, 59, 60);
        var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        Assert.Equal("Try again in 60 minutes.", detail); // rounded up (old decision B)
        Assert.Equal(0, await RequestsTitledAsync(title));
        Assert.Equal(10, await SubmitCountAsync(await UserIdAsync(tokens.AccessToken))); // the refusal counted nothing (S14)
    }

    [Fact]
    public async Task Over_the_limit_invalid_input_is_still_400() // S15: valid → limit
    {
        // The rate limit is the LAST check, so a user over the limit who sends
        // a bad form hears about the form, and nothing is counted.
        var tokens = await RegisterAsync(_client);
        for (var i = 1; i <= 10; i++)
        {
            using var allowed = await SubmitAsync(_client, tokens.AccessToken, NewTitle());
        }

        using var response = await SubmitAsync(_client, tokens.AccessToken, title: "", description: "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task One_users_limit_doesnt_affect_another() // S16
    {
        var full = await RegisterAsync(_client);
        for (var i = 1; i <= 10; i++)
        {
            using var allowed = await SubmitAsync(_client, full.AccessToken, NewTitle());
        }

        var other = await RegisterAsync(_client);
        using var response = await SubmitAsync(_client, other.AccessToken, NewTitle());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
