namespace FeatureTracker.Api.Data;

/// <summary>
/// Converts between RequestStatus and the text stored in the database (decision D).
/// The conversion lambdas call these, because a switch can't go directly inside them.
/// </summary>
public static class RequestStatusText
{
    public static string ToDb(RequestStatus status) => status switch
    {
        RequestStatus.Open => "open",
        RequestStatus.Planned => "planned",
        RequestStatus.InProgress => "in_progress",
        RequestStatus.Shipped => "shipped",
        RequestStatus.Declined => "declined",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown status."),
    };

    public static RequestStatus FromDb(string value) => value switch
    {
        "open" => RequestStatus.Open,
        "planned" => RequestStatus.Planned,
        "in_progress" => RequestStatus.InProgress,
        "shipped" => RequestStatus.Shipped,
        "declined" => RequestStatus.Declined,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown status."),
    };
}
