using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.RateLimiting;

namespace FeatureTracker.Api.Votes;

/// <summary>
/// PUT /requests/{id}/vote ("set my vote to yes") and DELETE ("to no"):
/// M6, V1–V10. Steps 1, 2 and 4 are Jonathan's, in the methods below
/// <see cref="SetVoteAsync"/>.
/// </summary>
public static class VoteEndpoints
{
    public static IEndpointRouteBuilder MapVoteEndpoints(this IEndpointRouteBuilder app)
    {
        // {id:int}: "abc" or a number too big for int doesn't match the
        // route, so it's 404 before any code runs (V8).
        app.MapPut("/requests/{id:int}/vote",
                (int id, CurrentUser currentUser, VoteStore votes, RateLimiter rateLimiter) =>
                    SetVoteAsync(id, voted: true, currentUser, votes, rateLimiter))
            .WithResponses();
        app.MapDelete("/requests/{id:int}/vote",
                (int id, CurrentUser currentUser, VoteStore votes, RateLimiter rateLimiter) =>
                    SetVoteAsync(id, voted: false, currentUser, votes, rateLimiter))
            .WithResponses();
        return app;
    }

    // Every response these endpoints can give, for the OpenAPI document and
    // the app's generated types (and checked by OpenApiTests).
    private static RouteHandlerBuilder WithResponses(this RouteHandlerBuilder endpoint) =>
        endpoint
            .Produces<VoteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized) // a visitor: no body, just the status
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound) // no such request: no body either
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

    private static async Task<IResult> SetVoteAsync(
        int id, bool voted, CurrentUser currentUser, VoteStore votes, RateLimiter rateLimiter)
    {
        // 1. Who is this?  2. Are they allowed?   (🧑 Jonathan)
        var (user, refusal) = await IdentifyAndAuthorizeAsync(id, currentUser, votes);
        if (user is null)
        {
            return refusal ?? TypedResults.Unauthorized();
        }

        // 3. Is the input valid? Nothing left to check: the id is an int (the
        //    route), and yes or no is the HTTP method itself.

        // 4. Under the rate limit?   (🧑 Jonathan)
        if (await CheckRateLimitAsync(user, rateLimiter) is { } tooMany)
        {
            return tooMany;
        }

        // 5. Do it: set the vote, read the new count (V4).
        return await votes.SetVoteAsync(id, user.Id, voted) is { } result
            ? TypedResults.Ok(result)
            : TypedResults.NotFound(); // deleted since step 2's lookup
    }

    private static async Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeAsync(
    int requestId, CurrentUser currentUser, VoteStore votes)
    {
        // 1. Who is this?
        var user = await currentUser.GetAsync();

        // 2a. Visitors must sign in, before looking up the request (V9).
        if (user is null)
        {
            return (null, TypedResults.Unauthorized());
        }

        // 2b. Does the request exist?
        var status = await votes.FindStatusAsync(requestId);
        if (status is null)
        {
            return (null, TypedResults.NotFound());
        }

        // 2c. May they vote on it? Say why not, so they know what they can do (V10).
        if (!Permissions.CanVote(user, status.Value))
        {
            var message = user.IsDemo
                ? "The demo account can't vote. Sign up to vote on requests."
                : "Voting is closed: this request has been decided.";
            return (null, VoteRefusals.Forbidden(message));
        }

        return (user, null);
    }

    /// <summary>
    /// Step 4 (🧑 Jonathan, M6): 60 vote changes per user per minute (V7).
    /// The same shape as M5's, with <c>RateLimitAction.Vote</c>.
    /// </summary>
    /// <returns><c>null</c> if allowed (and counted), or the 429 to send.</returns>
    private static async Task<IResult?> CheckRateLimitAsync(AppUser user, RateLimiter rateLimiter)
    {
        var result = await rateLimiter.TryConsumeAsync(
            RateLimitSubject.ForUser(user),
            RateLimitAction.Vote);

        if (result is RateLimitResult.Refused refused)
        {
            return RateLimitResponses.TooManyRequests(refused.RetryAfter);
        }

        return null;
    }
}
