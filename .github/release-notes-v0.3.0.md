Quotation Calculator 0.3.0 brings the calculator's quotations to the "Today" feed of the [JSP Business Suite](https://github.com/JSP-IT/jsp-business-suite) dashboard.

## Highlights

- **Suite feed endpoint** `GET /api/suite/feed?date=YYYY-MM-DD&tz=Europe/Helsinki`: the day's items for the JSP Business Suite dashboard feed. It lists the sent quotations whose validity ends on the day, as all-day items linked to the quotation, with the customer as the detail.
- **Same access rules as the summary**: the provider's access token, the person's role and a deactivated user are checked as for `GET /api/suite/summary`. Every user sees every quotation, so the feed is the same for both roles.
- **Finnish and English** titles, chosen by `Accept-Language`. Without `date` and `tz` the day is today in the server's time zone; a bad `date` or `tz` gives 400.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.3.0`.

## Upgrading

No settings or database changes. Without single sign-on the feed answers 404, like the summary.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.3.0.tar.gz` and `quotation-calculator-v0.3.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
