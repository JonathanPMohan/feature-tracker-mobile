using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeatureTracker.Api.Data.Configurations;

public class FeatureRequestConfiguration : IEntityTypeConfiguration<FeatureRequest>
{
    public void Configure(EntityTypeBuilder<FeatureRequest> builder)
    {
        // Only the database assigns ids (decision A).
        builder.Property(r => r.Id).UseIdentityAlwaysColumn();

        // Maximum lengths (D3). The CHECKs below handle "visible content".
        builder.Property(r => r.Title).HasMaxLength(120).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(5000).IsRequired();

        // Stored as snake_case text, defaulting to 'open' (D2, decision D).
        builder.Property(r => r.Status)
            .HasConversion(
                status => RequestStatusText.ToDb(status),
                value => RequestStatusText.FromDb(value))
            .HasDefaultValue(RequestStatus.Open)
            .IsRequired();

        // Filled in by the database (D8).
        builder.Property(r => r.CreatedAt).HasDefaultValueSql("now()");

        // The author must exist, and deleting them deletes their requests (D4, D7).
        builder.HasOne(r => r.Author)
            .WithMany()
            .HasForeignKey(r => r.AuthorId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "feature_requests_status_valid",
                "status IN ('open', 'planned', 'in_progress', 'shipped', 'declined')");
            t.HasCheckConstraint("feature_requests_title_visible", "title ~ '[^[:space:]]'");
            t.HasCheckConstraint("feature_requests_description_visible", "description ~ '[^[:space:]]'");
        });

        // The home page filters by status, newest first (D9, decision F).
        builder.HasIndex(r => new { r.Status, r.CreatedAt })
            .HasDatabaseName("feature_requests_status_created_at_idx");
    }
}
