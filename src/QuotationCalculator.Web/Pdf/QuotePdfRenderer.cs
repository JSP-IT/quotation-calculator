using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Pdf;

/// <summary>
/// Renders the customer-facing quotation. Purchase costs, margins and internal notes are never included.
/// </summary>
public static class QuotePdfRenderer
{
    private static readonly Color Text = new(0x22, 0x26, 0x2e);
    private static readonly Color Muted = new(0x5f, 0x66, 0x73);
    private static readonly Color Rule = new(0xd5, 0xd9, 0xe0);
    private static readonly Color Stripe = new(0xf5, 0xf6, 0xf8);

    public static byte[] Render(Quotation quote, QuoteResult result, CompanySettings company, string language)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(company);
        LatoFontResolver.EnsureRegistered();

        var culture = Localizer.CultureFor(language);
        string T(string key) => Localizer.Get(language, key);
        string Money(decimal v) => Formatter.Money(v, quote.CurrencyCode, quote.CurrencyDecimals, culture);
        var accent = ParseColor(company.AccentColor);

        var doc = new Document();
        doc.Info.Title = $"{T("pdf.quotation")} {quote.Number}";
        doc.Info.Subject = quote.Title;
        doc.Info.Author = company.CompanyName;
        DefineStyles(doc);

        var section = doc.AddSection();
        var setup = section.PageSetup;
        setup.PageFormat = PageFormat.A4;
        setup.TopMargin = Unit.FromMillimeter(18);
        setup.BottomMargin = Unit.FromMillimeter(22);
        setup.LeftMargin = Unit.FromMillimeter(20);
        setup.RightMargin = Unit.FromMillimeter(20);
        setup.FooterDistance = Unit.FromMillimeter(10);

        AddFooter(section, company, T);
        AddHeader(section, quote, company, accent, culture, T);
        AddParties(section, quote, company, T);

        var title = section.AddParagraph(quote.Title, "Heading");
        title.Format.SpaceBefore = Unit.FromMillimeter(8);
        if (!string.IsNullOrWhiteSpace(quote.Introduction))
        {
            section.AddParagraph(quote.Introduction).Format.SpaceAfter = Unit.FromMillimeter(4);
        }

        AddLineTable(section, quote, result, accent, culture, Money, T);
        AddTotals(section, quote, result, accent, culture, Money, T);

