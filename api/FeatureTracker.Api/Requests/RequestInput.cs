using FeatureTracker.Api.Validation;

namespace FeatureTracker.Api.Requests;

/// <summary>POST /requests: what the phone may send. Nothing else can be set (U11's lesson).</summary>
public sealed record SubmitRequestRequest(string? Title, string? Description);

/// <summary>A submit request that passed validation, with its text cleaned up.</summary>
public sealed record SubmitRequestInput(string Title, string Description);

/// <summary>
/// S8's input rules: a pure function, like M3's RegisterValidation and your
/// old Zod schema. These are stricter than the database's CHECKs on
/// purpose: they also refuse the invisible characters M4 recorded as a
/// known limit.
/// </summary>
public static class RequestInput
{
    public const int TitleMaxLength = 120;        // the column's limit too (M4, D3)
    public const int DescriptionMaxLength = 5000;

    public static (SubmitRequestInput? Input, Dictionary<string, string[]> Errors) Validate(SubmitRequestRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var title = Clean(request.Title);
        var description = Clean(request.Description);

        CheckText(errors, "title", title, TitleMaxLength, "Enter a title.");
        CheckText(errors, "description", description, DescriptionMaxLength, "Describe the request.");

        return errors.Count == 0 ? (new SubmitRequestInput(title, description), errors) : (null, errors);
    }

    /// <summary>
    /// Trims surrounding whitespace, and turns <c>\r\n</c> into <c>\n</c>.
    /// Phones and browsers can send line breaks as <c>\r\n</c>, which would
    /// count as 2 characters against the limit, and store both (your old S8).
    /// </summary>
    public static string Clean(string? text) => (text ?? "").Replace("\r\n", "\n").Trim();

    /// <summary>
    /// S8's text rule for one field: at least one visible character, at most
    /// <paramref name="max"/> characters the way Postgres counts. Shared with
    /// M7's comment body (C5).
    /// </summary>
    internal static void CheckText(Dictionary<string, string[]> errors, string field, string text, int max, string emptyMessage)
    {
        if (!TextRules.HasVisibleCharacter(text))
        {
            errors[field] = [emptyMessage];
        }
        else if (TextRules.CountCharacters(text) > max)
        {
            errors[field] = [$"Use at most {max:N0} characters."];
        }
    }
}
