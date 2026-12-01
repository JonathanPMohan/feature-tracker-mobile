using FeatureTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FeatureTracker.Api.Tests.Integration;

// Jonathan's data model (M4, rules D1–D11 and decisions A and H), tested against
// the real database with plain SQL.
//
// Raw SQL, on purpose: these are DATABASE rules, so they must hold for any
// code that writes to the database, not only for code that goes through
// the entities. It also means this file compiles before the entities exist.
//
// Table and column names are the contract (spec, "Names the tests rely on",
// decision G: plural). Everything else (C# names, types, keys) is
// Jonathan's.
//
// Errors are checked by Postgres's SQLSTATE code:
//   23502 not_null_violation       a required column was NULL
//   23503 foreign_key_violation    pointed at a row that doesn't exist
//   23505 unique_violation         a duplicate where only one is allowed
//   23514 check_violation          a CHECK refused the value
//   22001 string_data_right_truncation  text longer than character varying(n)
//   428C9 generated_always         a value supplied for a GENERATED ALWAYS column
[Collection(PostgresCollection.Name)]
public sealed class DataModelTests(PostgresFixture fixture)
{
    private string Db => fixture.ConnectionString;

    // ---------- Building blocks ----------
    // Each test creates its own users and requests, so tests can't see each
    // other's rows in the shared database.

    private async Task<string> CreateUserAsync()
    {
        var id = Guid.NewGuid().ToString();
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await Sql.ExecuteAsync(Db, $"""
            INSERT INTO asp_net_users
                (id, user_name, normalized_user_name, email, normalized_email, display_name,
                 email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
            VALUES ('{id}', '{email}', '{email.ToUpperInvariant()}', '{email}', '{email.ToUpperInvariant()}',
                    'Model Test User', false, false, false, true, 0)
            """);
        return id;
    }

