namespace FeatureTracker.Api.RateLimiting;

/// <summary>
/// The actions that are rate-limited, each stored in Jonathan's
/// <c>rate_limit_counters.action</c> column (M4, D11).
/// </summary>
public enum RateLimitAction
{
    SignUp,
    Submit,
    Vote,
    Comment,
    DemoSignIn,
}

/// <summary>A limit: at most <see cref="Max"/> actions per <see cref="Window"/>.</summary>
public sealed record RateLimit(int Max, TimeSpan Window);

/// <summary>
/// Each action's database text and limit, in one place (PLAN.md, M5 spec).
/// The text must match the M4 CHECK <c>rate_limit_counters_action_valid</c>.
/// </summary>
public static class RateLimits
{
    public static string ToDb(RateLimitAction action) => action switch
    {
        RateLimitAction.SignUp => "sign_up",
        RateLimitAction.Submit => "submit",
        RateLimitAction.Vote => "vote",
        RateLimitAction.Comment => "comment",
        RateLimitAction.DemoSignIn => "demo_sign_in",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action."),
    };

    public static RateLimit For(RateLimitAction action) => action switch
    {
        RateLimitAction.SignUp => new(5, TimeSpan.FromHours(1)),        // per IP (S17)
        RateLimitAction.Submit => new(10, TimeSpan.FromHours(1)),       // per user (S12)
        RateLimitAction.Vote => new(60, TimeSpan.FromMinutes(1)),       // per user (M6)
        RateLimitAction.Comment => new(20, TimeSpan.FromMinutes(10)),   // per user (M7)
        RateLimitAction.DemoSignIn => new(20, TimeSpan.FromHours(1)),   // per IP (decision B)
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action."),
    };
}
