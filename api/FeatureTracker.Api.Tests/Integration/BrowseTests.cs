using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FeatureTracker.Api.Tests.Integration;

// GET /requests and GET /requests/{id}: browsing, for anyone (S1–S6).
//
// The board shows every request in the database, including ones other test
// files created, so each test here starts by emptying feature_requests
// (which cascades to votes and comments). That's safe because every test in
// the Postgres collection runs one at a time, never in parallel.
[Collection(PostgresCollection.Name)]
public sealed class BrowseTests(PostgresFixture fixture)
{
    private readonly HttpClient _client = fixture.Factory.CreateClient(); // a visitor: no token anywhere here
    private string Db => fixture.ConnectionString;

    // ---------- Building the board ----------

    private Task ClearBoardAsync() => Sql.ExecuteAsync(Db, "DELETE FROM feature_requests");

    private async Task<string> CreateUserAsync(string displayName = "Board User")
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

    // A request with an exact age and vote count, so the order is known.
    private async Task<int> CreateRequestAsync(
        string title, int votes = 0, string status = "open", int minutesAgo = 0, string? authorId = null)
    {
        authorId ??= await CreateUserAsync();
        var id = await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, status, author_id, created_at)
            VALUES ('{title}', 'Description of {title}', '{status}', '{authorId}', now() - interval '{minutesAgo} minutes')
            RETURNING id
            """);
        for (var i = 0; i < votes; i++)
        {
            await Sql.ExecuteAsync(Db, $"INSERT INTO votes (user_id, request_id) VALUES ('{await CreateUserAsync()}', {id})");
        }

        return id;
    }

    private async Task<JsonElement> GetBoardAsync(string query = "")
    {
        using var response = await _client.GetAsync($"/requests{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Titles(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToArray();

    // ---------- S1, S6: what a row contains ----------

    [Fact]
    public async Task A_row_has_the_public_fields_and_no_email() // S1, S6
    {
        await ClearBoardAsync();
        var author = await CreateUserAsync("Ann");
        await CreateRequestAsync("Dark mode", votes: 2, authorId: author);

        var page = await GetBoardAsync();
        var row = page.GetProperty("items")[0];

        // An exact list of fields: adding "authorEmail" by accident fails this.
        Assert.Equal(["authorName", "createdAt", "hasVoted", "id", "status", "title", "voteCount"],
            row.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("Ann", row.GetProperty("authorName").GetString());
        Assert.Equal(2, row.GetProperty("voteCount").GetInt32());
        Assert.Equal("open", row.GetProperty("status").GetString());
        Assert.DoesNotContain("@", page.GetRawText()); // no email anywhere in the response
    }

    [Fact]
    public async Task The_board_says_whether_you_voted() // M6, V2
    {
        await ClearBoardAsync();
        var voter = await AuthHelpers.RegisterAsync(_client);
        using var me = await AuthHelpers.GetMeAsync(_client, voter.AccessToken);
        var voterId = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var voted = await CreateRequestAsync("voted for");
        await CreateRequestAsync("not voted for");
        await Sql.ExecuteAsync(Db, $"INSERT INTO votes (request_id, user_id) VALUES ({voted}, '{voterId}')");

        var request = new HttpRequestMessage(HttpMethod.Get, "/requests");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", voter.AccessToken);
        using var response = await _client.SendAsync(request);
        var rows = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray()
            .ToDictionary(r => r.GetProperty("title").GetString()!, r => r.GetProperty("hasVoted").GetBoolean());

        Assert.True(rows["voted for"]);
        Assert.False(rows["not voted for"]);
        // And a visitor (no token) sees false everywhere.
        Assert.All((await GetBoardAsync()).GetProperty("items").EnumerateArray(),
            r => Assert.False(r.GetProperty("hasVoted").GetBoolean()));
    }

    // ---------- S2: the order ----------

    [Fact]
    public async Task Sorted_by_votes_then_newest_then_id() // S2
    {
        await ClearBoardAsync();
        await CreateRequestAsync("few votes", votes: 1, minutesAgo: 1);
        await CreateRequestAsync("most votes", votes: 3, minutesAgo: 30);
        await CreateRequestAsync("tied, older", votes: 2, minutesAgo: 20);
        await CreateRequestAsync("tied, newer", votes: 2, minutesAgo: 10);

        Assert.Equal(["most votes", "tied, newer", "tied, older", "few votes"], Titles(await GetBoardAsync()));
    }

    [Fact]
    public async Task Exact_ties_are_ordered_by_id_so_they_never_shuffle() // S2
    {
        await ClearBoardAsync();
        var author = await CreateUserAsync();
        // Same votes (0) and the same created_at: only the id can order them.
        var first = await Sql.ScalarAsync<int>(Db, $"INSERT INTO feature_requests (title, description, author_id, created_at) VALUES ('first', 'd', '{author}', '2026-01-01Z') RETURNING id");
        var second = await Sql.ScalarAsync<int>(Db, $"INSERT INTO feature_requests (title, description, author_id, created_at) VALUES ('second', 'd', '{author}', '2026-01-01Z') RETURNING id");

        var page = await GetBoardAsync();
        var ids = page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();

        Assert.Equal([second, first], ids); // higher id first, every time
    }

    // ---------- S3, S3a: paging ----------

    [Fact]
    public async Task Twenty_per_page_with_hasMore() // S3, decision A
    {
        await ClearBoardAsync();
        var author = await CreateUserAsync();
        for (var i = 1; i <= 25; i++)
        {
            await CreateRequestAsync($"request {i:D2}", minutesAgo: i, authorId: author); // request 01 is newest
        }

        var page1 = await GetBoardAsync("?page=1");
        var page2 = await GetBoardAsync("?page=2");

        Assert.Equal(20, page1.GetProperty("items").GetArrayLength());
        Assert.True(page1.GetProperty("hasMore").GetBoolean());
        Assert.Equal(5, page2.GetProperty("items").GetArrayLength());
        Assert.False(page2.GetProperty("hasMore").GetBoolean());
        Assert.Empty(Titles(page1).Intersect(Titles(page2))); // no request on both pages
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?page=-1")]
    [InlineData("?page=abc")]
    [InlineData("?page=")]
    [InlineData("")]
    public async Task A_bad_page_means_page_1(string query) // S3 (M0's PageParam)
    {
        await ClearBoardAsync();
        await CreateRequestAsync("only one");

        var page = await GetBoardAsync(query);

        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(["only one"], Titles(page));
    }

    [Theory]
    [InlineData("?page=2")]          // just past the end
    [InlineData("?page=107374183")]  // the last page whose offset still fits in an int
    [InlineData("?page=107374184")]  // the first whose offset doesn't: (page - 1) * 20 > int.MaxValue
    [InlineData("?page=2147483647")] // int.MaxValue: M0's /code-review finding #4
    public async Task A_page_past_the_end_is_empty_never_an_error(string query) // S3, S3a
    {
        await ClearBoardAsync();
        await CreateRequestAsync("only one");

        var page = await GetBoardAsync(query); // asserts 200 inside

        Assert.Empty(Titles(page));
        Assert.False(page.GetProperty("hasMore").GetBoolean());
    }

    // ---------- S4: the status filter ----------

    private async Task CreateOneOfEachStatusAsync()
    {
        await ClearBoardAsync();
        var author = await CreateUserAsync();
        foreach (var status in new[] { "open", "planned", "in_progress", "shipped", "declined" })
        {
            await CreateRequestAsync(status, status: status, authorId: author);
        }
    }

    [Theory]
    [InlineData("")]               // no filter
    [InlineData("?status=")]
    [InlineData("?status=closed")] // unknown: the default, not an error
    [InlineData("?status=Open")]   // wrong case: unknown
    public async Task By_default_only_active_requests_show(string query) // S4, your old decision A
    {
        await CreateOneOfEachStatusAsync();

        Assert.Equal(["in_progress", "open", "planned"], Titles(await GetBoardAsync(query)).Order().ToArray());
    }

    [Theory]
    [InlineData("shipped")]
    [InlineData("declined")]
    [InlineData("in_progress")]
    public async Task One_status_can_be_chosen(string status) // S4
    {
        await CreateOneOfEachStatusAsync();

        Assert.Equal([status], Titles(await GetBoardAsync($"?status={status}")));
    }

    [Fact]
    public async Task All_shows_every_status() // S4
    {
        await CreateOneOfEachStatusAsync();

        Assert.Equal(5, Titles(await GetBoardAsync("?status=all")).Length);
    }

    // ---------- S5: a request's own page ----------

    [Fact]
    public async Task A_request_page_has_its_description_and_line_breaks() // S5
    {
        await ClearBoardAsync();
        var author = await CreateUserAsync("Ann");
        var id = await Sql.ScalarAsync<int>(Db, $"""
            INSERT INTO feature_requests (title, description, author_id)
            VALUES ('Dark mode', E'Line one\nLine two', '{author}') RETURNING id
            """);
        await Sql.ExecuteAsync(Db, $"INSERT INTO votes (user_id, request_id) VALUES ('{author}', {id})");

        var request = await _client.GetFromJsonAsync<JsonElement>($"/requests/{id}");

        Assert.Equal("Line one\nLine two", request.GetProperty("description").GetString());
        Assert.Equal("Ann", request.GetProperty("authorName").GetString());
        Assert.Equal(1, request.GetProperty("voteCount").GetInt32());
        Assert.DoesNotContain("@", request.GetRawText());
    }

    [Theory]
    [InlineData("abc")]         // not a number: the {id:int} route doesn't match
    [InlineData("0")]           // a number, but never an id
    [InlineData("99999999999")] // too big for int: the route doesn't match
    [InlineData("2147483647")]  // a valid int, but no such request
    [InlineData("-1")]
    public async Task Any_other_id_is_404(string id) // S5
    {
        using var response = await _client.GetAsync($"/requests/{id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
