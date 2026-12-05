using FeatureTracker.Api.Data;

namespace FeatureTracker.Api.Admin;

/// <summary>
/// PATCH /requests/{id}/status: the new status, as text.
/// </summary>
/// <remarks>
/// A string, not <see cref="RequestStatus"/>, on purpose (as M7's submission
/// key): if it were the enum, <c>"sideways"</c> would fail ASP.NET Core's
/// JSON binding before our code runs, and a visitor would get 400 instead of
/// 401 (A10). As a string, it reaches step 3.
/// </remarks>
public sealed record SetStatusRequest(string? Status);

/// <summary>A3: the status must be one of the five, spelled as the API writes them.</summary>
public static class AdminInput
{
    // "open", "planned", "in_progress", "shipped", "declined": the same
    // spellings as the database and the API's JSON (M4, M5).
    private static readonly Dictionary<string, RequestStatus> Statuses =
        Enum.GetValues<RequestStatus>().ToDictionary(RequestStatusText.ToDb);

    public static (RequestStatus? Status, Dictionary<string, string[]> Errors) Validate(SetStatusRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request?.Status is { } text && Statuses.TryGetValue(text, out var status))
        {
            return (status, errors);
        }

        errors["status"] = [$"Use one of: {string.Join(", ", Statuses.Keys)}."];
        return (null, errors);
    }
}
