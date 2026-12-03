using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Paging;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FeatureTracker.Api.Requests;

/// <summary>GET /requests and GET /requests/{id}: browsing, for anyone (S1–S6).</summary>
public static class BrowseEndpoints
{
    public static IEndpointRouteBuilder MapBrowseEndpoints(this IEndpointRouteBuilder app)
    {
        // No RequireAuthorization: a visitor can browse (PLAN.md, U17).
        app.MapGet("/requests", ListAsync);

        // {id:int}: a route constraint. "abc", or a number too big for int,
        // doesn't match this route at all, so ASP.NET Core answers 404
        // before the code runs (S5).
        app.MapGet("/requests/{id:int}", GetAsync);

        return app;
    }

    // Query string values arrive as strings (string?), so a bad ?page=abc
    // reaches our parser instead of failing ASP.NET Core's own binding.
    //
    // M6: these endpoints don't REQUIRE sign-in, but if a valid token comes
    // with the request, CurrentUser knows who it is, and the rows say
    // whether that user voted (V2). No token: a visitor, HasVoted false.
    private static async Task<Ok<RequestPage>> ListAsync(
        string? status, string? page, RequestQueries queries, CurrentUser currentUser) =>
        TypedResults.Ok(await queries.ListAsync(StatusFilter.Parse(status), PageParam.Parse(page), (await currentUser.GetAsync())?.Id));

    private static async Task<Results<Ok<RequestDetail>, NotFound>> GetAsync(
        int id, RequestQueries queries, CurrentUser currentUser) =>
        await queries.GetAsync(id, (await currentUser.GetAsync())?.Id) is { } request
            ? TypedResults.Ok(request)
            : TypedResults.NotFound(); // 0, a deleted request, any id that isn't there
}
