using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// V2b (/code-review on PR #8, finding 3): browsing needs no token, but a
// token that is SENT and refused gets 401, never a visitor's answer.
//
// Why it matters: since M6 the board's rows say whether YOU voted. Before
// this, an hour after signing in, the expired token was quietly treated as a
// visitor: every row said "not voted", the app cached that under your name,
// and it never refreshed, because apiFetch refreshes only after a 401. A 401
// here is what makes the app refresh and ask again.
//
// Each test runs on both browse endpoints: the list and one request.
// Until Jonathan's IdentifyViewerAsync is written, these fail with
// "PR #8 review, finding 3: Jonathan's IdentifyViewerAsync".
[Collection(PostgresCollection.Name)]
public sealed class BrowseTokenTests(PostgresFixture fixture)
{
    // Moves only when told, as in TokenLifetimeTests (U6).
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    public static TheoryData<string> BrowsePaths => new() { "/requests", "/requests/{id}" };

    // ---------- Building blocks ----------

    private static async Task<string> UserIdAsync(HttpClient client, string accessToken)
    {
        using var me = await GetMeAsync(client, accessToken);
        return (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    // An open request, with a vote from `voterId` if given. Returns its id.
    // The board is cleared first, as in BrowseTests, so the request is on
    // page 1 whatever other tests left behind (this collection runs one
    // test at a time).
    private async Task<int> CreateRequestAsync(string authorId, string? voterId = null)
    {
        await Sql.ExecuteAsync(fixture.ConnectionString, "DELETE FROM feature_requests");
        var id = await Sql.ScalarAsync<int>(fixture.ConnectionString, $"""
            INSERT INTO feature_requests (title, description, status, author_id)
            VALUES ('Token check', 'd', 'open', '{authorId}') RETURNING id
            """);
        if (voterId is not null)
        {
            await Sql.ExecuteAsync(fixture.ConnectionString,
                $"INSERT INTO votes (request_id, user_id) VALUES ({id}, '{voterId}')");
        }

        return id;
    }

    private static Task<HttpResponseMessage> BrowseAsync(HttpClient client, string path, int requestId, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get,
            path.Replace("{id}", requestId.ToString(CultureInfo.InvariantCulture)));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    // hasVoted for this request, from either answer: the list's row or the request itself.
    private static async Task<bool> HasVotedAsync(HttpResponseMessage response, int requestId)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var item = body.TryGetProperty("items", out var items)
            ? items.EnumerateArray().Single(i => i.GetProperty("id").GetInt32() == requestId)
            : body;
        return item.GetProperty("hasVoted").GetBoolean();
    }

    // ---------- V2b ----------

    [Theory]
    [MemberData(nameof(BrowsePaths))]
    public async Task Without_a_token_you_browse_as_a_visitor(string path)
    {
        // Unchanged: no token is not a mistake, it's a visitor (U17).
        using var client = fixture.Factory.CreateClient();
        var author = await RegisterAsync(client);
        var id = await CreateRequestAsync(await UserIdAsync(client, author.AccessToken));

        using var response = await BrowseAsync(client, path, id, token: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await HasVotedAsync(response, id));
    }

    [Theory]
    [MemberData(nameof(BrowsePaths))]
    public async Task A_garbage_token_is_refused_not_treated_as_a_visitor(string path)
    {
        // A tampered or made-up token: the server can't read it.
        using var client = fixture.Factory.CreateClient();
        var author = await RegisterAsync(client);
        var id = await CreateRequestAsync(await UserIdAsync(client, author.AccessToken));

        using var response = await BrowseAsync(client, path, id, "not-a-real-token");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(BrowsePaths))]
    public async Task An_expired_token_is_refused_and_a_refreshed_one_sees_your_vote(string path)
    {
        // The review's scenario, end to end: vote, wait over an hour, browse.
        // 401 first (before the fix: 200 with hasVoted false), then the same
        // thing the app does: refresh, ask again, and see your vote.
        await using var factory = new ApiFactory(fixture.ConnectionString,
            services => services.AddSingleton<TimeProvider>(_clock));
        using var client = factory.CreateClient();
        var tokens = await RegisterAsync(client);
        var userId = await UserIdAsync(client, tokens.AccessToken);
        var id = await CreateRequestAsync(userId, voterId: userId);

        _clock.Advance(TimeSpan.FromMinutes(61));
        using var expired = await BrowseAsync(client, path, id, tokens.AccessToken);

        using var refresh = await client.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });
        var fresh = (await refresh.Content.ReadFromJsonAsync<AccessTokenResponse>())!;
        using var retried = await BrowseAsync(client, path, id, fresh.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.True(await HasVotedAsync(retried, id));
    }

    [Theory]
    [MemberData(nameof(BrowsePaths))]
    public async Task A_deleted_accounts_token_browses_as_a_visitor(string path)
    {
        // The token itself is valid (signed, unexpired), but its account is
        // gone: a visitor, as CurrentUser has treated it since M3. Not a 401:
        // refreshing couldn't help, and the app would loop.
        using var client = fixture.Factory.CreateClient();
        var author = await RegisterAsync(client);
        var id = await CreateRequestAsync(await UserIdAsync(client, author.AccessToken));
        var gone = await RegisterAsync(client);
        await Sql.ExecuteAsync(fixture.ConnectionString,
            $"DELETE FROM asp_net_users WHERE id = '{await UserIdAsync(client, gone.AccessToken)}'");

        using var response = await BrowseAsync(client, path, id, gone.AccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await HasVotedAsync(response, id));
    }
}
