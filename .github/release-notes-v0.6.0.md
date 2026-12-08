Quotation Calculator 0.6.0 lets [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite) move all the calculator's data to another installation, for example from a hosted suite to your own server, with one export and one import. No lock-in.

## Highlights

- **Suite export** `GET /api/suite/export`: an administrator's access token gets the whole export document of the calculator: company settings and logo, VAT rates, customers and quotations with their rows and scenarios, with their original ids, and the users they refer to. Demo data, passwords, security stamps and single sign-on subjects are never in it. Amounts travel as exact decimal strings, and the same data always gives the same document.
- **Suite import** `POST /api/suite/import`: the document goes into an empty calculator in one transaction. Demo data is removed first, the settings, logo and VAT rates are replaced, and customers and quotations keep their ids, so links to them keep working. People are matched to existing users by email address; others are created without a password and linked at their first single sign-on.
- **Safe by default**: the whole document is checked before anything is written. A calculator with data of its own answers 409 `not_empty`, a document of another format or a newer version 400 `unsupported_format`, and a document that is not valid 400 `invalid_document` with the reason. Nothing is changed then. `GET /api/suite/import` tells beforehand whether the calculator is empty.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.6.0`.

## Upgrading

The database gets one new column at the first start (the id of the last import). No new settings. Without single sign-on the new endpoints answer 404, like the other suite endpoints.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.6.0.tar.gz` and `quotation-calculator-v0.6.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
