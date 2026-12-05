using Microsoft.EntityFrameworkCore;

namespace FeatureTracker.Api.Data;

/// <summary>
/// Issue #14's lock (M8): read a request's status and hold a shared lock on
/// its row until the current transaction ends.
/// </summary>
/// <remarks>
/// <para>
/// <c>FOR SHARE</c> lets many votes (and comments) hold the lock together,
/// so they don't wait for each other. But an admin's status change (an
/// <c>UPDATE</c>) and a request's deletion (a <c>DELETE</c>) each need a lock
/// that conflicts with it. So while any vote holds it, the status can't
/// change and the request can't vanish; and a vote that takes it after a
/// change sees the new status, or no row at all.
/// </para>
/// <para>
/// Only meaningful inside a transaction: without one, Postgres releases the
/// lock as soon as this one statement ends. The Next.js comparison: your old
/// <c>withRequestLocked</c>, Drizzle's <c>.for("share")</c>.
/// </para>
/// </remarks>
public static class RequestLock
{
    /// <summary>The request's status, locked until the transaction ends; <c>null</c> if there's no such request.</summary>
    public static Task<RequestStatus?> LockRequestForShareAsync(this AppDbContext db, int requestId) =>
        // FromSql: our own SQL, as an EF query EF can still build on. EF
        // wraps it ("SELECT f.status FROM (…) AS f"), which Postgres allows
        // with a locking clause inside. {requestId} becomes a parameter.
        db.FeatureRequests
            .FromSql($"SELECT * FROM feature_requests WHERE id = {requestId} FOR SHARE")
            .Select(r => (RequestStatus?)r.Status)
            .SingleOrDefaultAsync();
}
