using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace FeatureTracker.Api.Votes;

/// <summary>The response of PUT and DELETE /requests/{id}/vote: the server's answer (V5).</summary>
public sealed record VoteResponse(int VoteCount, bool HasVoted);

/// <summary>
/// Reading and writing votes (M6). Step 5 of the vote endpoints, plus the
/// lookup Jonathan's step 2 needs.
/// </summary>
public sealed class VoteStore(AppDbContext db)
{
    /// <summary>
    /// The request's status, or <c>null</c> if there's no such request: the
    /// one fact <c>CanVote</c> needs about it (decision A).
    /// </summary>
    public Task<RequestStatus?> FindStatusAsync(int requestId) =>
        db.FeatureRequests
            .Where(r => r.Id == requestId)
            // (RequestStatus?): without the cast, a missing request would
            // come back as the enum's default, Open, not as null.
            .Select(r => (RequestStatus?)r.Status)
            .SingleOrDefaultAsync();

    /// <summary>
    /// Sets this user's vote to yes or no, then reads the new count (V4),
    /// all under the request's row lock (M8, issue #14).
    /// </summary>
    /// <param name="mayStillVote">
    /// Jonathan's check on the status as it is NOW, under the lock: <c>null</c>
    /// to go ahead, or the refusal to send.
    /// </param>
    /// <returns>
    /// The new count; or the refusal; or neither, if the request no longer
    /// exists (404, for a vote or an unvote alike: A11).
    /// </returns>
    /// <remarks>
    /// <para>
    /// "Set", not "flip", so both are safe to repeat:
    /// - yes: <c>INSERT … ON CONFLICT DO NOTHING</c>. A second yes hits
    ///   Jonathan's (request_id, user_id) primary key and does nothing.
    /// - no: <c>DELETE</c>. A second no deletes nothing.
    /// </para>
    /// <para>
    /// The transaction (M8): step 2 checked the status earlier, without a
    /// lock, so an admin could have changed it since. Here the row is locked
    /// <c>FOR SHARE</c>, the status read again, and asked about again, and the
    /// vote written, before anything can change it. Commit releases the
    /// lock. Returning early without committing rolls back: nothing was
    /// written yet anyway.
    /// </para>
    /// <para>
    /// No foreign-key catch any more: with the row locked, the request
    /// can't be deleted before the insert (it was PR #8's finding 6, and it
    /// caught a missing user's error too).
    /// <c>ExecuteSqlInterpolatedAsync</c> turns each <c>{value}</c> into a SQL
    /// parameter, never pasted text.
    /// </para>
    /// </remarks>
    public async Task<(VoteResponse? Response, IResult? Refusal)> SetVoteAsync(
        int requestId, string userId, bool voted, Func<RequestStatus, IResult?> mayStillVote)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        var status = await db.LockRequestForShareAsync(requestId);
        if (status is null)
        {
            return (null, null); // deleted since step 2: 404, also for an unvote (A11)
        }

        if (mayStillVote(status.Value) is { } refusal)
        {
            return (null, refusal); // decided since step 2 (#14)
        }

        if (voted)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO votes (request_id, user_id) VALUES ({requestId}, {userId}) ON CONFLICT DO NOTHING");
        }
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM votes WHERE request_id = {requestId} AND user_id = {userId}");
        }

        var count = await db.Votes.CountAsync(v => v.RequestId == requestId);
        await transaction.CommitAsync();
        return (new VoteResponse(count, voted), null);
    }
}

/// <summary>The 403 for a vote CanVote refused (V10), with a message that says why.</summary>
public static class VoteRefusals
{
    public static ProblemHttpResult Forbidden(string message) =>
        TypedResults.Problem(detail: message, statusCode: StatusCodes.Status403Forbidden);
}