    // Returns the new request's id. Only the required columns are given, so
    // status and created_at come from the database defaults.
    private Task<int> CreateRequestAsync(string authorId, string title = "A title", string description = "A description") =>
        Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, author_id)
            VALUES ({Literal(title)}, {Literal(description)}, '{authorId}')
            RETURNING id
            """);

    private Task<int> VoteAsync(string userId, int requestId) =>
        Sql.ExecuteAsync(Db, $"INSERT INTO votes (user_id, request_id) VALUES ('{userId}', {requestId})");

    private Task<int> CommentAsync(int requestId, string authorId, string body = "A comment") =>
        Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO comments (request_id, author_id, body)
            VALUES ({requestId}, '{authorId}', {Literal(body)})
            RETURNING id
            """);

    private Task<long> CountAsync(string table, string where) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM {table} WHERE {where}");

    // A SQL string literal. E'...' understands \n and \t, so whitespace tests
    // can send real line breaks and tabs; quotes and backslashes are escaped.
    private static string Literal(string text) =>
        "E'" + text.Replace("\\", "\\\\").Replace("'", "''").Replace("\n", "\\n").Replace("\t", "\\t") + "'";

    // Runs SQL that must fail, and returns Postgres's error code.
    private async Task<string> FailsWithAsync(Func<Task> sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(sql);
        return error.SqlState;
    }

    // ---------- D1: required fields ----------

    [Theory]
    [InlineData("title")]
    [InlineData("description")]
    [InlineData("author_id")]
    [InlineData("status")]
    [InlineData("created_at")]
    public async Task A_request_column_set_to_null_is_refused(string column) // D1, D8
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        var code = await FailsWithAsync(() =>
            Sql.ExecuteAsync(Db, $"UPDATE feature_requests SET {column} = NULL WHERE id = {requestId}"));

        Assert.Equal(PostgresErrorCodes.NotNullViolation, code);
    }

    // ---------- Decision A: GENERATED ALWAYS ----------

    [Fact]
    public async Task Only_the_database_assigns_request_ids() // decision A
    {
        var author = await CreateUserAsync();

        var code = await FailsWithAsync(() => Sql.ExecuteAsync(Db, $"""
            INSERT INTO feature_requests (id, title, description, author_id)
            VALUES (999999, 'T', 'D', '{author}')
            """));

        Assert.Equal("428C9", code); // generated_always
    }

    [Fact]
    public async Task Only_the_database_assigns_comment_ids() // decision A
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        var code = await FailsWithAsync(() => Sql.ExecuteAsync(Db, $"""
            INSERT INTO comments (id, request_id, author_id, body)
            VALUES (999999, {requestId}, '{author}', 'Hi')
            """));

        Assert.Equal("428C9", code);
    }

    // ---------- D2: status ----------

    [Fact]
    public async Task A_new_request_is_open() // D2
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        Assert.Equal("open", await Sql.ScalarAsync<string>(Db, $"SELECT status FROM feature_requests WHERE id = {requestId}"));
    }

    [Theory]
    [InlineData("open")]
    [InlineData("planned")]
    [InlineData("in_progress")]
    [InlineData("shipped")]
    [InlineData("declined")]
    public async Task Each_of_the_five_statuses_is_allowed(string status) // D2
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        await Sql.ExecuteAsync(Db, $"UPDATE feature_requests SET status = '{status}' WHERE id = {requestId}");

        Assert.Equal(status, await Sql.ScalarAsync<string>(Db, $"SELECT status FROM feature_requests WHERE id = {requestId}"));
    }

    [Theory]
    [InlineData("closed")]      // not a status
    [InlineData("inprogress")]  // what ToString().ToLowerInvariant() would give (decision D)
    [InlineData("In_Progress")] // wrong case
    [InlineData("")]
    public async Task Any_other_status_is_refused(string status) // D2
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        var code = await FailsWithAsync(() =>
            Sql.ExecuteAsync(Db, $"UPDATE feature_requests SET status = '{status}' WHERE id = {requestId}"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, code);
    }

    [Fact]
    public void Every_status_converts_to_its_exact_text_and_back() // D2, decision D (the C# side)
    {
        // The raw-SQL tests above check what the DATABASE accepts. This one
        // checks what the C# conversion PRODUCES, so the two agree. It finds
        // the entity by its table name, so it doesn't depend on what the
        // enum or entity are called.
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = db.Model.GetEntityTypes().Single(e => e.GetTableName() == "feature_requests");
        var status = entity.GetProperties().Single(p => p.GetColumnName() == "status");
        var converter = status.GetTypeMapping().Converter;
        Assert.NotNull(converter); // stored as text, not the enum's number

        // Every value of the C# enum, whatever it's called.
        var values = Enum.GetValues(status.ClrType).Cast<object>().ToArray();
        var stored = values.Select(v => (string)converter.ConvertToProvider(v)!).ToArray();

        Assert.Equal(["declined", "in_progress", "open", "planned", "shipped"], stored.Order().ToArray());
        // And back: reading the text gives the same enum value.
        Assert.All(values, v => Assert.Equal(v, converter.ConvertFromProvider(converter.ConvertToProvider(v))));
        // The M3 trap: the enum's default (numeric 0) must be Open, since a
        // C# default is left out of the INSERT and the database fills in 'open'.
        Assert.Equal("open", converter.ConvertToProvider(Activator.CreateInstance(status.ClrType)));
    }

    // ---------- D3: visible content and length ----------

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\n")]
    [InlineData(" \n\t ")]
    public async Task A_title_with_nothing_visible_is_refused(string title) // D3
    {
        var author = await CreateUserAsync();

        var code = await FailsWithAsync(() => CreateRequestAsync(author, title: title));

        Assert.Equal(PostgresErrorCodes.CheckViolation, code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public async Task A_description_or_comment_with_nothing_visible_is_refused(string text) // D3
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        Assert.Equal(PostgresErrorCodes.CheckViolation, await FailsWithAsync(() => CreateRequestAsync(author, description: text)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await FailsWithAsync(() => CommentAsync(requestId, author, text)));
    }

    // Both sides of every limit. Too long can be refused by a CHECK (23514)
    // or by character varying(n) itself (22001): either meets D3.
    [Theory]
    [InlineData("title", 120)]
    [InlineData("description", 5000)]
    [InlineData("body", 2000)]
    public async Task Text_can_be_exactly_the_limit_but_not_one_more(string column, int limit) // D3
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);
        Func<string, Task> write = text => column == "body"
            ? CommentAsync(requestId, author, text)
            : Sql.ExecuteAsync(Db, $"UPDATE feature_requests SET {column} = {Literal(text)} WHERE id = {requestId}");

        await write(new string('a', limit)); // exactly the limit: fine

        var code = await FailsWithAsync(() => write(new string('a', limit + 1)));
        Assert.Contains(code, new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.StringDataRightTruncation });
    }

    [Fact]
    public async Task An_emoji_counts_as_one_character() // D3, counted the way Postgres counts
    {
        var author = await CreateUserAsync();

        // 120 emoji: 120 characters to Postgres (240 to C#'s .Length).
        var requestId = await CreateRequestAsync(author, title: string.Concat(Enumerable.Repeat("👍", 120)));

        Assert.True(requestId > 0);
    }

    // ---------- D4: everything belongs to something that exists ----------

    [Fact]
    public async Task A_request_by_a_user_who_doesnt_exist_is_refused() // D4
    {
        var code = await FailsWithAsync(() => CreateRequestAsync(Guid.NewGuid().ToString()));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, code);
    }

    [Fact]
    public async Task Votes_and_comments_must_point_at_a_real_user_and_request() // D4
    {
        var user = await CreateUserAsync();
        var requestId = await CreateRequestAsync(user);
        var ghost = Guid.NewGuid().ToString();
        const int missingRequest = int.MaxValue;

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await FailsWithAsync(() => VoteAsync(ghost, requestId)));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await FailsWithAsync(() => VoteAsync(user, missingRequest)));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await FailsWithAsync(() => CommentAsync(requestId, ghost)));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await FailsWithAsync(() => CommentAsync(missingRequest, user)));
    }

    // ---------- D5: one vote per user per request ----------

    [Fact]
    public async Task A_second_vote_by_the_same_user_on_the_same_request_is_refused() // D5
    {
        var user = await CreateUserAsync();
        var requestId = await CreateRequestAsync(user);
        await VoteAsync(user, requestId);

        var code = await FailsWithAsync(() => VoteAsync(user, requestId));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, code);
    }

    [Fact]
    public async Task Different_users_can_vote_on_the_same_request() // D5, not over-constrained
    {
        var first = await CreateUserAsync();
        var second = await CreateUserAsync();
        var requestId = await CreateRequestAsync(first);

        await VoteAsync(first, requestId);
        await VoteAsync(second, requestId);

        Assert.Equal(2, await CountAsync("votes", $"request_id = {requestId}"));
    }

    [Fact]
    public async Task A_vote_gets_a_timestamp_with_time_zone() // D8
    {
        var user = await CreateUserAsync();
        var requestId = await CreateRequestAsync(user);
        await VoteAsync(user, requestId);

        Assert.Equal(1, await CountAsync("votes", $"request_id = {requestId} AND created_at IS NOT NULL"));
    }

    // ---------- D6, D7: what deleting does ----------

    [Fact]
    public async Task Deleting_a_request_deletes_its_votes_and_comments() // D6
    {
        var author = await CreateUserAsync();
        var voter = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);
        await VoteAsync(voter, requestId);
        await CommentAsync(requestId, voter);

        await Sql.ExecuteAsync(Db, $"DELETE FROM feature_requests WHERE id = {requestId}");

        Assert.Equal(0, await CountAsync("votes", $"request_id = {requestId}"));
        Assert.Equal(0, await CountAsync("comments", $"request_id = {requestId}"));
    }

    [Fact]
    public async Task Deleting_a_user_deletes_their_votes_requests_and_comments() // D7, old decision C
    {
        var spammer = await CreateUserAsync();
        var other = await CreateUserAsync();
        var spamRequest = await CreateRequestAsync(spammer);
        var otherRequest = await CreateRequestAsync(other);
        await VoteAsync(spammer, otherRequest);       // their vote on someone else's request
        await CommentAsync(otherRequest, spammer);    // their comment on someone else's request
        await VoteAsync(other, spamRequest);          // someone else's vote on THEIR request

        await Sql.ExecuteAsync(Db, $"DELETE FROM asp_net_users WHERE id = '{spammer}'");

        Assert.Equal(0, await CountAsync("feature_requests", $"author_id = '{spammer}'"));
        Assert.Equal(0, await CountAsync("votes", $"user_id = '{spammer}'"));
        Assert.Equal(0, await CountAsync("comments", $"author_id = '{spammer}'"));
        // The cascade reaches others' votes on the deleted requests (your
        // old decision C accepted this)...
        Assert.Equal(0, await CountAsync("votes", $"request_id = {spamRequest}"));
        // ...but never others' own requests.
        Assert.Equal(1, await CountAsync("feature_requests", $"id = {otherRequest}"));
    }

    // ---------- D8: timestamps ----------

    [Theory]
    [InlineData("feature_requests")]
    [InlineData("votes")]
    [InlineData("comments")]
    public async Task Every_created_at_is_a_required_timestamp_with_time_zone_defaulting_to_now(string table) // D8
    {
        // information_schema describes the database's own tables: here, the
        // created_at column's type, nullability and default.
        var columnInfo = $"FROM information_schema.columns WHERE table_name = '{table}' AND column_name = 'created_at'";

        Assert.Equal("timestamp with time zone", await Sql.ScalarAsync<string>(Db, $"SELECT data_type {columnInfo}"));
        Assert.Equal("NO", await Sql.ScalarAsync<string>(Db, $"SELECT is_nullable {columnInfo}"));
        Assert.Contains("now()", await Sql.ScalarAsync<string>(Db, $"SELECT column_default {columnInfo}") ?? "");
    }

    // ---------- D10: the comment submission key (your old M7 decision C) ----------

    [Fact]
    public async Task A_comment_gets_a_random_submission_key() // D10
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);
        var first = await CommentAsync(requestId, author);
        var second = await CommentAsync(requestId, author);

        var firstKey = await Sql.ScalarAsync<Guid>(Db, $"SELECT submission_key FROM comments WHERE id = {first}");
        var secondKey = await Sql.ScalarAsync<Guid>(Db, $"SELECT submission_key FROM comments WHERE id = {second}");

        Assert.NotEqual(Guid.Empty, firstKey);
        Assert.NotEqual(firstKey, secondKey); // each one random
    }

    [Fact]
    public async Task The_same_key_twice_from_one_author_is_one_comment() // D10: a double-submit
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);
        var key = Guid.NewGuid();
        var insert = $"INSERT INTO comments (request_id, author_id, body, submission_key) VALUES ({requestId}, '{author}', 'Hi', '{key}')";
        await Sql.ExecuteAsync(Db, insert);

        var code = await FailsWithAsync(() => Sql.ExecuteAsync(Db, insert));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, code);
    }

    [Fact]
    public async Task Two_authors_can_use_the_same_key() // D10: scoped to the author, so nobody can block someone else's comment
    {
        var first = await CreateUserAsync();
        var second = await CreateUserAsync();
        var requestId = await CreateRequestAsync(first);
        var key = Guid.NewGuid();

        await Sql.ExecuteAsync(Db, $"INSERT INTO comments (request_id, author_id, body, submission_key) VALUES ({requestId}, '{first}', 'Hi', '{key}')");
        await Sql.ExecuteAsync(Db, $"INSERT INTO comments (request_id, author_id, body, submission_key) VALUES ({requestId}, '{second}', 'Hi', '{key}')");

        Assert.Equal(2, await CountAsync("comments", $"submission_key = '{key}'"));
    }

    [Fact]
    public async Task A_comment_key_cant_be_null() // D10
    {
        var author = await CreateUserAsync();
        var requestId = await CreateRequestAsync(author);

        var code = await FailsWithAsync(() => Sql.ExecuteAsync(Db,
            $"INSERT INTO comments (request_id, author_id, body, submission_key) VALUES ({requestId}, '{author}', 'Hi', NULL)"));

        Assert.Equal(PostgresErrorCodes.NotNullViolation, code);
    }

    // ---------- D11: the rate-limit table (decision H) ----------
    // rate_limit_counters (subject, action, count, window_start), named in
    // Jonathan's migration. Each test uses its own subject, so the counters
    // never collide with another test's.

    private static string UserSubject() => $"user:{Guid.NewGuid()}";

    private Task<int> InsertCounterAsync(string subject, string action, int count = 1) =>
        Sql.ExecuteAsync(Db, $"""
            INSERT INTO rate_limit_counters (subject, action, count)
            VALUES ({Literal(subject)}, {Literal(action)}, {count})
            """);

    [Theory]
    [InlineData("sign_up")]
    [InlineData("submit")]
    [InlineData("vote")]
    [InlineData("comment")]
    [InlineData("demo_sign_in")]
    public async Task Each_known_action_can_be_counted(string action) // D11
    {
        var subject = UserSubject();

        await InsertCounterAsync(subject, action);

        // window_start came from the database default (now()).
        Assert.Equal(1, await CountAsync("rate_limit_counters",
            $"subject = '{subject}' AND action = '{action}' AND window_start IS NOT NULL"));
    }

    [Theory]
    [InlineData("login")] // not an action (yet): M5 would add it to the CHECK first
    [InlineData("Vote")]  // wrong case
    [InlineData("")]
    public async Task An_unknown_action_is_refused(string action) // D11
    {
        var code = await FailsWithAsync(() => InsertCounterAsync(UserSubject(), action));

        Assert.Equal(PostgresErrorCodes.CheckViolation, code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_count_below_1_is_refused(int count) // D11
    {
        var code = await FailsWithAsync(() => InsertCounterAsync(UserSubject(), "vote", count));

        Assert.Equal(PostgresErrorCodes.CheckViolation, code);
    }

    [Theory]
    [InlineData("ip:203.0.113.7")]                         // an IPv4 address (a documentation range)
    [InlineData("ip:2001:db8::1")]                         // an IPv6 address: colons after the prefix are fine
    [InlineData("user:3f2a9c4e-0000-4000-8000-000000000000")] // a user id
    public async Task User_and_ip_subjects_are_allowed(string subject) // decision H
    {
        // These subjects are fixed text, unlike the GUIDs elsewhere, so remove
        // any row an earlier test in this run may have left.
        await Sql.ExecuteAsync(Db, $"DELETE FROM rate_limit_counters WHERE subject = '{subject}'");

        await InsertCounterAsync(subject, "sign_up");

        Assert.Equal(1, await CountAsync("rate_limit_counters", $"subject = '{subject}'"));
    }

    [Theory]
    [InlineData("3f2a9c4e")]     // no prefix
    [InlineData("user:")]        // a prefix with nothing after it
    [InlineData("admin:1")]      // an unknown prefix
    [InlineData("USER:1")]       // wrong case
    [InlineData(" user:1")]      // the prefix must come first
    [InlineData("")]
    public async Task A_subject_without_a_user_or_ip_prefix_is_refused(string subject) // decision H
    {
        var code = await FailsWithAsync(() => InsertCounterAsync(subject, "vote"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, code);
    }

    // The subject comes from request data in M5 (the IP from a header,
    // which can be spoofed), so the database refuses junk outright: no
    // whitespace after the prefix, and at most 300 characters. Otherwise an
    // attacker could mint endless distinct counters (/code-review on M4,
    // TightenRateLimitSubject).
    [Theory]
    [InlineData("ip: ")]             // only a space after the prefix
    [InlineData("ip:   ")]
    [InlineData("user:a b")]         // a space in the middle
    [InlineData("ip:203.0.113.7\n")] // a trailing line break
    [InlineData("user:\tabc")]       // a tab
    public async Task A_subject_with_whitespace_after_the_prefix_is_refused(string subject) // decision H
    {
        var code = await FailsWithAsync(() => InsertCounterAsync(subject, "vote"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, code);
    }

    [Fact]
    public async Task A_subject_can_be_300_characters_but_not_301() // decision H, varchar(300)
    {
        // "user:" is 5 characters, so 295 more make exactly 300. The suffix
        // is random, so the row is new each run.
        var suffix = Guid.NewGuid().ToString("N"); // 32 characters
        var exactly300 = "user:" + suffix + new string('x', 300 - 5 - suffix.Length);
        var tooLong = exactly300 + "x";

        await InsertCounterAsync(exactly300, "vote");

        var code = await FailsWithAsync(() => InsertCounterAsync(tooLong, "comment"));
        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, code); // 22001: longer than character varying(300)
    }

    [Fact]
    public async Task One_counter_per_subject_and_action() // decision H's primary key
    {
        var subject = UserSubject();
        await InsertCounterAsync(subject, "vote");
        await InsertCounterAsync(subject, "comment"); // same subject, another action: fine

        var code = await FailsWithAsync(() => InsertCounterAsync(subject, "vote"));

        // M5's helper updates the existing row with INSERT … ON CONFLICT
        // instead of inserting a second one; this key is what makes that work.
        Assert.Equal(PostgresErrorCodes.UniqueViolation, code);
    }
}
