using System.Net.Mail;
using FeatureTracker.Api.Validation;

namespace FeatureTracker.Api.Auth;

// The request bodies of the auth endpoints: what the phone may send.
//
// U11 lives here, by absence: none of these records has Role or IsDemo, so
// no JSON body can set them. Extra properties in the JSON ("role": "admin")
// have nowhere to go and are ignored. That's the C# version of Better
// Auth's `input: false`, and why request types are separate from AppUser.
//
// Every property is nullable (`string?`) because the phone could leave any
// of them out; validation then reports what's missing.

/// <summary>POST /auth/register</summary>
public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);

/// <summary>POST /auth/login</summary>
public sealed record LoginRequest(string? Email, string? Password);

/// <summary>POST /auth/refresh</summary>
public sealed record RefreshRequest(string? RefreshToken);

/// <summary>A register request that passed validation, with its text cleaned up.</summary>
public sealed record RegisterInput(string Email, string Password, string DisplayName);

/// <summary>
/// U1's input rules. A pure function, so every rule is a unit test
/// (<c>RegisterRequestTests</c>), like your old Zod schema.
/// </summary>
public static class RegisterValidation
{
    public const int DisplayNameMaxLength = 50; // also the column's limit (AppDbContext)
    public const int PasswordMinLength = 8;     // also Identity's (Program.cs)
    public const int PasswordMaxLength = 128;   // hashing huge inputs on purpose is a denial-of-service trick
    public const int EmailMaxLength = 256;      // Identity's column limit

    /// <summary>
    /// Returns the cleaned-up input, or the errors per field (keyed by the
    /// JSON property name, so the app can show each next to its field).
    /// </summary>
    public static (RegisterInput? Input, Dictionary<string, string[]> Errors) Validate(RegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        // Trim surrounding whitespace. Passwords are NOT trimmed: a space can
        // be part of one.
        var email = request.Email?.Trim() ?? "";
        var displayName = request.DisplayName?.Trim() ?? "";
        var password = request.Password ?? "";

        // MailAddress.TryCreate is .NET's email parser. The extra comparison
        // refuses inputs it "repairs", like "Ann <ann@x.com>".
        if (email.Length == 0)
        {
            errors["email"] = ["Enter your email."];
        }
        else if (email.Length > EmailMaxLength
            || !MailAddress.TryCreate(email, out var parsed)
            || parsed.Address != email)
        {
            errors["email"] = ["Enter a valid email address."];
        }
        else if (string.Equals(email, DemoAccount.Email, StringComparison.OrdinalIgnoreCase))
        {
            // Reserved for seed-demo. If someone registered it first, the
            // demo account could never be created (/code-review on PR #5).
            errors["email"] = ["This email is reserved."];
        }

        var passwordLength = TextRules.CountCharacters(password);
        if (passwordLength < PasswordMinLength)
        {
            errors["password"] = [$"Use at least {PasswordMinLength} characters."];
        }
        else if (passwordLength > PasswordMaxLength)
        {
            errors["password"] = [$"Use at most {PasswordMaxLength} characters."];
        }

        if (!TextRules.HasVisibleCharacter(displayName))
        {
            errors["displayName"] = ["Enter a display name."];
        }
        else if (TextRules.CountCharacters(displayName) > DisplayNameMaxLength)
        {
            errors["displayName"] = [$"Use at most {DisplayNameMaxLength} characters."];
        }
        else if (TextRules.HasLineBreakOrDirectionControl(displayName))
        {
            errors["displayName"] = ["Use a single line, without tabs, line breaks or text-direction characters."];
        }

        return errors.Count == 0
            ? (new RegisterInput(email, password, displayName), errors)
            : (null, errors);
    }
}
