using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// The API's OpenAPI description (M5) lists every response the endpoints
// can give, so the app's generated types know about them too.
//
// Some results don't describe themselves to OpenAPI (the bearer handler's
// token JSON, a custom 429 result before the fix), and then a response
// silently goes missing from the description. /code-review on PR #7 found
// the 429s missing from /auth/register and /auth/demo; these tests keep
// them, and the others, there.
[Collection(PostgresCollection.Name)]
public sealed class OpenApiTests(PostgresFixture fixture)
{
    private async Task<string[]> ResponsesAsync(string path, string method = "post")
    {
        using var client = fixture.Factory.CreateClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        return document.GetProperty("paths").GetProperty(path).GetProperty(method)
            .GetProperty("responses").EnumerateObject().Select(r => r.Name).Order().ToArray();
    }

    // The document says whether each response has a body: "content" means a
    // Problem JSON the app may read; no "content" means just a status. The M6
    // walkthrough found these disagreeing: a visitor's 401 was declared a
    // Problem JSON, but the server sent an empty body. These send each refusal
    // for real and check the document tells the truth about its body, both
    // ways: the demo's 403 does have one (its message is the point, V10).
    public static TheoryData<string, string, string, HttpStatusCode> Refusals => new()
    {
        // what to send,                          document path,         method,   expected status
        { "visitor PUT /requests/1/vote",        "/requests/{id}/vote", "put",    HttpStatusCode.Unauthorized },
        { "visitor DELETE /requests/1/vote",     "/requests/{id}/vote", "delete", HttpStatusCode.Unauthorized },
        { "visitor POST /requests",              "/requests",           "post",   HttpStatusCode.Unauthorized },
        { "user PUT /requests/2147483000/vote",  "/requests/{id}/vote", "put",    HttpStatusCode.NotFound },
        { "demo PUT /requests/{open}/vote",      "/requests/{id}/vote", "put",    HttpStatusCode.Forbidden },
        { "badtoken GET /requests",              "/requests",           "get",    HttpStatusCode.Unauthorized }, // V2b
        { "badtoken GET /requests/1",            "/requests/{id}",      "get",    HttpStatusCode.Unauthorized },
        { "visitor GET /requests/2147483000",    "/requests/{id}",      "get",    HttpStatusCode.NotFound },
        { "visitor POST /requests/1/comments",   "/requests/{id}/comments", "post", HttpStatusCode.Unauthorized }, // M7
        { "user POST /requests/2147483000/comments", "/requests/{id}/comments", "post", HttpStatusCode.NotFound },
        { "demo POST /requests/{open}/comments", "/requests/{id}/comments", "post", HttpStatusCode.Forbidden },
        { "visitor GET /requests/2147483000/comments", "/requests/{id}/comments", "get", HttpStatusCode.NotFound },
        { "visitor PATCH /requests/1/status",    "/requests/{id}/status", "patch", HttpStatusCode.Unauthorized }, // M8
        { "user PATCH /requests/1/status",       "/requests/{id}/status", "patch", HttpStatusCode.Forbidden },
        { "visitor DELETE /requests/1",          "/requests/{id}",      "delete", HttpStatusCode.Unauthorized },
        { "user DELETE /requests/1",             "/requests/{id}",      "delete", HttpStatusCode.Forbidden },
        { "user DELETE /comments/1",             "/comments/{id}",      "delete", HttpStatusCode.Forbidden },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refusal_has_a_body_exactly_when_the_document_says_so(
        string send, string path, string method, HttpStatusCode expected)
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.SendAsync(await BuildAsync(client, send));
        Assert.Equal(expected, response.StatusCode);

        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var declared = document.GetProperty("paths").GetProperty(path).GetProperty(method)
            .GetProperty("responses").GetProperty(((int)expected).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var declaresBody = declared.TryGetProperty("content", out _);
        var hasBody = (await response.Content.ReadAsByteArrayAsync()).Length > 0;

        Assert.True(declaresBody == hasBody,
            $"{send}: the document says {(declaresBody ? "a body" : "no body")}, the server sent {(hasBody ? "one" : "none")}.");
    }

    // Turns a row's "who, method, path" into the request, signing in as needed.
    private async Task<HttpRequestMessage> BuildAsync(HttpClient client, string send)
    {
        var parts = send.Split(' ');
        var (who, method, url) = (parts[0], new HttpMethod(parts[1]), parts[2]);
        var request = new HttpRequestMessage(method, url);

        if (method == HttpMethod.Post || method == HttpMethod.Patch)
        {
            // Valid for any POST or PATCH here: each endpoint reads only its own fields.
            request.Content = JsonContent.Create(new
            {
                title = "A valid title",
                description = "A valid description.",
                body = "A valid comment.",
                submissionKey = Guid.NewGuid().ToString(),
                status = "shipped",
            });
        }

        if (who == "badtoken") // sent, but not one the server issued (V2b)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");
        }
        else if (who == "user")
        {
            var tokens = await RegisterAsync(client);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        }
        else if (who == "demo")
        {
            await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);
            using var demo = await client.PostAsync("/auth/demo", null);
            var token = (await demo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // Any open request will do: the demo is refused before the vote.
            var author = await RegisterAsync(client);
            using var me = await GetMeAsync(client, author.AccessToken);
            var authorId = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
            var id = await Sql.ScalarAsync<int>(fixture.ConnectionString, $"""
                INSERT INTO feature_requests (title, description, status, author_id)
                VALUES ('Body check', 'd', 'open', '{authorId}') RETURNING id
                """);
            request.RequestUri = new Uri(url.Replace("{open}", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), UriKind.Relative);
        }

        return request;
    }

