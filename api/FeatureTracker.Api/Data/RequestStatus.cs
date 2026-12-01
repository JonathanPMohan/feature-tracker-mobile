namespace FeatureTracker.Api.Data;

/// <summary>Where a request stands (D2). Stored as snake_case text, e.g. in_progress.</summary>
public enum RequestStatus
{
    // Open must stay 0: EF Core treats 0 as "not set" and lets the database default ('open') fill it.
    Open = 0,
    Planned = 1,
    InProgress = 2,
    Shipped = 3,
    Declined = 4,
}
