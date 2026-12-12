Quotation Calculator 0.8.0 shares customer details with Contract Reminder and tells when a price list price has changed. In [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite), a new customer can be filled in from Contract Reminder's partners, Contract Reminder can fill in a partner from the customers, and a draft quotation shows which rows from a price list have a new price there.

## Highlights

- **Find in another app**: the form of a new customer gets **Find in another app**. Search Contract Reminder's partners by name, business ID, contact person or email, and **Use these details** fills in the form. Check and save: nothing is saved before. The customer remembers the partner it came from and links to it.
- **The other way round**: the new `GET /api/suite/directory` endpoint offers the customers to the other apps of the suite, so Contract Reminder can fill in a new partner from them. Read only, for both roles.
- **Price changes**: a row added from a price list remembers the product and its price. When you open a draft quotation, rows whose price has changed in Price List Builder since say so, with the new and the old price, and **Use the new price** takes the new one. Products no longer in the price lists say that too. Nothing changes by itself, and sent, accepted and rejected quotations keep the prices they were offered with.
- **Never in the way**: the price check runs after the editor has opened, and the searches run on the server with the person's own access token. When the other app is down or too old, a clear note says so and everything else works as before. Without the settings, nothing changes: the calculator works fully on its own.
- **Export and import**: the suite export and import keep the customers' source links and the rows' price list products.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.8.0`.

## Upgrading

The database gets six new columns at the first start. To find customers in Contract Reminder, set `SUITE_DIRECTORY_URL` to the internal address of Contract Reminder 0.7.0 or later, for example `http://contracts:8080`, with single sign-on on. The price hints need `SUITE_CATALOG_URL` and Price List Builder 0.6.0 or later; rows added before this version have no hints.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.8.0.tar.gz` and `quotation-calculator-v0.8.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
