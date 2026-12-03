using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.Paging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FeatureTracker.Api.Requests;

/// <summary>GET /requests and GET /requests/{id}: browsing, for anyone (S1–S6).</summary>
public static class BrowseEndpoints
{
    public static IEndpointRouteBuilder MapBrowseEndpoints(this IEndpointRouteBuilder app)
    {
        // No RequireAuthorization: a visitor can browse (PLAN.md, U17).
        // .Produces(401): UnauthorizedHttpResult doesn't describe itself to
        // OpenAPI (Ok and NotFound do), so it's listed by hand (V2b).
        app.MapGet("/requests", ListAsync)
            .Produces(StatusCodes.Status401Unauthorized);

        // {id:int}: a route constraint. "abc", or a number too big for int,
        // doesn't match this route at all, so ASP.NET Core answers 404
        // before the code runs (S5).
        app.MapGet("/requests/{id:int}", GetAsync)
            .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }

    // Query string values arrive as strings (string?), so a bad ?page=abc
    // reaches our parser instead of failing ASP.NET Core's own binding.
    //
    // M6: these endpoints don't REQUIRE sign-in, but if a valid token comes
    // with the request, the rows say whether that user voted (V2). No token:
    // a visitor, HasVoted false. A token that doesn't check out: 401 (V2b).
    private static async Task<Results<Ok<RequestPage>, UnauthorizedHttpResult>> ListAsync(
        string? status, string? page, RequestQueries queries, CurrentUser currentUser, HttpContext http)
    {
        var (viewer, tokenRefused) = await IdentifyViewerAsync(http, currentUser);
        if (tokenRefused)
        {
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(await queries.ListAsync(StatusFilter.Parse(status), PageParam.Parse(page), viewer?.Id));
    }

    private static async Task<Results<Ok<RequestDetail>, NotFound, UnauthorizedHttpResult>> GetAsync(
        int id, RequestQueries queries, CurrentUser currentUser, HttpContext http)
    {
        var (viewer, tokenRefused) = await IdentifyViewerAsync(http, currentUser);
        if (tokenRefused)
        {
            return TypedResults.Unauthorized();
        }

        return await queries.GetAsync(id, viewer?.Id) is { } request
            ? TypedResults.Ok(request)
            : TypedResults.NotFound(); // 0, a deleted request, any id that isn't there
    }

    private static async Task<(AppUser? Viewer, bool TokenRefused)> IdentifyViewerAsync(
    HttpContext http, CurrentUser currentUser)
    {
        // Did the request carry a token, and did it check out?
        var auth = await http.AuthenticateAsync();

        // A token was sent but refused (expired, tampered, garbage):
        // an error, not a visitor, so the app refreshes and retries (V2b).
        if (auth.Failure is not null)
        {
            return (null, true);
        }

        // No token, or a valid one. CurrentUser gives the user, or null for a
        // visitor, including a valid token for a deleted account (M3).
        var viewer = await currentUser.GetAsync();
        return (viewer, false);
    }
}
