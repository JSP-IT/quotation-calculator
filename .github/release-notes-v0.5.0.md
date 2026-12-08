Quotation Calculator 0.5.0 takes products and prices from the price lists of Price List Builder, the price list app of [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite). The suite is now called JSP-IT Business Suite (it was JSP Business Suite).

## Highlights

- **Add from price list**: with `SUITE_CATALOG_URL` set to Price List Builder's internal address, the quotation editor gets an "Add from price list" button. Type to search the price lists, choose with the arrow keys or a click, and the product becomes an ordinary row: name and description, unit, quantity 1, a fixed unit price excluding VAT and the product's VAT rate.
- **Exact price conversion**: prices travel as decimal strings. A price that includes VAT is divided by 1 + VAT rate and rounded like every amount of the quotation, so a consumer price of 4.90 at 25.5 % VAT becomes 3.90 excluding VAT. A product in another currency is shown but cannot be added, and the search says why.
- **As the person, from the server**: the application calls Price List Builder with the signed-in person's own access token, so people see only the price lists they may see there. No service accounts or shared secrets.
- **Tokens stay on the server**: the access and refresh tokens from single sign-on are kept in the server's memory, refreshed before they expire (one refresh at a time per session) and discarded at sign-out and when the session ends. The session cookie holds only a random id; the browser never sees the tokens.
- **Clear states**: when the person must sign in again, has no access to Price List Builder, or Price List Builder is not reachable or too old, the search says so, with a sign-in link that returns to the quotation. The rest of the editor keeps working.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.5.0`.

## Upgrading

No database changes. Without `SUITE_CATALOG_URL`, or without single sign-on, nothing changes. Sessions that started before the upgrade, or with a password, have no tokens: the price list search asks those people to sign in again once. A restart of the application has the same effect, as the tokens are kept in memory only.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.5.0.tar.gz` and `quotation-calculator-v0.5.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
