using FeatureTracker.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FeatureTracker.Api.Commands;

/// <summary>
/// Admin commands run from the terminal instead of starting the web server:
/// <c>dotnet run --project api/FeatureTracker.Api -- make-admin &lt;email&gt;</c>
/// and <c>… -- seed-demo</c>. Everything after <c>--</c> goes to the app as
/// <c>args</c>, not to <c>dotnet run</c>.
/// </summary>
/// <remarks>
/// The Next.js comparison: your <c>npm run make-admin</c> script. Here the
/// commands live inside the API, so they use the same configuration,
/// database connection and Identity services as the endpoints, with no
/// second copy of that setup. They run with the Development settings, so on
/// your Mac they change your Docker database.
/// </remarks>
public static class CommandLine
{
    /// <summary>
    /// Runs the command in <paramref name="args"/>, or returns <c>null</c>
    /// if there isn't one (start the web server as usual).
    /// The number returned is the process's exit code: 0 success, 1 refused,
    /// 2 wrong usage. Scripts and CI read it.
    /// </summary>
    public static async Task<int?> TryRunAsync(string[] args, IServiceProvider services, TextWriter output)
    {
        // A list pattern: matches by shape, like destructuring in TypeScript.
        // ["make-admin", var email] means "exactly two items, the first is
        // make-admin; call the second email".
        switch (args)
        {
            case ["make-admin", var email]:
                return await MakeAdminAsync(services, email, output);
            case ["seed-demo"]:
                return await SeedDemoAsync(services, output);
            case ["make-admin", ..] or ["seed-demo", ..]:
                await output.WriteLineAsync("Usage: make-admin <email> | seed-demo");
                return 2;
            default:
                return null;
        }
    }

    /// <summary>The demo account's email. A reserved test domain (RFC 2606), never a real inbox.</summary>
    public const string DemoEmail = "demo@example.com";

    // ---------- make-admin <email> (U15) ----------
    public static async Task<int> MakeAdminAsync(IServiceProvider services, string email, TextWriter output)
    {
        // A scope: a mini-request, so AppDbContext and UserManager (scoped
        // services) are created fresh and disposed at the end.
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            await output.WriteLineAsync($"No account with the email {email}.");
            return 1;
        }

        // Jonathan's check, asked before anything changes.
        if (!Permissions.CanBecomeAdmin(user))
        {
            await output.WriteLineAsync($"{email} can't become an admin: the demo account can never be an admin.");
            return 1;
        }

        if (user.Role == UserRole.Admin)
        {
            await output.WriteLineAsync($"{email} is already an admin. Nothing changed.");
            return 0;
        }

        user.Role = UserRole.Admin;
        try
        {
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded)
            {
                await output.WriteLineAsync($"Couldn't promote {email}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
                return 1;
            }
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation } pg)
        {
            // The database's own refusal (U13), if CanBecomeAdmin ever let
            // the demo through. The constraint's name says which rule.
            await output.WriteLineAsync($"The database refused: {pg.ConstraintName}.");
            return 1;
        }

        await output.WriteLineAsync($"{email} is now an admin.");
        return 0;
    }

    // ---------- seed-demo (U16) ----------
    public static async Task<int> SeedDemoAsync(IServiceProvider services, TextWriter output)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        // Safe to run twice: if a demo account exists, do nothing.
        if (await db.Users.AnyAsync(u => u.IsDemo))
        {
            await output.WriteLineAsync("The demo account already exists. Nothing changed.");
            return 0;
        }

        // IsDemo is set here, in server code, never from a request (U11).
        var demo = new AppUser
        {
            UserName = DemoEmail,
            Email = DemoEmail,
            DisplayName = "Demo User",
            IsDemo = true,
        };

        // CreateAsync without a password: the demo has none, so /auth/login
        // can never sign into it. Only /auth/demo can (decision D).
        var created = await users.CreateAsync(demo);
        if (!created.Succeeded)
        {
            await output.WriteLineAsync($"Couldn't create the demo account: {string.Join(" ", created.Errors.Select(e => e.Description))}");
            return 1;
        }

        // Decision C: the demo never locks. Identity turns lockout on for
        // every new account (Lockout.AllowedForNewUsers), so switch it off.
        await users.SetLockoutEnabledAsync(demo, false);

        await output.WriteLineAsync($"Created the demo account ({DemoEmail}).");
        return 0;
    }
}
