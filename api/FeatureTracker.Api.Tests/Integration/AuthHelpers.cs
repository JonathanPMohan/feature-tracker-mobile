using System.Net.Http.Headers;
using System.Net.Http.Json;
using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FeatureTracker.Api.Tests.Integration;

/// <summary>
/// Shared steps for the M3 tests: register a user, call an endpoint with a
/// token, read and write the database directly.
/// </summary>
/// <remarks>
/// Every test registers its own user with a unique email. The tests share
/// one database (PostgresFixture), so unique emails keep them from seeing
/// each other's accounts, whatever order they run in.
/// </remarks>
internal static class AuthHelpers
{
    // A long passphrase: valid under U1's 8-character minimum.
    public const string Password = "correct horse battery staple";

    /// <summary>A fresh, never-used email, e.g. user-3f2a…@example.com.</summary>
    public static string UniqueEmail() => $"user-{Guid.NewGuid():N}@example.com";

    /// <summary>
    /// Registers through the real endpoint and returns the tokens from the
    /// response. <c>AccessTokenResponse</c> is Identity's own type for
    /// that JSON: tokenType, accessToken, expiresIn, refreshToken.
    /// </summary>
    public static async Task<AccessTokenResponse> RegisterAsync(
        HttpClient client, string? email = null, string displayName = "Test User")
    {
        using var response = await client.PostAsJsonAsync("/auth/register", new
        {
            email = email ?? UniqueEmail(),
            password = Password,
            displayName,
        });
        response.EnsureSuccessStatusCode(); // throws with the status if it wasn't 2xx
        return (await response.Content.ReadFromJsonAsync<AccessTokenResponse>())!;
    }

    /// <summary>GET /me with a bearer token, the way the phone sends it.</summary>
    public static Task<HttpResponseMessage> GetMeAsync(HttpClient client, string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        // The header every authenticated request carries:
        //   Authorization: Bearer <access token>
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request);
    }

    /// <summary>
    /// Runs SQL straight against the test database, bypassing the API and
    /// EF Core's model. That's how the tests prove the <b>database</b>
    /// rules hold "even from code that bypasses the app".
    /// </summary>
    public static async Task ExecuteSqlAsync(ApiFactory factory, string sql)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    /// <summary>
    /// Reads one text value with SQL. EF Core's SqlQueryRaw for a single
    /// value expects the column to be named "Value".
    /// </summary>
    public static async Task<string?> QueryTextAsync(ApiFactory factory, string sql)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Database.SqlQueryRaw<string?>(sql).SingleAsync();
    }

    /// <summary>
    /// Inserts a user with raw SQL, filling only the columns Identity
    /// requires. <paramref name="extraColumns"/> and
    /// <paramref name="extraValues"/> add more, like role or is_demo.
    /// </summary>
    public static Task InsertUserWithSqlAsync(
        ApiFactory factory, string email, string extraColumns = "", string extraValues = "")
    {
        var upper = email.ToUpperInvariant();
        return ExecuteSqlAsync(factory, $"""
            INSERT INTO asp_net_users
                (id, user_name, normalized_user_name, email, normalized_email, display_name,
                 email_confirmed, phone_number_confirmed, two_factor_enabled,
                 lockout_enabled, access_failed_count{extraColumns})
            VALUES
                ('{Guid.NewGuid()}', '{email}', '{upper}', '{email}', '{upper}', 'Raw SQL User',
                 false, false, false, true, 0{extraValues})
            """);
    }
}
