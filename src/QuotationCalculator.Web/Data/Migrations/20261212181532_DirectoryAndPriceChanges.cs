using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotationCalculator.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class DirectoryAndPriceChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CatalogItemId",
                table: "QuoteLines",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CatalogPrice",
                table: "QuoteLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CatalogVatIncluded",
                table: "QuoteLines",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceApp",
                table: "Customers",
                type: "TEXT",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceTitle",
                table: "Customers",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceUrl",
                table: "Customers",
                type: "TEXT",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CatalogItemId",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "CatalogPrice",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "CatalogVatIncluded",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "SourceApp",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "SourceTitle",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "SourceUrl",
                table: "Customers");
        }
    }
}
