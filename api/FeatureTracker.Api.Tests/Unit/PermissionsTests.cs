using FeatureTracker.Api.Data;

namespace FeatureTracker.Api.Tests.Unit;

// Jonathan's permission functions, tested directly: plain objects in, a
// bool out. No database, so they run in the pre-commit hook.
public class PermissionsTests
{
    // CanBecomeAdmin (U15, step 5): the three rows from the spec's table.
    [Fact]
    public void A_normal_user_can_become_an_admin()
    {
        var user = new AppUser { Role = UserRole.User, IsDemo = false };

        Assert.True(Permissions.CanBecomeAdmin(user));
    }

    [Fact]
    public void The_demo_account_can_never_become_an_admin()
    {
        var demo = new AppUser { Role = UserRole.User, IsDemo = true };

        Assert.False(Permissions.CanBecomeAdmin(demo));
    }

    [Fact]
    public void An_existing_admin_can_become_an_admin_again()
    {
        // True: promoting again changes nothing, and the command says
        // "already an admin". Refusing here would turn a harmless repeat
        // into an error.
        var admin = new AppUser { Role = UserRole.Admin, IsDemo = false };

        Assert.True(Permissions.CanBecomeAdmin(admin));
    }

    // CanSubmitRequest (M5): the four rows from the spec's table.
    [Fact]
    public void A_visitor_cant_submit()
    {
        Assert.False(Permissions.CanSubmitRequest(null));
    }

    [Theory]
    [InlineData(UserRole.User, false)]  // a signed-in user
    [InlineData(UserRole.Admin, false)] // an admin
    [InlineData(UserRole.User, true)]   // the demo account: reviewers need to try submitting
    public void Any_signed_in_account_can_submit(UserRole role, bool isDemo)
    {
        var user = new AppUser { Role = role, IsDemo = isDemo };

        Assert.True(Permissions.CanSubmitRequest(user));
    }
}
