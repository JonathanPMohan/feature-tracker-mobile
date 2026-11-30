using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeatureTracker.Api.Data.Configurations;

/// <summary>
/// The database rules for <see cref="AppUser"/>'s own fields (M3, Jonathan's
/// step 3). <c>AppDbContext.OnModelCreating</c> finds and applies this class
/// automatically (<c>ApplyConfigurationsFromAssembly</c>).
/// </summary>
/// <remarks>
/// <para>
/// <c>IEntityTypeConfiguration&lt;AppUser&gt;</c> is an interface: a
/// contract saying "this class has a <c>Configure</c> method for AppUser".
/// The Drizzle comparison: the column options and <c>check(...)</c> calls
/// in your table definition, kept in their own class.
/// </para>
/// <para>
/// Identity already configures its inherited columns (email, password hash,
/// …) in <c>base.OnModelCreating</c>. This class adds the rules for
/// <c>Role</c> and <c>IsDemo</c>, and makes Identity's email index unique.
/// </para>
/// </remarks>
public sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        // Role: stored as 'user' or 'admin', required, defaults to 'user' (U9, U10).
        builder.Property(u => u.Role)
    .HasConversion(
        role => role.ToString().ToLowerInvariant(),
        // Ignore case: the database holds 'user', and the enum value is User.
        value => Enum.Parse<UserRole>(value, ignoreCase: true))
    .HasDefaultValue(UserRole.User)
    .IsRequired();

        // IsDemo: required, defaults to false (U10).
        builder.Property(u => u.IsDemo)
            .HasDefaultValue(false)
            .IsRequired();

        // Database rules: only known roles, and the demo can never be an admin (U12, U13).
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("user_role_valid", "role IN ('user', 'admin')");
            t.HasCheckConstraint("user_demo_not_admin", "NOT (is_demo AND role = 'admin')");
        });

        // One account per email, enforced by the database (U1).
        builder.HasIndex(u => u.NormalizedEmail)
            .IsUnique()
            .HasDatabaseName("user_email_unique");

        // At most one demo account (U13a). /auth/demo relies on there being exactly one.
        builder.HasIndex(u => u.IsDemo)
            .IsUnique()
            .HasFilter("is_demo")
            .HasDatabaseName("user_one_demo_account");
    }
}
