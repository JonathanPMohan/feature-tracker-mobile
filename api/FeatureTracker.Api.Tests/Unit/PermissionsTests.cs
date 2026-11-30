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
}
