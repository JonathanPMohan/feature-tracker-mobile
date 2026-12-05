using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// Issue #14 and the two deferred races (M8: A8, A11, A12), without timing
// luck.
//
// Each test plays the admin on a SECOND database connection: it starts a
// status change or a deletion and holds it, uncommitted. Then it sends a
// vote or a comment through the real API. That request passes step 2 (the
// change isn't committed, so it can't see it) and reaches step 5's
// FOR SHARE lock, where it must WAIT. The test doesn't sleep and hope: it
// watches Postgres's pg_stat_activity until a session is seen waiting on
// THAT connection's lock. Then it commits (or rolls back) and checks what the
// request did.
[Collection(PostgresCollection.Name)]
public sealed class RequestLockTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();
    private string Db => fixture.ConnectionString;

    // ---------- Building blocks ----------

    private async Task<(string Token, string Id)> SignedInUserAsync()
    {
        var tokens = await RegisterAsync(_client);
        using var me = await GetMeAsync(_client, tokens.AccessToken);
        var id = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        return (tokens.AccessToken, id);
    }

    private async Task<int> CreateRequestAsync(string authorId, string? voterId = null)
    {
        var id = await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, author_id)
            VALUES ('Lock target', 'd', '{authorId}') RETURNING id
            """);
        if (voterId is not null)
        {
            await Sql.ExecuteAsync(Db, $"INSERT INTO votes (request_id, user_id) VALUES ({id}, '{voterId}')");
        }

        return id;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return _client.SendAsync(request);
    }

    private Task<long> VotesAsync(int requestId) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM votes WHERE request_id = {requestId}");

    /// <summary>The admin's side: a second connection with an open transaction that has run `sql`.</summary>
    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Transaction)> HoldAsync(string sql)
    {
        var connection = new NpgsqlConnection(Db);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync();
        return (connection, transaction);
    }

    /// <summary>
    /// Waits until Postgres shows a session blocked by <paramref name="holder"/>:
    /// the API's request has reached FOR SHARE and is waiting for the admin.
    /// <c>pg_blocking_pids(pid)</c> lists who a session is waiting for, so a
    /// session left waiting by some other test can't satisfy this
    /// (/code-review on PR #11).
    /// </summary>
    private async Task WaitUntilARequestIsWaitingAsync(NpgsqlConnection holder)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var waiting = await Sql.ScalarAsync<long>(Db, $"""
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database()
                  AND {holder.ProcessID} = ANY(pg_blocking_pids(pid))
                """);
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Fail("No request ever waited on the lock: is step 5's FOR SHARE missing?");
    }

    // ---------- A8: issue #14 ----------

    [Fact]
    public async Task A_vote_waits_for_a_status_change_then_is_refused() // A8, #14
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId);
        var (admin, change) = await HoldAsync($"UPDATE feature_requests SET status = 'shipped' WHERE id = {requestId}");
        await using var _ = admin;

        var vote = SendAsync(HttpMethod.Put, $"/requests/{requestId}/vote", token);
        await WaitUntilARequestIsWaitingAsync(admin);
        Assert.False(vote.IsCompleted); // still waiting for the admin

        await change.CommitAsync(); // the request is shipped now
        using var response = await vote.WaitAsync(TimeSpan.FromSeconds(10));

        // Before M8, the vote checked "open" in step 2 and wrote anyway.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await VotesAsync(requestId)); // no vote on a decided request
    }

    [Fact]
    public async Task A_vote_waiting_on_a_change_that_rolls_back_lands() // A8: the control
    {
        // The same as above, but the admin changes their mind. Proves the
        // test above refuses because of the status, not because of waiting.
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId);
        var (admin, change) = await HoldAsync($"UPDATE feature_requests SET status = 'shipped' WHERE id = {requestId}");
        await using var _ = admin;

        var vote = SendAsync(HttpMethod.Put, $"/requests/{requestId}/vote", token);
        await WaitUntilARequestIsWaitingAsync(admin);
        await change.RollbackAsync(); // still open
        using var response = await vote.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await VotesAsync(requestId));
    }

    // ---------- A11, A12: the deferred races ----------

    [Fact]
    public async Task An_unvote_waiting_on_a_deletion_gets_404() // A11, PR #8's finding 6
    {
        // Before M8, the DELETE removed nothing (the cascade had) and
        // answered 200 {voteCount: 0} about a request that no longer existed.
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId, voterId: userId);
        var (admin, deletion) = await HoldAsync($"DELETE FROM feature_requests WHERE id = {requestId}");
        await using var _ = admin;

        var unvote = SendAsync(HttpMethod.Delete, $"/requests/{requestId}/vote", token);
        await WaitUntilARequestIsWaitingAsync(admin);
        await deletion.CommitAsync();
        using var response = await unvote.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_comment_waiting_on_a_deletion_gets_404() // A12, PR #10's finding 2
    {
        var (token, userId) = await SignedInUserAsync();
        var requestId = await CreateRequestAsync(userId);
        var (admin, deletion) = await HoldAsync($"DELETE FROM feature_requests WHERE id = {requestId}");
        await using var _ = admin;

        var comment = SendAsync(HttpMethod.Post, $"/requests/{requestId}/comments", token,
            new { body = "Just in time?", submissionKey = Guid.NewGuid().ToString() });
        await WaitUntilARequestIsWaitingAsync(admin);
        await deletion.CommitAsync();
        using var response = await comment.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM comments WHERE request_id = {requestId}"));
    }
}
