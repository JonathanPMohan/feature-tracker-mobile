using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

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
    /// Sets this user's vote to yes or no, then reads the new count (V4).
    /// Returns <c>null</c> if the request no longer exists.
    /// </summary>
    /// <remarks>
    /// "Set", not "flip", so both are safe to repeat:
    /// - yes: <c>INSERT … ON CONFLICT DO NOTHING</c>. A second yes hits
    ///   Jonathan's (request_id, user_id) primary key and does nothing.
    /// - no: <c>DELETE</c>. A second no deletes nothing.
    /// Neither needs to read first, so twenty at once can't race into two
    /// votes or an error: the database's key decides.
    /// <para>
    /// <c>ExecuteSqlInterpolatedAsync</c> turns each <c>{value}</c> in the
    /// string into a SQL parameter, never pasted text, so this is as safe
    /// as LINQ.
    /// </para>
    /// </remarks>
    public async Task<VoteResponse?> SetVoteAsync(int requestId, string userId, bool voted)
    {
        try
        {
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
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            // The request was deleted between step 2's lookup and this insert.
            // (Admins can delete requests from M8.) Same answer as "no such request".
            return null;
        }

        var count = await db.Votes.CountAsync(v => v.RequestId == requestId);
        return new VoteResponse(count, voted);
    }
}

/// <summary>The 403 for a vote CanVote refused (V10), with a message that says why.</summary>
public static class VoteRefusals
{
    public static ProblemHttpResult Forbidden(string message) =>
        TypedResults.Problem(detail: message, statusCode: StatusCodes.Status403Forbidden);
}
