using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Services;

public sealed partial class SettingsService(IDbContextFactory<AppDbContext> dbFactory)
{
    public const int MaxLogoBytes = 512 * 1024;

    public async Task<CompanySettings> GetAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new CompanySettings();
    }

    public static IReadOnlyList<FieldError> Validate(CompanySettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var errors = new List<FieldError>();
        Check.Required(errors, nameof(s.CompanyName), s.CompanyName, 200);
        Check.Length(errors, nameof(s.BusinessId), s.BusinessId, 50);
        Check.Length(errors, nameof(s.Address), s.Address, 500);
        Check.Email(errors, nameof(s.Email), s.Email, required: false);
        Check.Length(errors, nameof(s.Phone), s.Phone, 50);
        Check.Length(errors, nameof(s.Website), s.Website, 200);
        Check.Length(errors, nameof(s.DefaultTerms), s.DefaultTerms, 4000);
        Check.Length(errors, nameof(s.PdfFooter), s.PdfFooter, 500);
        if (!HexColor().IsMatch(s.AccentColor ?? string.Empty))
        {
            errors.Add(new(nameof(s.AccentColor), ErrorCodes.InvalidFormat));
        }

        if (!CurrencyCode().IsMatch(s.CurrencyCode ?? string.Empty))
        {
            errors.Add(new(nameof(s.CurrencyCode), ErrorCodes.InvalidFormat));
        }

        if (s.CurrencyDecimals is < 0 or > 4)
        {
            errors.Add(new(nameof(s.CurrencyDecimals), ErrorCodes.OutOfRange));
        }

        if (s.ValidityDays is < 1 or > 365)
        {
            errors.Add(new(nameof(s.ValidityDays), ErrorCodes.OutOfRange));
        }

        if (!NumberPrefix().IsMatch(s.QuoteNumberPrefix ?? string.Empty))
        {
            errors.Add(new(nameof(s.QuoteNumberPrefix), ErrorCodes.InvalidFormat));
        }

        if (s.TargetMarginPercent is < 0m or > 99m)
        {
            errors.Add(new(nameof(s.TargetMarginPercent), ErrorCodes.OutOfRange));
        }

        if (s.MinimumMarginPercent < 0m || s.MinimumMarginPercent > s.TargetMarginPercent)
        {
            errors.Add(new(nameof(s.MinimumMarginPercent), ErrorCodes.OutOfRange));
        }

        if (s.DefaultMarkupPercent is < 0m or > QuoteValidator.MaxMarkupPercent)
        {
            errors.Add(new(nameof(s.DefaultMarkupPercent), ErrorCodes.OutOfRange));
        }

        if (!Localizer.IsSupported(s.DefaultLanguage))
        {
            errors.Add(new(nameof(s.DefaultLanguage), ErrorCodes.OutOfRange));
        }

        return errors;
    }

    /// <summary>Saves everything except the logo, which has its own methods.</summary>
    public async Task<ServiceResult<CompanySettings>> SaveAsync(CompanySettings input, CancellationToken ct = default)
    {
        var errors = Validate(input);
        if (errors.Count > 0)
        {
            return ServiceResult<CompanySettings>.Fail(errors);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var s = await db.Settings.SingleOrDefaultAsync(ct);
        if (s is null)
        {
            s = new CompanySettings();
            db.Settings.Add(s);
        }
        else if (s.ConcurrencyStamp != input.ConcurrencyStamp)
        {
            return ServiceResult<CompanySettings>.Fail(string.Empty, ErrorCodes.Concurrency);
        }

        s.CompanyName = input.CompanyName.Trim();
        s.BusinessId = input.BusinessId?.Trim() ?? string.Empty;
        s.Address = input.Address?.Trim() ?? string.Empty;
        s.Email = input.Email?.Trim() ?? string.Empty;
        s.Phone = input.Phone?.Trim() ?? string.Empty;
        s.Website = input.Website?.Trim() ?? string.Empty;
        s.AccentColor = input.AccentColor.ToLowerInvariant();
        s.CurrencyCode = input.CurrencyCode.ToUpperInvariant();
        s.CurrencyDecimals = input.CurrencyDecimals;
        s.ValidityDays = input.ValidityDays;
        s.QuoteNumberPrefix = input.QuoteNumberPrefix;
        s.TargetMarginPercent = input.TargetMarginPercent;
        s.MinimumMarginPercent = input.MinimumMarginPercent;
        s.DefaultMarkupPercent = input.DefaultMarkupPercent;
        s.DefaultLanguage = input.DefaultLanguage;
        s.DefaultTerms = input.DefaultTerms?.Trim() ?? string.Empty;
        s.PdfFooter = input.PdfFooter?.Trim() ?? string.Empty;
        s.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        return ServiceResult<CompanySettings>.Success(s);
    }

    /// <summary>Stores a PNG or JPEG logo. The type is detected from the file content, not from its name.</summary>
    public async Task<ServiceResult> SetLogoAsync(byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxLogoBytes)
        {
            return ServiceResult.Fail("Logo", ErrorCodes.FileTooLarge);
        }

        var type = DetectImageType(content);
        if (type is null)
        {
            return ServiceResult.Fail("Logo", ErrorCodes.UnsupportedImage);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var s = await db.Settings.SingleOrDefaultAsync(ct);
        if (s is null)
        {
            s = new CompanySettings();
            db.Settings.Add(s);
        }

        s.Logo = content;
        s.LogoContentType = type;
        s.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok;
    }

    public async Task RemoveLogoAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var s = await db.Settings.SingleOrDefaultAsync(ct);
        if (s is not null)
        {
            s.Logo = null;
            s.LogoContentType = null;
            s.ConcurrencyStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync(ct);
        }
    }

    public static string? DetectImageType(ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (content.StartsWith(png))
        {
            return "image/png";
        }

        return content.Length > 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF ? "image/jpeg" : null;
    }

    public async Task<List<VatRate>> GetVatRatesAsync(bool activeOnly = false, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.VatRates.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(v => v.IsActive);
        }

        var rates = await query.ToListAsync(ct);
        return [.. rates.OrderBy(v => v.SortOrder).ThenByDescending(v => v.RatePercent)];
    }

    /// <summary>The VAT rate of a new row: the default rate, otherwise the first active one, or 0 when there is none.</summary>
    public async Task<decimal> GetDefaultVatRateAsync(CancellationToken ct = default)
    {
        var rates = await GetVatRatesAsync(activeOnly: true, ct);
        return (rates.FirstOrDefault(r => r.IsDefault) ?? rates.FirstOrDefault())?.RatePercent ?? 0m;
    }

    public async Task<ServiceResult<VatRate>> SaveVatRateAsync(VatRate input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new List<FieldError>();
        Check.Required(errors, nameof(VatRate.Name), input.Name, 60);
        errors.AddRange(QuoteValidator.ValidateVatRate(input.RatePercent, nameof(VatRate.RatePercent)).Select(e => new FieldError(e.Field, e.Code)));
        if (errors.Count > 0)
        {
            return ServiceResult<VatRate>.Fail(errors);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rate = input.Id == 0 ? null : await db.VatRates.SingleOrDefaultAsync(v => v.Id == input.Id, ct);
        if (input.Id != 0 && rate is null)
        {
            return ServiceResult<VatRate>.Fail(string.Empty, ErrorCodes.NotFound);
        }

        if (rate is null)
        {
            rate = new VatRate { SortOrder = await db.VatRates.CountAsync(ct) };
            db.VatRates.Add(rate);
        }

        rate.Name = input.Name.Trim();
        rate.RatePercent = input.RatePercent;
        rate.IsActive = input.IsActive || input.IsDefault;
        if (input.IsDefault)
        {
            await db.VatRates.Where(v => v.Id != rate.Id).ExecuteUpdateAsync(u => u.SetProperty(v => v.IsDefault, false), ct);
        }

        rate.IsDefault = input.IsDefault;
        await db.SaveChangesAsync(ct);
        return ServiceResult<VatRate>.Success(rate);
    }

    /// <summary>Deletes a rate. Saved quotation rows keep their own copy of the percentage, so nothing else changes.</summary>
    public async Task DeleteVatRateAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.VatRates.Where(v => v.Id == id).ExecuteDeleteAsync(ct);
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    [GeneratedRegex("^[A-Za-z]{3}$")]
    private static partial Regex CurrencyCode();

    [GeneratedRegex("^[A-Za-z0-9]{1,10}$")]
    private static partial Regex NumberPrefix();
}
