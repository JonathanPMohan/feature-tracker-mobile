namespace FeatureTracker.Api.Data;

/// <summary>One user's vote on one request (D5).</summary>
public class Vote
{
    public int RequestId { get; set; }

    public FeatureRequest Request { get; set; } = null!;

    /// <summary>The voter's asp_net_users.id, which is text (D4).</summary>
    public string UserId { get; set; } = "";

    public AppUser User { get; set; } = null!;

    /// <summary>Filled in by the database (D8).</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
