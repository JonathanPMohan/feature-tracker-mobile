namespace FeatureTracker.Api.Data;

/// <summary>
/// How many times a subject has done an action in the current window (decision H).
/// The subject is "user:&lt;id&gt;" or "ip:&lt;address&gt;".
/// </summary>
public class RateLimitCounter
{
    public string Subject { get; set; } = "";

    /// <summary>sign_up, submit, vote, comment or demo_sign_in (D11).</summary>
    public string Action { get; set; } = "";

    /// <summary>Starts at 1: a counter exists because something happened (D11).</summary>
    public int Count { get; set; } = 1;

    /// <summary>When the current window started (D8).</summary>
    public DateTimeOffset WindowStart { get; set; }
}
