Quotation Calculator 0.10.0 brings the quotations into the cash flow forecast of [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite). Cashflow Planner can show your sent and accepted quotations as expected income on the days the customers are expected to pay, each line linked back to the quotation.

## Highlights

- **Expected income**: the new `GET /api/suite/cashflow?from=&to=` endpoint answers with one expected payment per sent quotation that has not expired and per accepted quotation, with the total including VAT and the VAT in it, both calculated from the quotation's rows. Drafts, rejected and expired quotations are left out.
- **Expected payment date**: an accepted quotation is expected to be paid its payment term after the day it was accepted, a sent one its payment term after the last day of its validity. The payment term is read from the quotation's terms ("Payment term 14 days net", "Maksuehto 14 päivää netto", "net 30" and so on), and is 14 days when the terms do not state one. The full rule is in [docs/calculations.md](https://github.com/JSP-IT/quotation-calculator/blob/main/docs/calculations.md#expected-income-for-cashflow-planner).
- **Win probability in the planner**: an accepted quotation comes with a probability of 100 %, a sent one without: the person sets its win probability in Cashflow Planner.
- **Stable and safe**: each quotation keeps the same id in the forecast (`quote:<id>`), the answer is never cached, and both roles get the same items, as both see every quotation in the calculator. The calculator's own pages do not change.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.10.0`.

## Upgrading

No database changes and nothing to set in the calculator. The endpoint needs single sign-on; Cashflow Planner shows the income in its server mode when the calculator's internal address is in its `SUITE_CASHFLOW_URLS`.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.10.0.tar.gz` and `quotation-calculator-v0.10.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
