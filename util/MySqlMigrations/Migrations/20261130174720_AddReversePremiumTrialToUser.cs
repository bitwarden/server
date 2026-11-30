using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bit.MySqlMigrations.Migrations;

/// <inheritdoc />
public partial class AddReversePremiumTrialToUser : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "ReversePremiumTrialEndDate",
            table: "User",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "ReversePremiumTrialGroup",
            table: "User",
            type: "tinyint unsigned",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ReversePremiumTrialEndDate",
            table: "User");

        migrationBuilder.DropColumn(
            name: "ReversePremiumTrialGroup",
            table: "User");
    }
}
