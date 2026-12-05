using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace FeatureTracker.Api.Comments;

/// <summary>One comment as the API shows it (C1): the author's name, never their email.</summary>
public sealed record CommentItem(int Id, string Body, string AuthorName, DateTimeOffset CreatedAt);

/// <summary>GET /requests/{id}/comments. A wrapper, not a bare array, so paging can be added later.</summary>
public sealed record CommentList(IReadOnlyList<CommentItem> Items);

/// <summary>What happened to an add (C12, decision D).</summary>
public enum AddOutcome
{
    /// <summary>A new comment: 201.</summary>
    Created,

    /// <summary>The key was already used for this same comment (a retry): 200 with it.</summary>
    Repeated,

    /// <summary>The key was already used for a different comment: 409, nothing changed.</summary>
    KeyUsedElsewhere,

    /// <summary>The request was deleted since step 2's lookup (before or just after the insert): 404.</summary>
    RequestGone,
}

/// <summary>
/// Reading and writing comments (M7). Step 5 of the comment endpoints, plus
/// the lookup Jonathan's step 2 needs.
/// </summary>
public sealed class CommentStore(AppDbContext db)
{
    /// <summary>Does this request exist? Jonathan's step 2 asks before <c>CanComment</c> (C8).</summary>
    public Task<bool> RequestExistsAsync(int requestId) =>
        db.FeatureRequests.AnyAsync(r => r.Id == requestId);

    /// <summary>
    /// A request's comments, oldest first (C1), or <c>null</c> if there's no
    /// such request (C8: 404, not an empty list).
    /// </summary>
    public async Task<CommentList?> ListAsync(int requestId)
    {
        if (!await RequestExistsAsync(requestId))
        {
            return null;
        }

        // Sorted BEFORE the Select: EF can't translate an OrderBy on a record
        // built by a constructor (found in M5). Id breaks exact ties in time.
        var items = await db.Comments
            .Where(c => c.RequestId == requestId)
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new CommentItem(c.Id, c.Body, c.Author.DisplayName, c.CreatedAt))
            .ToListAsync();
        return new CommentList(items);
    }

    /// <summary>
    /// Adds a comment, unless this author already used this key (C12).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>INSERT … ON CONFLICT (author_id, submission_key) DO NOTHING</c>: the
    /// same shape as M6's vote. M4's unique index decides, so twenty
    /// requests with one key at the same moment save one comment, with no
    /// exception and no read-then-write race. Then the comment that key
    /// saved is read back: the new one, or the earlier one.
    /// </para>
    /// <para>
    /// A repeat is the same comment only if it's on the same request with
    /// the same (cleaned) body: then it's a retry, and gets the saved
    /// comment (200). Anything else is a key reused for a different
    /// comment: 409 (decision D, option 2), and nothing changes.
    /// </para>
    /// </remarks>
    public async Task<(AddOutcome Outcome, CommentItem? Comment)> AddAsync(int requestId, string authorId, AddCommentInput input)
    {
        // M8 (A12): the request's row is locked FOR SHARE until the end, so
        // it can't be deleted between the insert and the read-back below.
        // Before M8, that gap was PR #10's finding 2. A deletion that came
        // first means no row here: the request is gone (404).
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await db.LockRequestForShareAsync(requestId) is null)
        {
            return (AddOutcome.RequestGone, null);
        }

        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO comments (request_id, author_id, body, submission_key)
            VALUES ({requestId}, {authorId}, {input.Body}, {input.SubmissionKey})
            ON CONFLICT (author_id, submission_key) DO NOTHING
            """);

        // SingleOrDefault, not Single. A row this call just inserted can't
        // vanish: it isn't committed yet, so nobody else can delete it. But
        // on a repeat (inserted == 0) the earlier comment is committed, and
        // an admin may delete it in the gap (M8). The request is locked, so
        // it still exists: the 404 below really means "your earlier comment
        // was deleted". Deferred: see the M8 spec's "Deleted comments and
        // their submission keys" (/code-review on PR #11, findings 3 and 4).
        var saved = await db.Comments
            .Where(c => c.AuthorId == authorId && c.SubmissionKey == input.SubmissionKey)
            .Select(c => new { c.RequestId, Item = new CommentItem(c.Id, c.Body, c.Author.DisplayName, c.CreatedAt) })
            .SingleOrDefaultAsync();
        await transaction.CommitAsync();

        if (saved is null)
        {
            return (AddOutcome.RequestGone, null);
        }

        if (inserted == 1)
        {
            return (AddOutcome.Created, saved.Item);
        }

        return saved.RequestId == requestId && saved.Item.Body == input.Body
            ? (AddOutcome.Repeated, saved.Item)
            : (AddOutcome.KeyUsedElsewhere, null);
    }
}

/// <summary>The comment endpoints' refusals with a message (C10, C12).</summary>
public static class CommentRefusals
{
    /// <summary>The 403 for a comment CanComment refused, with a message that says why.</summary>
    public static ProblemHttpResult Forbidden(string message) =>
        TypedResults.Problem(detail: message, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>The 409 for a key already used for a different comment (decision D).</summary>
    public static ProblemHttpResult KeyUsedElsewhere() =>
        TypedResults.Problem(
            detail: "Your earlier version of this comment was already posted.",
            statusCode: StatusCodes.Status409Conflict);
}
