# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - Unreleased

First release.

### Added

- Quotations with automatic numbering, customer, issue date, validity, status (draft, sent, accepted, rejected,
  automatically expired), introduction, terms and internal notes; create, edit, duplicate, search, filter and
  delete.
- Product, material, service and labour rows with quantity, unit, unit cost, VAT rate and row discount; up to 500
  reorderable rows per quotation.
- Pricing by markup on cost, margin on price or fixed price, with conversion between the methods.
- Percentage and fixed-amount quotation discounts, allocated to the rows to the cent.
- Configurable VAT rates with a default rate; VAT totalled per rate; each saved row keeps its rate.
- Live totals excluding and including VAT, cost, profit, margin and markup, with a margin indicator against the
  company's minimum and target margins and below-cost warnings.
- Up to ten pricing scenarios per quotation (cost change, price change, alternative discount), compared with the
  quotation side by side.
- Exact decimal pricing engine with documented rounding rules (`docs/calculations.md`) and server-side validation
  of every amount, quantity and percentage.
- Branded A4 PDF quotations in Finnish or English with logo, accent colour, VAT breakdown, terms and footer.
- Customers with contact details and quotation language.
- Dashboard with status counts, open and won value, recent quotations and quotations below the minimum margin.
- Company settings: details, logo, accent colour, currency and decimals, number prefix, validity, default terms,
  PDF footer, default markup and margin targets.
- Finnish and English user interface with localized numbers and dates; responsive, keyboard-operable layout.
- Sign-in with administrator and user roles, first-run setup, user management, password change, account lockout,
  rate limiting and session revalidation.
- SQLite storage with EF Core migrations, sample data, Docker image and Compose example.
- Calculation, service, component, PDF and HTTP integration tests; GitHub Actions CI with build, tests,
  vulnerable-package check, license check, migration check and Docker smoke test; tag-triggered release workflow.

[Unreleased]: https://github.com/JSP-IT/quotation-calculator/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/JSP-IT/quotation-calculator/releases/tag/v0.1.0
