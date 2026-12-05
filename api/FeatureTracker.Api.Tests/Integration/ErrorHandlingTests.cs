using System.Net;
using System.Text.Json;

namespace FeatureTracker.Api.Tests.Integration;

// M9, P8: an exception nobody caught answers 500 with a Problem Details body
// and no details. The way to make the real API throw, with no test-only
// endpoint: point it at a database where nothing listens, as HealthTests
// does. GET /requests then fails inside EF Core with an Npgsql exception
// whose message names the host. Before M9, the in-memory test client threw
// that exception at the test itself, and a real client got an empty 500.
[Collection(PostgresCollection.Name)]
public sealed class ErrorHandlingTests
{
    // Port 1: connection refused at once. Recognizable fake credentials, so
    // the test can check none of them leak.
    private const string UnreachableDatabase =
        "Host=127.0.0.1;Port=1;Database=leak_check_db;Username=leak_check_user;Password=leak_check_pw;Timeout=3";

    [Fact]
    public async Task An_unexpected_error_is_a_500_with_problem_details_and_no_details() // P8
    {
        await using var factory = new ApiFactory(UnreachableDatabase); // the "Testing" environment, not Development
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/requests");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        // The standard fields, so the app's readProblemDetail can parse it.
        using var json = JsonDocument.Parse(body);
        Assert.Equal(500, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("title").GetString()));

        // Nothing about what went wrong inside: no exception type, message,
        // stack trace or connection details.
        Assert.DoesNotContain("Npgsql", body);
        Assert.DoesNotContain("Exception", body);
        Assert.DoesNotContain("127.0.0.1", body);
        Assert.DoesNotContain("leak_check", body);
        Assert.DoesNotContain(" at ", body); // a stack trace's lines
    }

    [Fact]
    public async Task Refusals_keep_their_own_answers() // P8 changes only the uncaught case
    {
        // A 404 with no body stays a 404 with no body: the OpenAPI document
        // (and OpenApiTests) describe it that way.
        await using var factory = new ApiFactory(UnreachableDatabase);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/requests/abc");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }
}