    [Theory]
    [InlineData("/requests/{id}/vote", new[] { "200", "401", "403", "404", "429" }, "put")]    // M6
    [InlineData("/requests/{id}/vote", new[] { "200", "401", "403", "404", "429" }, "delete")]
    public async Task The_vote_endpoints_describe_every_response(string path, string[] expected, string method)
    {
        Assert.Equal(expected, await ResponsesAsync(path, method));
    }

    [Theory]
    [InlineData("/requests", new[] { "200", "401" })]               // V2b: a token sent but refused
    [InlineData("/requests/{id}", new[] { "200", "401", "404" })]
    [InlineData("/requests/{id}/comments", new[] { "200", "404" })]   // M7: open to all, ignores tokens
    public async Task The_browse_endpoints_describe_every_response(string path, string[] expected)
    {
        Assert.Equal(expected, await ResponsesAsync(path, "get"));
    }

    [Theory]
    [InlineData("/auth/register", new[] { "200", "400", "429" })] // tokens, field errors, 5 per hour per IP
    [InlineData("/auth/login", new[] { "200", "401" })]
    [InlineData("/auth/refresh", new[] { "200", "401" })]
    [InlineData("/auth/demo", new[] { "200", "429" })]            // 20 per hour per IP
    [InlineData("/requests", new[] { "201", "400", "401", "403", "429" })]
    [InlineData("/requests/{id}/comments", new[] { "200", "201", "400", "401", "403", "404", "409", "429" })] // M7
    public async Task Each_endpoint_describes_every_response_it_can_give(string path, string[] expected)
    {
        Assert.Equal(expected, await ResponsesAsync(path));
    }

    [Theory]
    [InlineData("/requests/{id}/status", "patch", new[] { "200", "400", "401", "403", "404" })] // M8
    [InlineData("/requests/{id}", "delete", new[] { "204", "401", "403", "404" })]
    [InlineData("/comments/{id}", "delete", new[] { "204", "401", "403", "404" })]
    public async Task The_admin_endpoints_describe_every_response(string path, string method, string[] expected)
    {
        Assert.Equal(expected, await ResponsesAsync(path, method));
    }
}
