using FeatureTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FeatureTracker.Api.Requests;

/// <summary>
/// One row on the board (S1). No email anywhere (S6). <see cref="HasVoted"/>
/// is whether the signed-in user voted for it, false for a visitor (M6, V2).
/// </summary>
public sealed record RequestSummary(
    int Id, string Title, RequestStatus Status, int VoteCount, string AuthorName, DateTimeOffset CreatedAt, bool HasVoted);

/// <summary>A request's own page (S5), with <see cref="HasVoted"/> as on the board.</summary>
public sealed record RequestDetail(
    int Id, string Title, string Description, RequestStatus Status, int VoteCount, string AuthorName, DateTimeOffset CreatedAt,
    bool HasVoted);

/// <summary>
/// One page of the board. <see cref="HasMore"/> tells the app whether to
/// load another page as you scroll (decision A).
/// </summary>
public sealed record RequestPage(IReadOnlyList<RequestSummary> Items, int Page, bool HasMore);

/// <summary>Which requests the board shows (S4).</summary>
public sealed record StatusFilter(IReadOnlyList<RequestStatus> Statuses)
{
    /// <summary>Open, planned and in progress: your old decision A.</summary>
    public static readonly StatusFilter Active = new([RequestStatus.Open, RequestStatus.Planned, RequestStatus.InProgress]);

    public static readonly StatusFilter All = new(Enum.GetValues<RequestStatus>());

    /// <summary>
    /// <c>?status=</c>: a status's database text (<c>in_progress</c>), or
    /// <c>all</c>. Missing or unknown means the default (Active), not an error.
    /// </summary>
    public static StatusFilter Parse(string? value)
    {
        if (value == "all")
        {
            return All;
        }

        // Jonathan's RequestStatusText decides the text for each status.
        foreach (var status in Enum.GetValues<RequestStatus>())
        {
            if (RequestStatusText.ToDb(status) == value)
            {
                return new([status]);
            }
        }

        return Active;
    }
}

/// <summary>The board's and a request page's queries, in LINQ (primer, section 5).</summary>
public sealed class RequestQueries(AppDbContext db)
{
    public const int PageSize = 20;

    /// <param name="viewerId">The signed-in user's id, for HasVoted; null for a visitor.</param>
    public async Task<RequestPage> ListAsync(StatusFilter filter, int page, string? viewerId)
    {
        // S3a: the offset is computed as a long. (page - 1) * 20 in int
        // overflows past page 107,374,183 and turns negative. Any page that
        // far out is past the end, so it's an empty list without a query.
        var offset = (long)(page - 1) * PageSize;
        if (offset > int.MaxValue)
        {
            return new RequestPage([], page, HasMore: false);
        }

        var statuses = filter.Statuses;
        var rows = await db.FeatureRequests
            .AsNoTracking() // read-only: EF doesn't need to watch these for changes
            .Where(r => statuses.Contains(r.Status))
            // S2: votes, then newest, then id, so ties never shuffle. Votes are
            // counted on read (Jonathan's old decision B): r.Votes.Count()
            // becomes a COUNT subquery in the SQL.
            // Sort BEFORE the Select: EF can translate r.Votes.Count() on the
            // entity, but not a property of a record built with a constructor.
            .OrderByDescending(r => r.Votes.Count())
            .ThenByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((int)offset)
            .Take(PageSize + 1) // one extra row says whether there's a next page
            .Select(r => new RequestSummary(
                r.Id, r.Title, r.Status, r.Votes.Count(), r.Author.DisplayName, r.CreatedAt,
                // An EXISTS subquery in the SQL. For a visitor, viewerId is
                // null and the whole test is false without asking the database.
                viewerId != null && r.Votes.Any(v => v.UserId == viewerId)))
            .ToListAsync();

        var hasMore = rows.Count > PageSize;
        return new RequestPage(hasMore ? rows[..PageSize] : rows, page, hasMore);
    }

    public Task<RequestDetail?> GetAsync(int id, string? viewerId) =>
        db.FeatureRequests
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new RequestDetail(
                r.Id, r.Title, r.Description, r.Status, r.Votes.Count(), r.Author.DisplayName, r.CreatedAt,
                viewerId != null && r.Votes.Any(v => v.UserId == viewerId)))
            .SingleOrDefaultAsync();
}
