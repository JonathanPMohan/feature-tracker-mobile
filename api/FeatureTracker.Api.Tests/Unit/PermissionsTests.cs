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

    // CanVote (M6): visitor, user, admin, demo, against each status.

    [Theory]
    [InlineData(RequestStatus.Open)]
    [InlineData(RequestStatus.Planned)]
    [InlineData(RequestStatus.InProgress)]
    [InlineData(RequestStatus.Shipped)]
    public void A_visitor_cant_vote(RequestStatus status)
    {
        Assert.False(Permissions.CanVote(null, status));
    }

    [Theory]
    [InlineData(UserRole.User, RequestStatus.Open, true)]
    [InlineData(UserRole.User, RequestStatus.Planned, true)]
    [InlineData(UserRole.User, RequestStatus.InProgress, true)]
    [InlineData(UserRole.User, RequestStatus.Shipped, false)]   // decided: votes frozen (decision A)
    [InlineData(UserRole.User, RequestStatus.Declined, false)]
    [InlineData(UserRole.Admin, RequestStatus.Open, true)]      // admins vote like anyone
    [InlineData(UserRole.Admin, RequestStatus.Shipped, false)]  // and are frozen like anyone
    public void Users_and_admins_can_vote_only_on_active_requests(UserRole role, RequestStatus status, bool expected)
    {
        Assert.Equal(expected, Permissions.CanVote(new AppUser { Role = role }, status));
    }

    [Theory]
    [InlineData(RequestStatus.Open)]
    [InlineData(RequestStatus.InProgress)]
    [InlineData(RequestStatus.Shipped)]
    public void The_demo_account_can_never_vote(RequestStatus status) // decision B
    {
        Assert.False(Permissions.CanVote(new AppUser { IsDemo = true }, status));
    }

    [Fact]
    public void A_status_added_later_is_closed_until_someone_decides() // decision A: an allow-list
    {
        // A value the enum doesn't name yet stands in for "a status added in
        // M8 or later". An allow-list says no; a block-list ("not shipped or
        // declined") would have said yes.
        var futureStatus = (RequestStatus)99;

        Assert.False(Permissions.CanVote(new AppUser(), futureStatus));
    }

    // CanComment (M7): the rows from the spec's table. No status: by
    // decision A, comments are allowed on every status.

    [Fact]
    public void A_visitor_cant_comment() // C4
    {
        Assert.False(Permissions.CanComment(null));
    }

    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public void A_signed_in_user_or_admin_can_comment(UserRole role) // C3
    {
        Assert.True(Permissions.CanComment(new AppUser { Role = role }));
    }

    [Fact]
    public void The_demo_account_cant_comment() // decision B
    {
        Assert.False(Permissions.CanComment(new AppUser { IsDemo = true }));
    }

    // The M8 admin checks (decision C: one per action). They answer the
    // same today; each is still tested on its own, so when one changes
    // (say, authors deleting their own comments) the others stay pinned.

    public static TheoryData<string> AdminChecks => new() { "CanChangeStatus", "CanDeleteRequest", "CanDeleteComment" };

    private static bool Ask(string check, AppUser? user) => check switch
    {
        "CanChangeStatus" => Permissions.CanChangeStatus(user),
        "CanDeleteRequest" => Permissions.CanDeleteRequest(user),
        _ => Permissions.CanDeleteComment(user),
    };

    [Theory]
    [MemberData(nameof(AdminChecks))]
    public void A_visitor_cant_do_admin_actions(string check) // A2
    {
        Assert.False(Ask(check, null));
    }

    [Theory]
    [MemberData(nameof(AdminChecks))]
    public void A_user_cant_do_admin_actions(string check) // A2
    {
        Assert.False(Ask(check, new AppUser { Role = UserRole.User }));
    }

    [Theory]
    [MemberData(nameof(AdminChecks))]
    public void The_demo_cant_do_admin_actions(string check) // A2
    {
        Assert.False(Ask(check, new AppUser { IsDemo = true }));
    }

    [Theory]
    [MemberData(nameof(AdminChecks))]
    public void An_admin_can_do_admin_actions(string check) // A2
    {
        Assert.True(Ask(check, new AppUser { Role = UserRole.Admin }));
    }
}
