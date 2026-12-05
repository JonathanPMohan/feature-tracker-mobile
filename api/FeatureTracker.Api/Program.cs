// Program.cs: the entry point of the API, the code that runs on `dotnet run`.
//
// It uses "top-level statements": plain code at the top of the file, with no
// `class Program { static void Main() { ... } }` wrapper around it. The
// compiler adds that wrapper for you. Only one file per project may do this.
//
// The file has two phases, and the order matters:
//   1. builder: register services (configuration, logging, later the
//      database and auth), before the app exists.
//   2. app: describe how each HTTP request is handled (middleware and
//      endpoints), then start listening.
// In Next.js, the framework did both for you from the folder structure. Here
// they're explicit, which is why every new feature starts with a line here.

// ApiInfo lives in the FeatureTracker.Api namespace (ApiInfo.cs). This file
// can't declare a namespace, so it imports that one.
using System.Text.Json;
using System.Text.Json.Serialization;
using FeatureTracker.Api;
using FeatureTracker.Api.Admin;
using FeatureTracker.Api.Auth;
using FeatureTracker.Api.Commands;
using FeatureTracker.Api.Comments;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.RateLimiting;
using FeatureTracker.Api.Requests;
using FeatureTracker.Api.Votes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

// ---------- 1. Build: register services ----------

// CreateBuilder reads configuration from appsettings.json, then
// appsettings.{Environment}.json, then environment variables, then the
// command line (later sources win). It also sets up logging to the console.
// `args` are the command-line arguments, available here automatically.
var builder = WebApplication.CreateBuilder(args);

// The database (M2, B2–B4). AddDbContext registers AppDbContext as a scoped
// service: one instance per HTTP request, handed to any endpoint that lists
// it as a parameter (primer, section 7).
//
// The lambda runs when an AppDbContext is first needed, not now. So the
// connection string is read late, after every configuration source is
// loaded, including the one the integration tests add to point at their
// Testcontainers database (B12). `sp` is the service provider: the container
// of registered services, from which IConfiguration is read.
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    // ConnectionStrings:Default, from appsettings.Development.json on your
    // Mac (decision B) or from the tests. GetConnectionString returns null
    // if it's missing, and `??` turns that into a clear error instead of a
    // confusing one deep inside Npgsql.
    var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
        ?? throw new InvalidOperationException(
            "Missing connection string 'ConnectionStrings:Default'. " +
            "In development it's in appsettings.Development.json.");

    options
        .UseNpgsql(connectionString) // Postgres, through Npgsql
        .UseSnakeCaseNamingConvention(); // FeatureRequest.AuthorId → feature_request.author_id (decision C)
});

// Health checks (B7–B9): ASP.NET Core's built-in system. AddDbContextCheck
// asks EF Core "can you connect?" (it runs a trivial query).
builder.Services
    .AddHealthChecks()
    .AddDbContextCheck<AppDbContext>();

// ---------- Identity: users and passwords (M3) ----------
// AddIdentityCore registers Identity's services for AppUser: UserManager
// (create, find and update users; hash and check passwords) without any UI
// or cookie setup. The options set the rules:
builder.Services
    .AddIdentityCore<AppUser>(options =>
    {
        // U1: one account per email. Identity compares emails normalized
        // (upper-cased), so "Ann@x.com" and "ann@X.COM" are the same.
        options.User.RequireUniqueEmail = true;

        // We use the email as Identity's user name, and Identity's default
        // allowed characters for user names (a-z, 0-9 and -._@+) refuse
        // valid emails like o'brien@example.com or jöhn@example.com. Our own
        // validation already checks the email (RegisterValidation), so an
        // empty list means "allow any character" (/code-review on PR #5).
        options.User.AllowedUserNameCharacters = "";

        // U1: at least 8 characters, and no composition rules. Current NIST
        // guidance (SP 800-63B): length beats "must contain a symbol".
        // Identity's defaults require a digit, upper, lower and a symbol.
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredUniqueChars = 1;

        // U8, decision C: 5 wrong passwords in a row lock the account for
        // 5 minutes. Short on purpose, so nobody can lock a real user out
        // for long. The demo account opts out (LockoutEnabled = false on
        // that user, set by seed-demo).
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    // Store users in our database through EF Core (asp_net_users and
    // friends, which IdentityDbContext adds to AppDbContext).
    .AddEntityFrameworkStores<AppDbContext>()
    // SignInManager and the token providers our own endpoints use: the same
    // services MapIdentityApi uses inside (decision A), without its routes.
    .AddApiEndpoints();

// ---------- Authentication: who is this? ----------
// Bearer tokens: the phone sends `Authorization: Bearer <token>` with each
// request, and this handler turns a valid token back into the user's
// identity (a ClaimsPrincipal: "who"). The tokens are encrypted with
// ASP.NET Core's Data Protection keys, so the phone can't read them, only
// send them back. IdentityConstants.BearerScheme is Identity's name for it.
builder.Services
    .AddAuthentication(IdentityConstants.BearerScheme)
    .AddBearerToken(IdentityConstants.BearerScheme, options =>
    {
        // U6: Identity's defaults, written out so they're visible here.
        options.BearerTokenExpiration = TimeSpan.FromHours(1);
        options.RefreshTokenExpiration = TimeSpan.FromDays(14);
    });

// Authorization: "is this endpoint allowed for this user?". Endpoints that
// need a signed-in user say so with .RequireAuthorization(). Finer rules
// (admin, demo) are Jonathan's functions in Permissions.cs, called inside
// endpoints with the user loaded from the database (U7).
builder.Services.AddAuthorization();

// CurrentUser (step 1 of every endpoint, U7) needs the current request,
// which IHttpContextAccessor provides. Scoped: one per request.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();

// JSON: send enums as snake_case strings ("user", "admin", "in_progress")
// instead of numbers (0, 1, 2). The phone, the database and the CHECKs then
// use the same words. (M3 used camelCase, which would have sent
// RequestStatus.InProgress as "inProgress"; changed in M5.)
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));

    // Numbers must be JSON numbers. ASP.NET Core's default also accepts
    // "42" (a string) for a number, and the OpenAPI document then describes
    // every id as "integer or string", which the app's generated types would
    // copy as `number | string`. Strict: an id is a number.
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

