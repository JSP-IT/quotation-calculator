using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Services;

public sealed record CustomerSummary(int Id, string Name, string BusinessId, string ContactPerson, string Email, string Phone, int QuotationCount);

public sealed class CustomerService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    public async Task<List<CustomerSummary>> ListAsync(string? search = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(c => EF.Functions.Like(c.Name, term) || EF.Functions.Like(c.ContactPerson, term)
                || EF.Functions.Like(c.Email, term) || EF.Functions.Like(c.BusinessId, term));
        }

        return await query
            .OrderBy(c => c.Name)
            .Select(c => new CustomerSummary(c.Id, c.Name, c.BusinessId, c.ContactPerson, c.Email, c.Phone, c.Quotations.Count))
            .ToListAsync(ct);
    }

    /// <summary>Every customer with all details, for the suite's directory endpoint.</summary>
    public async Task<List<Customer>> AllAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Customers.AsNoTracking().ToListAsync(ct);
    }

    public async Task<Customer?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
    }

    public static IReadOnlyList<FieldError> Validate(Customer c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var errors = new List<FieldError>();
        Check.Required(errors, nameof(c.Name), c.Name, 200);
        Check.Length(errors, nameof(c.BusinessId), c.BusinessId, 50);
        Check.Length(errors, nameof(c.ContactPerson), c.ContactPerson, 100);
        Check.Email(errors, nameof(c.Email), c.Email, required: false);
        Check.Length(errors, nameof(c.Phone), c.Phone, 50);
        Check.Length(errors, nameof(c.Address), c.Address, 500);
        Check.Length(errors, nameof(c.BillingAddress), c.BillingAddress, 500);
        Check.Length(errors, nameof(c.Notes), c.Notes, 2000);
        if (!Localizer.IsSupported(c.Language))
        {
            errors.Add(new(nameof(c.Language), ErrorCodes.OutOfRange));
        }

        // The link to the record the details were copied from: all three parts, or none. The record's id is optional.
        if (c.SourceApp is not null || c.SourceTitle is not null || c.SourceUrl is not null || c.SourceRef is not null)
        {
            if (!ValidSource(c.SourceApp, c.SourceTitle, c.SourceUrl, c.SourceRef))
            {
                errors.Add(new(nameof(c.SourceUrl), ErrorCodes.OutOfRange));
            }
        }

        return errors;
    }

    /// <summary>
    /// A source link: an app id such as "contract-reminder", a title of at most 200 characters, an http or https address
    /// and, when it is known, the id of the record.
    /// </summary>
    public static bool ValidSource(string? app, string? title, string? url, string? id = null) =>
        Suite.ContractLinks.ValidApp(app)
        && (id is null || Suite.ContractLinks.ValidRef(id))
        && title is { Length: > 0 and <= 200 } && title.Trim().Length > 0
        && Suite.ContractLinks.ValidUrl(url);

    public async Task<ServiceResult<Customer>> SaveAsync(Customer input, CancellationToken ct = default)
    {
        var errors = Validate(input);
        if (errors.Count > 0)
        {
            return ServiceResult<Customer>.Fail(errors);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var customer = input.Id == 0 ? null : await db.Customers.SingleOrDefaultAsync(c => c.Id == input.Id, ct);
        if (input.Id != 0 && customer is null)
        {
            return ServiceResult<Customer>.Fail(string.Empty, ErrorCodes.NotFound);
        }

        if (customer is null)
        {
            customer = new Customer { CreatedAt = now };
            db.Customers.Add(customer);
        }

        customer.Name = input.Name.Trim();
        customer.BusinessId = input.BusinessId?.Trim() ?? string.Empty;
        customer.ContactPerson = input.ContactPerson?.Trim() ?? string.Empty;
        customer.Email = input.Email?.Trim() ?? string.Empty;
        customer.Phone = input.Phone?.Trim() ?? string.Empty;
        customer.Address = input.Address?.Trim() ?? string.Empty;
        customer.BillingAddress = input.BillingAddress?.Trim() ?? string.Empty;
        customer.Notes = input.Notes?.Trim() ?? string.Empty;
        customer.Language = input.Language;
        customer.SourceApp = input.SourceApp;
        customer.SourceRef = input.SourceRef;
        customer.SourceTitle = input.SourceTitle;
        customer.SourceUrl = input.SourceUrl;
        customer.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return ServiceResult<Customer>.Success(customer);
    }

    /// <summary>Deletes a customer that has no quotations. Quotations are business records and are never removed implicitly.</summary>
    public async Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Quotations.AnyAsync(q => q.CustomerId == id, ct))
        {
            return ServiceResult.Fail(string.Empty, ErrorCodes.InUse);
        }

        var deleted = await db.Customers.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? ServiceResult.Fail(string.Empty, ErrorCodes.NotFound) : ServiceResult.Ok;
    }
}
