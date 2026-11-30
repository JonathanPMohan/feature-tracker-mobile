using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// U6: access tokens last 1 hour, refresh tokens 14 days. Tested by moving a
// fake clock, not by waiting an hour.
//
// FakeTimeProvider is a TimeProvider (.NET's clock abstraction) that only
// moves when told: fakeClock.Advance(TimeSpan.FromMinutes(61)). The token
// handler and the refresh endpoint ask the app's TimeProvider for "now", so
// replacing it in this test's ApiFactory moves time for the whole app.
// Vitest's fake timers (vi.advanceTimersByTime) are the same idea.
[Collection(PostgresCollection.Name)]
public sealed class TokenLifetimeTests(PostgresFixture fixture)
{
    // Starts at the real current time, so encryption keys (which have their
    // own creation dates) are valid from the first request.
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    // An app on the same test database, with the fake clock swapped in.
    private ApiFactory CreateFactoryWithFakeClock() =>
        new(fixture.ConnectionString, services => services.AddSingleton<TimeProvider>(_clock));

    [Fact]
    public async Task An_access_token_works_for_an_hour_then_stops()
    {
        await using var factory = CreateFactoryWithFakeClock();
        using var client = factory.CreateClient();
        var tokens = await RegisterAsync(client);

        _clock.Advance(TimeSpan.FromMinutes(59));
        using var at59 = await GetMeAsync(client, tokens.AccessToken);

        _clock.Advance(TimeSpan.FromMinutes(2)); // 61 minutes in total
        using var at61 = await GetMeAsync(client, tokens.AccessToken);

        Assert.Equal(HttpStatusCode.OK, at59.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, at61.StatusCode);
    }

    [Fact]
    public async Task After_the_access_token_expires_a_refresh_gets_a_working_one() // U3 + U6, what U19 relies on
    {
        await using var factory = CreateFactoryWithFakeClock();
        using var client = factory.CreateClient();
        var tokens = await RegisterAsync(client);

        _clock.Advance(TimeSpan.FromMinutes(61));
        using var refresh = await client.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });
        var fresh = (await refresh.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Authentication.BearerToken.AccessTokenResponse>())!;
        using var me = await GetMeAsync(client, fresh.AccessToken);

        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_works_at_13_days()
    {
        await using var factory = CreateFactoryWithFakeClock();
        using var client = factory.CreateClient();
        var tokens = await RegisterAsync(client);

        _clock.Advance(TimeSpan.FromDays(13));
        using var refresh = await client.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_is_refused_at_15_days()
    {
        await using var factory = CreateFactoryWithFakeClock();
        using var client = factory.CreateClient();
        var tokens = await RegisterAsync(client);

        _clock.Advance(TimeSpan.FromDays(15));
        using var refresh = await client.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }
}
