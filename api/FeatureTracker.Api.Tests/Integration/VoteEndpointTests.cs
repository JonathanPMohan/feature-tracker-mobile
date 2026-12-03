using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// PUT and DELETE /requests/{id}/vote through the real endpoints (V1–V3,
// V7–V10), and the board saying whether you voted (V2). Steps 1, 2 and 4 are
// Jonathan's: until they're written, these fail with "M6: Jonathan's…".
[Collection(PostgresCollection.Name)]
public sealed class VoteEndpointTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();
    private string Db => fixture.ConnectionString;

    // ---------- Building blocks ----------

    // A signed-in user: their access token and id.
    private async Task<(string Token, string Id)> SignedInUserAsync()
    {
        var tokens = await RegisterAsync(_client);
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

    // A request with a given status and, optionally, its author's vote.
    private async Task<int> CreateRequestAsync(string authorId, string status = "open", bool authorVoted = false)
    {
        var id = await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, status, author_id)
            VALUES ('Vote target', 'd', '{status}', '{authorId}') RETURNING id
            """);
        if (authorVoted)
        {
            await Sql.ExecuteAsync(Db, $"INSERT INTO votes (request_id, user_id) VALUES ({id}, '{authorId}')");
        }

        return id;
    }

    // PUT (voted: true) or DELETE (voted: false), with or without a token.
    private async Task<HttpResponseMessage> VoteAsync(string requestId, bool voted, string? token)
    {
        var request = new HttpRequestMessage(voted ? HttpMethod.Put : HttpMethod.Delete, $"/requests/{requestId}/vote");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> VoteAsync(int requestId, bool voted, string? token) =>
        VoteAsync(requestId.ToString(System.Globalization.CultureInfo.InvariantCulture), voted, token);

    private Task<long> VotesAsync(int requestId) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM votes WHERE request_id = {requestId}");

    private Task<long> VoteQuotaUsedAsync(string userId) =>
        Sql.ScalarAsync<long>(Db,
            $"SELECT coalesce(max(count), 0)::bigint FROM rate_limit_counters WHERE subject = 'user:{userId}' AND action = 'vote'");

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    // ---------- V1, V4: voting and unvoting ----------

    [Fact]
    public async Task A_user_can_vote_and_take_it_back() // V1
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId);

        using var vote = await VoteAsync(requestId, voted: true, token);
        var afterVote = await vote.Content.ReadFromJsonAsync<JsonElement>();
        using var unvote = await VoteAsync(requestId, voted: false, token);
        var afterUnvote = await unvote.Content.ReadFromJsonAsync<JsonElement>();

        // The server's answer, which the button settles on (V5).
        Assert.Equal(HttpStatusCode.OK, vote.StatusCode);
        Assert.Equal(1, afterVote.GetProperty("voteCount").GetInt32());
        Assert.True(afterVote.GetProperty("hasVoted").GetBoolean());
        Assert.Equal(0, afterUnvote.GetProperty("voteCount").GetInt32());
        Assert.False(afterUnvote.GetProperty("hasVoted").GetBoolean());
    }

    [Fact]
    public async Task An_author_can_take_back_their_own_first_vote() // V1: a request can reach 0
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId, authorVoted: true); // as M5's submit leaves it

        using var response = await VoteAsync(requestId, voted: false, token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await VotesAsync(requestId));
    }

    [Fact]
    public async Task Two_identical_votes_are_one_vote_through_the_endpoint() // V4
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId);

        using var first = await VoteAsync(requestId, voted: true, token);
        using var second = await VoteAsync(requestId, voted: true, token);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode); // not an error
        Assert.Equal(1, await VotesAsync(requestId));
    }

    // ---------- V3, V9: visitors ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_visitors_vote_is_401_and_changes_nothing(bool voted) // V3
    {
        var (_, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId, authorVoted: true);

        using var response = await VoteAsync(requestId, voted, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, await VotesAsync(requestId)); // unchanged
    }

    [Fact]
    public async Task A_visitor_is_told_to_sign_in_even_for_a_request_that_doesnt_exist() // V9
    {
        // Visitor first, before the lookup (your old M6's finding 6): the
        // same answer for any id, and no database query.
        using var response = await VoteAsync(int.MaxValue, voted: true, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------- V8: odd ids ----------

    [Theory]
    [InlineData("2147483647")]  // an int, but no such request
    [InlineData("0")]
    [InlineData("abc")]         // not a number: the route doesn't match
    [InlineData("99999999999")] // too big for int: the route doesn't match
    public async Task A_request_that_doesnt_or_cant_exist_is_404(string requestId) // V8
    {
        var (token, _) = await SignedInUserAsync();

        using var response = await VoteAsync(requestId, voted: true, token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- V10: decisions A and B ----------

    [Theory]
    [InlineData("shipped", true)]
    [InlineData("shipped", false)]  // frozen both ways: no removing old votes either
    [InlineData("declined", true)]
    [InlineData("declined", false)]
    public async Task Votes_on_a_decided_request_are_frozen(string status, bool voted) // V10, decision A
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId, status, authorVoted: true);

        using var response = await VoteAsync(requestId, voted, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await DetailAsync(response))); // a message that says why
        Assert.Equal(1, await VotesAsync(requestId)); // unchanged
    }

    [Fact]
    public async Task The_demo_account_cant_vote() // V10, decision B
    {
        var (_, authorId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(authorId);
        var demoToken = await DemoTokenAsync();

        using var response = await VoteAsync(requestId, voted: true, demoToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await DetailAsync(response)));
        Assert.Equal(0, await VotesAsync(requestId));
    }

    [Fact]
    public async Task A_refused_vote_uses_no_quota() // V9: the limit is the last check
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId, "shipped");

        using var refused = await VoteAsync(requestId, voted: true, token);

        Assert.Equal(0, await VoteQuotaUsedAsync(userId));
    }

    // ---------- V7: the rate limit ----------

    [Fact]
    public async Task The_61st_vote_change_in_a_minute_is_429() // V7
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId);
        for (var i = 0; i < 60; i++)
        {
            using var allowed = await VoteAsync(requestId, voted: i % 2 == 0, token); // vote, unvote, vote, …
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var response = await VoteAsync(requestId, voted: true, token);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("Try again in 1 minute.", await DetailAsync(response));
        Assert.Equal(0, await VotesAsync(requestId)); // the 60th change (an unvote) stands; the 61st changed nothing
    }

    // ---------- V2: the board says whether you voted ----------

    [Fact]
    public async Task A_request_says_whether_you_voted() // V2
    {
        var (voterToken, voterId) = await SignedInUserAsync();
        var (otherToken, _) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(voterId, authorVoted: true);

        async Task<bool> HasVotedAsync(string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"/requests/{requestId}");
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await _client.SendAsync(request);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("hasVoted").GetBoolean();
        }

        Assert.True(await HasVotedAsync(voterToken));
        Assert.False(await HasVotedAsync(otherToken)); // someone else's vote isn't yours
        Assert.False(await HasVotedAsync(null));        // a visitor: always false
        // The board's rows: BrowseTests.The_board_says_whether_you_voted
        // (it empties the board first, so the row is certain to be there).
    }
}
