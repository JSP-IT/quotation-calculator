using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace QuotationCalculator.Web.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<CompanySettings> Settings => Set<CompanySettings>();
    public DbSet<VatRate> VatRates => Set<VatRate>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<QuoteLine> QuoteLines => Set<QuoteLine>();
    public DbSet<QuoteScenario> QuoteScenarios => Set<QuoteScenario>();
    public DbSet<QuoteLink> QuoteLinks => Set<QuoteLink>();
    public DbSet<QuoteNumberSeries> QuoteNumbers => Set<QuoteNumberSeries>();
    public DbSet<EndedSession> EndedSessions => Set<EndedSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(e =>
        {
            e.Property(u => u.Email).HasMaxLength(254);
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.DisplayName).HasMaxLength(100);
            e.Property(u => u.SecurityStamp).HasMaxLength(64);
            e.Property(u => u.OidcSubject).HasMaxLength(255);
            e.HasIndex(u => u.OidcSubject).IsUnique();
        });

        modelBuilder.Entity<CompanySettings>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.ConcurrencyStamp).IsConcurrencyToken();
            e.Property(s => s.CurrencyCode).HasMaxLength(3);
            e.Property(s => s.AccentColor).HasMaxLength(7);
            e.Property(s => s.LastImportId).HasMaxLength(100);
        });

        modelBuilder.Entity<Customer>(e =>
        {
            e.Property(c => c.Name).HasMaxLength(200);
            e.HasIndex(c => c.Name);
            e.Property(c => c.SourceApp).HasMaxLength(40);
            e.Property(c => c.SourceRef).HasMaxLength(80);
            e.Property(c => c.SourceTitle).HasMaxLength(200);
            e.Property(c => c.SourceUrl).HasMaxLength(500);
        });

        modelBuilder.Entity<Quotation>(e =>
        {
            e.Property(q => q.Number).HasMaxLength(40);
            e.HasIndex(q => q.Number).IsUnique();
            e.Property(q => q.Title).HasMaxLength(200);
            e.Property(q => q.ConcurrencyStamp).IsConcurrencyToken();
            e.Property(q => q.ContractRef).HasMaxLength(80);
            e.Property(q => q.ContractUrl).HasMaxLength(500);
            e.Property(q => q.SourceApp).HasMaxLength(40);
            e.Property(q => q.SourceRef).HasMaxLength(80);
            e.HasIndex(q => q.SourceRef);
            e.HasOne(q => q.Customer).WithMany(c => c.Quotations).HasForeignKey(q => q.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(q => q.CreatedBy).WithMany().HasForeignKey(q => q.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(q => q.Lines).WithOne().HasForeignKey(l => l.QuotationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(q => q.Scenarios).WithOne().HasForeignKey(s => s.QuotationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(q => q.Links).WithOne().HasForeignKey(l => l.QuotationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(q => q.Status);
        });

        modelBuilder.Entity<QuoteLine>(e =>
        {
            e.Property(l => l.RowRef).HasMaxLength(40);
            e.Property(l => l.Description).HasMaxLength(500);
            e.Property(l => l.CatalogItemId).HasMaxLength(80);
            e.Property(l => l.CostSource).HasConversion(new ValueConverter<CostSource?, string>(s => CostSource.ToJson(s!), json => CostSource.FromJson(json)));
        });
        modelBuilder.Entity<QuoteScenario>(e => e.Property(s => s.Name).HasMaxLength(100));

        modelBuilder.Entity<QuoteLink>(e =>
        {
            e.Property(l => l.App).HasMaxLength(40);
            e.Property(l => l.Ref).HasMaxLength(80);
            e.Property(l => l.Title).HasMaxLength(200);
            e.Property(l => l.Url).HasMaxLength(500);
            e.Property(l => l.Code).HasMaxLength(30);
            e.Property(l => l.ProjectRef).HasMaxLength(80);
        });

        modelBuilder.Entity<QuoteNumberSeries>(e =>
        {
            e.HasKey(n => new { n.Prefix, n.Year });
            e.Property(n => n.Prefix).HasMaxLength(40);
        });

        modelBuilder.Entity<EndedSession>(e =>
        {
            e.Property(s => s.SessionId).HasMaxLength(255);
            e.Property(s => s.Subject).HasMaxLength(255);
            e.HasIndex(s => s.SessionId);
            e.HasIndex(s => s.Subject);
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no decimal type: EF Core stores decimals as TEXT, which keeps every digit exactly.
        // Store timestamps as ticks so they can be compared and ordered in SQL.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }
}
