Quotation Calculator 0.12.0 fits Business Suite 0.19.0: one language and one sign-out in the whole suite, the same link back in every header, and a more complete **Today** on the dashboard. Without the suite the app works as before, and it can also be isolated from all networks.

## Security

- **Signing out of Business Suite signs out here too.** Before, the app stayed signed in until its own session expired, so on a shared computer the next person got in. Now the sign-in service tells the app when a person signs out in the suite or in another app of it, or when an administrator ends their sessions there. The sessions of that browser end at once, and a page that is open within a minute. Other browsers, and sessions that started with a password, go on. The client at the sign-in service needs the new back-channel logout address; see the README.

## Added

- **Isolated mode**: with `ISOLATED_MODE=true` the app opens no outbound connections at all. It wins over the other settings: single sign-on and every suite feature are off, and people sign in with the app's own passwords. The log names the settings that are ignored, and administrators see a badge on every page and the reason in the settings. If everybody has used single sign-on, the setup page gives an administrator a password with a code from the server's log.
- The example data that Business Suite adds tells the suite the address of the accepted club room quotation, so that the example data of other apps, such as the contract draft made from it, can link to it.

## Changed

- The link back to Business Suite always says **Business Suite**, the name the suite and its apps now use for it everywhere. On a phone it is on a row of its own above the app's name, beside the menu button.
- In Finnish, this app and the others of Business Suite are called by their Finnish names everywhere, as here *Tarjouslaskuri*. Earlier the names of the other apps were in English, for example where rows are added from the price lists of *Hinnastotyökalu* and a contract draft is made in *Sopimusmuistuttaja*.
- The bell of the suite's notifications is beside the language switch, and the header fits the screen of a phone: the account page and signing out are in the menu there.
- The dashboard's lists no longer make the page wider than the screen, and on a phone a quotation's status and amount no longer cover the customer's name.
- "Today" on the suite's dashboard shows an expired quotation without an answer as overdue, with a title that says so, as the *Sent, expired* view of the quotation list does. A quotation is marked as a warning when it expires within 7 days, as the dashboard's number counts, and no longer weeks before.
- The dashboard can show only your own quotations: each one tells whether you made it.

## Fixed

- **The app follows the language chosen in Business Suite**, and the suite follows the language chosen in the app. An app opened from the suite's dashboard shows its first page in the language of the dashboard, a page opened from a bookmark changes to it, and FI/EN here changes the language of the whole suite. A page on which you have already typed something is not loaded again: the next page is in the new language.
- The customer list has a space between the customer's name and business ID, and the Finnish heading of the unit cost no longer covers the next one.

## Upgrading

Take a backup first, as before every update. Then pull the new image and restart the container, or replace the application. The database is updated by itself at the start. `ISOLATED_MODE` is a new, optional setting; without it nothing changes.

Business Suite 0.19.0 uses this version. Update there the whole suite and run its `upgrade.sh`, which makes signing out reach every app; an older suite stays with version 0.11.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.12.0.tar.gz` and `quotation-calculator-v0.12.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
