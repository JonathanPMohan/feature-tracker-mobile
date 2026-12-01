namespace FeatureTracker.Api.Data;

/// <summary>An idea someone submitted (D1).</summary>
public class FeatureRequest
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public string Description { get; set; } = "";

    /// <summary>A new request is open (D2).</summary>
    public RequestStatus Status { get; set; } = RequestStatus.Open;

    /// <summary>The author's asp_net_users.id, which is text (D4).</summary>
    public string AuthorId { get; set; } = "";

    /// <summary>Lets code read r.Author.DisplayName without writing a join.</summary>
    public AppUser Author { get; set; } = null!;

    /// <summary>Filled in by the database (D8).</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Counted when read (decision B), e.g. r.Votes.Count().</summary>
    public List<Vote> Votes { get; set; } = [];

    public List<Comment> Comments { get; set; } = [];
}
