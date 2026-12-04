using FeatureTracker.Api.Requests;

namespace FeatureTracker.Api.Comments;

/// <summary>
/// POST /requests/{id}/comments: what the phone may send. Nothing else can
/// be set: not the author, not the date (U11's lesson).
/// </summary>
/// <remarks>
/// <c>SubmissionKey</c> is a string, not a <c>Guid</c>, on purpose. If it
/// were a Guid, a key like "abc" would fail ASP.NET Core's JSON binding
/// before our code runs, so a visitor sending one would get 400 instead of
/// 401 (C9: the visitor check comes first). As a string, it reaches step 3,
/// which says exactly what's wrong.
/// </remarks>
public sealed record AddCommentRequest(string? Body, string? SubmissionKey);

/// <summary>A comment that passed validation: its body cleaned up, its key parsed.</summary>
public sealed record AddCommentInput(string Body, Guid SubmissionKey);

/// <summary>
/// C5 and C11: a pure function, like M5's <see cref="RequestInput"/>, and
/// sharing its text rules.
/// </summary>
public static class CommentInput
{
    public const int BodyMaxLength = 2000; // the column's limit too (M4, D3)

    public static (AddCommentInput? Input, Dictionary<string, string[]> Errors) Validate(AddCommentRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        var body = RequestInput.Clean(request?.Body);

        RequestInput.CheckText(errors, "body", body, BodyMaxLength, "Write a comment.");

        // C11: a key the app made. Guid.Empty (all zeros) is refused too:
        // it isn't random, so it means "no key". Saved through EF it would be
        // left out of the INSERT, and the database's random default would
        // make every retry a new comment (M4's /code-review); saved through
        // our SQL, every comment an author sent with it would be "the same
        // comment". The app always sends a key, so this message is for
        // whoever calls the API by hand.
        if (!Guid.TryParse(request?.SubmissionKey, out var key) || key == Guid.Empty)
        {
            errors["submissionKey"] = ["Send a submissionKey: a random UUID, made once per comment."];
        }

        return errors.Count == 0 ? (new AddCommentInput(body, key), errors) : (null, errors);
    }
}
