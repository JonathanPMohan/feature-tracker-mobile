using System.Net;
using FeatureTracker.Api.Data;

namespace FeatureTracker.Api.RateLimiting;

/// <summary>
/// Who a counter belongs to: <c>user:&lt;id&gt;</c> or <c>ip:&lt;address&gt;</c>
/// (M4, decision H). Built only here, so the format lives in one place and
/// always passes the M4 CHECK <c>rate_limit_counters_subject_valid</c>.
/// </summary>
public static class RateLimitSubject
{
    public static string ForUser(AppUser user) => $"user:{user.Id}";

    /// <summary>
    /// The subject for a client's IP address, taken from the CONNECTION
    /// (<c>HttpContext.Connection.RemoteIpAddress</c>), never from a header
    /// like <c>X-Forwarded-For</c>, which any client can set to anything (S17).
    /// </summary>
    /// <remarks>
    /// An IPv4 address can arrive written as IPv6 (<c>::ffff:203.0.113.7</c>).
    /// It's normalized to plain IPv4, so one client never gets two counters.
    /// No address at all (possible behind some proxies, or in a test server)
    /// shares one <c>ip:unknown</c> counter: stricter, never looser.
    /// </remarks>
    public static string ForIp(IPAddress? address)
    {
        if (address is null)
        {
            return "ip:unknown";
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return $"ip:{normalized}";
    }
}
