using FeatureTracker.Api.Admin;
using FeatureTracker.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using static FeatureTracker.Api.Tests.Integration.AdminHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// The admin writes in the database (A3–A5, A7), without the endpoints
// around them. Who may call them is in AdminEndpointTests and
// AdminRefusalTests.
[Collection(PostgresCollection.Name)]
public sealed class AdminStoreTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient();

    // A fresh scope per call, as each HTTP request gets its own AdminStore.
    private async Task<T> WithStoreAsync<T>(Func<AdminStore, Task<T>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AdminStore>());
    }

    private async Task<(int RequestId, int CommentId)> TargetAsync()
    {
        var (_, authorId) = await SignedInUserAsync(_client);
        return await RequestWithAVoteAndACommentAsync(fixture, authorId);
    }

    [Fact]
    public async Task Setting_a_status_changes_it() // A3
    {
        var (requestId, _) = await TargetAsync();

        Assert.True(await WithStoreAsync(s => s.SetStatusAsync(requestId, RequestStatus.InProgress)));
        Assert.Equal("in_progress", await StatusAsync(fixture, requestId));
    }

    [Fact]
    public async Task Setting_the_same_status_again_is_fine() // A3: a repeat changes nothing, and isn't an error
    {
        var (requestId, _) = await TargetAsync();

        Assert.True(await WithStoreAsync(s => s.SetStatusAsync(requestId, RequestStatus.Open)));
        Assert.Equal("open", await StatusAsync(fixture, requestId));
    }

    [Fact]
    public async Task Setting_a_status_on_a_missing_request_says_so() // A7
    {
        Assert.False(await WithStoreAsync(s => s.SetStatusAsync(int.MaxValue, RequestStatus.Shipped)));
    }

    [Fact]
    public async Task Deleting_a_request_takes_its_votes_and_comments_with_it() // A4, M4's D6
    {
        var (requestId, _) = await TargetAsync();

        Assert.True(await WithStoreAsync(s => s.DeleteRequestAsync(requestId)));

        Assert.Null(await StatusAsync(fixture, requestId));
        Assert.Equal(0, await CountAsync(fixture, "votes", $"request_id = {requestId}"));
        Assert.Equal(0, await CountAsync(fixture, "comments", $"request_id = {requestId}"));
    }

    [Fact]
    public async Task Deleting_a_request_twice_says_the_second_time() // A7, decision E
    {
        var (requestId, _) = await TargetAsync();
        await WithStoreAsync(s => s.DeleteRequestAsync(requestId));

        Assert.False(await WithStoreAsync(s => s.DeleteRequestAsync(requestId)));
    }

    [Fact]
    public async Task Deleting_a_comment_deletes_that_comment_only() // A5
    {
        var (requestId, commentId) = await TargetAsync();
        var (_, otherId) = await SignedInUserAsync(_client);
        await Sql.ExecuteAsync(fixture.ConnectionString,
            $"INSERT INTO comments (request_id, author_id, body) VALUES ({requestId}, '{otherId}', 'Keep me')");

        Assert.True(await WithStoreAsync(s => s.DeleteCommentAsync(commentId)));

        Assert.Equal(0, await CountAsync(fixture, "comments", $"id = {commentId}"));
        Assert.Equal(1, await CountAsync(fixture, "comments", $"request_id = {requestId}")); // "Keep me"
        Assert.Equal(1, await CountAsync(fixture, "votes", $"request_id = {requestId}"));    // untouched
        Assert.Equal("open", await StatusAsync(fixture, requestId));                       // the request too
    }

    [Fact]
    public async Task Deleting_a_comment_twice_says_the_second_time() // A7, decision E
    {
        var (_, commentId) = await TargetAsync();
        await WithStoreAsync(s => s.DeleteCommentAsync(commentId));

        Assert.False(await WithStoreAsync(s => s.DeleteCommentAsync(commentId)));
    }
}
