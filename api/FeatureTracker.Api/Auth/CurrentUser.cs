using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Identity;

namespace FeatureTracker.Api.Auth;

/// <summary>
/// "Who is this?", step 1 of every endpoint: the signed-in user, loaded
/// fresh from the database, or <c>null</c> for a visitor.
/// </summary>
/// <remarks>
/// <para>
/// Your old <c>getCurrentUser()</c>. The bearer token only proves <i>who</i>
/// someone is: it carries their user id. Everything that decides what they
/// may do (role, demo) is read from the database here, on every request.
/// That's U7: a token lives up to an hour, so if the role came from the
/// token, a demoted admin would keep admin rights until it expired.
/// </para>
/// <para>
/// Registered as a scoped service (one per HTTP request), and it remembers
/// the user after the first load, so asking twice in one request costs one
/// query. <c>IHttpContextAccessor</c> gives it the current request's
/// <c>User</c> (the token's identity, set by UseAuthentication).
/// </para>
/// </remarks>
public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor, UserManager<AppUser> users)
{
    private AppUser? _user;
    private bool _loaded;

    /// <summary>The signed-in user from the database, or <c>null</c> for a visitor.</summary>
    public async Task<AppUser?> GetAsync()
    {
        if (!_loaded)
        {
            var principal = httpContextAccessor.HttpContext?.User;

            // GetUserAsync reads the user id from the token's claims, then
            // loads that row. A deleted account comes back null: treated as
            // a visitor, even though its token is still unexpired.
            _user = principal?.Identity?.IsAuthenticated == true
                ? await users.GetUserAsync(principal)
                : null;
            _loaded = true;
        }

        return _user;
    }
}
