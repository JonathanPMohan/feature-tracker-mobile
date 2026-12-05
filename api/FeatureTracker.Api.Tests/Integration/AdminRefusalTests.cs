using System.Net;
using static FeatureTracker.Api.Tests.Integration.AdminHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// 🧑 Jonathan's tests (M8, decision D): A2 and A10. Everyone but an admin is
// refused by every admin endpoint, and NOTHING changes.
//
// The first test is finished, as the pattern. The rest throw until you
// write them. The building blocks are in AdminHelpers.cs:
//   SignedInUserAsync(_client)         a normal user's (Token, Id)
//   DemoTokenAsync(_client, fixture)   the demo account's token
//   AdminAsync(_client, fixture)       an admin's (Token, Id), for A10's test
//   RequestWithAVoteAndACommentAsync(fixture, authorId)   something to act on
//   SendAsync(_client, method, path, token, body)          token null = a visitor
//   StatusAsync(fixture, requestId)    the status as stored (null: deleted)
//   CountAsync(fixture, table, where)  e.g. CountAsync(fixture, "comments", $"id = {commentId}")
//
// For each test: arrange (who, and a target), act (one request), assert
// (the status code AND that the database is unchanged). Name the rule in a
// comment, as the other test files do.
[Collection(PostgresCollection.Name)]
public sealed class AdminRefusalTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    // ---------- PATCH /requests/{id}/status ----------

    [Fact]
    public async Task A_visitor_cant_change_a_status() // A2: 401, nothing changes
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, authorId);

        using var response = await SendAsync(_client, HttpMethod.Patch, $"/requests/{requestId}/status",
            token: null, new { status = "shipped" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("open", await StatusAsync(fixture, requestId)); // unchanged
    }

    [Fact]
    public async Task A_user_cant_change_a_status() // A2: 403, nothing changes
    {
        var (token, userId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, userId);

        using var response = await SendAsync(_client, HttpMethod.Patch, $"/requests/{requestId}/status",
            token, new { status = "shipped" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("open", await StatusAsync(fixture, requestId)); // unchanged
    }

    [Fact]
    public async Task The_demo_cant_change_a_status() // A2: 403, nothing changes
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, authorId);
        var demoToken = await DemoTokenAsync(_client, fixture);

        using var response = await SendAsync(_client, HttpMethod.Patch, $"/requests/{requestId}/status",
            demoToken, new { status = "shipped" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("open", await StatusAsync(fixture, requestId)); // unchanged
    }

    // ---------- DELETE /requests/{id} ----------

    [Fact]
    public async Task A_visitor_cant_delete_a_request() // A2: 401; the request, its vote and comment remain
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, authorId);

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/requests/{requestId}", token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertRequestRemainsAsync(requestId);
    }

    [Fact]
    public async Task A_user_cant_delete_a_request() // A2: 403; the request, its vote and comment remain
    {
        var (token, userId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, userId);

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/requests/{requestId}", token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertRequestRemainsAsync(requestId);
    }

    [Fact]
    public async Task The_demo_cant_delete_a_request() // A2: 403; the request, its vote and comment remain
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, authorId);
        var demoToken = await DemoTokenAsync(_client, fixture);

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/requests/{requestId}", demoToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertRequestRemainsAsync(requestId);
    }

    // ---------- DELETE /comments/{id} ----------

    [Fact]
    public async Task A_visitor_cant_delete_a_comment() // A2: 401; the comment remains
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        var (_, commentId) = await RequestWithAVoteAndACommentAsync(fixture, authorId);

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/comments/{commentId}", token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, await CountAsync(fixture, "comments", $"id = {commentId}"));
    }

    [Fact]
    public async Task A_user_cant_delete_a_comment() // A2: 403; the comment remains (even the user's own: authors can't, yet)
    {
        // The user wrote this comment themselves, and still can't delete it.
        var (token, userId) = await SignedInUserAsync(_client);
        var (_, commentId) = await RequestWithAVoteAndACommentAsync(fixture, userId);

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/comments/{commentId}", token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await CountAsync(fixture, "comments", $"id = {commentId}"));
    }

    [Fact]
    public async Task The_demo_cant_delete_a_comment() // A2: 403; the comment remains
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        var (_, commentId) = await RequestWithAVoteAndACommentAsync(fixture, authorId);
        var demoToken = await DemoTokenAsync(_client, fixture);

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/comments/{commentId}", demoToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await CountAsync(fixture, "comments", $"id = {commentId}"));
    }

    // ---------- A10: the order ----------

    [Fact]
    public async Task A_non_admin_gets_403_even_for_an_id_that_doesnt_exist() // A10: allowed? comes before exists?
    {
        const int missingId = 2147483000;
        var (token, _) = await SignedInUserAsync(_client);
        var (adminToken, _) = await AdminAsync(_client, fixture);

        // First prove the id really doesn't exist: an admin gets 404.
        using (var asAdmin = await SendAsync(_client, HttpMethod.Delete, $"/requests/{missingId}", adminToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, asAdmin.StatusCode);
        }

        // A non-admin gets 403 for all three endpoints, so they learn nothing about which ids exist.
        using var status = await SendAsync(_client, HttpMethod.Patch, $"/requests/{missingId}/status",
            token, new { status = "shipped" });
        using var deleteRequest = await SendAsync(_client, HttpMethod.Delete, $"/requests/{missingId}", token);
        using var deleteComment = await SendAsync(_client, HttpMethod.Delete, $"/comments/{missingId}", token);

        Assert.Equal(HttpStatusCode.Forbidden, status.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deleteRequest.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deleteComment.StatusCode);
    }

    /// <summary>The request is still open, with its one vote and one comment.</summary>
    private async Task AssertRequestRemainsAsync(int requestId)
    {
        Assert.Equal("open", await StatusAsync(fixture, requestId));
        Assert.Equal(1, await CountAsync(fixture, "votes", $"request_id = {requestId}"));
        Assert.Equal(1, await CountAsync(fixture, "comments", $"request_id = {requestId}"));
    }
}

