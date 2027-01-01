namespace QuotationCalculator.Web.Suite;

/// <summary>
/// Single sign-on and Business Suite settings (integration contract 1). They are plain configuration keys, so
/// the environment variables have the same names as in every other app of the suite: OIDC_ISSUER, OIDC_CLIENT_ID,
/// OIDC_CLIENT_SECRET (or OIDC_CLIENT_SECRET_FILE), OIDC_PROVIDER_NAME, AUTH_LOCAL_LOGIN, SUITE_URL, SUITE_INTERNAL_URL,
/// PUBLIC_URL, SUITE_CATALOG_URL, SUITE_CONTRACT_URL, SUITE_PROJECT_DRAFT_URL, SUITE_TIME_PROJECT_URL,
/// SUITE_INVOICE_DRAFT_URL, SUITE_DIRECTORY_URL and ISOLATED_MODE.
/// </summary>
public sealed class SuiteSettings
{
    /// <summary>The client id at the provider when OIDC_CLIENT_ID is not set: the repository name.</summary>
    public const string DefaultClientId = "quotation-calculator";

    /// <summary>The settings that isolated mode ignores, for the note in the log.</summary>
    private static readonly string[] Outbound =
    [
        "OIDC_ISSUER", "OIDC_CLIENT_ID", "OIDC_CLIENT_SECRET", "OIDC_CLIENT_SECRET_FILE", "OIDC_PROVIDER_NAME",
        "SUITE_URL", "SUITE_INTERNAL_URL", "SUITE_CATALOG_URL", "SUITE_CONTRACT_URL", "SUITE_PROJECT_DRAFT_URL",
        "SUITE_TIME_PROJECT_URL", "SUITE_INVOICE_DRAFT_URL", "SUITE_DIRECTORY_URL",
    ];

    /// <summary>The most addresses in SUITE_DIRECTORY_URL: every search asks all of them at the same time.</summary>
    public const int MaxDirectories = 10;

    /// <summary>
    /// ISOLATED_MODE: the app opens no outbound connections at all and works with its own accounts. It wins over every
    /// setting that would connect out: those are then read as empty.
    /// </summary>
    public bool Isolated { get; init; }

    /// <summary>The names of the settings that were given but are ignored in isolated mode.</summary>
    public IReadOnlyList<string> Ignored { get; init; } = [];

    /// <summary>The issuer URL without a trailing slash, or empty when single sign-on is off.</summary>
    public string Issuer { get; init; } = string.Empty;

    public string ClientId { get; init; } = DefaultClientId;
    public string ClientSecret { get; init; } = string.Empty;

    /// <summary>Name on the single sign-on button, or empty for a generic text.</summary>
    public string ProviderName { get; init; } = string.Empty;

    /// <summary>The AUTH_LOCAL_LOGIN setting as given. Use <see cref="LocalLogin"/> to decide.</summary>
    public bool AllowLocalLogin { get; init; } = true;

    /// <summary>The suite dashboard, linked from the header, or empty.</summary>
    public string SuiteUrl { get; init; } = string.Empty;

    /// <summary>
    /// The dashboard's address for calls from this server (the suite bar), without a trailing slash, or empty to use
    /// <see cref="SuiteUrl"/>. In the suite's compose file this is the dashboard's internal address.
    /// </summary>
    public string SuiteInternalUrl { get; init; } = string.Empty;

    /// <summary>The public base URL of the app without a trailing slash, or empty.</summary>
    public string PublicUrl { get; init; } = string.Empty;

    /// <summary>
    /// The internal base URL of Price List Builder without a trailing slash, or empty. The quotation editor then offers
    /// products from its price lists, with the signed-in person's own access token.
    /// </summary>
    public string CatalogUrl { get; init; } = string.Empty;

    /// <summary>
    /// The internal base URL of Contract Reminder without a trailing slash, or empty. An accepted quotation then offers
    /// to make a contract draft there, with the signed-in person's own access token.
    /// </summary>
    public string ContractUrl { get; init; } = string.Empty;

    /// <summary>
    /// The internal base URL of Project Management without a trailing slash, or empty. An accepted quotation then offers
    /// to make a project there, with the signed-in person's own access token.
    /// </summary>
    public string ProjectDraftUrl { get; init; } = string.Empty;

    /// <summary>
    /// The internal base URL of Timesheet without a trailing slash, or empty. A project that was made of a quotation can
    /// then be opened there too, for recording hours, with the signed-in person's own access token.
    /// </summary>
    public string TimeProjectUrl { get; init; } = string.Empty;

    /// <summary>
    /// The internal base URL of Invoicing without a trailing slash, or empty. An accepted quotation then offers to make
    /// an invoice draft of its rows there, with the signed-in person's own access token.
    /// </summary>
    public string InvoiceDraftUrl { get; init; } = string.Empty;

