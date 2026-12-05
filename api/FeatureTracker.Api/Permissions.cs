using System.Diagnostics.CodeAnalysis;
using FeatureTracker.Api.Data;

namespace FeatureTracker.Api;

/// <summary>
/// Every permission rule in the API, as small pure functions (Jonathan's).
/// </summary>
/// <remarks>
/// The same idea as <c>lib/permissions.ts</c> in your old project: no
/// database, no HTTP, only "given this user (and later this request), is
/// it allowed?". That's what makes each rule a fast unit test. Endpoints and
/// commands load the user, ask here, and act on the answer.
/// M5 to M8 add their checks beside this one.
/// </remarks>
public static class Permissions
{
    /// <summary>
    /// May this account be promoted to admin? Asked by the make-admin
    /// command (U15) before it changes anything.
    /// </summary>
    /// <remarks>
    /// The database refuses a demo admin too (U13), so a bug here is
    /// caught twice. Expected results (docs/specs/m3-auth.md, step 5):
    /// normal user true, demo false, existing admin (not demo) true.
    /// </remarks>
    public static bool CanBecomeAdmin(AppUser user)
    {
        return !user.IsDemo;
    }

    /// <summary>
    /// May this user submit a feature request? Asked by POST /requests (M5).
    /// </summary>
    /// <remarks>
    /// Expected results (docs/specs/m5-submit-and-browse.md): visitor
    /// (null) false; signed-in user, admin and the demo account true.
    /// </remarks>
    public static bool CanSubmitRequest([NotNullWhen(true)] AppUser? user)
    {
        return user is not null;
    }

    /// <summary>
    /// May this user vote (or take back a vote) on a request with this
    /// status? Asked by PUT and DELETE /requests/{id}/vote (M6).
    /// </summary>
    /// <remarks>
    /// A plain bool, not [NotNullWhen(true)]: it refuses signed-in users too
    /// (the demo, decided requests). Expected results
    /// (docs/specs/m6-voting.md): visitor false; user or admin true for
    /// open, planned and in progress (an allow-list, decision A), false for
    /// shipped and declined; the demo account false for any status
    /// (decision B).
    /// </remarks>
    public static bool CanVote(AppUser? user, RequestStatus status)
    {
        if (user is null)
        {
            return false; // visitors must sign in
        }

        if (user.IsDemo)
        {
            return false; // the shared demo account can't vote (decision B)
        }

        // Only active requests take votes: an allow-list, so a new status stays closed until decided (decision A).
        return status is RequestStatus.Open or RequestStatus.Planned or RequestStatus.InProgress;
    }

    /// <summary>
    /// May this user add a comment? Asked by POST /requests/{id}/comments
    /// (M7, C3, C10).
    /// </summary>
    /// <remarks>
    /// No status parameter: decision A allows comments on every status.
    /// Expected results (docs/specs/m7-comments.md): visitor false; user or
    /// admin true; the demo account false (decision B). Jonathan's decision:
    /// a plain bool with [NotNullWhen(true)], because true always means a
    /// signed-in user, while false can mean a visitor or the demo.
    /// </remarks>
    public static bool CanComment([NotNullWhen(true)] AppUser? user)
    {
        if (user is null)
        {
            return false; // visitors must sign in
        }

        if (user.IsDemo)
        {
            return false; // the shared demo account can't comment (decision B)
        }
        return true; // any signed-in user or admin may comment (decision A)

    }

    // ---------- M8: admin (decision C: one check per action) ----------
    // Expected results (docs/specs/m8-admin.md): visitor, user and demo
    // false; admin true. Jonathan's decision: a plain bool with
    // [NotNullWhen(true)], because true always means a signed-in admin.

    /// <summary>May this user change a request's status? Asked by PATCH /requests/{id}/status (A2).</summary>
    public static bool CanChangeStatus([NotNullWhen(true)] AppUser? user)
    {
        return user is { Role: UserRole.Admin };
    }

    /// <summary>May this user delete a request? Asked by DELETE /requests/{id} (A2).</summary>
    public static bool CanDeleteRequest([NotNullWhen(true)] AppUser? user)
    {
        return user is { Role: UserRole.Admin };
    }

    /// <summary>
    /// May this user delete a comment? Asked by DELETE /comments/{id} (A2).
    /// If authors may one day delete their own, only this one changes (and
    /// gains the comment as a parameter).
    /// </summary>
    public static bool CanDeleteComment([NotNullWhen(true)] AppUser? user)
    {
        return user is { Role: UserRole.Admin };
    }
}
