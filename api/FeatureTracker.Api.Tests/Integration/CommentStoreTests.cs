using System.Data.Common;
using FeatureTracker.Api.Comments;
using FeatureTracker.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace FeatureTracker.Api.Tests.Integration;

// Reading and adding comments in the database (C1, C12), without the
// endpoint around them. The endpoint's checks are in CommentEndpointTests.
[Collection(PostgresCollection.Name)]
public sealed class CommentStoreTests(PostgresFixture fixture)
{
    private string Db => fixture.ConnectionString;

    // ---------- Building blocks ----------

    private async Task<string> CreateUserAsync(string displayName = "Commenter")
    {
        var id = Guid.NewGuid().ToString();
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await Sql.ExecuteAsync(Db, $"""
            INSERT INTO asp_net_users
                (id, user_name, normalized_user_name, email, normalized_email, display_name,
                 email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
            VALUES ('{id}', '{email}', '{email.ToUpperInvariant()}', '{email}', '{email.ToUpperInvariant()}',
                    '{displayName}', false, false, false, true, 0)
            """);
        return id;
    }

    private async Task<int> CreateRequestAsync() =>
        await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, author_id)
            VALUES ('Comment target', 'd', '{await CreateUserAsync()}') RETURNING id
            """);

    // A fresh scope per call, as each HTTP request gets its own CommentStore.
    private async Task<(AddOutcome Outcome, CommentItem? Comment)> AddAsync(
        int requestId, string authorId, string body, Guid key)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CommentStore>()
            .AddAsync(requestId, authorId, new AddCommentInput(body, key));
    }

    private async Task<CommentList?> ListAsync(int requestId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CommentStore>().ListAsync(requestId);
    }

    private Task<long> CommentsAsync(int requestId) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM comments WHERE request_id = {requestId}");

    // ---------- C1: reading ----------

    [Fact]
    public async Task Comments_are_oldest_first_with_the_authors_name() // C1
    {
        var requestId = await CreateRequestAsync();
        var ann = await CreateUserAsync("Ann");
        var bob = await CreateUserAsync("Bob");
        // Inserted out of order, with explicit times, so the order can only
        // come from the sort, not from insertion.
        await Sql.ExecuteAsync(Db, $"""
            INSERT INTO comments (request_id, author_id, body, created_at) VALUES
                ({requestId}, '{bob}', 'second', now() - interval '1 minute'),
                ({requestId}, '{ann}', 'first',  now() - interval '2 minutes'),
                ({requestId}, '{ann}', 'third',  now())
            """);

        var list = await ListAsync(requestId);

        Assert.Equal(["first", "second", "third"], list!.Items.Select(c => c.Body));
        Assert.Equal(["Ann", "Bob", "Ann"], list.Items.Select(c => c.AuthorName));
    }

    [Fact]
    public async Task Only_this_requests_comments_are_listed() // C1
    {
        var mine = await CreateRequestAsync();
        var other = await CreateRequestAsync();
        var author = await CreateUserAsync();
        await AddAsync(other, author, "elsewhere", Guid.NewGuid());

        Assert.Empty((await ListAsync(mine))!.Items);
    }

    [Fact]
    public async Task A_missing_request_has_no_list_rather_than_an_empty_one() // C8: 404, not []
    {
        Assert.Null(await ListAsync(int.MaxValue));
    }

    [Fact]
    public void A_listed_comment_carries_no_email() // C1: the shape itself can't leak it
    {
        // The record's fields ARE the JSON. No email field, so no email,
        // whatever a query might load (U11's lesson, applied to output).
        Assert.Equal(["AuthorName", "Body", "CreatedAt", "Id"],
            typeof(CommentItem).GetProperties().Select(p => p.Name).Order());
    }

    // ---------- C12: the submission key ----------

    [Fact]
    public async Task A_new_key_saves_a_comment() // C12
    {
        var requestId = await CreateRequestAsync();

        var (outcome, comment) = await AddAsync(requestId, await CreateUserAsync("Ann"), "Nice idea", Guid.NewGuid());

        Assert.Equal(AddOutcome.Created, outcome);
        Assert.Equal("Nice idea", comment!.Body);
        Assert.Equal("Ann", comment.AuthorName);
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task The_same_key_and_text_again_is_the_same_comment() // C12, decision D: a retry
    {
        var requestId = await CreateRequestAsync();
        var author = await CreateUserAsync();
        var key = Guid.NewGuid();

        var first = await AddAsync(requestId, author, "Nice idea", key);
        var retry = await AddAsync(requestId, author, "Nice idea", key);

        Assert.Equal(AddOutcome.Repeated, retry.Outcome);
        Assert.Equal(first.Comment, retry.Comment); // the same id, body, name and time
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task The_same_key_with_different_text_changes_nothing() // C12, decision D: 409
    {
        var requestId = await CreateRequestAsync();
        var author = await CreateUserAsync();
        var key = Guid.NewGuid();
        await AddAsync(requestId, author, "Nice idea", key);

        var edited = await AddAsync(requestId, author, "Nice idea, but…", key);

        Assert.Equal((AddOutcome.KeyUsedElsewhere, (CommentItem?)null), edited);
        Assert.Equal(["Nice idea"], (await ListAsync(requestId))!.Items.Select(c => c.Body)); // the first stands
    }

    [Fact]
    public async Task The_same_key_on_another_request_changes_nothing() // C12: a key is one comment, anywhere
    {
        var first = await CreateRequestAsync();
        var second = await CreateRequestAsync();
        var author = await CreateUserAsync();
        var key = Guid.NewGuid();
        await AddAsync(first, author, "+1", key);

        var elsewhere = await AddAsync(second, author, "+1", key); // same text, different request

        Assert.Equal(AddOutcome.KeyUsedElsewhere, elsewhere.Outcome);
        Assert.Equal(0, await CommentsAsync(second));
    }

    [Fact]
    public async Task Two_authors_may_use_the_same_key() // C12, M4's D10: unique per author
    {
        // Otherwise anyone could block your comment by guessing your key.
        var requestId = await CreateRequestAsync();
        var key = Guid.NewGuid();

        var ann = await AddAsync(requestId, await CreateUserAsync(), "+1", key);
        var bob = await AddAsync(requestId, await CreateUserAsync(), "+1", key);

        Assert.Equal(AddOutcome.Created, ann.Outcome);
        Assert.Equal(AddOutcome.Created, bob.Outcome);
        Assert.Equal(2, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task A_new_key_with_the_same_text_is_a_second_comment() // C13: a deliberate "+1"
    {
        var requestId = await CreateRequestAsync();
        var author = await CreateUserAsync();

        await AddAsync(requestId, author, "+1", Guid.NewGuid());
        var again = await AddAsync(requestId, author, "+1", Guid.NewGuid());

        Assert.Equal(AddOutcome.Created, again.Outcome);
        Assert.Equal(2, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task Twenty_sends_of_one_key_at_once_save_one_comment() // C12: under a race
    {
        // The case a "look first, then insert" check gets wrong: all twenty
        // look, all see nothing, all insert. ON CONFLICT lets the unique
        // index decide, so exactly one is Created and the rest are Repeated.
        var requestId = await CreateRequestAsync();
        var author = await CreateUserAsync();
        var key = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => AddAsync(requestId, author, "Once", key)));

        Assert.Single(results, r => r.Outcome == AddOutcome.Created);
        Assert.All(results, r => Assert.NotEqual(AddOutcome.KeyUsedElsewhere, r.Outcome));
        Assert.Single(results.Select(r => r.Comment!.Id).Distinct()); // all point at the same comment
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    [Fact]
    public async Task A_deleted_request_is_reported_as_gone() // C8: deleted between step 2 and the save
    {
        var requestId = await CreateRequestAsync();
        await Sql.ExecuteAsync(Db, $"DELETE FROM feature_requests WHERE id = {requestId}");

        var result = await AddAsync(requestId, await CreateUserAsync(), "Too late", Guid.NewGuid());

        Assert.Equal((AddOutcome.RequestGone, (CommentItem?)null), result);
    }

    // ---------- M9, P9: a deleted comment's key (decision D) ----------

    [Fact]
    public async Task A_retry_whose_earlier_comment_is_deleted_mid_save_gets_Removed() // P9, PR #11's finding 4
    {
        // The gap is between two statements: the INSERT … ON CONFLICT (which
        // finds the earlier comment) and the read-back. No lock can hold a
        // delete there, so an EF Core interceptor runs the admin's delete
        // just before the read-back's query, on its own connection.
        var requestId = await CreateRequestAsync();
        var author = await CreateUserAsync();
        var key = Guid.NewGuid();
        var (_, first) = await AddAsync(requestId, author, "Hello", key);

        var deleteFirst = new BeforeCommentsQuery(() =>
            Sql.ExecuteAsync(Db, $"DELETE FROM comments WHERE id = {first!.Id}"));
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(Db)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(deleteFirst)
            .Options);

        var (outcome, comment) = await new CommentStore(db).AddAsync(requestId, author, new AddCommentInput("Hello", key));

        // Before M9: RequestGone, a 404 "This request no longer exists"
        // about a request that still exists.
        Assert.True(deleteFirst.Ran); // the delete really landed in the gap
        Assert.Equal(AddOutcome.Removed, outcome);
        Assert.Null(comment);
        Assert.Equal(0, await CommentsAsync(requestId)); // and nothing came back
    }

    [Fact]
    public async Task A_retry_after_the_delete_saves_the_comment_again() // P9: decision D accepts this
    {
        // The key is free again once its comment is deleted, so the retry is
        // a new comment (201). Harmless: the author could post it anew anyway.
        // If this ever has to change, it needs a record of deleted keys
        // (decision D's options 2 and 3).
        var requestId = await CreateRequestAsync();
        var author = await CreateUserAsync();
        var key = Guid.NewGuid();
        var (_, first) = await AddAsync(requestId, author, "Hello", key);
        await Sql.ExecuteAsync(Db, $"DELETE FROM comments WHERE id = {first!.Id}");

        var (outcome, _) = await AddAsync(requestId, author, "Hello", key);

        Assert.Equal(AddOutcome.Created, outcome);
        Assert.Equal(1, await CommentsAsync(requestId));
    }

    /// <summary>
    /// Runs <paramref name="action"/> once, just before the first query that
    /// reads from <c>comments</c> (the read-back): an admin acting at that moment.
    /// </summary>
    private sealed class BeforeCommentsQuery(Func<Task> action) : DbCommandInterceptor
    {
        public bool Ran { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!Ran && command.CommandText.Contains("FROM comments", StringComparison.Ordinal))
            {
                Ran = true;
                await action();
            }

            return result;
        }
    }
}