    /// <summary>
    /// The internal base URLs of the suite apps whose directories of organizations (Customer Management's customers,
    /// Contract Reminder's partners) the customer form searches, without trailing slashes, in the order in which the
    /// results are shown.
    /// </summary>
    public IReadOnlyList<string> DirectoryUrls { get; init; } = [];

    /// <summary>Single sign-on is on.</summary>
    public bool Enabled => Issuer.Length > 0;

    /// <summary>Products from Price List Builder are offered: SUITE_CATALOG_URL is set and single sign-on is on.</summary>
    public bool CatalogEnabled => Enabled && CatalogUrl.Length > 0;

    /// <summary>Contract drafts in Contract Reminder are offered: SUITE_CONTRACT_URL is set and single sign-on is on.</summary>
    public bool ContractsEnabled => Enabled && ContractUrl.Length > 0;

    /// <summary>Projects in Project Management are offered: SUITE_PROJECT_DRAFT_URL is set and single sign-on is on.</summary>
    public bool ProjectsEnabled => Enabled && ProjectDraftUrl.Length > 0;

    /// <summary>Opening a project in Timesheet is offered: SUITE_TIME_PROJECT_URL is set and single sign-on is on.</summary>
    public bool TimeProjectsEnabled => Enabled && TimeProjectUrl.Length > 0;

    /// <summary>Invoice drafts in Invoicing are offered: SUITE_INVOICE_DRAFT_URL is set and single sign-on is on.</summary>
    public bool InvoicesEnabled => Enabled && InvoiceDraftUrl.Length > 0;

    /// <summary>The customer form finds details in other apps: SUITE_DIRECTORY_URL is set and single sign-on is on.</summary>
    public bool DirectoryEnabled => Enabled && DirectoryUrls.Count > 0;

    /// <summary>The suite bar (the bell and the administrators' messages) is shown: SUITE_URL is set and single sign-on is on.</summary>
    public bool SuiteBarEnabled => Enabled && SuiteUrl.Length > 0;

    /// <summary>
    /// Single sign-on sessions keep the person's access and refresh tokens on the server: some feature calls another app
    /// of the suite or the dashboard as the person.
    /// </summary>
    public bool KeepsTokens => CatalogEnabled || ContractsEnabled || ProjectsEnabled || TimeProjectsEnabled || InvoicesEnabled || DirectoryEnabled || SuiteBarEnabled;

    /// <summary>The dashboard's address for calls from this server: SUITE_INTERNAL_URL, or SUITE_URL without it.</summary>
    public string SuiteApiUrl => SuiteInternalUrl.Length > 0 ? SuiteInternalUrl : SuiteUrl;

    /// <summary>Password sign-in, the first-run setup page and password management are available.</summary>
    public bool LocalLogin => !Enabled || AllowLocalLogin;

    public string RedirectUri => PublicUrl + "/auth/oidc/callback";

    public string PostLogoutRedirectUri => PublicUrl + "/";

    /// <summary>Scheme and host of the issuer, for the Content-Security-Policy, or empty.</summary>
    public string IssuerOrigin => Enabled ? new Uri(Issuer).GetLeftPart(UriPartial.Authority) : string.Empty;

    /// <summary>Reads and checks the settings. Throws with every problem at once when they are inconsistent.</summary>
    public static SuiteSettings Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string Get(string key) => configuration[key]?.Trim() ?? string.Empty;
        var errors = new List<string>();

        // A typing error stops the start, so that it never leaves an installation connecting out.
        var isolated = false;
        var isolatedText = Get("ISOLATED_MODE");
        if (isolatedText.Length > 0 && !bool.TryParse(isolatedText, out isolated))
        {
            errors.Add("ISOLATED_MODE must be true or false");
        }

        if (isolated)
        {
            var ignored = Outbound.Where(k => Get(k).Length > 0).ToList();
            if (bool.TryParse(Get("AUTH_LOCAL_LOGIN"), out var passwords) && !passwords)
            {
                ignored.Add("AUTH_LOCAL_LOGIN");
            }

            return new SuiteSettings { Isolated = true, Ignored = ignored, PublicUrl = Get("PUBLIC_URL").TrimEnd('/') };
        }

        var secret = Get("OIDC_CLIENT_SECRET");
        var secretFile = Get("OIDC_CLIENT_SECRET_FILE");
        if (secret.Length == 0 && secretFile.Length > 0)
        {
            try
            {
                secret = File.ReadAllText(secretFile).Trim();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                errors.Add($"OIDC_CLIENT_SECRET_FILE cannot be read: {e.Message}");
            }
        }

        var localLogin = true;
        var localLoginText = Get("AUTH_LOCAL_LOGIN");
        if (localLoginText.Length > 0 && !bool.TryParse(localLoginText, out localLogin))
        {
            errors.Add("AUTH_LOCAL_LOGIN must be true or false");
            localLogin = true;
        }

