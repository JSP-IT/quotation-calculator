Quotation Calculator 0.7.0 takes an accepted quotation on to a contract. In [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite), one click makes a contract draft of it in Contract Reminder, and the quotation and the contract link to each other.

## Highlights

- **Make a contract draft**: a saved, accepted quotation gets a **Contract** panel next to its totals. Choose the start date (today by default) and, for a fixed term, the end date. The customer becomes the partner in Contract Reminder (an existing partner with the same business ID or name is used), and the title, number, total excluding VAT, currency and dates go with it, with a link back to the quotation.
- **Linked both ways**: the quotation shows **Open the contract in Contract Reminder**, and the contract shows the quotation it came from. The link survives saving and is not copied to duplicates.
- **Safe to try again**: every try for a quotation sends the same `Idempotency-Key`, so a lost answer never makes a second draft. When Contract Reminder is down, refuses or is too old, the panel says so plainly and nothing is lost; an expired session asks to sign in again.
- **Your own access**: the server calls Contract Reminder with the signed-in person's own token, so Contract Reminder applies the person's own role. Nothing changes without `SUITE_CONTRACT_URL`: the calculator works fully on its own.
- **Export and import**: the suite export and import keep the link, and the import moves its address to the new installation.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.7.0`.

## Upgrading

The database gets three new columns at the first start (the contract link of a quotation). To turn the feature on, set `SUITE_CONTRACT_URL` to the internal address of Contract Reminder 0.6.0 or later, for example `http://contracts:8080`, with single sign-on on. People need a role in Contract Reminder that may add contracts.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.7.0.tar.gz` and `quotation-calculator-v0.7.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
