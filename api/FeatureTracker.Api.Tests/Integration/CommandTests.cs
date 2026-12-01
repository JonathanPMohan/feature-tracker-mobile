using FeatureTracker.Api.Commands;
using FeatureTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// make-admin (U15) and seed-demo (U16), called the way Program.cs calls
// them, with a StringWriter catching what they print to the terminal.
[Collection(PostgresCollection.Name)]
public sealed class CommandTests(PostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Factory.Services;

    private async Task<UserRole> RoleOfAsync(string email)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Role).SingleAsync();
    }

    private async Task<string> RegisterUserAsync()
    {
        var email = UniqueEmail();
        using var client = fixture.Factory.CreateClient();
        await RegisterAsync(client, email);
        return email;
    }

    [Fact]
    public async Task Make_admin_promotes_a_normal_user() // U15, U14
    {
        var email = await RegisterUserAsync();
        var output = new StringWriter();

        var exitCode = await CommandLine.MakeAdminAsync(Services, email, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("is now an admin", output.ToString());
        Assert.Equal(UserRole.Admin, await RoleOfAsync(email));
    }

    [Fact]
    public async Task Make_admin_on_an_admin_changes_nothing() // U15
    {
        var email = await RegisterUserAsync();
        await CommandLine.MakeAdminAsync(Services, email, TextWriter.Null);
        var output = new StringWriter();

        var exitCode = await CommandLine.MakeAdminAsync(Services, email, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("already an admin", output.ToString());
    }

    [Fact]
    public async Task Make_admin_refuses_the_demo_account() // U15, U13
    {
        await CommandLine.SeedDemoAsync(Services, TextWriter.Null);
        var output = new StringWriter();

        var exitCode = await CommandLine.MakeAdminAsync(Services, CommandLine.DemoEmail, output);

        // Refused by CanBecomeAdmin, before the database would refuse too.
        Assert.Equal(1, exitCode);
        Assert.Contains("never be an admin", output.ToString());
        Assert.Equal(UserRole.User, await RoleOfAsync(CommandLine.DemoEmail));
    }

    [Fact]
    public async Task Make_admin_reports_an_unknown_email() // U15
    {
        var output = new StringWriter();

        var exitCode = await CommandLine.MakeAdminAsync(Services, UniqueEmail(), output);

        Assert.Equal(1, exitCode);
        Assert.Contains("No account", output.ToString());
    }

    [Fact]
    public async Task Seed_demo_twice_leaves_exactly_one_demo_account() // U16
    {
        await CommandLine.SeedDemoAsync(Services, TextWriter.Null);
        var output = new StringWriter();

        var exitCode = await CommandLine.SeedDemoAsync(Services, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("already exists", output.ToString());
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.IsDemo));
    }

    [Fact]
    public async Task Seed_demo_runs_racing_each_other_all_succeed_with_one_demo() // /code-review on PR #5
    {
        // Start from no demo, then five seed-demo runs at the same moment.
        // Each can find "no demo yet" before any of them inserts; the
        // database's one-demo index (U13a) decides, and the losers must say
        // "already exists" instead of crashing.
        await AuthHelpers.ExecuteSqlAsync(fixture.Factory, "DELETE FROM asp_net_users WHERE is_demo");

        var exitCodes = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            CommandLine.SeedDemoAsync(Services, TextWriter.Null)));

        Assert.All(exitCodes, code => Assert.Equal(0, code));
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var demo = await db.Users.SingleAsync(u => u.IsDemo);
        Assert.False(demo.LockoutEnabled); // the winner finished the job
    }

    [Fact]
    public async Task Seed_demo_repairs_a_demo_left_lockable() // decision C, /code-review on M4
    {
        // A run that crashed (or is still running) after inserting the demo
        // but before switching its lockout off leaves a lockable demo.
        // The next seed-demo must fix that, not report "nothing changed".
        await CommandLine.SeedDemoAsync(Services, TextWriter.Null);
        await AuthHelpers.ExecuteSqlAsync(fixture.Factory, "UPDATE asp_net_users SET lockout_enabled = true WHERE is_demo");
        var output = new StringWriter();

        var exitCode = await CommandLine.SeedDemoAsync(Services, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("lockout is now off", output.ToString());
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False((await db.Users.SingleAsync(u => u.IsDemo)).LockoutEnabled);
    }

    [Theory]
    [InlineData(false, "lockout is now off")]   // found a lockable demo another run made
    [InlineData(true, "Created the demo account")] // this run made it; only its lockout step needed a second look
    public async Task Seed_demo_reports_who_created_the_demo(bool createdByThisRun, string expected) // /code-review on PR #6
    {
        // The race that ends in EnsureDemoReady with createdByThisRun: true
        // can't be produced on demand, so the message is checked directly.
        await CommandLine.SeedDemoAsync(Services, TextWriter.Null);
        await AuthHelpers.ExecuteSqlAsync(fixture.Factory, "UPDATE asp_net_users SET lockout_enabled = true WHERE is_demo");
        var output = new StringWriter();

        var exitCode = await CommandLine.EnsureDemoReadyAsync(Services, output, createdByThisRun);

        Assert.Equal(0, exitCode);
        Assert.Contains(expected, output.ToString());
    }

    [Fact]
    public async Task Seed_demo_stops_if_an_ordinary_account_has_the_demo_email() // /code-review on PR #5
    {
        // Registration refuses the demo's email now, but an account could
        // predate that rule. Simulate one with raw SQL.
        await AuthHelpers.ExecuteSqlAsync(fixture.Factory, "DELETE FROM asp_net_users WHERE is_demo");
        await AuthHelpers.InsertUserWithSqlAsync(fixture.Factory, CommandLine.DemoEmail);
        var output = new StringWriter();

        try
        {
            var exitCode = await CommandLine.SeedDemoAsync(Services, output);

            Assert.Equal(1, exitCode);
            Assert.Contains("ordinary account already uses", output.ToString());
        }
        finally
        {
            // Put the database back the way the other tests expect it: the
            // ordinary account gone, the real demo there.
            await AuthHelpers.ExecuteSqlAsync(fixture.Factory,
                $"DELETE FROM asp_net_users WHERE email = '{CommandLine.DemoEmail}'");
            await CommandLine.SeedDemoAsync(Services, TextWriter.Null);
        }
    }

    // Each row is a command line, split on spaces into args. (Attributes
    // only accept constants, so a string[] can't be an InlineData value.)
    [Theory]
    [InlineData("make-admin")]                 // missing the email
    [InlineData("make-admin a@example.com b")] // one too many
    [InlineData("seed-demo extra")]
    public async Task A_command_with_the_wrong_arguments_shows_usage(string commandLine)
    {
        var args = commandLine.Split(' ');
        var output = new StringWriter();

        var exitCode = await CommandLine.TryRunAsync(args, Services, output);

        Assert.Equal(2, exitCode);
        Assert.Contains("Usage", output.ToString());
    }

    [Fact]
    public async Task No_command_means_start_the_server()
    {
        // null tells Program.cs "not a command": carry on and app.Run().
        Assert.Null(await CommandLine.TryRunAsync([], Services, TextWriter.Null));
    }
}
