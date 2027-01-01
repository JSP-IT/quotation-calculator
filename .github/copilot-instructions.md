# Instructions for Copilot and other AI agents

Quotation Calculator is a self-hosted web application for pricing and quotations: ASP.NET Core 10 and Blazor Server
with SQLite. The application is in `src/QuotationCalculator.Web` and the pricing engine, which has no dependencies, in
`src/QuotationCalculator.Core`.

## Build and test

```bash
dotnet build -c Release                        # warnings are errors
dotnet test --solution QuotationCalculator.slnx -c Release
python3 scripts/check-licenses.py
dotnet ef migrations has-pending-model-changes --project src/QuotationCalculator.Web
```

See [CONTRIBUTING.md](../CONTRIBUTING.md) for the rest. CI runs the same steps.

## Rules that stay

- **Works alone.** Quotation Calculator must work fully without Business Suite, single sign-on or any other
  application. Every integration is optional, off until it is set, and hidden when it is off.
- **Operating modes.** Standalone, Server, Isolated and Suite-integrated are supported. Do not add an offline or local
  mode, a PWA, a sync engine or a command-line tool without a decision of the maintainers in an issue.
- **Data.** The app owns quotations, customers, company details, VAT rates and pricing defaults. No shared database
  and no two-way synchronization with other applications: keep a link and, at most, the last known status of their
  records.
- **Between applications.** Products and customers are copied once with the id or link of their source; a contract,
  project or invoice draft goes one way, by a person's action, with that person's own token and a stable `Idempotency-Key`.
- **The unit cost file.** `docs/unit-cost-file.md` is the only definition of the file from Expense Calculator, and
  `docs/unit-costs-v1.json` is the same file in both repositories. A change that an older reader would misunderstand
  needs a new `formatVersion`. An imported value is a cost, never a selling price.
- **The quotation draft file.** `docs/quotation-draft-file.md` defines the file from AI Workflow Toolkit, which is not a part of
  Business Suite. It has no prices, and the import never invents them; it makes only a draft, after a person has checked it.
- **Outbound connections.** Every HTTP client comes from `IHttpClientFactory`, so that
  `src/QuotationCalculator.Web/Suite/OutboundGate.cs` refuses it when `ISOLATED_MODE=true`; never write `new
  HttpClient()`. Add a new outbound setting to the list in `Suite/SuiteSettings.cs`. The app sends no email.
- **Nothing else goes out.** No telemetry, analytics, CDNs or web fonts, and no names or email addresses in the log.
- **Sign-in.** Never weaken it. Permissions are checked on the server. The setup page opens only when nobody can
  administer the app, and with data in it only with the code from the server's log (`Auth/SetupCode.cs`).
- **Do not promise.** The README and the texts tell only what the code does; an integration is not mentioned before it
  exists.
- **User interface.** Every text is in both tables of `Localization/Strings.cs`. Keep it usable with a keyboard and a
  screen reader, and check the light and the dark theme. No inline styles or scripts: the Content Security Policy
  blocks them.
- **Calculations.** Pricing logic belongs in the engine: `decimal` only, `RoundingOptions.Round`, tests with values
  calculated by hand, and `docs/calculations.md` updated in the same change.

## In the same change

- Tests for the new behaviour, and a line under *Unreleased* in `CHANGELOG.md` for the people who use the app.
- The README's *Operating Modes and Deployment Options* and *Integrations with other JSP-IT applications* when a mode,
  a setting or an integration changes.
- The suite's compatibility table and registry (`internal/modules` in
  [jsp-business-suite](https://github.com/JSP-IT/jsp-business-suite)) in a pull request there.

Commit messages are plain English sentences in the imperative, **without** `Co-authored-by` or AI attribution lines.

## Common rules of the suite's applications

- [New app checklist](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/new-app-checklist.md)
- [Operating modes](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/operating-modes.md)
- [Data ownership](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/data-ownership.md)
- [Integration contract](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/integration.md)
