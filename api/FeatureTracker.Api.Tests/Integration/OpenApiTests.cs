using System.Net.Http.Json;
using System.Text.Json;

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

    [Theory]
    [InlineData("/auth/register", new[] { "200", "400", "429" })] // tokens, field errors, 5 per hour per IP
    [InlineData("/auth/login", new[] { "200", "401" })]
    [InlineData("/auth/refresh", new[] { "200", "401" })]
    [InlineData("/auth/demo", new[] { "200", "429" })]            // 20 per hour per IP
    [InlineData("/requests", new[] { "201", "400", "401", "403", "429" })]
    public async Task Each_endpoint_describes_every_response_it_can_give(string path, string[] expected)
    {
        Assert.Equal(expected, await ResponsesAsync(path));
    }
}
