using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bit.MySqlMigrations.Migrations;

/// <inheritdoc />
public partial class FixPlayItemCheckConstraintColumnQuoting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_PlayItem_UserOrOrganizationOrProvider",
            table: "PlayItem");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PlayItem_UserOrOrganizationOrProvider",
            table: "PlayItem",
            sql: "((CASE WHEN `UserId` IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN `OrganizationId` IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN `ProviderId` IS NOT NULL THEN 1 ELSE 0 END)) = 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_PlayItem_UserOrOrganizationOrProvider",
            table: "PlayItem");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PlayItem_UserOrOrganizationOrProvider",
            table: "PlayItem",
            sql: "((CASE WHEN \"UserId\" IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN \"OrganizationId\" IS NOT NULL THEN 1 ELSE 0 END) + (CASE WHEN \"ProviderId\" IS NOT NULL THEN 1 ELSE 0 END)) = 1");
    }
}