        if (!string.IsNullOrWhiteSpace(quote.Terms))
        {
            var heading = section.AddParagraph(T("pdf.terms"), "Label");
            heading.Format.SpaceBefore = Unit.FromMillimeter(8);
            section.AddParagraph(quote.Terms);
        }

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var output = new MemoryStream();
        renderer.PdfDocument.Save(output, false);
        return output.ToArray();
    }

    private static void DefineStyles(Document doc)
    {
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = LatoFontResolver.FamilyName;
        normal.Font.Size = 9.5;
        normal.Font.Color = Text;
        normal.ParagraphFormat.LineSpacingRule = LineSpacingRule.Multiple;
        normal.ParagraphFormat.LineSpacing = 1.15;

        var heading = doc.Styles.AddStyle("Heading", StyleNames.Normal);
        heading.Font.Size = 13;
        heading.Font.Bold = true;
        heading.ParagraphFormat.SpaceAfter = Unit.FromMillimeter(2);

        var label = doc.Styles.AddStyle("Label", StyleNames.Normal);
        label.Font.Size = 7.5;
        label.Font.Bold = true;
        label.Font.Color = Muted;
        label.ParagraphFormat.SpaceAfter = Unit.FromMillimeter(1);

        var small = doc.Styles.AddStyle("Small", StyleNames.Normal);
        small.Font.Size = 8;
        small.Font.Color = Muted;
    }

    private static void AddHeader(Section section, Quotation quote, CompanySettings company, Color accent, CultureInfo culture, Func<string, string> t)
    {
        var table = section.AddTable();
        table.AddColumn(Unit.FromMillimeter(95));
        table.AddColumn(Unit.FromMillimeter(75));
        var row = table.AddRow();

        var left = row.Cells[0];
        if (company.Logo is { Length: > 0 })
        {
            var image = left.AddImage("base64:" + Convert.ToBase64String(company.Logo));
            image.LockAspectRatio = true;
            image.Height = Unit.FromMillimeter(16);
        }
        else
        {
            var name = left.AddParagraph(company.CompanyName);
            name.Format.Font.Size = 15;
            name.Format.Font.Bold = true;
            name.Format.Font.Color = accent;
        }

        var right = row.Cells[1];
        var heading = right.AddParagraph(t("pdf.quotation").ToUpper(culture));
        heading.Format.Font.Size = 18;
        heading.Format.Font.Bold = true;
        heading.Format.Font.Color = accent;
        heading.Format.Alignment = ParagraphAlignment.Right;
        heading.Format.SpaceAfter = Unit.FromMillimeter(2);

        foreach (var (label, value) in new[]
        {
            (t("pdf.number"), quote.Number),
            (t("pdf.date"), Formatter.Date(quote.IssueDate, culture)),
            (t("pdf.validUntil"), Formatter.Date(quote.ValidUntil, culture)),
        })
        {
            var p = right.AddParagraph();
            p.Format.Alignment = ParagraphAlignment.Right;
            p.AddFormattedText(label + "  ", "Small");
            p.AddFormattedText(value, TextFormat.Bold);
        }
    }

    private static void AddParties(Section section, Quotation quote, CompanySettings company, Func<string, string> t)
    {
        // Spacing goes on a separate paragraph: a table's Format applies to every paragraph in its cells.
        section.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(6);
        var table = section.AddTable();
        table.AddColumn(Unit.FromMillimeter(95));
        table.AddColumn(Unit.FromMillimeter(75));
        var row = table.AddRow();

        var to = row.Cells[0];
        to.AddParagraph(t("pdf.to").ToUpperInvariant()).Style = "Label";
        if (quote.Customer is { } c)
        {
            to.AddParagraph().AddFormattedText(c.Name, TextFormat.Bold);
            AddLines(to, c.ContactPerson, c.Address);
            if (c.BusinessId.Length > 0)
            {
                to.AddParagraph($"{t("pdf.businessId")} {c.BusinessId}");
            }

            AddLines(to, c.Email, c.Phone);
        }
        else
        {
            to.AddParagraph("–");
        }

        var from = row.Cells[1];
        from.AddParagraph(t("pdf.from").ToUpperInvariant()).Style = "Label";
        from.AddParagraph().AddFormattedText(company.CompanyName, TextFormat.Bold);
        AddLines(from, company.Address);
        if (company.BusinessId.Length > 0)
        {
            from.AddParagraph($"{t("pdf.businessId")} {company.BusinessId}");
        }

        AddLines(from, company.Email, company.Phone, company.Website);
    }

    private static void AddLines(Cell cell, params string[] values)
    {
        foreach (var line in values.Where(v => !string.IsNullOrWhiteSpace(v)).SelectMany(v => v.Split('\n')))
        {
            cell.AddParagraph(line.TrimEnd('\r'));
        }
    }

    private static void AddLineTable(Section section, Quotation quote, QuoteResult result, Color accent, CultureInfo culture, Func<decimal, string> money, Func<string, string> t)
    {
        var showDiscount = result.Lines.Any(l => l.RowDiscount != 0m);
        var table = section.AddTable();
        table.Borders.Width = 0;
        table.LeftPadding = Unit.FromMillimeter(1.5);
        table.RightPadding = Unit.FromMillimeter(1.5);
        table.TopPadding = Unit.FromMillimeter(1.4);
        table.BottomPadding = Unit.FromMillimeter(1.4);

        var columns = new List<(string Header, double Mm, ParagraphAlignment Align)>
        {
            (t("pdf.description"), showDiscount ? 62 : 76, ParagraphAlignment.Left),
            (t("pdf.quantity"), 22, ParagraphAlignment.Right),
            (t("pdf.unitPrice"), 24, ParagraphAlignment.Right),
        };
        if (showDiscount)
        {
            columns.Add((t("pdf.discount"), 14, ParagraphAlignment.Right));
        }

        columns.Add((t("pdf.vat"), 14, ParagraphAlignment.Right));
        columns.Add((t("pdf.amount"), 34, ParagraphAlignment.Right));
        foreach (var c in columns)
        {
            table.AddColumn(Unit.FromMillimeter(c.Mm)).Format.Alignment = c.Align;
        }

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Shading.Color = accent;
        header.Format.Font.Bold = true;
        header.Format.Font.Color = Colors.White;
        header.Format.Font.Size = 8;
        for (var i = 0; i < columns.Count; i++)
        {
            header.Cells[i].AddParagraph(columns[i].Header);
        }

        for (var i = 0; i < quote.Lines.Count; i++)
        {
            var line = quote.Lines[i];
            var calc = result.Lines[i];
            var row = table.AddRow();
            row.KeepWith = 0;
            if (i % 2 == 1)
            {
                row.Shading.Color = Stripe;
            }

            var col = 0;
            row.Cells[col++].AddParagraph(line.Description);
            row.Cells[col++].AddParagraph($"{Formatter.Quantity(line.Quantity, culture)} {line.Unit}".Trim());
            row.Cells[col++].AddParagraph(money(calc.UnitPrice));
            if (showDiscount)
            {
                row.Cells[col++].AddParagraph(line.DiscountPercent == 0m ? string.Empty : Formatter.Rate(line.DiscountPercent, culture));
            }

            row.Cells[col++].AddParagraph(Formatter.Rate(line.VatRatePercent, culture));
            row.Cells[col].AddParagraph(money(calc.NetAmount));
        }

        table.SetEdge(0, table.Rows.Count - 1, table.Columns.Count, 1, Edge.Bottom, BorderStyle.Single, 0.75, Rule);
    }

    private static void AddTotals(Section section, Quotation quote, QuoteResult result, Color accent, CultureInfo culture, Func<decimal, string> money, Func<string, string> t)
    {
        section.AddParagraph().Format.SpaceAfter = Unit.FromMillimeter(1);
        var table = section.AddTable();
        table.AddColumn(Unit.FromMillimeter(80));
        table.AddColumn(Unit.FromMillimeter(56)).Format.Alignment = ParagraphAlignment.Right;
        table.AddColumn(Unit.FromMillimeter(34)).Format.Alignment = ParagraphAlignment.Right;
        table.TopPadding = Unit.FromMillimeter(1);
        table.BottomPadding = Unit.FromMillimeter(1);
        table.RightPadding = Unit.FromMillimeter(1.5);

        void Add(string label, string value, bool bold = false, bool rule = false)
        {
            var row = table.AddRow();
            row.Cells[1].AddParagraph(label);
            row.Cells[2].AddParagraph(value);
            if (bold)
            {
                row.Format.Font.Bold = true;
                row.Format.Font.Size = 11;
                row.Format.Font.Color = accent;
            }

            if (rule)
            {
                row.Cells[1].Borders.Top.Width = 0.75;
                row.Cells[1].Borders.Top.Color = Rule;
                row.Cells[2].Borders.Top.Width = 0.75;
                row.Cells[2].Borders.Top.Color = Rule;
            }
        }

        if (result.QuoteDiscountTotal != 0m)
        {
            Add(t("pdf.subtotal"), money(result.Subtotal));
            var label = quote.DiscountType == DiscountType.Percent
                ? $"{t("pdf.quoteDiscount")} {Formatter.Rate(quote.DiscountValue, culture)}"
                : t("pdf.quoteDiscount");
            Add(label, money(-result.QuoteDiscountTotal));
        }

        Add(t("pdf.totalExclVat"), money(result.NetTotal), rule: result.QuoteDiscountTotal != 0m);
        foreach (var vat in result.Vat)
        {
            Add(string.Format(culture, t("pdf.vatLine"), Formatter.Rate(vat.RatePercent, culture), money(vat.TaxableAmount)), money(vat.VatAmount));
        }

        Add(t("pdf.totalInclVat"), money(result.TotalIncludingVat), bold: true, rule: true);

        // Never split the totals over two pages.
        table.Rows[0].KeepWith = table.Rows.Count - 1;
    }

    private static void AddFooter(Section section, CompanySettings company, Func<string, string> t)
    {
        var footer = section.Footers.Primary;
        var p = footer.AddParagraph();
        p.Style = "Small";
        p.Format.Alignment = ParagraphAlignment.Center;
        p.Format.Borders.Top.Width = 0.5;
        p.Format.Borders.Top.Color = Rule;
        p.Format.Borders.DistanceFromTop = Unit.FromMillimeter(2);
        if (!string.IsNullOrWhiteSpace(company.PdfFooter))
        {
            p.AddText(company.PdfFooter);
            p.AddText("   ·   ");
        }

        p.AddText(t("pdf.page") + " ");
        p.AddPageField();
        p.AddText(" / ");
        p.AddNumPagesField();
    }

    internal static Color ParseColor(string? hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#'
            && byte.TryParse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return new Color(r, g, b);
        }

        return new Color(0x1f, 0x5f, 0x8b);
    }
}
