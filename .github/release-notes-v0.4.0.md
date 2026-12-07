Quotation Calculator 0.4.0 gives the [JSP Business Suite](https://github.com/JSP-IT/jsp-business-suite) the quotations' deadlines for its calendars and a demo data button that fills the calculator with realistic example data and removes it again.

## Highlights

- **Suite agenda endpoint** `GET /api/suite/agenda?from=YYYY-MM-DD&to=YYYY-MM-DD&tz=Europe/Helsinki`: the sent quotations whose validity ends on a day of the range (at most 92 days), as all-day items with the same ids as in the feed, so the suite can show them in its calendars without duplicates.
- **Suite demo data endpoint** `GET`, `POST` and `DELETE /api/suite/demo`: an administrator adds a fresh set of example data (eight customers and twenty quotations of a fictitious renovation company, dated relative to today, in Finnish or English) or removes it. Every demo row is marked in the database and only marked rows are removed; real data is never changed. Demo quotations are numbered `DEMO-Q-2026-0001` and so on, so the real numbering is not affected. Any role can ask whether the demo data is there.
- **Activity in the feed**: the "Today" feed now also shows the quotations sent, accepted or rejected during the day.
- **Demo users stay out**: the demo colleagues are inactive, have no password and an `.invalid` address, and can never sign in or be linked by single sign-on.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.4.0`.

## Upgrading

The database gets new columns at the first start (a demo mark and the time of a quotation's status change). Quotations saved before the upgrade have no stored status time and appear in the feed's activity only after their status changes again. Without single sign-on the new endpoints answer 404, like the summary.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.4.0.tar.gz` and `quotation-calculator-v0.4.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
