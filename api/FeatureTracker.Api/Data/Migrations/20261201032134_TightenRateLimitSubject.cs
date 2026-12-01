using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FeatureTracker.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TightenRateLimitSubject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "rate_limit_counters_subject_valid",
                table: "rate_limit_counters");

            migrationBuilder.AlterColumn<string>(
                name: "subject",
                table: "rate_limit_counters",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddCheckConstraint(
                name: "rate_limit_counters_subject_valid",
                table: "rate_limit_counters",
                sql: "subject ~ '^(user|ip):[^[:space:]]+$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "rate_limit_counters_subject_valid",
                table: "rate_limit_counters");

            migrationBuilder.AlterColumn<string>(
                name: "subject",
                table: "rate_limit_counters",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AddCheckConstraint(
                name: "rate_limit_counters_subject_valid",
                table: "rate_limit_counters",
                sql: "subject ~ '^(user|ip):.+'");
        }
    }
}
