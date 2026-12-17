using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bit.PostgresMigrations.Migrations
{
    /// <inheritdoc />
    public partial class ApiKeyKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "Kind",
                table: "ApiKey",
                type: "smallint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApiKey_DecryptOnly",
                table: "ApiKey",
                sql: "\"Kind\" <> 1 OR (\"ServiceAccountId\" IS NOT NULL AND \"ClientSecretHash\" IS NOT NULL AND \"EncryptedPayload\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ApiKey_DecryptOnly",
                table: "ApiKey");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "ApiKey");
        }
    }
}
