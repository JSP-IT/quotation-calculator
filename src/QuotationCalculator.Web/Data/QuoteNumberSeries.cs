namespace QuotationCalculator.Web.Data;

/// <summary>
/// The highest quotation number that has been given with a prefix in a year. It stays when quotations are deleted, so
/// that a number that a customer or an invoice may already have is never given to another quotation.
/// </summary>
public sealed class QuoteNumberSeries
{
    public required string Prefix { get; set; }

    public int Year { get; set; }

    public int Highest { get; set; }
}
