namespace FeatureTracker.Api.Auth;

/// <summary>
/// The shared demo account's fixed details, used by seed-demo (which creates
/// it) and by registration (which must never hand its email to anyone else).
/// </summary>
public static class DemoAccount
{
    /// <summary>A reserved test domain (RFC 2606), never a real inbox.</summary>
    public const string Email = "demo@example.com";

    public const string DisplayName = "Demo User";
}
