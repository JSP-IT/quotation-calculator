Quotation Calculator 0.11.0 can write its sample data in Finnish, and fixes the layout on narrow phone screens.

## Added

- **Finnish sample data**: `QuotationCalculator__DemoDataLanguage=fi` writes the sample data in Finnish: the same customers, quotations, amounts, dates and statuses as in English, with the company details, terms, PDF footer, VAT rate names, rows, scenarios and notes in Finnish, and the sent quotation for a Finnish customer, so its PDF is in Finnish. The default `en` keeps the English sample data as it was. The sample data that the first-run setup page offers follows the default language chosen there.
- Finnish versions of the screenshots in `docs/screenshots/fi/`.

## Fixed

- **Phone layout**: on narrow screens (360–390 px) the quotation editor's summary card no longer runs off the right edge with its amounts and help text cut off, and the dashboard's latest quotations no longer widen the page. The quotation, customer and user lists no longer let the whole page scroll sideways; a wide table scrolls inside its own box.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.11.0`.

## Upgrading

No database changes. Replace the image or the application and restart. The new setting `QuotationCalculator__DemoDataLanguage` is optional and only affects sample data written from now on.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.11.0.tar.gz` and `quotation-calculator-v0.11.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
