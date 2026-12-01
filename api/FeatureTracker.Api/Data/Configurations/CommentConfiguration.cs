using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeatureTracker.Api.Data.Configurations;

public class CommentConfiguration : IEntityTypeConfiguration<Comment>
{
    public void Configure(EntityTypeBuilder<Comment> builder)
    {
        // Only the database assigns ids (decision A).
        builder.Property(c => c.Id).UseIdentityAlwaysColumn();

        // Maximum length (D3). The CHECK below handles "visible content".
        builder.Property(c => c.Body).HasMaxLength(2000).IsRequired();

        // A random key by default (D10).
        builder.Property(c => c.SubmissionKey).HasDefaultValueSql("gen_random_uuid()");

        // Filled in by the database (D8).
        builder.Property(c => c.CreatedAt).HasDefaultValueSql("now()");

        // The request must exist, and deleting it deletes its comments (D4, D6).
        builder.HasOne(c => c.Request)
            .WithMany(r => r.Comments)
            .HasForeignKey(c => c.RequestId)
            .OnDelete(DeleteBehavior.Cascade);

        // The author must exist, and deleting them deletes their comments (D4, D7).
        builder.HasOne(c => c.Author)
            .WithMany()
            .HasForeignKey(c => c.AuthorId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t =>
            t.HasCheckConstraint("comments_body_visible", "body ~ '[^[:space:]]'"));

        // The same key twice from one author is the same comment (D10).
        // This index also covers lookups by author.
        builder.HasIndex(c => new { c.AuthorId, c.SubmissionKey })
            .IsUnique()
            .HasDatabaseName("comments_author_submission_key_unique");

        // A request's comments, oldest first (decision F).
        builder.HasIndex(c => new { c.RequestId, c.CreatedAt })
            .HasDatabaseName("comments_request_id_created_at_idx");
    }
}
