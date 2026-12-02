using FeatureTracker.Api.Data;
using FeatureTracker.Api.RateLimiting;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FeatureTracker.Api.Auth;

/// <summary>
/// POST /auth/register, /auth/login, /auth/refresh and /auth/demo
/// (M3, decisions A and D).
/// </summary>
/// <remarks>
/// <para>
/// Our own endpoints on Identity's services, instead of <c>MapIdentityApi</c>
/// (decision A). The login and refresh code follows what <c>MapIdentityApi</c>
/// does inside, so the token handling is Identity's own; we just don't
/// expose its other endpoints (password reset, 2FA, change email).
/// </para>
/// <para>
/// How tokens get to the phone: <c>SignInManager</c> signs the user in with
/// the bearer scheme (<c>IdentityConstants.BearerScheme</c>), and the bearer
/// handler writes the response itself:
/// <c>{ "tokenType": "Bearer", "accessToken": "…", "expiresIn": 3600, "refreshToken": "…" }</c>.
/// That's why the endpoints return <c>TypedResults.Empty</c> after signing
/// in: the body is already written.
/// </para>
/// <para>
/// <c>TypedResults</c> are typed HTTP responses: <c>Ok</c>,
/// <c>ValidationProblem</c> (400 with errors per field), <c>Problem</c>
/// (any status, with a message), <c>Challenge</c> (401). The
/// <c>Results&lt;A, B&gt;</c> return types list which ones an endpoint can
/// give, which M5's OpenAPI types will read.
/// </para>
/// </remarks>
public static class AuthEndpoints
{
    /// <summary>
    /// Adds the /auth endpoints. An extension method (<c>this</c> on the
    /// first parameter), so Program.cs can write <c>app.MapAuthEndpoints()</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // A route group: every endpoint below starts with /auth.
        var auth = app.MapGroup("/auth");

