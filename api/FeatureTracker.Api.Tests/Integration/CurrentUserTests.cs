using System.Net.Http.Json;
using System.Text.Json;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// U7: permissions read the role from the database on every request, never
// from the token. Your old M8 added this as A9 after the fact; here it's a
// test from the start.
[Collection(PostgresCollection.Name)]
public sealed class CurrentUserTests(PostgresFixture fixture)
{
    [Fact]
    public async Task A_role_change_shows_on_the_very_next_request_with_the_same_token()
    {
        var email = UniqueEmail();
        using var client = fixture.Factory.CreateClient();
        var tokens = await RegisterAsync(client, email);

        // Promote, then demote, directly in the database. The token stays the
        // same the whole time: it was issued when the user was a 'user'.
        await ExecuteSqlAsync(fixture.Factory, $"UPDATE asp_net_users SET role = 'admin' WHERE email = '{email}'");
        var afterPromotion = await RoleFromMeAsync(client, tokens.AccessToken);

        await ExecuteSqlAsync(fixture.Factory, $"UPDATE asp_net_users SET role = 'user' WHERE email = '{email}'");
        var afterDemotion = await RoleFromMeAsync(client, tokens.AccessToken);

        // If the role came from the token, both would still say "user".
        // The demotion is the case that matters: a demoted admin must lose
        // admin rights now, not when their token expires an hour later.
        Assert.Equal("admin", afterPromotion);
        Assert.Equal("user", afterDemotion);
    }

    private static async Task<string?> RoleFromMeAsync(HttpClient client, string accessToken)
    {
        using var me = await GetMeAsync(client, accessToken);
        var json = await me.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("role").GetString();
    }
}
