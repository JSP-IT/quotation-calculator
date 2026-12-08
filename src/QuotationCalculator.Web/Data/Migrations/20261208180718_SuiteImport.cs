using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotationCalculator.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SuiteImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LastImportId",
                table: "Settings",
                type: "TEXT",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastImportId",
                table: "Settings");
        }
    }
}
