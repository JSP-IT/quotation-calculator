# Contributing

Thank you for helping to improve Quotation Calculator. Bug reports, translations, documentation and code are all
welcome.

## Reporting issues

- Search the existing issues first.
- For bugs, describe what you did, what you expected and what happened, and include the version, browser and
  operating system. For calculation problems, include the row values, the discount and the VAT rate, and the
  figures you expected.
- Report security problems privately as described in [SECURITY.md](SECURITY.md), not in public issues.

## Development setup

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet tool restore
dotnet run --project src/QuotationCalculator.Web --launch-profile http   # http://localhost:5221, with sample data
```

## Before you open a pull request

```bash
dotnet build -c Release
dotnet test --solution QuotationCalculator.slnx -c Release
dotnet list package --vulnerable --include-transitive
python3 scripts/check-licenses.py
dotnet ef migrations has-pending-model-changes --project src/QuotationCalculator.Web
```

CI runs the same steps, plus a Docker build and smoke test. Warnings are treated as errors.

## Guidelines

The lasting rules of the application, for people and AI agents alike, are in
[.github/copilot-instructions.md](.github/copilot-instructions.md); [AGENTS.md](AGENTS.md) points there.

- **Small, focused pull requests** with a clear description of the change and why it is needed.
- **Calculations:** pricing logic belongs in `QuotationCalculator.Core`, which has no dependencies. Use `decimal`
  only, round with `RoundingOptions.Round`, and add tests with hand-calculated expected values. If a rule changes,
  update [docs/calculations.md](docs/calculations.md) in the same pull request.
- **Tests:** add or update tests with every behaviour change: unit tests for the engine and services, bUnit tests
  for components, and integration tests in `IntegrationTests.cs` for anything that touches HTTP, sign-in or
  permissions.
- **Validation and permissions:** validate input in the service layer, not only in the form, and check roles on the
  server (`[Authorize(Roles = ...)]` or `RequireAuthorization`).
- **Database changes:** add a migration with
  `dotnet ef migrations add <Name> --project src/QuotationCalculator.Web --output-dir Data/Migrations`. Never edit
  a migration that has been released.
- **Translations:** every user-visible text goes into both the English and the Finnish table in
  `Localization/Strings.cs` (the tests check that the keys and placeholders match). Format numbers, money and
  dates with `Formatter`.
- **Accessibility:** label every form control, keep everything keyboard-operable, link errors to their fields and
  never communicate status with colour alone.
- **Styling:** use the existing CSS custom properties and classes in `wwwroot/app.css`. Inline `style` attributes
  and inline scripts are blocked by the Content-Security-Policy.
- **Dependencies:** avoid new dependencies where possible. New packages must have an MIT-compatible license;
  note that PDFsharp must stay below 6.3.0 (see [docs/dependency-licenses.md](docs/dependency-licenses.md)).
- **Changelog:** add a line under *Unreleased* in [CHANGELOG.md](CHANGELOG.md).

## License

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
