using System.Globalization;
using System.Text;

namespace FeatureTracker.Api.Validation;

/// <summary>
/// Rules for user-typed text, shared by every input that has them: the
/// display name now, request titles and comments from M5 (your old S8).
/// </summary>
public static class TextRules
{
    /// <summary>
    /// The number of characters the way Postgres counts them: Unicode code
    /// points ("runes" in .NET). An emoji like 👍 is 1, where C#'s
    /// <c>string.Length</c> (like JavaScript's <c>.length</c>) says 2,
    /// because both count UTF-16 units.
    /// </summary>
    public static int CountCharacters(string text) => text.EnumerateRunes().Count();

    /// <summary>
    /// True if the text has at least one character a person can see: not
    /// whitespace (including the non-breaking space), not a control
    /// character, and not an invisible "format" character such as the
    /// zero-width space. Your old M4 noted these slip past a plain
    /// whitespace check.
    /// </summary>
    public static bool HasVisibleCharacter(string text) => text.EnumerateRunes().Any(IsVisible);

    /// <summary>True if the text contains a control character (like a line break).</summary>
    public static bool HasControlCharacter(string text) =>
        text.EnumerateRunes().Any(r => Rune.GetUnicodeCategory(r) == UnicodeCategory.Control);

    private static bool IsVisible(Rune rune) =>
        Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.SpaceSeparator => false,      // spaces, incl. non-breaking
            UnicodeCategory.LineSeparator => false,
            UnicodeCategory.ParagraphSeparator => false,
            UnicodeCategory.Control => false,             // tabs, line breaks, …
            UnicodeCategory.Format => false,              // zero-width space and friends
            _ => true,
        };
}
