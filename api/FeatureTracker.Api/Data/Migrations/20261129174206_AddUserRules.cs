using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FeatureTracker.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "email_index",
                table: "asp_net_users");

            migrationBuilder.AlterColumn<string>(
                name: "display_name",
                table: "asp_net_users",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<bool>(
                name: "is_demo",
                table: "asp_net_users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "asp_net_users",
                type: "text",
                nullable: false,
                defaultValue: "user");

            migrationBuilder.CreateIndex(
                name: "user_email_unique",
                table: "asp_net_users",
                column: "normalized_email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "user_one_demo_account",
                table: "asp_net_users",
                column: "is_demo",
                unique: true,
                filter: "is_demo");

            migrationBuilder.AddCheckConstraint(
                name: "user_demo_not_admin",
                table: "asp_net_users",
                sql: "NOT (is_demo AND role = 'admin')");

            migrationBuilder.AddCheckConstraint(
                name: "user_role_valid",
                table: "asp_net_users",
                sql: "role IN ('user', 'admin')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "user_email_unique",
                table: "asp_net_users");

            migrationBuilder.DropIndex(
                name: "user_one_demo_account",
                table: "asp_net_users");

            migrationBuilder.DropCheckConstraint(
                name: "user_demo_not_admin",
                table: "asp_net_users");

            migrationBuilder.DropCheckConstraint(
                name: "user_role_valid",
                table: "asp_net_users");

            migrationBuilder.DropColumn(
                name: "is_demo",
                table: "asp_net_users");

            migrationBuilder.DropColumn(
                name: "role",
                table: "asp_net_users");

            migrationBuilder.AlterColumn<string>(
                name: "display_name",
                table: "asp_net_users",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.CreateIndex(
                name: "email_index",
                table: "asp_net_users",
                column: "normalized_email");
        }
    }
}
