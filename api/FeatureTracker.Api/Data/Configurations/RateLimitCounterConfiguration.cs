using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeatureTracker.Api.Data.Configurations;

public class RateLimitCounterConfiguration : IEntityTypeConfiguration<RateLimitCounter>
{
    public void Configure(EntityTypeBuilder<RateLimitCounter> builder)
    {
        // One counter per subject and action (decision H).
        builder.HasKey(c => new { c.Subject, c.Action });

        // Filled in by the database (D8).
        builder.Property(c => c.WindowStart).HasDefaultValueSql("now()");

        // Bounded, so a faked header can't create huge keys (decision H).
        builder.Property(c => c.Subject).HasMaxLength(300);

        builder.ToTable(t =>
        {
            // Only known actions (D11).
            t.HasCheckConstraint(
                "rate_limit_counters_action_valid",
                "action IN ('sign_up', 'submit', 'vote', 'comment', 'demo_sign_in')");

            // A count below 1 makes no sense: a row exists because something happened (D11).
            t.HasCheckConstraint("rate_limit_counters_count_positive", "count >= 1");

            // The subject starts with user: or ip:, then at least one character and no whitespace (decision H).
            t.HasCheckConstraint(
                "rate_limit_counters_subject_valid",
                "subject ~ '^(user|ip):[^[:space:]]+$'");
        });
    }
}
