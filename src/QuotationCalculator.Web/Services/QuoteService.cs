using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Services;

public sealed record QuoteSummary(
    int Id,
    string Number,
    string Title,
    string? CustomerName,
    QuoteStatus Status,
    DateOnly IssueDate,
    DateOnly ValidUntil,
    string CurrencyCode,
    int CurrencyDecimals,
    decimal NetTotal,
    decimal TotalIncludingVat,
    decimal Profit,
    decimal? MarginPercent,
    DateTimeOffset? StatusChangedAt = null,
    int? CreatedById = null)
{
    /// <summary>A sent quotation whose validity has ended.</summary>
    public bool IsExpired(DateOnly today) => Status == QuoteStatus.Sent && ValidUntil < today;
}

/// <summary>Views of the quotation list beyond the plain statuses, used by the list page and the suite summary.</summary>
public enum QuoteView
{
    /// <summary>Sent and still valid: waiting for the customer's answer.</summary>
    AwaitingAnswer,

    /// <summary>Sent and valid for at most <see cref="QuoteService.ExpiringSoonDays"/> more days.</summary>
    ExpiringSoon,

    /// <summary>Sent and past their validity.</summary>
    Expired,

    /// <summary>Accepted, issued this calendar month.</summary>
    AcceptedThisMonth,
}

public sealed record DashboardStats(
    IReadOnlyDictionary<QuoteStatus, int> CountByStatus,
    decimal OpenValue,
    decimal AcceptedValueThisYear,
    decimal? AverageMargin,
    int ExpiredCount,
    IReadOnlyList<QuoteSummary> Recent,
    IReadOnlyList<QuoteSummary> LowMargin);

public sealed class QuoteService(IDbContextFactory<AppDbContext> dbFactory, SettingsService settings, TimeProvider clock)
{
    public const int MaxScenarios = 10;

    /// <summary>A sent quotation is "expiring soon" when it is valid for at most this many more days.</summary>
    public const int ExpiringSoonDays = 7;

    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<List<QuoteSummary>> ListAsync(string? search = null, QuoteStatus? status = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Quotations.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(q => EF.Functions.Like(q.Number, term) || EF.Functions.Like(q.Title, term)
                || (q.Customer != null && EF.Functions.Like(q.Customer.Name, term)));
        }

        if (status is not null)
        {
            query = query.Where(q => q.Status == status);
        }

