using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace FeatureTracker.Api.Admin;

/// <summary>
/// The admin endpoints' writes (M8), plus the lookups Jonathan's step 2 needs.
/// </summary>
/// <remarks>
/// Each write is one statement, built by EF's <c>ExecuteUpdateAsync</c> /
/// <c>ExecuteDeleteAsync</c>: no loading first. Each returns whether a row
/// was there, so a request or comment deleted since step 2's lookup is a
/// 404, not a crash (A7). The statement's own row lock is what #14's
/// <c>FOR SHARE</c> conflicts with: a status change or deletion waits for
/// votes and comments in progress, and they see its result afterwards.
/// </remarks>
public sealed class AdminStore(AppDbContext db)
{
    /// <summary>Does this request exist? Jonathan's step 2, after the permission check.</summary>
    public Task<bool> RequestExistsAsync(int requestId) =>
        db.FeatureRequests.AnyAsync(r => r.Id == requestId);

    /// <summary>Does this comment exist? Jonathan's step 2, after the permission check.</summary>
    public Task<bool> CommentExistsAsync(int commentId) =>
        db.Comments.AnyAsync(c => c.Id == commentId);

    /// <summary>Sets a request's status (A3). False if it no longer exists.</summary>
    public async Task<bool> SetStatusAsync(int requestId, RequestStatus status) =>
        await db.FeatureRequests
            .Where(r => r.Id == requestId)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, status)) == 1;

    /// <summary>
    /// Deletes a request; the database deletes its votes and comments with it
    /// (M4, D6: ON DELETE CASCADE, A4). False if it was already gone.
    /// </summary>
    public async Task<bool> DeleteRequestAsync(int requestId) =>
        await db.FeatureRequests.Where(r => r.Id == requestId).ExecuteDeleteAsync() == 1;

    /// <summary>Deletes one comment, nothing else (A5). False if it was already gone.</summary>
    public async Task<bool> DeleteCommentAsync(int commentId) =>
        await db.Comments.Where(c => c.Id == commentId).ExecuteDeleteAsync() == 1;
}

/// <summary>The admin endpoints' refusal with a message (A2).</summary>
public static class AdminRefusals
{
    /// <summary>The 403 for a signed-in non-admin, with a message that says why.</summary>
    public static ProblemHttpResult Forbidden(string message) =>
        TypedResults.Problem(detail: message, statusCode: StatusCodes.Status403Forbidden);
}
