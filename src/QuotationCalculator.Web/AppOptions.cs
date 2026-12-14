namespace QuotationCalculator.Web;

/// <summary>Settings under the "QuotationCalculator" configuration section (environment: QuotationCalculator__Name).</summary>
public sealed class AppOptions
{
    public const string Section = "QuotationCalculator";

    /// <summary>Directory for the SQLite database and the data-protection keys. Relative paths start from the app directory.</summary>
    public string DataDirectory { get; set; } = "App_Data";

    /// <summary>Fills an empty database with demo users, customers and quotations. For evaluation only.</summary>
    public bool SeedDemoData { get; set; }

    /// <summary>Language of the demo data that <see cref="SeedDemoData"/> adds: "en" (default) or "fi".</summary>
    public string DemoDataLanguage { get; set; } = "en";

    /// <summary>Trust X-Forwarded-For/-Proto from a reverse proxy that terminates TLS.</summary>
    public bool ForwardedHeaders { get; set; }

    /// <summary>Send cookies only over HTTPS. Turn on in production behind TLS.</summary>
    public bool SecureCookies { get; set; }
}
