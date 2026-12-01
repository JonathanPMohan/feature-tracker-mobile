using System.Net;
using System.Net.Http.Json;
using FeatureTracker.Api.Commands;
using FeatureTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// The DATABASE rules from Jonathan's AppUserConfiguration (step 3): U1's
// unique email, and U9–U14 (your old R1–R6). Most tests use raw SQL on
// purpose: these rules must hold "even if the API has a bug", so the tests
// go around the API.
//
// They check the error by Postgres's SQLSTATE code, not by constraint name,
// so they don't depend on what Jonathan names his constraints:
//   23514 check_violation   a CHECK refused the row
//   23505 unique_violation  a unique index refused the row
//
// The demo tests use THE demo account (seed-demo), never extra demo rows:
// the tests share one database, and a second demo row would break every
// other test that signs in as the demo. (Postgres checks a row's CHECK
// constraints before its unique indexes, so a demo admin is reported as a
// check violation even though a demo account already exists.)
[Collection(PostgresCollection.Name)]
public sealed class RoleConstraintTests(PostgresFixture fixture)
{
    private ApiFactory Factory => fixture.Factory;

    private Task<string?> StoredAsync(string column, string email) =>
        QueryTextAsync(Factory, $"SELECT {column}::text AS \"Value\" FROM asp_net_users WHERE email = '{email}'");

    [Fact]
    public async Task A_raw_insert_gets_role_user_and_is_not_demo() // U9, U10
    {
        var email = UniqueEmail();

        // No role, no is_demo: the database fills them in.
        await InsertUserWithSqlAsync(Factory, email);

        Assert.Equal("user", await StoredAsync("role", email));      // text, not a number (decision B)
        Assert.Equal("false", await StoredAsync("is_demo", email));
    }

    [Fact]
    public async Task Registering_stores_role_as_the_text_user() // U9, decision B
    {
        var email = UniqueEmail();
        using var client = Factory.CreateClient();
        await RegisterAsync(client, email);

        Assert.Equal("user", await StoredAsync("role", email));
    }

    [Theory]
    [InlineData("superuser")] // not a role
    [InlineData("Admin")]     // wrong case: only 'admin' is
    [InlineData("")]          // empty
    public async Task Any_other_role_is_refused(string role) // U12
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertUserWithSqlAsync(Factory, UniqueEmail(), ", role", $", '{role}'"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task A_null_role_is_refused() // U9
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertUserWithSqlAsync(Factory, UniqueEmail(), ", role", ", NULL"));

        Assert.Equal(PostgresErrorCodes.NotNullViolation, error.SqlState); // 23502
    }

    [Fact]
    public async Task The_demo_account_cant_be_inserted_as_an_admin() // U13
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertUserWithSqlAsync(Factory, UniqueEmail(), ", role, is_demo", ", 'admin', true"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task The_demo_account_cant_be_updated_to_admin() // U13
    {
        await CommandLine.SeedDemoAsync(Factory.Services, TextWriter.Null);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteSqlAsync(Factory, "UPDATE asp_net_users SET role = 'admin' WHERE is_demo"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("user", await StoredAsync("role", CommandLine.DemoEmail)); // unchanged
    }

    [Fact]
    public async Task There_can_be_only_one_demo_account() // U13a (proposed): /auth/demo assumes exactly one
    {
        await CommandLine.SeedDemoAsync(Factory.Services, TextWriter.Null);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertUserWithSqlAsync(Factory, UniqueEmail(), ", is_demo", ", true"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }

    [Fact]
    public async Task An_admin_cant_be_turned_into_the_demo_account() // U13, from the other side
    {
        var email = UniqueEmail();
        await InsertUserWithSqlAsync(Factory, email, ", role", ", 'admin'");

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteSqlAsync(Factory, $"UPDATE asp_net_users SET is_demo = true WHERE email = '{email}'"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task A_normal_user_can_become_an_admin() // U14: don't over-constrain
    {
        var email = UniqueEmail();
        await InsertUserWithSqlAsync(Factory, email);

        await ExecuteSqlAsync(Factory, $"UPDATE asp_net_users SET role = 'admin' WHERE email = '{email}'");

        Assert.Equal("admin", await StoredAsync("role", email));
    }

    [Fact]
    public async Task The_database_refuses_a_second_account_with_the_same_email() // U1's database half
    {
        var email = UniqueEmail();
        await InsertUserWithSqlAsync(Factory, email);

        // A different user name, so only the email index can catch it.
        var upper = email.ToUpperInvariant();
        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteSqlAsync(Factory, $"""
            INSERT INTO asp_net_users
                (id, user_name, normalized_user_name, email, normalized_email, display_name,
                 email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
            VALUES
                ('{Guid.NewGuid()}', 'other-name', 'OTHER-NAME-{Guid.NewGuid():N}', '{email}', '{upper}', 'Twin',
                 false, false, false, true, 0)
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }

    [Fact]
    public async Task Registrations_racing_with_one_email_create_exactly_one_account() // U1
    {
        var email = UniqueEmail();
        using var client = Factory.CreateClient();

        // Five registrations sent at the same moment. Each can pass
        // Identity's "does this email exist?" check before any of them
        // inserts, so only the database can guarantee one winner.
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            client.PostAsJsonAsync("/auth/register", new { email, password = Password, displayName = "Racer" })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.NormalizedEmail == email.ToUpperInvariant()));

        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}
