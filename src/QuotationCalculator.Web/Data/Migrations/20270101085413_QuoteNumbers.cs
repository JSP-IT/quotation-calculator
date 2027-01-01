using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotationCalculator.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class QuoteNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QuoteNumbers",
                columns: table => new
                {
                    Prefix = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: false),
                    Highest = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteNumbers", x => new { x.Prefix, x.Year });
                });

            // The quotations that are there already: PREFIX-YYYY-NNNN is taken apart from its end. Numbers of another form are left out.
            migrationBuilder.Sql(
                """
                INSERT INTO QuoteNumbers (Prefix, Year, Highest)
                SELECT substr(Series, 1, length(Series) - 1), CAST(substr(Head, length(Series) + 1) AS INTEGER), MAX(CAST(Running AS INTEGER))
                FROM (
                    SELECT Head, Running, rtrim(substr(Head, 1, length(Head) - 1), '0123456789') AS Series
                    FROM (
                        SELECT rtrim(Number, '0123456789') AS Head, substr(Number, length(rtrim(Number, '0123456789')) + 1) AS Running
                        FROM Quotations
                        WHERE NOT IsDemo
                    )
                    WHERE Head LIKE '%-' AND length(Running) BETWEEN 1 AND 9
                )
                WHERE Series LIKE '_%-' AND length(Head) - length(Series) BETWEEN 2 AND 5
                GROUP BY 1, 2;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QuoteNumbers");
        }
    }
}
