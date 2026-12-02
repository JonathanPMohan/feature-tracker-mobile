using System.Net;
using FeatureTracker.Api.Data;
using FeatureTracker.Api.RateLimiting;

namespace FeatureTracker.Api.Tests.Unit;

// Who a rate-limit counter belongs to (decision H, S17), and the 429
// message (your old decision B).
public class RateLimitSubjectTests
{
    [Fact]
    public void A_user_subject_is_user_colon_id()
    {
        Assert.Equal("user:abc-123", RateLimitSubject.ForUser(new AppUser { Id = "abc-123" }));
    }

    [Theory]
    [InlineData("203.0.113.7", "ip:203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "ip:203.0.113.7")] // IPv4 written as IPv6: the same client, so the same counter
    [InlineData("2001:db8::1", "ip:2001:db8::1")]       // real IPv6 stays IPv6
    public void An_ip_subject_is_ip_colon_address(string address, string expected)
    {
        Assert.Equal(expected, RateLimitSubject.ForIp(IPAddress.Parse(address)));
    }

    [Fact]
    public void No_address_shares_one_counter()
    {
        // Stricter, never looser: unknown clients share one limit.
        Assert.Equal("ip:unknown", RateLimitSubject.ForIp(null));
    }

    [Theory]
    [InlineData(59 * 60 + 1, "Try again in 60 minutes.")] // 59:01 left: rounded UP, never down
    [InlineData(61, "Try again in 2 minutes.")]
    [InlineData(60, "Try again in 1 minute.")]          // singular
    [InlineData(1, "Try again in 1 minute.")]           // a second left still says 1, never 0
    [InlineData(0, "Try again in 1 minute.")]
    public void The_message_rounds_up_and_never_says_zero(int secondsLeft, string expected)
    {
        Assert.Equal(expected, RateLimitResponses.Message(TimeSpan.FromSeconds(secondsLeft)));
    }
}
