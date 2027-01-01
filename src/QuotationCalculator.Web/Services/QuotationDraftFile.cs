using System.Globalization;
using System.Text.RegularExpressions;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

/// <param name="Quantity">As in the file: a decimal string. <see cref="Amount"/> is the number.</param>
public sealed partial record QuotationDraftRow(string Description, UnitCostKind Kind, string Quantity, string Unit)
{
    public const decimal MaxQuantity = 1_000_000m;

    /// <summary>The quantity of a row that has been checked.</summary>
    public decimal Amount => decimal.Parse(Quantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    /// <summary>An hour becomes labour and everything else a product, as in the import of unit costs.</summary>
    public LineKind LineKind => Kind == UnitCostKind.Hour ? LineKind.Labor : LineKind.Product;

    // The digits are checked as text, because parsing would round a number that has too many of them.
    internal bool ValidQuantity() => Decimal().IsMatch(Quantity) && Amount is > 0m and <= MaxQuantity;

    [GeneratedRegex(@"^[0-9]{1,7}(\.[0-9]{1,3})?\z")]
    private static partial Regex Decimal();
}

/// <summary>
/// A draft of a quotation that a person saves in AI Workflow Toolkit: the work and the quantities, never prices or costs.
/// The format and its limits are in docs/quotation-draft-file.md. <see cref="Read"/> accepts a file completely or not at all.
/// </summary>
public sealed record QuotationDraftFile(string Format, int Version, string Source, DateTimeOffset ExportedAt, string Id, string Title,
    List<QuotationDraftRow> Rows, string Customer = "", string Description = "", DateOnly? Deadline = null)
{
    public const string FormatName = "business-suite/quotation-draft";
    public const int FormatVersion = 1;

    /// <summary>The only application that makes the file.</summary>
    public const string AiWorkflowToolkit = "ai-workflow-toolkit";

    public const int MaxRows = 100;
    public const int MaxTitle = 200;
    public const int MaxCustomer = 200;
    public const int MaxDescription = 4000;
    public const int MaxRowDescription = 300;
    public const int MaxUnit = 20;

    /// <summary>Reads and checks a file. A problem is a message key with the place in the file as its argument.</summary>
    /// <param name="bytes">The file, or null for one that is too large.</param>
    public static (QuotationDraftFile? File, string? Problem, string? Place) Read(ReadOnlyMemory<byte>? bytes) =>
        JsonFile.Read<QuotationDraftFile>(bytes, FormatName, "version", FormatVersion, "draftFile.file", file => file.InvalidPlace());

    /// <summary>Whether a quotation can say that it was made from this draft.</summary>
    public static bool ValidSource(string? app, string? id) => app == AiWorkflowToolkit && Suite.ContractLinks.ValidRef(id);

    /// <summary>The first place that breaks the limits of the format, such as "rows[2].quantity", or null.</summary>
    private string? InvalidPlace()
    {
        if (Source != AiWorkflowToolkit)
        {
            return "source";
        }

        if (!ValidSource(Source, Id))
        {
            return "id";
        }

        if (!CostSource.Text(Title, MaxTitle))
        {
            return "title";
        }

        if (Customer.Length > MaxCustomer || Customer.Any(char.IsControl))
        {
            return "customer";
        }

        if (Description.Length > MaxDescription || Description.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
        {
            return "description";
        }

        if (Rows.Count is 0 or > MaxRows)
        {
            return "rows";
        }

        for (var i = 0; i < Rows.Count; i++)
        {
            var place = $"rows[{i}]";
            if (Rows[i] is not { } row)
            {
                return place;
            }

            if (!CostSource.Text(row.Description, MaxRowDescription))
            {
                return place + ".description";
            }

            if (!row.ValidQuantity())
            {
                return place + ".quantity";
            }

            if (!CostSource.Text(row.Unit, MaxUnit))
            {
                return place + ".unit";
            }
        }

        return null;
    }
}
