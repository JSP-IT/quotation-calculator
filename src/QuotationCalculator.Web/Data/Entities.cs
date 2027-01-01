using QuotationCalculator.Core.Pricing;

namespace QuotationCalculator.Web.Data;

public enum UserRole
{
    User = 0,
    Admin = 1,
}

public enum QuoteStatus
{
    Draft = 0,
    Sent = 1,
    Accepted = 2,
    Rejected = 3,
}

public sealed class AppUser
{
    public int Id { get; set; }

    /// <summary>Lower-case e-mail address used for signing in.</summary>
    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Changes whenever the password, role or status changes; signs out existing sessions.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public int FailedSignIns { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }

    /// <summary>The single sign-on provider's subject (<c>sub</c>) of a linked user, or null.</summary>
    public string? OidcSubject { get; set; }

    /// <summary>Example data of the Business Suite demo, removed with it.</summary>
    public bool IsDemo { get; set; }

    /// <summary>The user can sign in with a password. Users created by single sign-on have none.</summary>
    public bool HasPassword => PasswordHash.Length > 0;
}

/// <summary>Company details, branding and pricing defaults. There is exactly one row (Id 1).</summary>
public sealed class CompanySettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string CompanyName { get; set; } = string.Empty;
    public string BusinessId { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Website { get; set; } = string.Empty;
    public byte[]? Logo { get; set; }
    public string? LogoContentType { get; set; }

    /// <summary>Accent colour of the PDF and the user interface, #rrggbb.</summary>
    public string AccentColor { get; set; } = "#1f5f8b";

    /// <summary>ISO 4217 currency code shown on quotations.</summary>
    public string CurrencyCode { get; set; } = "EUR";

    public int CurrencyDecimals { get; set; } = 2;
    public int ValidityDays { get; set; } = 30;
    public string QuoteNumberPrefix { get; set; } = "Q";

    /// <summary>Margin at or above which a quotation is shown as healthy.</summary>
    public decimal TargetMarginPercent { get; set; } = 25m;

    /// <summary>Margin below which a quotation is shown as a warning.</summary>
    public decimal MinimumMarginPercent { get; set; } = 10m;

    public decimal DefaultMarkupPercent { get; set; } = 25m;
    public string DefaultLanguage { get; set; } = "fi";
    public string DefaultTerms { get; set; } = string.Empty;
    public string PdfFooter { get; set; } = string.Empty;

    /// <summary>The export id of the last import from another Business Suite installation, or null.</summary>
    public string? LastImportId { get; set; }

    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString("N");
}

