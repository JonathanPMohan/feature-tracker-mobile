using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FeatureTracker.Api.Comments;

/// <summary>
/// GET and POST /requests/{id}/comments: M7, C1–C13. Steps 1, 2 and 4 of
/// the POST are Jonathan's, in the methods below <see cref="AddAsync"/>.
/// </summary>
public static class CommentEndpoints
{
    public static IEndpointRouteBuilder MapCommentEndpoints(this IEndpointRouteBuilder app)
    {
        // {id:int}: "abc" or a number too big for int doesn't match the
        // route, so it's 404 before any code runs (C8).
        //
        // GET is the same for everyone (nothing in it is about you), so it
        // takes no CurrentUser and ignores tokens: no V2b 401 here.
        app.MapGet("/requests/{id:int}/comments", ListAsync);

        // Every response the POST can give, for the OpenAPI document and the
        // app's generated types (and checked by OpenApiTests, including
        // which ones have a body).
        app.MapPost("/requests/{id:int}/comments", AddAsync)
            .Produces<CommentItem>(StatusCodes.Status201Created)
            .Produces<CommentItem>(StatusCodes.Status200OK) // a retry with the same key and text (decision D)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized) // a visitor: no body, just the status
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        return app;
    }

    private static async Task<Results<Ok<CommentList>, NotFound>> ListAsync(int id, CommentStore comments) =>
        await comments.ListAsync(id) is { } list
            ? TypedResults.Ok(list)
            : TypedResults.NotFound();

    // `AddCommentRequest? request`: the ? makes the body optional, so a
    // visitor who sends no body at all still gets 401 from step 1, not a 400
    // from ASP.NET Core's binding (C9). Step 3 treats a missing body as empty.
    private static async Task<IResult> AddAsync(
        int id, AddCommentRequest? request, CurrentUser currentUser, CommentStore comments, RateLimiter rateLimiter)
    {
        // 1. Who is this?  2. Are they allowed?   (🧑 Jonathan)
        var (user, refusal) = await IdentifyAndAuthorizeAsync(id, currentUser, comments);
        if (user is null)
        {
            return refusal ?? TypedResults.Unauthorized();
        }

        // 3. Is the input valid? (C5, C11)
        var (input, errors) = CommentInput.Validate(request);
        if (input is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // 4. Under the rate limit?   (🧑 Jonathan)
        if (await CheckRateLimitAsync(user, rateLimiter) is { } tooMany)
        {
            return tooMany;
        }

        // 5. Do it. The database decides whether this key is new (C12); the
        //    409 can only be known here, by the insert itself, so it comes
        //    after step 4 on purpose (the spec's decision D explains why).
        var (outcome, comment) = await comments.AddAsync(id, user.Id, input);
        return outcome switch
        {
            // No Location header: a 201's Location should point at the new
            // comment, and comments have no URL of their own (/code-review on
            // PR #10, finding 5). The body carries the comment.
            AddOutcome.Created => TypedResults.Created((string?)null, comment),
            AddOutcome.Repeated => TypedResults.Ok(comment),
            AddOutcome.KeyUsedElsewhere => CommentRefusals.KeyUsedElsewhere(),
            AddOutcome.Removed => CommentRefusals.Removed(), // M9, P9
            _ => TypedResults.NotFound(), // RequestGone: deleted since step 2's lookup
        };
    }

    private static async Task<(AppUser? User, IResult? Refusal)> IdentifyAndAuthorizeAsync(
     int requestId, CurrentUser currentUser, CommentStore comments)
    {
        // 1. Who is this?
        var user = await currentUser.GetAsync();

        // 2a. Visitors must sign in, before looking up the request.
        if (user is null)
        {
            return (null, TypedResults.Unauthorized());
        }

        // 2b. Does the request exist?
        if (!await comments.RequestExistsAsync(requestId))
        {
            return (null, TypedResults.NotFound());
        }

        // 2c. May they comment? Only the demo account is refused (decision B).
        if (!Permissions.CanComment(user))
        {
            return (null, CommentRefusals.Forbidden("The demo account can't comment. Sign up to join the conversation."));
        }

        return (user, null);
    }

    private static async Task<IResult?> CheckRateLimitAsync(AppUser user, RateLimiter rateLimiter)
    {
        var result = await rateLimiter.TryConsumeAsync(
            RateLimitSubject.ForUser(user),
            RateLimitAction.Comment);

        if (result is RateLimitResult.Refused refused)
        {
            return RateLimitResponses.TooManyRequests(refused.RetryAfter);
        }

        return null;
    }
}
