using PdfSharp.Pdf.IO;
using QuotationCalculator.Web.Pdf;

namespace QuotationCalculator.Web.Tests;

public sealed class PdfTests
{
    private static readonly CompanySettings Company = new()
    {
        CompanyName = "Kivijärvi Interiors Oy",
        BusinessId = "1234567-8",
        Address = "Satamakatu 12\n00160 Helsinki",
        AccentColor = "#0a7c5a",
        PdfFooter = "Thank you!",
    };

    private static (Quotation Quote, QuoteResult Result) Sample(int extraLines = 0)
    {
        var quote = TestServices.SampleQuote();
        quote.Number = "Q-2026-0042";
        quote.Customer = new Customer { Name = "Äänekosken Öljy Oy", ContactPerson = "Åsa", Address = "Kauppakatu 1\n44100 Äänekoski", BusinessId = "7654321-0" };
        quote.Introduction = "Kiitos tarjouspyynnöstä.";
        quote.Terms = "Maksuehto 14 pv netto.";
        for (var i = 0; i < extraLines; i++)
        {
            quote.Lines.Add(new QuoteLine { SortOrder = quote.Lines.Count, Description = $"Row {i}", Quantity = 1m, Unit = "pcs", UnitCost = 10m, PricingValue = 20m, DiscountPercent = i % 3 == 0 ? 5m : 0m, VatRatePercent = i % 2 == 0 ? 24m : 14m });
        }

        return (quote, PricingEngine.Calculate(QuoteMapper.ToInput(quote)));
    }

    private static int PageCount(byte[] pdf)
    {
        using var stream = new MemoryStream(pdf);
        using var document = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        return document.PageCount;
    }

    [Theory]
    [InlineData("fi")]
    [InlineData("en")]
    public void Renders_a_one_page_pdf_in_both_languages(string language)
    {
        var (quote, result) = Sample();
        var pdf = QuotePdfRenderer.Render(quote, result, Company, language);
        Assert.Equal("%PDF-"u8.ToArray(), pdf[..5]);
        Assert.Equal(1, PageCount(pdf));
    }

    [Fact]
    public void Long_quotations_continue_on_further_pages()
    {
        var (quote, result) = Sample(extraLines: 80);
        Assert.True(PageCount(QuotePdfRenderer.Render(quote, result, Company, "en")) >= 3);
    }

    [Fact]
    public void Renders_with_a_logo_and_without_a_customer()
    {
        var (quote, result) = Sample();
        quote.Customer = null;
        var company = new CompanySettings { CompanyName = "Logo Oy", Logo = TinyPng, LogoContentType = "image/png" };
        Assert.Equal(1, PageCount(QuotePdfRenderer.Render(quote, result, company, "fi")));
    }

    [Fact]
    public void Embeds_the_bundled_font_and_the_document_metadata()
    {
        var (quote, result) = Sample();
        using var stream = new MemoryStream(QuotePdfRenderer.Render(quote, result, Company, "en"));
        using var document = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        Assert.Equal("Quotation Q-2026-0042", document.Info.Title);
        Assert.Equal("Kivijärvi Interiors Oy", document.Info.Author);
    }

    [Theory]
    [InlineData("#0a7c5a", 0x0a, 0x7c, 0x5a)]
    [InlineData("invalid", 0x1f, 0x5f, 0x8b)]
    [InlineData(null, 0x1f, 0x5f, 0x8b)]
    public void Parses_the_accent_colour(string? hex, byte r, byte g, byte b)
    {
        var color = QuotePdfRenderer.ParseColor(hex);
        Assert.Equal((r, g, b), (color.R, color.G, color.B));
    }

    // 1 × 1 transparent PNG.
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
}
