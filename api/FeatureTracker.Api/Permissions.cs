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
}
