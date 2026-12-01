namespace FeatureTracker.Api.Data;

/// <summary>A comment on a request.</summary>
public class Comment
{
    public int Id { get; set; }

    public int RequestId { get; set; }

    public FeatureRequest Request { get; set; } = null!;

    /// <summary>The author's asp_net_users.id, which is text (D4).</summary>
    public string AuthorId { get; set; } = "";

    public AppUser Author { get; set; } = null!;

    public string Body { get; set; } = "";

    /// <summary>One per comment form, so a double-submit saves once (D10).</summary>
    public Guid SubmissionKey { get; set; }

    /// <summary>Filled in by the database (D8).</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
