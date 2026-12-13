Quotation Calculator 0.9.0 takes part in the notifications of [JSP-IT Business Suite](https://github.com/JSP-IT/jsp-business-suite). The suite dashboard's bell tells you when your sent quotations are about to expire, and the calculator's top bar shows the bell and the administrators' messages.

## Highlights

- **Notifications**: the new `GET /api/suite/notifications` endpoint tells the dashboard's bell about your own sent quotations whose validity ends within 7 days, each linked to the quotation. Only the person who made a quotation is notified about it, and the notification goes away when the validity has ended.
- **Suite bar**: next to the link back to the dashboard, the top bar shows a bell with the number of unread notifications, which opens the dashboard's notification panel. The administrators' messages appear under the top bar with *Read more* and *Dismiss*; a dismissed message is hidden in every app.
- **Never in the way**: the bar is loaded on the server after the page has appeared, with the person's own access token, which never reaches the browser. The answer is kept for a minute. When the dashboard is down or slow, there is simply no bell and no message, and everything else works as before.
- **Fixed**: with only `SUITE_CONTRACT_URL` or `SUITE_DIRECTORY_URL` set, making a contract draft or searching the directory no longer asks to sign in again.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.9.0`.

## Upgrading

No database changes. The suite bar needs single sign-on, `SUITE_URL` and JSP-IT Business Suite 0.11.0 or later. When the dashboard's public address cannot be reached from the server, set `SUITE_INTERNAL_URL` to its internal address, for example `http://portal:8080`. People who signed in before the upgrade see the bar after their next sign-in.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.9.0.tar.gz` and `quotation-calculator-v0.9.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
