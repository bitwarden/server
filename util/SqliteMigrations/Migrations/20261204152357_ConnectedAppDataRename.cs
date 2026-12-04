using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bit.SqliteMigrations.Migrations
{
    /// <inheritdoc />
    public partial class ConnectedAppDataRename : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Key",
                table: "ConnectedApp",
                newName: "Data");

            migrationBuilder.AddColumn<byte>(
                name: "Type",
                table: "ConnectedApp",
                type: "INTEGER",
                nullable: false,
                defaultValue: (byte)1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Type",
                table: "ConnectedApp");

            migrationBuilder.RenameColumn(
                name: "Data",
                table: "ConnectedApp",
                newName: "Key");
        }
    }
}
