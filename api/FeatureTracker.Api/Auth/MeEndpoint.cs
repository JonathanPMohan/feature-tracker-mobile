using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FeatureTracker.Api.Auth;

/// <summary>The response of <c>GET /me</c> (U4).</summary>
/// <remarks>
/// A record listing exactly what the phone may see. Returning
/// <c>AppUser</c> itself would also send <c>PasswordHash</c>,
/// <c>SecurityStamp</c> and the lockout fields: a response type is an
/// allow-list. <c>Role</c> serializes as <c>"user"</c> or <c>"admin"</c>
/// (the JSON enum setting in Program.cs).
/// </remarks>
public sealed record MeResponse(string Id, string Email, string DisplayName, UserRole Role, bool IsDemo);

public static class MeEndpoint
{
    public static IEndpointRouteBuilder MapMeEndpoint(this IEndpointRouteBuilder app)
    {
        // RequireAuthorization: no valid token → 401 before this code runs.
        app.MapGet("/me", GetMeAsync).RequireAuthorization();
        return app;
    }

    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> GetMeAsync(CurrentUser currentUser)
    {
        // Step 1, from the database (U7): the role shown is the role now,
        // not the role when the token was issued.
        var user = await currentUser.GetAsync();
        if (user is null)
        {
            // A valid token for an account that no longer exists.
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(new MeResponse(user.Id, user.Email ?? "", user.DisplayName, user.Role, user.IsDemo));
    }
}
