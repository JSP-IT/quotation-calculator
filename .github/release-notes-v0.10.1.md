Quotation Calculator 0.10.1 stops the same income from being counted twice in the cash flow forecast of [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite) when an accepted quotation has been made into a contract in Contract Reminder. No other changes.

## Fixed

- **Quotations made into contracts**: a quotation from which a contract draft was made in Contract Reminder (*Create a contract draft*; the quotation shows the link to the contract) is no longer expected income in `GET /api/suite/cashflow`, whatever its status. Contract Reminder's own cash flow answer carries the payments from then on, first the draft's and then the active contract's; until now Cashflow Planner counted the same income twice. The other quotations keep their items and ids.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.10.1`.

## Upgrading

No settings or database changes. Replace the image or the application and restart. The quotations already linked to a contract draft drop out of the forecast the next time Cashflow Planner asks for it.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.10.1.tar.gz` and `quotation-calculator-v0.10.1.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
