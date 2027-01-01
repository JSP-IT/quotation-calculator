using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

/// <summary>A quotation that has been made from a draft file before.</summary>
public sealed record MadeQuotation(int Id, string Number, string Title);

/// <summary>A row as the person left it in the preview.</summary>
public sealed record DraftRowChoice(LineKind Kind, string Description, decimal Quantity, string Unit);

/// <summary>The preview as the person left it.</summary>
/// <param name="AllowAnother">The person wants a new quotation although one has been made from the same draft.</param>
public sealed record DraftChoices(string Title, int? CustomerId, string Introduction, string InternalNotes, IReadOnlyList<DraftRowChoice> Rows, bool AllowAnother = false);

/// <summary>
/// Makes a quotation from a draft file (docs/quotation-draft-file.md). It is always a draft, and it has no prices: its
/// rows start as new rows made by hand do. Every rule is checked here, on the server, whatever the page showed.
/// </summary>
public sealed class QuotationDraftService(IDbContextFactory<AppDbContext> dbFactory, QuoteService quotes, SettingsService settings)
{
    /// <summary>The quotations that have been made from the same draft, oldest first.</summary>
    public async Task<List<MadeQuotation>> EarlierAsync(QuotationDraftFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Quotations.AsNoTracking().Where(q => q.SourceApp == file.Source && q.SourceRef == file.Id).OrderBy(q => q.Id)
            .Select(q => new MadeQuotation(q.Id, q.Number, q.Title)).ToListAsync(ct);
    }

    /// <summary>Saves the chosen rows as a new draft quotation, all or nothing. Returns its id.</summary>
    public async Task<ServiceResult<int>> CreateAsync(QuotationDraftFile file, DraftChoices choices, int? userId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(choices);
        var quote = await quotes.NewAsync(ct);
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            if (userId is null || !await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct))
            {
                return Fail(ErrorCodes.NotAllowed);
            }

            // As in the editor: a new quotation follows the customer's preferred document language.
            if (choices.CustomerId is { } id && await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is { } customer)
            {
                quote.Language = customer.Language;
            }
        }

        if (choices.Rows.Count == 0)
        {
            return Fail(ErrorCodes.NoRows);
        }

        var company = await settings.GetAsync(ct);
        var vatRate = await settings.GetDefaultVatRateAsync(ct);
        quote.Title = choices.Title;
        quote.CustomerId = choices.CustomerId;
        quote.Introduction = choices.Introduction;
        quote.InternalNotes = choices.InternalNotes;
        quote.SourceApp = file.Source;
        quote.SourceRef = file.Id;
        foreach (var row in choices.Rows)
        {
            var line = QuoteService.NewLine(row.Kind, quote.Language, company, vatRate);
            line.SortOrder = quote.Lines.Count;
            line.Description = row.Description;
            line.Quantity = row.Quantity;
            line.Unit = row.Unit;
            quote.Lines.Add(line);
        }

        return await quotes.SaveAsync(quote, userId, oncePerSource: !choices.AllowAnother, ct);
    }

    private static ServiceResult<int> Fail(string code) => ServiceResult<int>.Fail(string.Empty, code);
}
