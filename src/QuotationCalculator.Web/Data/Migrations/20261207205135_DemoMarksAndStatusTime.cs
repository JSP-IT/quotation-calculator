using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotationCalculator.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class DemoMarksAndStatusTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "QuoteScenarios",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "QuoteLines",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "Quotations",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "StatusChangedAt",
                table: "Quotations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "Customers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "QuoteScenarios");

            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "StatusChangedAt",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "Customers");
        }
    }
}
