using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.RateLimiting;

namespace FeatureTracker.Api.Requests;

/// <summary>The response of a successful submit: where the new request is.</summary>
public sealed record CreatedRequest(int Id);

/// <summary>
/// POST /requests (M5, S7–S16). The five steps are visible in
/// <see cref="SubmitAsync"/>; steps 1, 2 and 4 are Jonathan's, in the two
/// methods below it.
/// </summary>
public static class SubmitRequestEndpoint
{
    public static IEndpointRouteBuilder MapSubmitRequestEndpoint(this IEndpointRouteBuilder app)
    {
        // The responses this endpoint can give, listed for the OpenAPI
        // document (and so for the app's generated types). They're listed by
        // hand because the handler returns IResult: its refusals come from
        // Jonathan's methods.
        app.MapPost("/requests", SubmitAsync)
            .Produces<CreatedRequest>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized) // a visitor: no body, just the status
            .Produces(StatusCodes.Status403Forbidden) // TypedResults.Forbid(): no body
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        return app;
    }

    private static async Task<IResult> SubmitAsync(
        SubmitRequestRequest request,
        CurrentUser currentUser,
        RateLimiter rateLimiter,
        AppDbContext db)
    {
        // 1. Who is this?  2. Are they allowed?   (🧑 Jonathan)
        var (user, refusal) = await IdentifyAndAuthorizeAsync(currentUser);
        if (user is null)
        {
            // A visitor or a refused user: Jonathan's method says how.
            return refusal ?? TypedResults.Unauthorized();
        }

        // 3. Is the input valid?
        var (input, errors) = RequestInput.Validate(request);
        if (input is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // 4. Under the rate limit?   (🧑 Jonathan)
        if (await CheckRateLimitAsync(user, rateLimiter) is { } tooMany)
        {
            return tooMany;
        }

        // 5. Do it: the request AND the author's vote (S10). Adding the vote
        // to the request's Votes list makes EF insert both in ONE
        // SaveChanges, and SaveChanges runs in one transaction: if the vote
        // insert fails, the request is rolled back too. Your old M5 did the
        // same with an explicit db.transaction(...).
        var created = new FeatureRequest
        {
            Title = input.Title,
            Description = input.Description,
            AuthorId = user.Id,
        };
        created.Votes.Add(new Vote { UserId = user.Id });
        db.FeatureRequests.Add(created);
        await db.SaveChangesAsync(); // EF fills in created.Id from the database

        return TypedResults.Created($"/requests/{created.Id}", new CreatedRequest(created.Id));
    }

    /// <summary>
    /// Steps 1 and 2 (🧑 Jonathan, M5).
    /// </summary>
    /// <returns>
    /// The signed-in user if they may submit, with no refusal. Otherwise no
    /// user, and the refusal to send:
    /// <c>TypedResults.Unauthorized()</c> (401) for a visitor,
    /// <c>TypedResults.Forbid()</c> (403) if <c>Permissions.CanSubmitRequest</c> says no.
    /// </returns>
    /// <remarks>
    /// Step 1 is <c>await currentUser.GetAsync()</c> (M3). The visitor check
    /// comes before validation: your old M5's /code-review finding 7.
    /// Make the method <c>async</c> when you write it.
    /// </remarks>
    private static async Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeAsync(CurrentUser currentUser)
    {
        // 1. Who is this?
        var user = await currentUser.GetAsync();

        // 2a. Visitors must sign in (401).
        if (user is null)
        {
            return (null, TypedResults.Unauthorized());
        }

        // 2b. Signed in, but may they submit? (403)
        if (!Permissions.CanSubmitRequest(user))
        {
            return (null, TypedResults.Forbid());
        }

        return (user, null);
    }
    private static async Task<IResult?> CheckRateLimitAsync(AppUser user, RateLimiter rateLimiter)
    {
        var result = await rateLimiter.TryConsumeAsync(
            RateLimitSubject.ForUser(user),
            RateLimitAction.Submit);

        if (result is RateLimitResult.Refused refused)
        {
            return RateLimitResponses.TooManyRequests(refused.RetryAfter);
        }

        return null;
    }
}
