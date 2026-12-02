using System.Data;
using System.Data.Common;
using FeatureTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FeatureTracker.Api.RateLimiting;

/// <summary>The answer to "may this subject do this action now?".</summary>
public abstract record RateLimitResult
{
    public sealed record Allowed : RateLimitResult;

    /// <summary>Refused; the window ends after <paramref name="RetryAfter"/>.</summary>
    public sealed record Refused(TimeSpan RetryAfter) : RateLimitResult;
}

/// <summary>
/// The rate-limit helper (M5, S12–S18), on Jonathan's
/// <c>rate_limit_counters</c> table. Step 4 of every write endpoint.
/// </summary>
/// <remarks>
/// Registered as scoped (one per request), like AppDbContext, whose
/// database connection it borrows.
/// </remarks>
public sealed class RateLimiter(AppDbContext db, TimeProvider clock)
{
    // The whole check-and-count is ONE statement (S13). In words:
    //
    //   Insert a counter with count 1 and a fresh window.
    //   If the counter already exists (ON CONFLICT on the primary key):
    //     - if its window has ended: start again at 1, with a fresh window
    //     - otherwise: add 1
    //   ...but only WHERE the window has ended, or the count is under the
    //   limit. If neither, nothing is updated and no row is returned:
    //   that's "refused".
    //
    // Postgres locks the row while it updates it, so two requests can't both
    // read 9 and both write 10. The bug this avoids, "read the count, check it
    // in C#, then write", is exactly what 15 simultaneous submits would break
    // (S13's test). Your old M5 helper was the same statement in Drizzle.
    //
    // `excluded` is Postgres's name for the row the INSERT tried to add.
    // @now comes from the app's TimeProvider, not the database's now(), so the
    // tests can move time with a fake clock (S18).
    private const string ConsumeSql = """
        INSERT INTO rate_limit_counters (subject, action, count, window_start)
        VALUES (@subject, @action, 1, @now)
        ON CONFLICT (subject, action) DO UPDATE
        SET count = CASE WHEN rate_limit_counters.window_start <= @now - @window
                         THEN 1 ELSE rate_limit_counters.count + 1 END,
            window_start = CASE WHEN rate_limit_counters.window_start <= @now - @window
                                THEN excluded.window_start ELSE rate_limit_counters.window_start END
        WHERE rate_limit_counters.window_start <= @now - @window
           OR rate_limit_counters.count < @max
        RETURNING count
        """;

    /// <summary>
    /// Counts one <paramref name="action"/> for <paramref name="subject"/> if
    /// it's under the limit. A refused attempt counts nothing (S14).
    /// </summary>
    public async Task<RateLimitResult> TryConsumeAsync(string subject, RateLimitAction action)
    {
        var limit = RateLimits.For(action);

        // Postgres keeps timestamps to the microsecond; .NET to 100
        // nanoseconds. Rounding "now" down to whole microseconds first means
        // the window_start the database stores is exactly the `now` used
        // here, so the retry time comes out exact. (Found by CI: on Linux,
        // UtcNow has 100 ns resolution and the retry came out 600 ns short;
        // on macOS, UtcNow has only microseconds, so it never showed.)
        var now = ToMicroseconds(clock.GetUtcNow());

        var connection = await OpenConnectionAsync();
        await using var consume = connection.CreateCommand();
        consume.CommandText = ConsumeSql;
        Add(consume, "subject", subject);
        Add(consume, "action", RateLimits.ToDb(action));
        Add(consume, "now", now);
        Add(consume, "window", limit.Window);
        Add(consume, "max", limit.Max);

        // A row back: counted and allowed. Nothing back: refused.
        if (await consume.ExecuteScalarAsync() is not null)
        {
            return new RateLimitResult.Allowed();
        }

        // Refused: when does this window end? (A second, read-only query.
        // If the window ended in between, "now" is fine: retry is 0.)
        await using var read = connection.CreateCommand();
        read.CommandText = "SELECT window_start FROM rate_limit_counters WHERE subject = @subject AND action = @action";
        Add(read, "subject", subject);
        Add(read, "action", RateLimits.ToDb(action));
        var windowStart = (DateTime)(await read.ExecuteScalarAsync())!; // Npgsql reads timestamptz as UTC DateTime

        var retryAfter = new DateTimeOffset(windowStart, TimeSpan.Zero) + limit.Window - now;
        return new RateLimitResult.Refused(retryAfter < TimeSpan.Zero ? TimeSpan.Zero : retryAfter);
    }

    private static DateTimeOffset ToMicroseconds(DateTimeOffset time) =>
        new(time.Ticks - time.Ticks % TimeSpan.TicksPerMicrosecond, time.Offset);

    // Uses the DbContext's own connection (opened once; EF closes it when the
    // request's DbContext is disposed). Plain ADO.NET, not EF Core: the SQL is
    // an INSERT … ON CONFLICT … RETURNING, which LINQ can't express.
    private async Task<DbConnection> OpenConnectionAsync()
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync();
        }

        return connection;
    }

    // Parameters, never string concatenation: the subject holds client data.
    private static void Add(DbCommand command, string name, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, value));
}

/// <summary>The 429 response for a refused rate limit (S12).</summary>
public static class RateLimitResponses
{
    /// <summary>
    /// "Try again in N minutes", rounded UP so it never says 0 (your old
    /// decision B), plus a standard <c>Retry-After</c> header in seconds.
    /// </summary>
    public static TooManyRequestsHttpResult TooManyRequests(TimeSpan retryAfter) => new(retryAfter);

    /// <summary>The message on its own, for tests and the app.</summary>
    public static string Message(TimeSpan retryAfter)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
        return minutes == 1 ? "Try again in 1 minute." : $"Try again in {minutes} minutes.";
    }

}

/// <summary>
/// A 429 response. An IResult is "something that writes a response"; this
/// one sets the Retry-After header, then writes the same Problem body as
/// other refusals. A concrete public type (not just IResult) so endpoints can
/// list it in their <c>Results&lt;…&gt;</c> return types.
/// </summary>
public sealed class TooManyRequestsHttpResult(TimeSpan retryAfter) : IResult
{
    public TimeSpan RetryAfter => retryAfter;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.Headers.RetryAfter =
            Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return TypedResults.Problem(detail: RateLimitResponses.Message(retryAfter), statusCode: StatusCodes.Status429TooManyRequests)
            .ExecuteAsync(httpContext);
    }
}
