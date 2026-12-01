using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeatureTracker.Api.Data.Configurations;

public class VoteConfiguration : IEntityTypeConfiguration<Vote>
{
    public void Configure(EntityTypeBuilder<Vote> builder)
    {
        // One vote per user per request (D5). Its index also finds a request's votes.
        builder.HasKey(v => new { v.RequestId, v.UserId });

        // Filled in by the database (D8).
        builder.Property(v => v.CreatedAt).HasDefaultValueSql("now()");

        // The request must exist, and deleting it deletes its votes (D4, D6).
        builder.HasOne(v => v.Request)
            .WithMany(r => r.Votes)
            .HasForeignKey(v => v.RequestId)
            .OnDelete(DeleteBehavior.Cascade);

        // The user must exist, and deleting them deletes their votes (D4, D7).
        builder.HasOne(v => v.User)
            .WithMany()
            .HasForeignKey(v => v.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
