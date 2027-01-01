using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotationCalculator.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class DraftSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceApp",
                table: "Quotations",
                type: "TEXT",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceRef",
                table: "Quotations",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quotations_SourceRef",
                table: "Quotations",
                column: "SourceRef");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Quotations_SourceRef",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "SourceApp",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "SourceRef",
                table: "Quotations");
        }
    }
}