        // .Produces<AccessTokenResponse>(200): a successful sign-in returns
        // tokens, but the bearer handler writes that JSON, not the endpoint,
        // so OpenAPI can't see it unless told. (Before /code-review on PR #7
        // only /auth/demo showed a 200, and only by default.)
        auth.MapPost("/register", RegisterAsync).Produces<AccessTokenResponse>(StatusCodes.Status200OK);
        auth.MapPost("/login", LoginAsync).Produces<AccessTokenResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized); // wrong credentials, or locked
        auth.MapPost("/refresh", RefreshAsync).Produces<AccessTokenResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized); // an expired or tampered refresh token
        auth.MapPost("/demo", DemoSignInAsync).Produces<AccessTokenResponse>(StatusCodes.Status200OK);

        return app;
    }

    // ---------- POST /auth/register (U1, U11) ----------
    // The endpoint's parameters are filled in by ASP.NET Core: `request`
    // from the JSON body, the rest from the registered services (primer,
    // section 7).
    private static async Task<Results<EmptyHttpResult, ValidationProblem, TooManyRequestsHttpResult>> RegisterAsync(
        RegisterRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        RateLimiter rateLimiter,
        HttpContext httpContext)
    {
        // The five steps (CLAUDE.md):
        // 1. Who is this?        Anyone: registering needs no account.
        // 2. Are they allowed?   Anyone may register.
        // 3. Is the input valid?
        var (input, errors) = RegisterValidation.Validate(request);
        if (input is null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // 4. Under the rate limit? 5 sign-ups per hour per IP (S17). The IP
        //    comes from the connection, never a header (RateLimitSubject).
        var limit = await rateLimiter.TryConsumeAsync(
            RateLimitSubject.ForIp(httpContext.Connection.RemoteIpAddress), RateLimitAction.SignUp);
        if (limit is RateLimitResult.Refused refused)
        {
            return RateLimitResponses.TooManyRequests(refused.RetryAfter);
        }

        // 5. Do it. Role and IsDemo aren't set here, and can't be (U11):
        //    a new AppUser starts as Role.User, not demo, and the database
        //    defaults agree (U10, Jonathan's step 3).
        var user = new AppUser
        {
            UserName = input.Email, // Identity signs in by user name; ours is the email
            Email = input.Email,
            DisplayName = input.DisplayName,
        };

        IdentityResult result;
        try
        {
            // Hashes the password (U5), checks Identity's rules (unique
            // email, password length), and inserts the row.
            result = await users.CreateAsync(user, input.Password);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two registrations with the same email at the same moment: both
            // passed Identity's "does this email exist?" check, and the
            // database's unique index refused the second insert (U1's
            // database half). Same answer as the ordinary duplicate.
            return TypedResults.ValidationProblem(DuplicateEmail());
        }

        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(ToFieldErrors(result));
        }

        // Sign the new user straight in: the phone gets tokens in the same
        // response, so registering doesn't need a second "now log in" step.
        signIn.AuthenticationScheme = IdentityConstants.BearerScheme;
        await signIn.SignInAsync(user, isPersistent: false);
        return TypedResults.Empty;
    }

    // ---------- POST /auth/login (U2, U8) ----------
    private static async Task<Results<EmptyHttpResult, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        SignInManager<AppUser> signIn)
    {
        // 1–2: anyone may try. 3: nothing to validate beyond "present";
        // an empty email or password simply doesn't match.
        // 4: M5 adds a rate limit.
        signIn.AuthenticationScheme = IdentityConstants.BearerScheme;

        // lockoutOnFailure: true counts wrong passwords toward decision C's
        // lockout (5 in a row → 5 minutes). The demo account has lockout
        // disabled (seed-demo), and no password at all, so this can never
        // sign into it or lock it (decision D).
        var result = await signIn.PasswordSignInAsync(
            request.Email?.Trim() ?? "",
            request.Password ?? "",
            isPersistent: false,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            return TypedResults.Empty; // the bearer handler wrote the tokens
        }

        if (result.IsLockedOut)
        {
            // A trade-off, on purpose: saying "locked" tells someone the
            // account exists, but only after 5 failed tries on it, and a
            // real user deserves to know why they can't sign in.
            return TypedResults.Problem(
                detail: "Too many failed attempts. Try again in a few minutes.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        // U2: the same answer for an unknown email and a wrong password, so
        // this endpoint can't be used to find out who has an account.
        return TypedResults.Problem(
            detail: "Invalid email or password.",
            statusCode: StatusCodes.Status401Unauthorized);
    }

    // ---------- POST /auth/refresh (U3) ----------
    // Follows MapIdentityApi's refresh endpoint.
    private static async Task<Results<SignInHttpResult, ChallengeHttpResult>> RefreshAsync(
        RefreshRequest request,
        SignInManager<AppUser> signIn,
        IOptionsMonitor<BearerTokenOptions> bearerOptions,
        TimeProvider clock)
    {
        // A refresh token is an encrypted "ticket": who the user is, and when
        // it expires. Unprotect decrypts it, and returns null if it was
        // tampered with or made with different keys.
        var protector = bearerOptions.Get(IdentityConstants.BearerScheme).RefreshTokenProtector;
        var ticket = protector.Unprotect(request.RefreshToken);

        // Refuse (401) if: it didn't decrypt, it has expired (`clock` is the
        // app's TimeProvider, which the tests replace with a fake one), or
        // the user's security stamp has changed since it was issued (a
        // password change invalidates old refresh tokens) or the user is gone.
        if (ticket?.Properties.ExpiresUtc is not { } expiresUtc
            || clock.GetUtcNow() >= expiresUtc
            || await signIn.ValidateSecurityStampAsync(ticket.Principal) is not { } user)
        {
            return TypedResults.Challenge();
        }

        // Fresh tokens, for a fresh principal built from the database.
        var principal = await signIn.CreateUserPrincipalAsync(user);
        return TypedResults.SignIn(principal, authenticationScheme: IdentityConstants.BearerScheme);
    }

    // ---------- POST /auth/demo (U21, decision D) ----------
    private static async Task<Results<EmptyHttpResult, ProblemHttpResult, TooManyRequestsHttpResult>> DemoSignInAsync(
        AppDbContext db,
        SignInManager<AppUser> signIn,
        RateLimiter rateLimiter,
        HttpContext httpContext)
    {
        // No input at all, on purpose: this endpoint can only ever sign into
        // the one account marked IsDemo. There's nothing to pass that could
        // point it at anyone else.

        // 20 demo sign-ins per hour per IP (S17, decision B).
        var limit = await rateLimiter.TryConsumeAsync(
            RateLimitSubject.ForIp(httpContext.Connection.RemoteIpAddress), RateLimitAction.DemoSignIn);
        if (limit is RateLimitResult.Refused refused)
        {
            return RateLimitResponses.TooManyRequests(refused.RetryAfter);
        }

        var demo = await db.Users.SingleOrDefaultAsync(u => u.IsDemo);
        if (demo is null)
        {
            return TypedResults.Problem(
                detail: "The demo account isn't set up. Run: dotnet run --project api/FeatureTracker.Api -- seed-demo",
                statusCode: StatusCodes.Status404NotFound);
        }

        signIn.AuthenticationScheme = IdentityConstants.BearerScheme;
        await signIn.SignInAsync(demo, isPersistent: false);
        return TypedResults.Empty;
    }

    // ---------- Helpers ----------

    private static Dictionary<string, string[]> DuplicateEmail() =>
        new() { ["email"] = ["An account with this email already exists."] };

    /// <summary>
    /// Turns Identity's error codes into errors per field, so the app can
    /// show each one next to the right input.
    /// </summary>
    private static Dictionary<string, string[]> ToFieldErrors(IdentityResult result)
    {
        if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            return DuplicateEmail();
        }

        // Identity's own email and user-name checks: about the email, since
        // the user name IS the email. (Shouldn't happen now that any
        // character is allowed, but if it does, show it under Email.)
        if (result.Errors.Any(e => e.Code is "InvalidEmail" or "InvalidUserName"))
        {
            return new() { ["email"] = ["Enter a valid email address."] };
        }

        // Anything else from Identity is about the password (our own
        // validation already checked email and display name).
        return new() { ["password"] = result.Errors.Select(e => e.Description).ToArray() };
    }
}
