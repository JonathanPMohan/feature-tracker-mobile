using FeatureTracker.Api.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FeatureTracker.Api.Tests.Integration;

// The rate-limit helper on its own (S12–S16, S18), against the real table.
// Endpoint-level limits (submit, sign-up) are tested in their own files.
[Collection(PostgresCollection.Name)]
public sealed class RateLimiterTests(PostgresFixture fixture) : IAsyncDisposable
{
    // A fake clock, so "an hour later" takes no time (S18, M3's FakeTimeProvider).
    // It starts at the real current time plus 7 ticks (700 nanoseconds), so
    // the time ALWAYS has detail finer than Postgres's microseconds. On
    // macOS, UtcNow never does, and a rounding bug only showed in CI on
    // Linux; with the extra ticks it shows on every machine.
    private readonly FakeTimeProvider _clock = new(
        new DateTimeOffset(DateTimeOffset.UtcNow.Ticks - DateTimeOffset.UtcNow.Ticks % TimeSpan.TicksPerMicrosecond + 7, TimeSpan.Zero));
    private ApiFactory? _factory;

    private ApiFactory Factory => _factory ??=
        new ApiFactory(fixture.ConnectionString, services => services.AddSingleton<TimeProvider>(_clock));

    // Each subject is new, so counters never collide with another test's.
    private static string NewSubject() => $"user:{Guid.NewGuid()}";

    // A fresh scope (a fresh RateLimiter and DbContext) per call, the way
    // each HTTP request gets its own.
    private async Task<RateLimitResult> ConsumeAsync(string subject, RateLimitAction action)
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<RateLimiter>().TryConsumeAsync(subject, action);
    }

    private Task<long> CountAsync(string subject, string action) =>
        Sql.ScalarAsync<long>(fixture.ConnectionString,
            $"SELECT coalesce(max(count), 0)::bigint FROM rate_limit_counters WHERE subject = '{subject}' AND action = '{action}'");

    [Fact]
    public async Task The_10th_submit_is_allowed_and_the_11th_refused() // S12
    {
        var subject = NewSubject();

        for (var i = 1; i <= 10; i++)
        {
            Assert.IsType<RateLimitResult.Allowed>(await ConsumeAsync(subject, RateLimitAction.Submit));
        }

        var eleventh = await ConsumeAsync(subject, RateLimitAction.Submit);

        // `is` with a pattern: the result IS a Refused, and here it is as one.
        var refused = Assert.IsType<RateLimitResult.Refused>(eleventh);
        Assert.InRange(refused.RetryAfter, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task A_refused_attempt_counts_nothing() // S14
    {
        var subject = NewSubject();
        for (var i = 1; i <= 12; i++)
        {
            await ConsumeAsync(subject, RateLimitAction.Submit); // 10 allowed, 2 refused
        }

        Assert.Equal(10, await CountAsync(subject, "submit"));
    }

    [Fact]
    public async Task Fifteen_at_the_same_moment_let_exactly_ten_through() // S13
    {
        // The race "read the count, check it in C#, then write" loses: several
        // requests read 9 at once and all write 10. One SQL statement can't.
        var subject = NewSubject();

        var results = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => ConsumeAsync(subject, RateLimitAction.Submit)));

        Assert.Equal(10, results.Count(r => r is RateLimitResult.Allowed));
        Assert.Equal(5, results.Count(r => r is RateLimitResult.Refused));
        Assert.Equal(10, await CountAsync(subject, "submit"));
    }

    [Fact]
    public async Task When_the_window_ends_the_count_starts_again() // S16, S18
    {
        var subject = NewSubject();
        for (var i = 1; i <= 10; i++)
        {
            await ConsumeAsync(subject, RateLimitAction.Submit);
        }

        _clock.Advance(TimeSpan.FromMinutes(59));
        var stillRefused = await ConsumeAsync(subject, RateLimitAction.Submit);

        _clock.Advance(TimeSpan.FromMinutes(1)); // the hour is over
        var allowedAgain = await ConsumeAsync(subject, RateLimitAction.Submit);

        Assert.IsType<RateLimitResult.Refused>(stillRefused);
        Assert.IsType<RateLimitResult.Allowed>(allowedAgain);
        Assert.Equal(1, await CountAsync(subject, "submit")); // a fresh window, counting from 1
    }

    [Fact]
    public async Task The_retry_time_is_what_is_left_of_the_window() // S12: "Try again in N minutes"
    {
        var subject = NewSubject();
        for (var i = 1; i <= 10; i++)
        {
            await ConsumeAsync(subject, RateLimitAction.Submit);
        }

        _clock.Advance(TimeSpan.FromMinutes(45));
        var refused = Assert.IsType<RateLimitResult.Refused>(await ConsumeAsync(subject, RateLimitAction.Submit));

        Assert.Equal(TimeSpan.FromMinutes(15), refused.RetryAfter);
        Assert.Equal("Try again in 15 minutes.", RateLimitResponses.Message(refused.RetryAfter));
    }

    [Fact]
    public async Task One_subject_at_its_limit_doesnt_affect_another() // S16
    {
        var full = NewSubject();
        for (var i = 1; i <= 10; i++)
        {
            await ConsumeAsync(full, RateLimitAction.Submit);
        }

        Assert.IsType<RateLimitResult.Allowed>(await ConsumeAsync(NewSubject(), RateLimitAction.Submit));
    }

    [Fact]
    public async Task Each_action_has_its_own_count() // S16: submits don't use up sign-ups
    {
        var subject = $"ip:{Guid.NewGuid():N}";
        for (var i = 1; i <= 5; i++)
        {
            await ConsumeAsync(subject, RateLimitAction.SignUp); // sign-up: 5 per hour, now full
        }

        Assert.IsType<RateLimitResult.Refused>(await ConsumeAsync(subject, RateLimitAction.SignUp));
        Assert.IsType<RateLimitResult.Allowed>(await ConsumeAsync(subject, RateLimitAction.DemoSignIn));
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }
}
