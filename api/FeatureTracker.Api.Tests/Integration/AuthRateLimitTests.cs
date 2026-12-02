using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;

namespace FeatureTracker.Api.Tests.Integration;

// S17: sign-up and the demo sign-in are limited per IP address, and the
// address comes from the connection, never from a header.
//
// Each test picks its own client IP and sends it in ApiFactory's test-only
// header (TestClientIp.Header). The real API never reads that header; it
// stands in for "this request came from this address".
[Collection(PostgresCollection.Name)]
public sealed class AuthRateLimitTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    // An address in 203.0.113.0/24, reserved for documentation (RFC 5737),
    // with a random last part so tests don't share a counter. (The default
    // random addresses come from a different range, 198.18.0.0/15.)
    private static string NewIp() => $"203.0.113.{Random.Shared.Next(1, 255)}";

    private async Task<HttpResponseMessage> RegisterFromAsync(string ip, string? email = null, Dictionary<string, string>? extraHeaders = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = email ?? AuthHelpers.UniqueEmail(),
                password = AuthHelpers.Password,
                displayName = "Rate Limited",
            }),
        };
        request.Headers.Add(TestClientIp.Header, ip);
        foreach (var (name, value) in extraHeaders ?? [])
        {
            request.Headers.Add(name, value);
        }

        return await _client.SendAsync(request);
    }

    // The sign-up counter for an IP, cleared first: NewIp has only 254 values,
    // so an address may have been used earlier in this test run.
    private Task ResetAsync(string ip) =>
        Sql.ExecuteAsync(fixture.ConnectionString, $"DELETE FROM rate_limit_counters WHERE subject = 'ip:{ip}'");

    [Fact]
    public async Task The_6th_sign_up_from_one_ip_in_an_hour_is_refused() // S17
    {
        var ip = NewIp();
        await ResetAsync(ip);
        for (var i = 1; i <= 5; i++)
        {
            using var allowed = await RegisterFromAsync(ip);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        var email = AuthHelpers.UniqueEmail();
        using var sixth = await RegisterFromAsync(ip, email);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.StartsWith("Try again in", (await sixth.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal(0, await Sql.ScalarAsync<long>(fixture.ConnectionString,
            $"SELECT count(*) FROM asp_net_users WHERE email = '{email}'")); // no account made
    }

    [Fact]
    public async Task Another_ip_can_still_sign_up() // S16, S17
    {
        var full = NewIp();
        await ResetAsync(full);
        for (var i = 1; i <= 5; i++)
        {
            using var allowed = await RegisterFromAsync(full);
        }

        var other = $"198.51.100.{Random.Shared.Next(1, 255)}"; // another documentation range
        await ResetAsync(other);
        using var response = await RegisterFromAsync(other);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_header_cant_change_the_ip() // S17: the reason M4 tightened the subject
    {
        // An attacker sends a different X-Forwarded-For with every request,
        // hoping each one counts as a new client. The API never reads it.
        var ip = NewIp();
        await ResetAsync(ip);
        for (var i = 1; i <= 5; i++)
        {
            using var allowed = await RegisterFromAsync(ip, extraHeaders: new() { ["X-Forwarded-For"] = $"10.0.0.{i}", ["X-Real-IP"] = $"10.0.1.{i}" });
        }

        using var sixth = await RegisterFromAsync(ip, extraHeaders: new() { ["X-Forwarded-For"] = "10.0.0.99", ["X-Real-IP"] = "10.0.1.99" });

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
    }

    [Fact]
    public async Task Invalid_sign_ups_use_no_quota() // S14 for sign-up: valid → limit
    {
        var ip = NewIp();
        await ResetAsync(ip);
        for (var i = 1; i <= 6; i++)
        {
            using var invalid = await RegisterFromAsync(ip, email: "not-an-email");
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using var valid = await RegisterFromAsync(ip);

        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task The_21st_demo_sign_in_from_one_ip_in_an_hour_is_refused() // S17, decision B
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);
        var ip = NewIp();
        await ResetAsync(ip);

        async Task<HttpResponseMessage> DemoAsync()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/auth/demo");
            request.Headers.Add(TestClientIp.Header, ip);
            return await _client.SendAsync(request);
        }

        for (var i = 1; i <= 20; i++)
        {
            using var allowed = await DemoAsync();
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var response = await DemoAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }
}
