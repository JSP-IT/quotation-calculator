using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotationCalculator.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ContractLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ContractLinkedAt",
                table: "Quotations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContractRef",
                table: "Quotations",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContractUrl",
                table: "Quotations",
                type: "TEXT",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContractLinkedAt",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "ContractRef",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "ContractUrl",
                table: "Quotations");
        }
    }
}