// M5: the clock (the rate limiter reads it; tests replace it with a fake
// one), the rate limiter, and the board's queries. Scoped, like AppDbContext,
// which they use.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<RateLimiter>();
builder.Services.AddScoped<RequestQueries>();
builder.Services.AddScoped<VoteStore>(); // M6
builder.Services.AddScoped<CommentStore>(); // M7
builder.Services.AddScoped<AdminStore>(); // M8

// OpenAPI: the API describes its own endpoints and types (served at
// /openapi/v1.json, and written to api/openapi/ on every build). The app's
// TypeScript types are generated from it (M5).
builder.Services.AddOpenApi();

// M9, P8: Problem Details (RFC 9457) is the shape every refusal already has.
// This registers the writer the exception handler below uses for 500s.
builder.Services.AddProblemDetails();

var app = builder.Build();

// Terminal commands (U15, U16): `dotnet run -- make-admin <email>` or
// `-- seed-demo` run the command and exit, without starting the server.
// `is { } exitCode` means "a command ran, and here's its exit code".
if (await CommandLine.TryRunAsync(args, app.Services, Console.Out) is { } exitCode)
{
    return exitCode;
}

// M9, P8: an exception nobody caught becomes a 500 with a Problem Details
// body ({ type, title, status }), never the exception's message or stack
// trace, so the app (and anyone else) can always parse an error. Before
// this, it was a 500 with an empty body. The error itself goes to the log.
// Development keeps ASP.NET Core's developer exception page, with all the
// details, which only ever shows on your Mac. The Next.js comparison:
// production builds hide a server error's details behind a digest.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}

// Middleware: runs for every request, in this order, before the endpoint.
// UseAuthentication reads the bearer token (if any) and sets HttpContext.User.
// UseAuthorization then enforces .RequireAuthorization() on endpoints.
app.UseAuthentication();
app.UseAuthorization();

// ---------- 2. Handle requests: endpoints ----------

// A Minimal API endpoint: an HTTP verb, a route, and a function.
// The Next.js comparison: a route handler at app/route.ts exporting GET().
// Not a server action: this has its own URL and verb, and any HTTP client
// (the phone, curl, a browser) can call it.
//
// The function returns a C# object, and ASP.NET Core serializes it to JSON
// with property names in camelCase: ApiInfo.Name becomes "name". So the
// response is  {"name":"Feature Tracker API"}  with Content-Type
// application/json, and status 200.
app.MapGet("/", () => new ApiInfo("Feature Tracker API"));

// GET /health (B7–B9): 200 "Healthy" when every registered check passes,
// 503 "Unhealthy" when one fails. The default response is just that one
// word, on purpose: no connection string, host or error message, because
// this endpoint is public (B9). The details go to the server's log instead.
app.MapHealthChecks("/health");

// M3: /auth/register, /auth/login, /auth/refresh, /auth/demo and GET /me.
app.MapAuthEndpoints();
app.MapMeEndpoint();

// M5: the board, a request's page, and submitting.
app.MapBrowseEndpoints();
app.MapSubmitRequestEndpoint();

// M6: PUT and DELETE /requests/{id}/vote.
app.MapVoteEndpoints();
app.MapCommentEndpoints(); // M7
app.MapAdminEndpoints(); // M8

// GET /openapi/v1.json: the API's description, as JSON.
app.MapOpenApi();

// Start the web server and block until it's stopped (Ctrl+C). The address
// comes from Properties/launchSettings.json in development: 0.0.0.0:5080,
// meaning every network interface, not only localhost, so the phone on your
// Wi-Fi can reach it (B14).
app.Run();

// Program.cs returns an exit code (the commands above need one), so the
// normal path returns 0 when the server stops.
return 0;
