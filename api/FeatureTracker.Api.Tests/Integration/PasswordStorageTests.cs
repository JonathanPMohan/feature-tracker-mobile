using static FeatureTracker.Api.Tests.Integration.AuthHelpers;

namespace FeatureTracker.Api.Tests.Integration;

// U5: passwords are stored only as salted hashes. These tests read the
// password_hash column directly, the way an attacker with a copy of the
// database would.
[Collection(PostgresCollection.Name)]
public sealed class PasswordStorageTests(PostgresFixture fixture)
{
    private Task<string?> StoredHashAsync(string email) =>
        QueryTextAsync(fixture.Factory, $"SELECT password_hash AS \"Value\" FROM asp_net_users WHERE email = '{email}'");

    [Fact]
    public async Task The_password_itself_is_never_stored()
    {
        var email = UniqueEmail();
        using var client = fixture.Factory.CreateClient();
        await RegisterAsync(client, email);

        var hash = await StoredHashAsync(email);

        Assert.NotNull(hash);
        Assert.DoesNotContain(Password, hash);

        // Identity's hash is base64 text. Its first byte is a format marker:
        // 0x01 means "version 3" (PBKDF2 with HMAC-SHA512, a random salt and
        // many iterations), the format Identity uses today.
        Assert.Equal(0x01, Convert.FromBase64String(hash)[0]);
    }

    [Fact]
    public async Task The_same_password_hashes_differently_for_two_users()
    {
        var first = UniqueEmail();
        var second = UniqueEmail();
        using var client = fixture.Factory.CreateClient();
        await RegisterAsync(client, first);
        await RegisterAsync(client, second); // same Password

        // Each hash includes its own random salt. Without one, identical
        // passwords would have identical hashes, and cracking one would
        // crack them all (and precomputed "rainbow tables" would work).
        Assert.NotEqual(await StoredHashAsync(first), await StoredHashAsync(second));
    }
}
