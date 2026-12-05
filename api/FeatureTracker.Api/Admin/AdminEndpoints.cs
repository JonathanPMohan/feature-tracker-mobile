using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.Requests;

namespace FeatureTracker.Api.Admin;

/// <summary>
/// PATCH /requests/{id}/status, DELETE /requests/{id}, DELETE /comments/{id}:
/// M8, A1–A10. Steps 1 and 2 of each are Jonathan's, in the methods at the
/// bottom. No step 4: admin actions aren't rate-limited (the spec explains).
/// </summary>
public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        // {id:int}: "abc" or a number too big for int doesn't match the
        // route, so it's 404 before any code runs (A7). Each endpoint lists
        // every response it can give, for the OpenAPI document and the
        // app's types (checked by OpenApiTests, bodies included).
        app.MapPatch("/requests/{id:int}/status", SetStatusAsync)
            .Produces<RequestDetail>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized) // a visitor: no body
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        app.MapDelete("/requests/{id:int}", DeleteRequestAsync).WithDeleteResponses();
        app.MapDelete("/comments/{id:int}", DeleteCommentAsync).WithDeleteResponses();
        return app;
    }

    private static RouteHandlerBuilder WithDeleteResponses(this RouteHandlerBuilder endpoint) =>
        endpoint
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound); // none, or already deleted (decision E)

    // `SetStatusRequest? request`: optional, so a visitor who sends no body
    // still gets 401 from step 1, not a 400 from binding (A10, as M7).
    private static async Task<IResult> SetStatusAsync(
        int id, SetStatusRequest? request, CurrentUser currentUser, AdminStore admin, RequestQueries queries)
    {
        // 1. Who is this?  2. Are they allowed? Does the request exist?   (🧑 Jonathan)
        var (user, refusal) = await IdentifyAndAuthorizeStatusChangeAsync(id, currentUser, admin);
        if (user is null)
        {
            return refusal ?? TypedResults.Unauthorized();
        }

        // 3. Is the input valid? One of the five statuses (A3).
        var (status, errors) = AdminInput.Validate(request);
        if (status is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // 5. Do it, then answer with the request as the admin now sees it,
        //    so the app can show the change at once.
        if (!await admin.SetStatusAsync(id, status.Value))
        {
            return TypedResults.NotFound(); // deleted since step 2's lookup
        }

        return await queries.GetAsync(id, user.Id) is { } updated
            ? TypedResults.Ok(updated)
            : TypedResults.NotFound();
    }

    private static async Task<IResult> DeleteRequestAsync(int id, CurrentUser currentUser, AdminStore admin)
    {
        // 1. Who is this?  2. Are they allowed? Does the request exist?   (🧑 Jonathan)
        var (user, refusal) = await IdentifyAndAuthorizeRequestDeletionAsync(id, currentUser, admin);
        if (user is null)
        {
            return refusal ?? TypedResults.Unauthorized();
        }

        // 5. Do it. Its votes and comments go with it (A4). False: another
        //    admin deleted it since step 2 (decision E: 404, the app treats
        //    it as done).
        return await admin.DeleteRequestAsync(id) ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    private static async Task<IResult> DeleteCommentAsync(int id, CurrentUser currentUser, AdminStore admin)
    {
        // 1. Who is this?  2. Are they allowed? Does the comment exist?   (🧑 Jonathan)
        var (user, refusal) = await IdentifyAndAuthorizeCommentDeletionAsync(id, currentUser, admin);
        if (user is null)
        {
            return refusal ?? TypedResults.Unauthorized();
        }

        // 5. Do it: this comment only (A5).
        return await admin.DeleteCommentAsync(id) ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    /// <summary>Steps 1 and 2 for PATCH /requests/{id}/status, with <c>Permissions.CanChangeStatus</c>.</summary>
    private static Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeStatusChangeAsync(
        int requestId, CurrentUser currentUser, AdminStore admin) =>
        IdentifyAndAuthorizeAsync(
            currentUser,
            Permissions.CanChangeStatus,
            "Only admins can change a request's status.",
            () => admin.RequestExistsAsync(requestId));

    /// <summary>Steps 1 and 2 for DELETE /requests/{id}, with <c>Permissions.CanDeleteRequest</c>.</summary>
    private static Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeRequestDeletionAsync(
        int requestId, CurrentUser currentUser, AdminStore admin) =>
        IdentifyAndAuthorizeAsync(
            currentUser,
            Permissions.CanDeleteRequest,
            "Only admins can delete requests.",
            () => admin.RequestExistsAsync(requestId));

    /// <summary>Steps 1 and 2 for DELETE /comments/{id}, with <c>Permissions.CanDeleteComment</c>.</summary>
    private static Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeCommentDeletionAsync(
        int commentId, CurrentUser currentUser, AdminStore admin) =>
        IdentifyAndAuthorizeAsync(
            currentUser,
            Permissions.CanDeleteComment,
            "Only admins can delete comments.",
            () => admin.CommentExistsAsync(commentId));

    /// <summary>
    /// The shared steps: 401 for a visitor, then 403 if the check says no,
    /// then 404 if the thing doesn't exist. The lookup runs last, so a
    /// non-admin learns nothing about which ids exist (A10).
    /// </summary>
    private static async Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeAsync(
        CurrentUser currentUser,
        Func<AppUser?, bool> isAllowed,
        string refusalMessage,
        Func<Task<bool>> exists)
    {
        // 1. Who is this?
        var user = await currentUser.GetAsync();

        // 2a. Visitors must sign in (401).
        if (user is null)
        {
            return (null, TypedResults.Unauthorized());
        }

        // 2b. Is this user allowed? (403), before any lookup.
        if (!isAllowed(user))
        {
            return (null, AdminRefusals.Forbidden(refusalMessage));
        }

        // 2c. Does it exist? (404)
        if (!await exists())
        {
            return (null, TypedResults.NotFound());
        }

        return (user, null);
    }
}
