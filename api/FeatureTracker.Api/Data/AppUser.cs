using Microsoft.AspNetCore.Identity;

namespace FeatureTracker.Api.Data;

/// <summary>
/// A user account: one row in <c>asp_net_users</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>: IdentityUser</c> means "inherit everything Identity needs": <c>Id</c>
/// (a string GUID), <c>Email</c>, <c>UserName</c> (we set it to the email),
/// <c>PasswordHash</c>, <c>SecurityStamp</c> (changes when credentials
/// change, which invalidates refresh tokens), and the lockout fields
/// (<c>AccessFailedCount</c>, <c>LockoutEnd</c>, <c>LockoutEnabled</c>).
/// The Better Auth comparison: those are the columns <c>auth:generate</c>
/// wrote into your old <c>user</c> table.
/// </para>
/// <para>
/// This class adds our own fields on top. <b>None of them may ever be set
/// from request input</b> (U11): no request DTO has <c>Role</c> or
/// <c>IsDemo</c>, so there's no way for a JSON body to reach them. That's
/// the C# version of Better Auth's <c>input: false</c>.
/// </para>
/// </remarks>
public class AppUser : IdentityUser
{
    /// <summary>
    /// The name shown next to requests and comments. 1–50 visible
    /// characters (U1), checked when registering. Never the email.
    /// </summary>
    public string DisplayName { get; set; } = "";

    public UserRole Role { get; set; } = UserRole.User;

    public bool IsDemo { get; set; }
}
