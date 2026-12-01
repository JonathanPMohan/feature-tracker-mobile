using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FeatureTracker.Api.Data;

/// <summary>
/// The API's connection to the database: EF Core's "unit of work". Every
/// query and save goes through an instance of this class.
/// </summary>
/// <remarks>
/// <para>
/// The Drizzle comparison: this is your <c>db</c> object plus your schema in
/// one place. Each table becomes a <c>DbSet&lt;T&gt;</c> property, and
/// LINQ on that property becomes SQL (primer, section 5).
/// </para>
/// <para>
/// <b>M3:</b> it inherits from <c>IdentityUserContext&lt;AppUser&gt;</c>,
/// which brings Identity's user tables into the model: users, plus the
/// claims, logins and tokens tables Identity uses internally. It's what
/// <c>npm run auth:generate</c> did in your old project, except the tables
/// come from a base class. Users are reached through the inherited
/// <c>Users</c> property.
/// </para>
/// <para>
/// Why <c>IdentityUserContext</c>, not the more common
/// <c>IdentityDbContext</c>: the latter also adds Identity's <i>roles</i>
/// tables. Our role is a column on the user (R1, decision B), so a second,
/// unused role system would only invite the question "which one is real?".
/// </para>
/// </remarks>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityUserContext<AppUser>(options)
{
    /// <summary>
    /// Fine-tunes the model: keys, defaults, constraints, indexes.
    /// </summary>
    /// <remarks>
    /// <c>override</c> replaces the base class's version of this method;
    /// <c>base.OnModelCreating(builder)</c> runs Identity's version first,
    /// which defines its own tables. Leave that call first, or Identity's
    /// tables lose their configuration.
    /// </remarks>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Applies every IEntityTypeConfiguration<T> class in this project,
        // such as AppUserConfiguration (Jonathan's, step 3). One class per
        // entity keeps this method short as M4 adds tables.
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // DisplayName (Claude's field): at most 50 characters in the
        // database too, matching U1's input rule. Your old D3 put text
        // limits in the database, so a bug in validation can't store more.
        builder.Entity<AppUser>()
            .Property(u => u.DisplayName)
            .HasMaxLength(Auth.RegisterValidation.DisplayNameMaxLength);

        // snake_case for names someone chose explicitly (decision C).
        // The naming convention (Program.cs) only renames names nobody
        // chose, which covers every column. But Identity names its tables
        // and two indexes itself ("AspNetUsers", "EmailIndex"), and an
        // explicit name is left alone. Found by Jonathan in the generated
        // SQL. This loop converts every table and index name in the model;
        // a name that's already snake_case comes out unchanged, so tables
        // added in M4 are safe too.
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            if (entity.GetTableName() is { } table)
            {
                entity.SetTableName(ToSnakeCase(table));
            }

            foreach (var index in entity.GetIndexes())
            {
                if (index.GetDatabaseName() is { } indexName)
                {
                    index.SetDatabaseName(ToSnakeCase(indexName));
                }
            }
        }
    }

    /// <summary>
    /// "AspNetUsers" → "asp_net_users", "EmailIndex" → "email_index",
    /// "HTMLParser" → "html_parser"; "asp_net_users" stays as it is.
    /// </summary>
    /// <remarks>
    /// Two regular expressions: the first splits a run of capitals before a
    /// capitalized word ("HTMLParser" → "HTML_Parser"), the second splits a
    /// lowercase letter or digit followed by a capital ("AspNet" →
    /// "Asp_Net"). Then everything is lowercased.
    /// </remarks>
    internal static string ToSnakeCase(string name) =>
        Regex.Replace(
            Regex.Replace(name, "([A-Z]+)([A-Z][a-z])", "$1_$2"),
            "([a-z0-9])([A-Z])",
            "$1_$2")
        .ToLowerInvariant();

    public DbSet<FeatureRequest> FeatureRequests => Set<FeatureRequest>();

    public DbSet<Vote> Votes => Set<Vote>();

    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<RateLimitCounter> RateLimitCounters => Set<RateLimitCounter>();
}
