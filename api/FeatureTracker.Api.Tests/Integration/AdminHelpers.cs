using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

/// <summary>
/// Building blocks for the M8 admin tests (AdminEndpointTests, and
/// Jonathan's AdminRefusalTests): the four kinds of caller, something to act
/// on, and a way to send a request as each of them.
/// </summary>
internal static class AdminHelpers
{
    /// <summary>A normal signed-in user: their access token and id.</summary>
    public static async Task<(string Token, string Id)> SignedInUserAsync(HttpClient client)
    {
        var tokens = await RegisterAsync(client);
        using var me = await GetMeAsync(client, tokens.AccessToken);
        var id = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        return (tokens.AccessToken, id);
    }

    /// <summary>
    /// An admin, made the real way: register, then M3's make-admin command
    /// (the same code `dotnet run -- make-admin` runs). The token from before
    /// the promotion works: the role is read from the database on every
    /// request (U7), never from the token.
    /// </summary>
    public static async Task<(string Token, string Id)> AdminAsync(HttpClient client, PostgresFixture fixture)
    {
        var email = UniqueEmail();
        var tokens = await RegisterAsync(client, email);
        await CommandLine.MakeAdminAsync(fixture.Factory.Services, email, TextWriter.Null);
        using var me = await GetMeAsync(client, tokens.AccessToken);
        var id = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        return (tokens.AccessToken, id);
    }

    /// <summary>The shared demo account's token (seeded first, safe to repeat).</summary>
    public static async Task<string> DemoTokenAsync(HttpClient client, PostgresFixture fixture)
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);
        using var response = await client.PostAsync("/auth/demo", null);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    /// <summary>An open request by `authorId`, with one vote and one comment from them. Returns both ids.</summary>
    public static async Task<(int RequestId, int CommentId)> RequestWithAVoteAndACommentAsync(PostgresFixture fixture, string authorId)
    {
        var requestId = await Sql.ScalarAsync<int>(fixture.ConnectionString, $"""
            INSERT INTO feature_requests (title, description, author_id)
            VALUES ('Admin target', 'd', '{authorId}') RETURNING id
            """);
        await Sql.ExecuteAsync(fixture.ConnectionString,
            $"INSERT INTO votes (request_id, user_id) VALUES ({requestId}, '{authorId}')");
        var commentId = await Sql.ScalarAsync<int>(fixture.ConnectionString,
            $"INSERT INTO comments (request_id, author_id, body) VALUES ({requestId}, '{authorId}', 'A comment') RETURNING id");
        return (requestId, commentId);
    }

    /// <summary>Sends a request, with a token if given (null: a visitor), and a JSON body if given.</summary>
    public static Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, string? token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    /// <summary>The request's status as stored, or null if it's gone.</summary>
    public static Task<string?> StatusAsync(PostgresFixture fixture, int requestId) =>
        Sql.ScalarAsync<string?>(fixture.ConnectionString, $"SELECT status FROM feature_requests WHERE id = {requestId}");

    public static Task<long> CountAsync(PostgresFixture fixture, string table, string where) =>
        Sql.ScalarAsync<long>(fixture.ConnectionString, $"SELECT count(*) FROM {table} WHERE {where}");
}