        var clientId = Get("OIDC_CLIENT_ID");
        string One(string key, string app)
        {
            var urls = SplitUrls(Get(key));
            if (urls.Count > 1)
            {
                errors.Add($"{key} takes the address of one {app}");
            }

            return urls.Count > 0 ? urls[0] : string.Empty;
        }

        var directoryUrls = SplitUrls(Get("SUITE_DIRECTORY_URL")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (directoryUrls.Count > MaxDirectories)
        {
            errors.Add($"SUITE_DIRECTORY_URL takes at most {MaxDirectories} addresses");
        }

        var settings = new SuiteSettings
        {
            Issuer = Get("OIDC_ISSUER").TrimEnd('/'),
            ClientId = clientId.Length > 0 ? clientId : DefaultClientId,
            ClientSecret = secret,
            ProviderName = Get("OIDC_PROVIDER_NAME"),
            AllowLocalLogin = localLogin,
            SuiteUrl = Get("SUITE_URL").TrimEnd('/'),
            SuiteInternalUrl = Get("SUITE_INTERNAL_URL").TrimEnd('/'),
            PublicUrl = Get("PUBLIC_URL").TrimEnd('/'),
            CatalogUrl = One("SUITE_CATALOG_URL", "Price List Builder"),
            ContractUrl = One("SUITE_CONTRACT_URL", "Contract Reminder"),
            ProjectDraftUrl = One("SUITE_PROJECT_DRAFT_URL", "Project Management"),
            TimeProjectUrl = One("SUITE_TIME_PROJECT_URL", "Timesheet"),
            InvoiceDraftUrl = One("SUITE_INVOICE_DRAFT_URL", "Invoicing"),
            DirectoryUrls = directoryUrls,
        };

        if (settings.Enabled)
        {
            if (!IsHttpUrl(settings.Issuer))
            {
                errors.Add("OIDC_ISSUER must start with https:// or http://");
            }

            if (settings.PublicUrl.Length == 0)
            {
                errors.Add("PUBLIC_URL is required with OIDC_ISSUER: the sign-in redirect address is built from it");
            }

            if (settings.ClientSecret.Length == 0)
            {
                errors.Add("OIDC_CLIENT_SECRET (or OIDC_CLIENT_SECRET_FILE) is required with OIDC_ISSUER");
            }
        }
        else if (!localLogin)
        {
            errors.Add("AUTH_LOCAL_LOGIN=false needs single sign-on: set OIDC_ISSUER");
        }

        if (settings.PublicUrl.Length > 0 && !IsHttpUrl(settings.PublicUrl))
        {
            errors.Add("PUBLIC_URL must start with https:// or http://");
        }

        if (settings.SuiteUrl.Length > 0 && !IsHttpUrl(settings.SuiteUrl))
        {
            errors.Add("SUITE_URL must start with https:// or http://");
        }

        if (settings.SuiteInternalUrl.Length > 0 && !IsHttpUrl(settings.SuiteInternalUrl))
        {
            errors.Add("SUITE_INTERNAL_URL must start with https:// or http://");
        }

        if (settings.CatalogUrl.Length > 0 && !IsHttpUrl(settings.CatalogUrl))
        {
            errors.Add("SUITE_CATALOG_URL must start with https:// or http://");
        }

        if (settings.ContractUrl.Length > 0 && !IsHttpUrl(settings.ContractUrl))
        {
            errors.Add("SUITE_CONTRACT_URL must start with https:// or http://");
        }

        if (settings.ProjectDraftUrl.Length > 0 && !IsHttpUrl(settings.ProjectDraftUrl))
        {
            errors.Add("SUITE_PROJECT_DRAFT_URL must start with https:// or http://");
        }

        if (settings.TimeProjectUrl.Length > 0 && !IsHttpUrl(settings.TimeProjectUrl))
        {
            errors.Add("SUITE_TIME_PROJECT_URL must start with https:// or http://");
        }

        if (settings.InvoiceDraftUrl.Length > 0 && !IsHttpUrl(settings.InvoiceDraftUrl))
        {
            errors.Add("SUITE_INVOICE_DRAFT_URL must start with https:// or http://");
        }

        if (!settings.DirectoryUrls.All(IsHttpUrl))
        {
            errors.Add("SUITE_DIRECTORY_URL must start with https:// or http://");
        }

        return errors.Count == 0 ? settings : throw new InvalidOperationException("Invalid configuration: " + string.Join("; ", errors) + ".");
    }

    /// <summary>Comma-separated base URLs, trimmed, without trailing slashes and without empty entries.</summary>
    public static List<string> SplitUrls(string value) =>
        [.. (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(u => u.TrimEnd('/')).Where(u => u.Length > 0)];

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}
