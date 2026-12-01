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

    /// <summary>
    /// True if the text can't be shown as one plain line: it contains a
    /// control character (tab, line break), a Unicode line or paragraph
    /// separator (U+2028, U+2029), or a text-direction control.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Direction controls like U+202E ("right-to-left override") make text
    /// display reversed: "\u202Enimda" shows as "admin". That's a known
    /// spoofing trick for names (found by /code-review on PR #5).
    /// </para>
    /// <para>
    /// This deliberately does NOT refuse every invisible "format" character:
    /// the zero-width joiner (U+200D) holds emoji like 👨‍👩‍👧 and 🏳️‍🌈
    /// together, and refusing it would refuse those names.
    /// </para>
    /// </remarks>
    public static bool HasLineBreakOrDirectionControl(string text) =>
        text.EnumerateRunes().Any(r =>
            Rune.GetUnicodeCategory(r) is UnicodeCategory.Control
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
            || IsDirectionControl(r.Value));

    // The Unicode bidirectional ("bidi") control characters.
    private static bool IsDirectionControl(int codePoint) =>
        codePoint is 0x061C                  // Arabic letter mark
            or 0x200E or 0x200F              // left-to-right / right-to-left marks
            or (>= 0x202A and <= 0x202E)     // embeddings and overrides
            or (>= 0x2066 and <= 0x2069);    // isolates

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
