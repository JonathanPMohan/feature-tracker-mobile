using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FeatureTracker.Api.Commands;
using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// U8 (decision C: lockout, never for the demo) and U21 (decision D: the
// passwordless demo sign-in).
[Collection(PostgresCollection.Name)]
public sealed class LockoutAndDemoTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account() // U8
    {
        var email = UniqueEmail();
        await RegisterAsync(_client, email);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var wrong = await _client.PostAsJsonAsync("/auth/login", new { email, password = "wrong password!" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        // Now even the RIGHT password is refused, with a different message.
        using var right = await _client.PostAsJsonAsync("/auth/login", new { email, password = Password });

        Assert.Equal(HttpStatusCode.Unauthorized, right.StatusCode);
        Assert.Contains("Too many failed attempts", await DetailAsync(right));
    }

    [Fact]
    public async Task Four_wrong_passwords_dont_lock_the_account() // U8: the boundary
    {
        var email = UniqueEmail();
        await RegisterAsync(_client, email);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var wrong = await _client.PostAsJsonAsync("/auth/login", new { email, password = "wrong password!" });
        }

        using var right = await _client.PostAsJsonAsync("/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
    }

    [Fact]
    public async Task The_demo_account_never_locks() // U8, decision C
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);

        // Ten failed logins as the demo: one visitor trying to break it for
        // everyone.
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            using var wrong = await _client.PostAsJsonAsync("/auth/login",
                new { email = CommandLine.DemoEmail, password = "anything at all" });

            // Always the ordinary refusal, never "too many attempts".
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            Assert.Equal("Invalid email or password.", await DetailAsync(wrong));
        }

        // And the demo sign-in still works.
        using var demo = await _client.PostAsync("/auth/demo", null);
        Assert.Equal(HttpStatusCode.OK, demo.StatusCode);
    }

    [Fact]
    public async Task Demo_sign_in_needs_no_password_and_signs_into_the_demo() // U21, decision D
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);

        using var response = await _client.PostAsync("/auth/demo", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = (await response.Content.ReadFromJsonAsync<AccessTokenResponse>())!;
        using var me = await GetMeAsync(_client, tokens.AccessToken);
        var json = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(CommandLine.DemoEmail, json.GetProperty("email").GetString());
        Assert.True(json.GetProperty("isDemo").GetBoolean());
        Assert.Equal("user", json.GetProperty("role").GetString());
    }

    [Fact]
    public async Task The_demo_account_has_no_password_and_no_lockout() // decisions C and D, in the database
    {
        await CommandLine.SeedDemoAsync(fixture.Factory.Services, TextWriter.Null);

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var demo = await db.Users.SingleAsync(u => u.IsDemo);

        Assert.Null(demo.PasswordHash);     // so /auth/login can never succeed
        Assert.False(demo.LockoutEnabled);  // so it can never lock
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("detail").GetString();
    }
}
