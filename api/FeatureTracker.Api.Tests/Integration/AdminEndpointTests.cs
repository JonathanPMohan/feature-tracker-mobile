using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static FeatureTracker.Api.Tests.Integration.AdminHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// The admin endpoints as an admin uses them (A3, A4, A7, A9, A10, and
// decision A's frozen and reopened votes). Who is REFUSED is in Jonathan's
// AdminRefusalTests. Until his M8 pieces are written, these fail with
// "M8: Jonathan's…".
[Collection(PostgresCollection.Name)]
public sealed class AdminEndpointTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    private async Task<(string AdminToken, int RequestId, int CommentId)> AdminAndTargetAsync()
    {
        var (adminToken, _) = await AdminAsync(_client, fixture);
        var (_, authorId) = await SignedInUserAsync(_client);
        var (requestId, commentId) = await RequestWithAVoteAndACommentAsync(fixture, authorId);
        return (adminToken, requestId, commentId);
    }

    private Task<HttpResponseMessage> SetStatusAsync(object requestId, string? token, object? body) =>
        SendAsync(_client, HttpMethod.Patch, $"/requests/{requestId}/status", token, body);

    // ---------- Changing a status ----------

    [Fact]
    public async Task An_admin_changes_a_status_and_gets_the_request_back() // A3
    {
        var (adminToken, requestId, _) = await AdminAndTargetAsync();

        using var response = await SetStatusAsync(requestId, adminToken, new { status = "in_progress" });
        var request = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("in_progress", request.GetProperty("status").GetString()); // the app shows it at once
        Assert.Equal(1, request.GetProperty("voteCount").GetInt32());
        Assert.Equal("in_progress", await StatusAsync(fixture, requestId));
    }

    [Fact]
    public async Task Shipping_freezes_the_votes_and_reopening_unfreezes_them() // decision A, with M6's CanVote
    {
        // Any status to any status: shipped by mistake → back to planned.
        // Nothing about votes is stored; CanVote reads the status each time.
        var (adminToken, requestId, _) = await AdminAndTargetAsync();
        var (voterToken, _) = await SignedInUserAsync(_client);

        using var shipped = await SetStatusAsync(requestId, adminToken, new { status = "shipped" });
        using var frozen = await SendAsync(_client, HttpMethod.Put, $"/requests/{requestId}/vote", voterToken);
        using var planned = await SetStatusAsync(requestId, adminToken, new { status = "planned" });
        using var reopened = await SendAsync(_client, HttpMethod.Put, $"/requests/{requestId}/vote", voterToken);

        Assert.Equal(HttpStatusCode.Forbidden, frozen.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        Assert.Equal(2, await CountAsync(fixture, "votes", $"request_id = {requestId}")); // the author's and this one
    }

    [Theory]
    [InlineData("sideways")]
    [InlineData("Shipped")]     // the C# name, not the API's spelling
    [InlineData("in progress")] // the screen's label, not the API's spelling
    [InlineData("")]
    public async Task An_unknown_status_is_400_on_its_field_and_changes_nothing(string status) // A3
    {
        var (adminToken, requestId, _) = await AdminAndTargetAsync();

        using var response = await SetStatusAsync(requestId, adminToken, new { status });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("status", out _));
        Assert.Equal("open", await StatusAsync(fixture, requestId));
    }

    [Fact]
    public async Task A_status_change_with_no_body_is_400() // A3, the optional body
    {
        var (adminToken, requestId, _) = await AdminAndTargetAsync();

        using var response = await SetStatusAsync(requestId, adminToken, body: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_visitor_with_no_body_and_a_bad_status_still_gets_401_first() // A10
    {
        using var noBody = await SetStatusAsync(2147483000, token: null, body: null);
        using var badStatus = await SetStatusAsync(2147483000, token: null, new { status = "sideways" });

        Assert.Equal(HttpStatusCode.Unauthorized, noBody.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, badStatus.StatusCode);
    }

    // ---------- Deleting ----------

    [Fact]
    public async Task An_admin_deletes_a_request_with_its_votes_and_comments() // A4
    {
        var (adminToken, requestId, _) = await AdminAndTargetAsync();

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/requests/{requestId}", adminToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(await StatusAsync(fixture, requestId));
        Assert.Equal(0, await CountAsync(fixture, "comments", $"request_id = {requestId}"));
    }

    [Fact]
    public async Task An_admin_deletes_one_comment() // A5
    {
        var (adminToken, requestId, commentId) = await AdminAndTargetAsync();

        using var response = await SendAsync(_client, HttpMethod.Delete, $"/comments/{commentId}", adminToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await CountAsync(fixture, "comments", $"id = {commentId}"));
        Assert.Equal("open", await StatusAsync(fixture, requestId)); // the request stays
    }

    [Theory]
    [InlineData("requests")]
    [InlineData("comments")]
    public async Task Deleting_twice_gets_404_the_second_time(string what) // A7, decision E
    {
        var (adminToken, requestId, commentId) = await AdminAndTargetAsync();
        var path = what == "requests" ? $"/requests/{requestId}" : $"/comments/{commentId}";

        using var first = await SendAsync(_client, HttpMethod.Delete, path, adminToken);
        using var second = await SendAsync(_client, HttpMethod.Delete, path, adminToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    [Theory]
    [InlineData("PATCH", "/requests/2147483000/status")] // no such request
    [InlineData("DELETE", "/requests/2147483000")]
    [InlineData("DELETE", "/comments/2147483000")]
    [InlineData("DELETE", "/requests/0")]
    [InlineData("DELETE", "/comments/abc")]              // not a number: the route doesn't match
    [InlineData("DELETE", "/requests/2147483648")]       // too big for int: the route doesn't match
    public async Task An_odd_id_is_404_for_an_admin(string method, string path) // A7
    {
        var (adminToken, _) = await AdminAsync(_client, fixture);

        using var response = await SendAsync(_client, new HttpMethod(method), path, adminToken, new { status = "shipped" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- A9: a demoted admin ----------

    [Fact]
    public async Task A_demoted_admin_is_refused_on_their_very_next_request() // A9, M3's U7
    {
        // The same token before and after: the role comes from the database
        // on every request, never from the token.
        var (adminToken, adminId) = await AdminAsync(_client, fixture);
        var (_, authorId) = await SignedInUserAsync(_client);
        var (requestId, _) = await RequestWithAVoteAndACommentAsync(fixture, authorId);

        using var before = await SetStatusAsync(requestId, adminToken, new { status = "planned" });
        await Sql.ExecuteAsync(fixture.ConnectionString, $"UPDATE asp_net_users SET role = 'user' WHERE id = '{adminId}'");
        using var after = await SetStatusAsync(requestId, adminToken, new { status = "shipped" });

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
        Assert.Equal("planned", await StatusAsync(fixture, requestId));
    }
}
