using FeatureTracker.Api.Auth;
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

    /// <summary>The demo account's email (see <see cref="DemoAccount"/>).</summary>
    public const string DemoEmail = DemoAccount.Email;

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

        // Safe to run twice: if a demo account exists, make sure it's ready
        // (lockout off) and stop.
        if (await db.Users.AnyAsync(u => u.IsDemo))
        {
            return await EnsureDemoReadyAsync(services, output);
        }

        // The demo's email belongs to an ordinary account: someone registered
        // it before registration reserved it. A person has to decide what
        // happens to that account, so stop with a clear message.
        if (await users.FindByEmailAsync(DemoEmail) is { } existing)
        {
            // Another seed-demo run may have created the demo between the
            // check above and this one. Then it's the demo, not an ordinary
            // account. (A flaky test caught this race, about 1 run in 4.)
            if (existing.IsDemo)
            {
                return await EnsureDemoReadyAsync(services, output);
            }

            await output.WriteLineAsync(
                $"An ordinary account already uses {DemoEmail}, so the demo account can't be created. Delete or rename that account first.");
            return 1;
        }

        // IsDemo is set here, in server code, never from a request (U11).
        var demo = new AppUser
        {
            UserName = DemoEmail,
            Email = DemoEmail,
            DisplayName = DemoAccount.DisplayName,
            IsDemo = true,
        };

        // CreateAsync without a password: the demo has none, so /auth/login
        // can never sign into it. Only /auth/demo can (decision D).
        IdentityResult created;
        try
        {
            created = await users.CreateAsync(demo);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another run inserted at the same moment, and a unique index
            // refused this one. Which index? Don't assume it was the demo's
            // (U13a): EnsureDemoReady looks for the actual demo, and fails
            // if there isn't one (/code-review on M4).
            return await EnsureDemoReadyAsync(services, output);
        }

        if (!created.Succeeded)
        {
            // Identity's own duplicate check can also catch the race.
            if (await db.Users.AnyAsync(u => u.IsDemo))
            {
                return await EnsureDemoReadyAsync(services, output);
            }

            await output.WriteLineAsync($"Couldn't create the demo account: {string.Join(" ", created.Errors.Select(e => e.Description))}");
            return 1;
        }

        // Decision C: the demo never locks. Identity turns lockout on for
        // every new account (Lockout.AllowedForNewUsers), so switch it off.
        var lockout = await users.SetLockoutEnabledAsync(demo, false);
        if (!lockout.Succeeded)
        {
            // A racing run may have switched it off first, changing the
            // row under us. Look again before calling it a failure. This run
            // DID create the demo, so the message must say so.
            return await EnsureDemoReadyAsync(services, output, createdByThisRun: true);
        }

        await output.WriteLineAsync($"Created the demo account ({DemoEmail}).");
        return 0;
    }

    /// <summary>
    /// Every "the demo already exists" path ends here: find the actual demo
    /// account, make sure its lockout is off (decision C), and report. So
    /// seed-demo always ends with a working demo, or a non-zero exit code.
    /// </summary>
    /// <remarks>
    /// A fresh scope, so a fresh AppDbContext: after a failed insert, the
    /// caller's context still holds the unsaved demo, and saving anything
    /// through it would try that insert again.
    /// <para>
    /// <paramref name="createdByThisRun"/>: true when this run inserted the
    /// demo and only its lockout step needed a second look, so the message
    /// says "Created", not "already exists" (/code-review on PR #6).
    /// <c>internal</c> so the tests can check that message directly; the
    /// race that leads here can't be produced on demand.
    /// </para>
    /// </remarks>
    internal static async Task<int> EnsureDemoReadyAsync(
        IServiceProvider services, TextWriter output, bool createdByThisRun = false)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var demo = await users.Users.SingleOrDefaultAsync(u => u.IsDemo);
        if (demo is null)
        {
            await output.WriteLineAsync(
                $"Couldn't create the demo account, and there isn't one: another account may have taken {DemoEmail}. Check the asp_net_users table.");
            return 1;
        }

        if (!demo.LockoutEnabled)
        {
            await output.WriteLineAsync(createdByThisRun
                ? $"Created the demo account ({DemoEmail})."
                : "The demo account already exists. Nothing changed.");
            return 0;
        }

        // Left lockable: a run that crashed before switching it off, or one
        // still about to. Switching it off twice is harmless.
        var result = await users.SetLockoutEnabledAsync(demo, false);
        if (!result.Succeeded && !await LockoutIsOffAsync(services))
        {
            await output.WriteLineAsync(
                $"The demo account exists, but its lockout couldn't be turned off: {string.Join(" ", result.Errors.Select(e => e.Description))} Run seed-demo again.");
            return 1;
        }

        await output.WriteLineAsync(createdByThisRun
            ? $"Created the demo account ({DemoEmail})."
            : "The demo account already existed; its lockout is now off.");
        return 0;
    }

    // A last look, in another fresh scope: did a racing run turn it off?
    private static async Task<bool> LockoutIsOffAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.AnyAsync(u => u.IsDemo && !u.LockoutEnabled);
    }
}
