First release of Quotation Calculator: a self-hosted quotation and pricing calculator for small businesses that sell products, materials, services and labour. It runs on your own server with a single SQLite file and needs no external services.

## Highlights

- **Quotations row by row:** product, material, service and labour rows priced from their purchase cost with a markup, a margin or a fixed price. Totals excluding and including VAT, profit, margin and markup update as you type.
- **Markup and margin kept apart:** both are shown for every row and for the quotation, and switching the pricing method keeps the price. A margin indicator compares each quotation with your minimum and target margins and warns about rows sold below cost.
- **Discounts and VAT:** row discounts, plus a percentage or fixed quotation discount allocated to the rows to the cent. VAT rates are configured by you, with nothing built in for any country, and are totalled per rate.
- **Pricing scenarios:** compare "what if" scenarios such as supplier costs +8 % or prices −3 % with the quotation side by side before sending it.
- **Professional PDF:** a branded A4 quotation with your logo and accent colour in Finnish or English. Costs, margins and internal notes are never printed.
- **Exact and documented:** decimal arithmetic throughout, with every formula, rounding rule and validation limit documented in `docs/calculations.md` with worked examples.
- **Finnish and English:** the interface, numbers, dates, validation messages and PDFs. Each quotation has its own language.
- **Everything a quotation needs:** customers, automatic numbering, statuses with automatic expiry, duplication, search, a dashboard and company settings.

## Security

- Sign-in with PBKDF2-hashed passwords, account lockout, per-IP rate limiting and encrypted `HttpOnly`, `SameSite=Strict` session cookies that end within a minute when a user is disabled or their role or password changes.
- Two roles (user, administrator) enforced on the server; anti-forgery tokens on every form; a strict Content-Security-Policy.
- Server-side validation of every amount, quantity, percentage and VAT rate.
- No telemetry and no external or paid services; customer and pricing data stays on your server.

## Getting started

- Docker: `docker compose up -d --build`, then open http://localhost:8080 and create the first administrator.
- From this release: download `quotation-calculator-v0.1.0.tar.gz` or `.zip`, verify it with `SHA256SUMS`, and start `dotnet QuotationCalculator.Web.dll` (ASP.NET Core Runtime 10 required).
- Sample data for a quick tour: set `QuotationCalculator__SeedDemoData=true` on an empty database (see the README for the demo accounts; do not use them in production).

## Assets

- `quotation-calculator-v0.1.0.tar.gz` and `quotation-calculator-v0.1.0.zip`: the built application (framework-dependent, any operating system).
- `SHA256SUMS`: checksums of the archives.

See the README for configuration, roles, architecture and backups, `docs/calculations.md` for the calculation rules, and SECURITY.md for deployment recommendations.