public sealed class VatRate
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal RatePercent { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string BusinessId { get; set; } = string.Empty;
    public string ContactPerson { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;

    /// <summary>The address for invoices, or empty when it is the same as <see cref="Address"/>.</summary>
    public string BillingAddress { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    /// <summary>Preferred language of documents sent to the customer ("fi" or "en").</summary>
    public string Language { get; set; } = "fi";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// The suite app whose directory the details were copied from (such as "contract-reminder"), or null for a customer
    /// typed in here.
    /// </summary>
    public string? SourceApp { get; set; }

    /// <summary>
    /// The id of the record there (such as "customer:12"), or null for a customer copied by an earlier version. It is
    /// how the current details are asked for, and how other apps find the quotations of the customer.
    /// </summary>
    public string? SourceRef { get; set; }

    /// <summary>The name of the record there when the details were copied.</summary>
    public string? SourceTitle { get; set; }

    /// <summary>The address of the record there (http or https), or null.</summary>
    public string? SourceUrl { get; set; }

    /// <summary>Example data of the Business Suite demo, removed with it.</summary>
    public bool IsDemo { get; set; }
    public List<Quotation> Quotations { get; set; } = [];
}

public sealed class Quotation
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public QuoteStatus Status { get; set; }
    public DateOnly IssueDate { get; set; }
    public DateOnly ValidUntil { get; set; }

    /// <summary>Language of the PDF document ("fi" or "en").</summary>
    public string Language { get; set; } = "fi";

    public string CurrencyCode { get; set; } = "EUR";
    public int CurrencyDecimals { get; set; } = 2;
    public DiscountType DiscountType { get; set; }
    public decimal DiscountValue { get; set; }
    public string Introduction { get; set; } = string.Empty;
    public string Terms { get; set; } = string.Empty;

    /// <summary>Notes for the team only; never printed.</summary>
    public string InternalNotes { get; set; } = string.Empty;

    // Totals cached at save time for lists and the dashboard. The editor and the PDF always recalculate.
    public decimal NetTotal { get; set; }
    public decimal TotalIncludingVat { get; set; }
    public decimal Profit { get; set; }
    public decimal? MarginPercent { get; set; }

    public int? CreatedById { get; set; }
    public AppUser? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>When the status was last set (null for quotations saved before version 0.4.0).</summary>
    public DateTimeOffset? StatusChangedAt { get; set; }

    /// <summary>
    /// The contract draft made from this quotation in Contract Reminder: its id there (such as "contract:12"), or null.
    /// </summary>
    public string? ContractRef { get; set; }

    /// <summary>The address of that contract in Contract Reminder (http or https), or null.</summary>
    public string? ContractUrl { get; set; }

    /// <summary>When the contract draft was made.</summary>
    public DateTimeOffset? ContractLinkedAt { get; set; }

    /// <summary>
    /// The application whose draft file (docs/quotation-draft-file.md) the quotation was made from, such as
    /// "ai-workflow-toolkit", or null for a quotation made here.
    /// </summary>
    public string? SourceApp { get; set; }

    /// <summary>The id of that draft, by which the same file is recognised when it is opened again, or null.</summary>
    public string? SourceRef { get; set; }

    /// <summary>Example data of the Business Suite demo, removed with it.</summary>
    public bool IsDemo { get; set; }
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString("N");
    public List<QuoteLine> Lines { get; set; } = [];
    public List<QuoteScenario> Scenarios { get; set; } = [];

    /// <summary>The projects, invoices and Timesheet projects made from this quotation in other apps, oldest first.</summary>
    public List<QuoteLink> Links { get; set; } = [];
}

/// <summary>
/// A record in another app that was made from a quotation: a project, an invoice or a project's counterpart in Timesheet.
/// </summary>
public sealed class QuoteLink
{
    public int Id { get; set; }
    public int QuotationId { get; set; }

    /// <summary>The app's id, such as "invoicing".</summary>
    public string App { get; set; } = string.Empty;

    /// <summary>The record's id there, such as "invoice:31".</summary>
    public string Ref { get; set; } = string.Empty;

    /// <summary>The record's name when it was made.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The address of the record there (http or https).</summary>
    public string Url { get; set; } = string.Empty;

    public DateTimeOffset LinkedAt { get; set; }

    /// <summary>The rows that were sent (<see cref="QuoteLine.RowRef"/>). Empty for a project.</summary>
    public List<string> Rows { get; set; } = [];

    /// <summary>The code of a project in Project Management, such as "P-2027-005", when that app told it.</summary>
    public string? Code { get; set; }

    /// <summary>For a project in Timesheet: the <see cref="Ref"/> of the project in Project Management that it was opened of.</summary>
    public string? ProjectRef { get; set; }
}

public sealed class QuoteLine
{
    public int Id { get; set; }
    public int QuotationId { get; set; }

    /// <summary>
    /// The row's own id, which it keeps when the quotation is saved again: saving gives every row a new
    /// <see cref="Id"/>. Invoicing remembers by it which rows have been invoiced. A copy of a row is another row.
    /// </summary>
    public string RowRef { get; set; } = Guid.NewGuid().ToString("N");

    public int SortOrder { get; set; }
    public LineKind Kind { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; } = 1m;
    public string Unit { get; set; } = string.Empty;
    public decimal UnitCost { get; set; }
    public PricingMethod Pricing { get; set; }
    public decimal PricingValue { get; set; }
    public decimal DiscountPercent { get; set; }

    /// <summary>VAT rate copied from the configured rates when chosen, so later changes to rates do not alter saved quotations.</summary>
    public decimal VatRatePercent { get; set; }

    /// <summary>The item of Price List Builder's catalog that the row was added from (such as "list-7:row-42"), or null.</summary>
    public string? CatalogItemId { get; set; }

    /// <summary>The item's price in the price list when the row was added or last took its price, as the list gives it.</summary>
    public decimal? CatalogPrice { get; set; }

    /// <summary>Whether that price includes VAT.</summary>
    public bool? CatalogVatIncluded { get; set; }

    /// <summary>Where the unit cost was imported from and how it was calculated, or null for a cost typed here.</summary>
    public CostSource? CostSource { get; set; }

    /// <summary>Example data of the Business Suite demo, removed with it.</summary>
    public bool IsDemo { get; set; }
}

public sealed class QuoteScenario
{
    public int Id { get; set; }
    public int QuotationId { get; set; }
    public int SortOrder { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal CostChangePercent { get; set; }
    public decimal PriceChangePercent { get; set; }
    public bool OverrideDiscount { get; set; }
    public DiscountType DiscountType { get; set; }
    public decimal DiscountValue { get; set; }

    /// <summary>Example data of the Business Suite demo, removed with it.</summary>
    public bool IsDemo { get; set; }
}