        return await query
            .OrderByDescending(q => q.IssueDate).ThenByDescending(q => q.Id)
            .Select(q => new QuoteSummary(q.Id, q.Number, q.Title, q.Customer != null ? q.Customer.Name : null, q.Status, q.IssueDate,
                q.ValidUntil, q.CurrencyCode, q.CurrencyDecimals, q.NetTotal, q.TotalIncludingVat, q.Profit, q.MarginPercent, q.StatusChangedAt, q.CreatedById))
            .ToListAsync(ct);
    }

    /// <summary>The quotations of a view, newest first.</summary>
    public async Task<List<QuoteSummary>> ListAsync(QuoteView view, string? search = null, CancellationToken ct = default)
    {
        var today = Today;
        return [.. (await ListAsync(search, ct: ct)).Where(q => InView(q, view, today))];
    }

    public static bool InView(QuoteSummary quote, QuoteView view, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(quote);
        return view switch
        {
            QuoteView.AwaitingAnswer => quote.Status == QuoteStatus.Sent && !quote.IsExpired(today),
            QuoteView.ExpiringSoon => quote.Status == QuoteStatus.Sent && !quote.IsExpired(today) && quote.ValidUntil <= today.AddDays(ExpiringSoonDays),
            QuoteView.Expired => quote.IsExpired(today),
            QuoteView.AcceptedThisMonth => quote.Status == QuoteStatus.Accepted && quote.IssueDate.Year == today.Year && quote.IssueDate.Month == today.Month,
            _ => false,
        };
    }

    public async Task<DashboardStats> GetDashboardAsync(CancellationToken ct = default)
    {
        var company = await settings.GetAsync(ct);
        var all = await ListAsync(ct: ct);
        var today = Today;
        var sameCurrency = all.Where(q => q.CurrencyCode == company.CurrencyCode).ToList();
        var won = sameCurrency.Where(q => q.Status is QuoteStatus.Sent or QuoteStatus.Accepted && q.NetTotal > 0).ToList();
        var counts = Enum.GetValues<QuoteStatus>().ToDictionary(s => s, s => all.Count(q => q.Status == s));
        return new DashboardStats(
            counts,
            sameCurrency.Where(q => q.Status == QuoteStatus.Sent && !q.IsExpired(today)).Sum(q => q.NetTotal),
            sameCurrency.Where(q => q.Status == QuoteStatus.Accepted && q.IssueDate.Year == today.Year).Sum(q => q.NetTotal),
            won.Count == 0 ? null : won.Sum(q => q.Profit) / won.Sum(q => q.NetTotal) * 100m,
            all.Count(q => q.IsExpired(today)),
            [.. all.Take(6)],
            [.. all.Where(q => q.Status is QuoteStatus.Draft or QuoteStatus.Sent && q.MarginPercent < company.MinimumMarginPercent).Take(6)]);
    }

    public async Task<Quotation?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var quote = await db.Quotations.AsNoTracking()
            .Include(q => q.Customer)
            .Include(q => q.Lines)
            .Include(q => q.Scenarios)
            .Include(q => q.Links)
            .AsSplitQuery()
            .SingleOrDefaultAsync(q => q.Id == id, ct);
        if (quote is not null)
        {
            quote.Lines = [.. quote.Lines.OrderBy(l => l.SortOrder)];
            quote.Scenarios = [.. quote.Scenarios.OrderBy(s => s.SortOrder)];
            quote.Links = [.. quote.Links.OrderBy(l => l.Id)];
        }

        return quote;
    }

    /// <summary>A new, unsaved quotation with the company's defaults.</summary>
    public async Task<Quotation> NewAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var today = Today;
        return new Quotation
        {
            Status = QuoteStatus.Draft,
            IssueDate = today,
            ValidUntil = today.AddDays(s.ValidityDays),
            Language = s.DefaultLanguage,
            CurrencyCode = s.CurrencyCode,
            CurrencyDecimals = s.CurrencyDecimals,
            Terms = s.DefaultTerms,
        };
    }

    /// <summary>A new row with the company's defaults: no cost, the default markup (labour: a fixed price) and quantity 1.</summary>
    public static QuoteLine NewLine(LineKind kind, string language, CompanySettings company, decimal defaultVatRate)
    {
        ArgumentNullException.ThrowIfNull(company);
        return new QuoteLine
        {
            Kind = kind,
            Quantity = 1m,
            Unit = kind == LineKind.Labor ? "h" : language == Localizer.Finnish ? "kpl" : "pcs",
            Pricing = kind == LineKind.Labor ? PricingMethod.FixedPrice : PricingMethod.Markup,
            PricingValue = kind == LineKind.Labor ? 0m : company.DefaultMarkupPercent,
            VatRatePercent = defaultVatRate,
        };
    }

    public static IReadOnlyList<FieldError> Validate(Quotation q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var errors = new List<FieldError>();
        Check.Required(errors, nameof(q.Title), q.Title, 200);
        Check.Length(errors, nameof(q.Introduction), q.Introduction, 4000);
        Check.Length(errors, nameof(q.Terms), q.Terms, 4000);
        Check.Length(errors, nameof(q.InternalNotes), q.InternalNotes, 4000);
        if (!Enum.IsDefined(q.Status))
        {
            errors.Add(new(nameof(q.Status), ErrorCodes.OutOfRange));
        }

        if (q.ValidUntil < q.IssueDate)
        {
            errors.Add(new(nameof(q.ValidUntil), ErrorCodes.OutOfRange));
        }

        if (!Localizer.IsSupported(q.Language))
        {
            errors.Add(new(nameof(q.Language), ErrorCodes.OutOfRange));
        }

        // The draft that the quotation was made from: both parts, or none.
        if ((q.SourceApp is not null || q.SourceRef is not null) && !QuotationDraftFile.ValidSource(q.SourceApp, q.SourceRef))
        {
            errors.Add(new(nameof(q.SourceRef), ErrorCodes.OutOfRange));
        }

        for (var i = 0; i < q.Lines.Count; i++)
        {
            Check.Length(errors, $"Lines[{i}].Description", q.Lines[i].Description, 500);
            Check.Length(errors, $"Lines[{i}].Unit", q.Lines[i].Unit, 20);
            if (q.Lines[i].CatalogItemId is { } itemId && !Suite.ContractLinks.ValidRef(itemId))
            {
                errors.Add(new($"Lines[{i}].CatalogItemId", ErrorCodes.OutOfRange));
            }

            if (q.Lines[i].CostSource is { } source && !source.IsValid())
            {
                errors.Add(new($"Lines[{i}].CostSource", ErrorCodes.OutOfRange));
            }
        }

        if (q.Scenarios.Count > MaxScenarios)
        {
            errors.Add(new("Scenarios", ErrorCodes.OutOfRange));
        }

        for (var i = 0; i < q.Scenarios.Count; i++)
        {
            var s = q.Scenarios[i];
            Check.Length(errors, $"Scenarios[{i}].Name", s.Name, 100);
            errors.AddRange(ScenarioCalculator.ValidateScenario(QuoteMapper.ToScenario(s)).Select(e => new FieldError($"Scenarios[{i}].{e.Field}", e.Code)));
        }

        errors.AddRange(QuoteValidator.Validate(QuoteMapper.ToInput(q)).Select(e => new FieldError(e.Field, e.Code)));
        return errors;
    }

    /// <summary>Saves a new or existing quotation. Returns the id; reload the quotation to continue editing.</summary>
    public Task<ServiceResult<int>> SaveAsync(Quotation input, int? userId, CancellationToken ct = default) =>
        SaveAsync(input, userId, oncePerSource: false, ct);

    /// <param name="oncePerSource">Refuse a new quotation when another one has been made from the same draft file.</param>
    public async Task<ServiceResult<int>> SaveAsync(Quotation input, int? userId, bool oncePerSource, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = Validate(input).ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (input.CustomerId is { } customerId && !await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            errors.Add(new(nameof(input.CustomerId), ErrorCodes.NotFound));
        }

        if (errors.Count > 0)
        {
            return ServiceResult<int>.Fail(errors);
        }

        var result = PricingEngine.Calculate(QuoteMapper.ToInput(input));
        var now = clock.GetUtcNow();
        Quotation quote;
        if (input.Id == 0)
        {
            quote = new Quotation { CreatedAt = now, CreatedById = userId, SourceApp = input.SourceApp, SourceRef = input.SourceRef };
            db.Quotations.Add(quote);
        }
        else
        {
            var existing = await db.Quotations.Include(q => q.Lines).Include(q => q.Scenarios).AsSplitQuery()
                .SingleOrDefaultAsync(q => q.Id == input.Id, ct);
            if (existing is null)
            {
                return ServiceResult<int>.Fail(string.Empty, ErrorCodes.NotFound);
            }

            if (existing.ConcurrencyStamp != input.ConcurrencyStamp)
            {
                return ServiceResult<int>.Fail(string.Empty, ErrorCodes.Concurrency);
            }

            quote = existing;
            db.QuoteLines.RemoveRange(quote.Lines);
            db.QuoteScenarios.RemoveRange(quote.Scenarios);
        }

        if (quote.Id == 0 || quote.Status != input.Status)
        {
            quote.StatusChangedAt = now;
        }

        quote.Title = input.Title.Trim();
        quote.CustomerId = input.CustomerId;
        quote.Status = input.Status;
        quote.IssueDate = input.IssueDate;
        quote.ValidUntil = input.ValidUntil;
        quote.Language = input.Language;
        quote.CurrencyCode = input.CurrencyCode;
        quote.CurrencyDecimals = input.CurrencyDecimals;
        quote.DiscountType = input.DiscountType;
        quote.DiscountValue = input.DiscountType == DiscountType.None ? 0m : input.DiscountValue;
        quote.Introduction = input.Introduction?.Trim() ?? string.Empty;
        quote.Terms = input.Terms?.Trim() ?? string.Empty;
        quote.InternalNotes = input.InternalNotes?.Trim() ?? string.Empty;
        quote.Lines = [.. input.Lines.Select((l, i) => new QuoteLine
        {
            RowRef = l.RowRef,
            SortOrder = i,
            Kind = l.Kind,
            Description = l.Description.Trim(),
            Quantity = l.Quantity,
            Unit = l.Unit?.Trim() ?? string.Empty,
            UnitCost = l.UnitCost,
            Pricing = l.Pricing,
            PricingValue = l.PricingValue,
            DiscountPercent = l.DiscountPercent,
            VatRatePercent = l.VatRatePercent,
            CatalogItemId = l.CatalogItemId,
            CatalogPrice = l.CatalogItemId is null ? null : l.CatalogPrice,
            CatalogVatIncluded = l.CatalogItemId is null ? null : l.CatalogVatIncluded,
            CostSource = l.CostSource,
            IsDemo = quote.IsDemo,
        })];
        quote.Scenarios = [.. input.Scenarios.Select((s, i) => new QuoteScenario
        {
            SortOrder = i,
            Name = s.Name.Trim(),
            CostChangePercent = s.CostChangePercent,
            PriceChangePercent = s.PriceChangePercent,
            OverrideDiscount = s.OverrideDiscount,
            DiscountType = s.DiscountType,
            DiscountValue = s.DiscountType == DiscountType.None ? 0m : s.DiscountValue,
            IsDemo = quote.IsDemo,
        })];
        quote.NetTotal = result.NetTotal;
        quote.TotalIncludingVat = result.TotalIncludingVat;
        quote.Profit = result.Profit;
        quote.MarginPercent = result.MarginPercent is { } m ? Math.Round(m, 4, MidpointRounding.AwayFromZero) : null;
        quote.UpdatedAt = now;
        quote.ConcurrencyStamp = Guid.NewGuid().ToString("N");

        return await SaveWithNumberAsync(db, quote, oncePerSource, ct)
            ? ServiceResult<int>.Success(quote.Id)
            : ServiceResult<int>.Fail(string.Empty, ErrorCodes.DraftAlreadyUsed);
    }

    /// <summary>Copies a quotation as a new draft dated today, with a new number.</summary>
    public async Task<ServiceResult<int>> DuplicateAsync(int id, int? userId, string titleSuffix, CancellationToken ct = default)
    {
        var source = await GetAsync(id, ct);
        if (source is null)
        {
            return ServiceResult<int>.Fail(string.Empty, ErrorCodes.NotFound);
        }

        var s = await settings.GetAsync(ct);
        var copy = QuoteMapper.Clone(source);
        copy.Id = 0;
        copy.Number = string.Empty;
        copy.Status = QuoteStatus.Draft;
        copy.IssueDate = Today;
        copy.ValidUntil = Today.AddDays(s.ValidityDays);
        var title = $"{source.Title} {titleSuffix}".Trim();
        copy.Title = title.Length > 200 ? title[..200] : title;
        return await SaveAsync(copy, userId, ct);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var quote = await db.Quotations.SingleOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null)
        {
            return false;
        }

        db.Quotations.Remove(quote);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Saves, and gives a new quotation the next number of the year (PREFIX-YYYY-NNNN) in the same transaction. Returns
    /// false, with nothing saved, when <paramref name="oncePerSource"/> is set and another quotation has the same source.
    /// </summary>
    private async Task<bool> SaveWithNumberAsync(AppDbContext db, Quotation quote, bool oncePerSource, CancellationToken ct)
    {
        if (quote.Id != 0 || quote.Number.Length > 0)
        {
            await db.SaveChangesAsync(ct);
            return true;
        }

        var prefix = (await settings.GetAsync(ct)).QuoteNumberPrefix;
        // SQLite's write lock is taken here, before the numbers are read: a save at the same moment waits for its turn.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (oncePerSource && await db.Quotations.AnyAsync(q => q.SourceApp == quote.SourceApp && q.SourceRef == quote.SourceRef, ct))
        {
            return false;
        }

        quote.Number = await QuoteNumbers.NextAsync(db, prefix, quote.IssueDate.Year, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
