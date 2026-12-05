using FeatureTracker.Api.Votes;
using Microsoft.Extensions.DependencyInjection;

namespace FeatureTracker.Api.Tests.Integration;

// Setting votes in the database: "set, not flip" (V4), without the
// endpoint around it. The endpoint's checks are in VoteEndpointTests.
[Collection(PostgresCollection.Name)]
public sealed class VoteStoreTests(PostgresFixture fixture)
{
    private string Db => fixture.ConnectionString;

    private async Task<string> CreateUserAsync()
    {
        var id = Guid.NewGuid().ToString();
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await Sql.ExecuteAsync(Db, $"""
            INSERT INTO asp_net_users
                (id, user_name, normalized_user_name, email, normalized_email, display_name,
                 email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
            VALUES ('{id}', '{email}', '{email.ToUpperInvariant()}', '{email}', '{email.ToUpperInvariant()}',
                    'Voter', false, false, false, true, 0)
            """);
        return id;
    }

    private async Task<int> CreateRequestAsync() =>
        await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, author_id)
            VALUES ('Vote target', 'd', '{await CreateUserAsync()}') RETURNING id
            """);

    // A fresh scope per call, as each HTTP request gets its own VoteStore.
    private async Task<VoteResponse?> SetAsync(int requestId, string userId, bool voted)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        // `_ => null`: the check under the lock always says yes here. These
        // tests are about "set, not flip"; the lock's own tests are in
        // RequestLockTests.
        var (response, _) = await scope.ServiceProvider.GetRequiredService<VoteStore>()
            .SetVoteAsync(requestId, userId, voted, _ => null);
        return response;
    }

    private Task<long> VotesAsync(int requestId) =>
        Sql.ScalarAsync<long>(Db, $"SELECT count(*) FROM votes WHERE request_id = {requestId}");

    [Fact]
    public async Task Voting_twice_leaves_one_vote() // V4: a double-tap
    {
        var requestId = await CreateRequestAsync();
        var user = await CreateUserAsync();

        var first = await SetAsync(requestId, user, voted: true);
        var second = await SetAsync(requestId, user, voted: true);

        Assert.Equal(new VoteResponse(1, true), first);
        Assert.Equal(new VoteResponse(1, true), second); // the same answer, no error
        Assert.Equal(1, await VotesAsync(requestId));
    }

    [Fact]
    public async Task Unvoting_twice_is_fine() // V4
    {
        var requestId = await CreateRequestAsync();
        var user = await CreateUserAsync();
        await SetAsync(requestId, user, voted: true);

        await SetAsync(requestId, user, voted: false);
        var second = await SetAsync(requestId, user, voted: false);

        Assert.Equal(new VoteResponse(0, false), second);
    }

    [Fact]
    public async Task Unvoting_without_a_vote_is_fine() // V4: "set to no" when it's already no
    {
        var requestId = await CreateRequestAsync();

        Assert.Equal(new VoteResponse(0, false), await SetAsync(requestId, await CreateUserAsync(), voted: false));
    }

    [Fact]
    public async Task Twenty_votes_at_the_same_moment_are_one_vote() // V4
    {
        var requestId = await CreateRequestAsync();
        var user = await CreateUserAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SetAsync(requestId, user, voted: true)));

        Assert.All(results, r => Assert.Equal(new VoteResponse(1, true), r)); // every one answered, none failed
        Assert.Equal(1, await VotesAsync(requestId));
    }

    [Fact]
    public async Task A_mix_of_votes_and_unvotes_at_once_ends_at_0_or_1_never_an_error() // V4
    {
        var requestId = await CreateRequestAsync();
        var user = await CreateUserAsync();

        // Task.WhenAll throws if any of them did: none may.
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => SetAsync(requestId, user, voted: i % 2 == 0)));

        Assert.InRange(await VotesAsync(requestId), 0, 1);
    }

    [Fact]
    public async Task The_count_includes_everyone() // the count returned is the request's, not the user's
    {
        var requestId = await CreateRequestAsync();
        await SetAsync(requestId, await CreateUserAsync(), voted: true);
        await SetAsync(requestId, await CreateUserAsync(), voted: true);

        var third = await SetAsync(requestId, await CreateUserAsync(), voted: true);

        Assert.Equal(new VoteResponse(3, true), third);
    }

    [Fact]
    public async Task A_vote_on_a_request_that_is_gone_is_null() // deleted between step 2 and step 5
    {
        Assert.Null(await SetAsync(int.MaxValue, await CreateUserAsync(), voted: true));
    }
}
