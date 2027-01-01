# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.15.0] - 2027-01-01

### Added

- **Open a draft of a quotation from a file.** *Quotations → Open a draft file* reads a file that was saved in AI Workflow Toolkit,
  with the title, the customer's name, a description, a deadline and the rows. You correct it, leave out rows and choose
  the customer, and only then is a draft quotation made. The file never has prices: the rows start at the price 0, and the
  quotation tells how many are missing. The deadline goes to the internal notes, which are never printed. The same
  draft makes a second quotation only when you ask for it. The format is in
  [docs/quotation-draft-file.md](docs/quotation-draft-file.md). Everything works without AI Workflow Toolkit as before.

## [0.14.0] - 2027-01-01

### Added

- **Open a made project in Timesheet too.** With `SUITE_TIME_PROJECT_URL`, the form for making a project has a choice that opens the
  project also in Timesheet, so that hours can be recorded at once. It needs the rights of an administrator there. If it does not
  succeed, the project is still made and linked, and it can be opened later from its row. The links are in the export and
  the import, and documents of earlier versions import as before.
- **Download the data as a file.** An administrator has a button for it in the settings. The file has all the customers and quotations,
  also their costs and margins, and *From Quotation Calculator* in Cashflow Planner reads it. It is the same document as that
  of the suite's export, and it works also without single sign-on.

### Fixed

- **A quotation number is given only once.** After the newest quotation had been deleted, the next one got its number, although the
  customer may have had the deleted one and an invoice may have had the number as its reference. The highest number of each
  prefix and year is now remembered. Upgrading takes it from the quotations that are there. It is also in the suite's export
  and import, as a field that earlier versions leave unread; documents without it import as before.
- Texts that count something are right also for one: *Make a draft of 1 row*, *1 accepted quotation*.

## [0.13.0] - 2027-01-01

### Added

- **Projects and invoices from accepted quotations** in Business Suite. *Make a project* sends the customer, the
  dates, the total and the rows that you choose as tasks to Project Management (`SUITE_PROJECT_DRAFT_URL`). *Make an invoice draft*
  sends the rows that you choose to Invoicing (`SUITE_INVOICE_DRAFT_URL`), with their share of the quotation's discount. Both show
  first what is sent, and costs, margins and internal notes never are. The quotation links to what was made and marks the rows that have been
  sent. Trying again after a failure never makes a second one.
- **Customers from several apps.** `SUITE_DIRECTORY_URL` takes several addresses separated by commas, such as Customer
  Management and Contract Reminder. The results are shown by app, and one that does not answer does not hide the others.
- **Compare a customer with its source.** A customer that was filled in from another app keeps the id of the record there.
  *Compare with the current details* shows what has changed, and you decide whether to take it. It also tells when the record
  has been archived or merged into another.
- A customer has a **billing address**, when invoices go to another address.
- Customer Management can show the quotations of a customer (`GET /api/suite/customer-records`), without amounts. The
  quotations of a customer that was imported there from this app are found also without a business ID. The directory
  endpoint gives customers also by their ids.
- A contract draft tells Contract Reminder the id of the quotation and of the customer's record. The payments of
  the contract can then be told apart from those of the quotation in the forecast.
- Drafts of contracts, projects and invoices tell the customer's record also when the customer was typed in this app. Customer
  Management then shows them for a customer that was imported there from here, also without a business ID.
- The suite export and import keep the new details. Documents of earlier versions import as before.
- **Import costs from Expense Calculator.** A saved draft has the button *Import costs*. It reads a file of unit costs and
  hourly costs and shows, before anything changes, each cost with its unit, VAT and calculation, and the selling price that
  it leads to. Add a cost as a new row or update the cost of a row that you choose. The cost goes to the cost of the row; the
  price still comes from the markup, margin or fixed price. A cost that the quotation already has is left out unless you ask
  for a second row, and a row remembers where its cost came from. The file is described in
  [docs/unit-cost-file.md](docs/unit-cost-file.md).
- The suite export and import keep the source of an imported cost (`costSource`).

### Changed

- The example customers of Business Suite have the same invented business IDs as in Customer Management, which then finds their
  quotations.

## [0.12.1] - 2026-12-26

### Fixed

- When a person opened the dashboard of Business Suite for the very first time, the dashboard could show an error for Quotation Calculator, because several requests
  tried to add the same new user at once. Now one of them adds the user and the others use it.

## [0.12.0] - 2026-12-26

### Security

- **Signing out of Business Suite signs out here too.** Before, the app stayed signed in until its own session
  expired, so on a shared computer the next person got in. Now the sign-in service tells the app when a person signs out
  in the suite or in another app of it, or when an administrator ends their sessions there. The sessions of that browser end at
  once, and a page that is open within a minute. Other browsers, and sessions that started with a password, go on. The
  client at the sign-in service needs the new back-channel logout address; see the README.

### Added

- **Isolated mode**: with `ISOLATED_MODE=true` the app opens no outbound connections at all. It wins over the other
  settings: single sign-on and every suite feature are off, and people sign in with the app's own passwords. The log names the settings that are
  ignored, and administrators see a badge on every page and the reason in the settings. If everybody has used single
  sign-on, the setup page gives an administrator a password with a code from the server's log.
- The example data that Business Suite adds tells the suite the address of the accepted club room quotation, so
  that the example data of other apps, such as the contract draft made from it, can link to it.

### Changed

- The link back to Business Suite always says **Business Suite**, the name the suite and its apps now use for it
  everywhere. On a phone it is on a row of its own above the app's name, beside the menu button.
- In Finnish, this app and the others of Business Suite are called by their Finnish names everywhere, as here
  *Tarjouslaskuri*. Earlier the names of the other apps were in English, for example where rows are added from the price
  lists of *Hinnastotyökalu* and a contract draft is made in *Sopimusmuistuttaja*.
- The bell of the suite's notifications is beside the language switch, and the header fits the screen of a phone: the
  account page and signing out are in the menu there.
- The dashboard's lists no longer make the page wider than the screen, and on a phone a quotation's status and amount
  no longer cover the customer's name.
- "Today" on the suite's dashboard shows an expired quotation without an answer as overdue, with a title that says so,
  as the *Sent, expired* view of the quotation list does. A quotation is marked as a warning when it expires within
  7 days, as the dashboard's number counts, and no longer weeks before.
- The dashboard can show only your own quotations: each one tells whether you made it.

### Fixed

- **The app follows the language chosen in Business Suite**, and the suite follows the language chosen in the app. An
  app opened from the suite's dashboard shows its first page in the language of the dashboard, a page opened from a
  bookmark changes to it, and FI/EN here changes the language of the whole suite. A page on which you have
  already typed something is not loaded again: the next page is in the new language.
- The customer list has a space between the customer's name and business ID, and the Finnish heading of the unit cost
  no longer covers the next one.

## [0.11.2] - 2026-12-26

### Changed

- The example data that JSP-IT Business Suite adds is now that of the example company the suite's apps share: its
  people are the same as in the other apps.

## [0.11.1] - 2026-12-25

### Changed

- The new apps of JSP-IT Business Suite are shown by their names, JSP-StaffManager and JSP-Timesheet, and not by their
  ids.

## [0.11.0] - 2026-12-14

Finnish sample data and a phone layout fix.

### Added

- **Finnish sample data**: `QuotationCalculator__DemoDataLanguage=fi` writes the sample data in Finnish: the same
  customers, quotations, amounts, dates and statuses as in English, with the company details, terms, PDF footer, VAT
  rate names, rows, scenarios and notes in Finnish, and the sent quotation for a Finnish customer
  (Satamalogistiikka Oy, "Neuvotteluhuoneen remontti"). The default `en` keeps the English sample data as it was.
  The sample data that the first-run setup page offers follows the default language chosen there.

### Fixed

- **Phone layout**: on narrow screens (360–390 px) the quotation editor's summary card no longer runs off the right
  edge with its amounts and help text cut off, and the dashboard's latest quotations no longer widen the page. The
  quotation, customer and user lists no longer let the whole page scroll sideways into empty space; a wide table
  scrolls inside its own box.

## [0.10.1] - 2026-12-13

No double income in Cashflow Planner for quotations made into contracts.

### Fixed

- **Suite cash flow**: a quotation from which a contract draft was made in Contract Reminder (the quotation stores
  the draft's link) is left out of `GET /api/suite/cashflow`, whatever its status. Contract Reminder's own cash flow
  answer carries its payments from then on, first the draft's and then the active contract's; until now Cashflow
  Planner counted the same income twice. The other quotations keep their items and ids.

## [0.10.0] - 2026-12-13

The quotations as expected income in Cashflow Planner's forecast.

### Added

- **Suite cash flow**: `GET /api/suite/cashflow?from=YYYY-MM-DD&to=YYYY-MM-DD` answers Cashflow Planner with one
  expected payment in per sent quotation that has not expired and per accepted quotation whose expected payment date
  is in the range (both days included, at most 731 days apart; otherwise 400 `invalid_range`). Each item has a stable
  `id` and `source` (`quote:<id>`), the date, the total including VAT and the VAT in it calculated from the rows and
  rounded to the cent, the title in the language of `Accept-Language`, the customer, the status (`sent` or
  `accepted`), a probability of 100 for an accepted quotation and `null` for a sent one, and a link to the
  quotation. Drafts, rejected and expired quotations, quotations in another currency than the company's and
  quotations with a total of zero are left out. At most 2000 items, sorted by date. Both roles get the same items;
  the tokens and errors are as for the summary.
- **Expected payment date**: the acceptance day (an accepted quotation's day of acceptance, or its issue date if it
  was accepted before 0.4.0; a sent quotation's last day of validity) plus the payment term that the quotation's
  terms state, such as "Payment term 14 days net" or "Maksuehto 14 päivää netto", or 14 days without one. Documented
  in [docs/calculations.md](docs/calculations.md#expected-income-for-cashflow-planner).

## [0.9.0] - 2026-12-13

Notifications and messages from the suite dashboard.

### Added

- **Suite notifications**: `GET /api/suite/notifications?since=` tells the suite dashboard's bell about the person's
  own sent quotations whose validity ends within 7 days (kind `quote_expiring`), linked to the quotation. `since` is
  an RFC 3339 time, 30 days back by default; a bad value gives 400. At most 100 items, newest first. Single sign-on
  only; the tokens and errors are as for the summary.
- **Suite bar**: with single sign-on and `SUITE_URL`, the top bar shows a bell with the number of unread
  notifications, linked to the dashboard's notification panel, and the administrators' messages appear under it
  with *Read more* and *Dismiss*. The server asks the dashboard after the page has appeared, with the person's own
  access token, keeps the answer for a minute and hides the bar when the dashboard is down or slow (3 seconds).
- `SUITE_INTERNAL_URL`: the dashboard's internal address for those calls; `SUITE_URL` is used without it.

### Changed

- With single sign-on and `SUITE_URL`, the person's access and refresh tokens are kept in the server's memory for
  the suite bar, as with the other suite settings.

### Fixed

- With only `SUITE_CONTRACT_URL` or `SUITE_DIRECTORY_URL` set (without `SUITE_CATALOG_URL`), the session's tokens
  were not kept, so making a contract draft or searching the directory asked to sign in again.

## [0.8.0] - 2026-12-12

Customers shared with Contract Reminder, and price list rows that tell when their price has changed.

### Added

- **Find in another app**: with `SUITE_DIRECTORY_URL` set (and single sign-on on), the form of a new customer
  searches the directory of another suite app, normally Contract Reminder's partners, with the person's own access
  token, and **Use these details** fills in the name, business ID, contact person, email, phone and address. Nothing
  is saved until the person saves. The customer remembers the record it came from and links to it.
- **Suite directory**: `GET /api/suite/directory?q=&limit=` offers the customers to the other apps of the suite
  (read only, both roles, demo customers included), so that Contract Reminder can fill in a partner from them. Bad
  parameters give 400 with `error` and `message`. `customers?edit=<id>` opens a customer.
- **Price changes on price list rows**: a row added from a price list remembers the product and its price. When a
  draft quotation is opened, the editor looks the products up in Price List Builder
  (`GET /api/suite/catalog?ids=`, Price List Builder 0.6.0 or later) after the page has opened, and tells on each
  row whose price has changed since or which is no longer in the price lists. **Use the new price** takes the new
  price as adding the product anew would. Sent, accepted and rejected quotations are not checked. A Price List
  Builder that is down gets a note with **Try again**; an older one shows no hints.
- The suite export and import keep a customer's `source` link and a row's `catalogItem`; the import's
  `urlRewrites` move the source address too.

### Changed

- The suite endpoints' error answers also have the `error` code and `message` of the JSP-IT interoperability
  standard, next to the problem details.
- The database gets six new columns at the first start (a customer's source link and a row's price list product).

## [0.7.0] - 2026-12-12

From quotation to contract: an accepted quotation becomes a contract draft in Contract Reminder.

### Added

- **Contract drafts in Contract Reminder**: with `SUITE_CONTRACT_URL` set (and single sign-on on), a saved, accepted
  quotation offers **Make a contract draft** with the start date and an optional end date. The server calls
  Contract Reminder's `POST /api/suite/contract-drafts` with the person's own access token: the customer becomes the
  partner (an existing one is reused there), and the title, number, total excluding VAT, currency and dates go with
  it, with a link back to the quotation. One `Idempotency-Key` per quotation, so trying again never makes a second
  draft. A Contract Reminder that is down, refuses or has no such endpoint gets a clear note and nothing is lost;
  an expired session asks to sign in again.
- The quotation stores the contract's id and address and shows **Open the contract in Contract Reminder**. Saving
  keeps the link; a duplicate does not copy it.
- The suite export and import keep the link (`contractLink` of a quotation), and the import's `urlRewrites` move
  its address to the new installation.

## [0.6.1] - 2026-12-11

A security update.

### Security

- The ASP.NET Core, Entity Framework Core and `System.Security.Cryptography.Pkcs` packages are updated to 10.0.16,
  and the transitive `Microsoft.Bcl.Cryptography` and `Microsoft.Extensions.Validation` packages are pinned to
  10.0.16: the earlier versions have denial of service vulnerabilities
  ([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg), CVE-2026-128145;
  [GHSA-rqwp-67g9-2w53](https://github.com/advisories/GHSA-rqwp-67g9-2w53), CVE-2026-136568). The container images
  include the .NET 10.0.16 runtime, which fixes them in the runtime too. Without the container, install ASP.NET Core
  Runtime 10.0.16 or later.

## [0.6.0] - 2026-12-08

Moving to another JSP-IT Business Suite installation: the suite exports all the calculator's data and imports it
into an empty installation.

### Added

- **Suite export** `GET /api/suite/export` (`admin` only): the whole export document of the calculator
  (`quotation-calculator-suite-export`, version 1) with the company settings and logo, the VAT rates, the customers
  and the quotations with their rows and scenarios, all with their original ids, and the real users they refer to.
  Demo data, passwords, security stamps and single sign-on subjects are never exported. Amounts are exact decimal
  strings, and the same data always gives the same document.
- **Suite import** `GET /api/suite/import` tells whether the calculator is empty and can take an import;
  `POST /api/suite/import` (`admin` only, up to 64 MiB) checks the whole document and imports it in one transaction:
  the demo data is removed, the settings, logo and VAT rates are replaced, and customers and quotations keep their
  ids. People are matched to existing users by email address or created without a password, with the `user` role,
  to be linked at their first single sign-on. An application with data of its own, a document of another format or
  a newer version, and a document that is not valid are refused without changing anything. The last import's id is
  stored (a new database column).

## [0.5.1] - 2026-12-08

### Changed

- Clearer Finnish in the JSP-IT Business Suite dashboard's numbers: the labels are in the plural, as in the other apps ("Lähetetyt, odottavat vastausta", "Vanhenevat 7 päivän sisällä", "Hyväksytyt tässä kuussa").

### Fixed

- The container image did not serve the Blazor script (`_framework/blazor.web.js`), so the pages in the image were not interactive: the figures did not update as you typed, and buttons such as "Add from price list" did nothing. The SDK restores the script only for a project whose `.razor` files it sees, and the image restored the packages before it copied the sources. The project now asks for the script itself, and the CI checks that the image serves it. The release archives were not affected.

## [0.5.0] - 2026-12-08

Products from the price lists of Price List Builder. The suite is now called JSP-IT Business Suite (it was JSP
Business Suite).

### Added

- **Add from price list** in the quotation editor (`SUITE_CATALOG_URL`, with single sign-on): searches the price
  lists of Price List Builder (`GET /api/suite/catalog`) as the signed-in person and adds a product as an ordinary
  fixed-price row. A price that includes VAT is converted to the quotation's prices excluding VAT with exact
  decimals and the quotation's rounding; a product in another currency cannot be added. The search says when the
  person must sign in again, has no access to Price List Builder, or Price List Builder is not reachable or too old.
- At single sign-on the person's access and refresh tokens are kept in the server's memory for calls to the other
  apps of the suite, refreshed before they expire and discarded at sign-out and when the session ends. The session
  cookie holds only a random id for them.

### Changed

- The name JSP Business Suite is now JSP-IT Business Suite everywhere.
## [0.4.0] - 2026-12-08

Demo data and deadlines for JSP Business Suite.

### Added

- `GET /api/suite/agenda`: the sent quotations whose validity ends in a range of days, with the feed's ids.
- `GET`, `POST` and `DELETE /api/suite/demo`: marked example data that an administrator adds and removes.

### Changed

- The suite feed also shows, as activity, the quotations sent, accepted or rejected during the day. The time of a
  quotation's status change is stored from this version on.
- Demo users of the suite cannot sign in with a password or be linked by single sign-on.

## [0.3.0] - 2026-12-07

The JSP Business Suite dashboard feed.

### Added

- `GET /api/suite/feed`: the day's items and today's activity for the JSP Business Suite dashboard feed.
- The feed shows the sent quotations whose validity ends on the day (the same for both roles, as every user sees
  every quotation). There are no activity items: status changes have no stored times.

## [0.2.1] - 2026-12-06

Signing in from JSP Business Suite without a click.

### Changed

- With single sign-on on and password sign-in off (`AUTH_LOCAL_LOGIN=false`), the sign-in page goes straight to
  single sign-on, so a person already signed in to JSP Business Suite gets in without a click. After signing out
  the page stays, with a notice; it also stays when it already did this within the last minute.

## [0.2.0] - 2026-12-06

Single sign-on and JSP Business Suite integration.

### Added

- Single sign-on with any OpenID Connect provider (`OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`,
  `PUBLIC_URL`): the authorization code flow with PKCE, a single sign-on button on the sign-in page and sign-out at
  the provider. People are linked to users by the provider's subject or by a verified email address, or created at
  their first sign-in, and get their role (`user` or `admin`) from the provider's client roles.
- `AUTH_LOCAL_LOGIN=false` for single sign-on only: no password sign-in, first-run setup, password changes or
  adding users in the application.
- `GET /api/suite/summary` for the JSP Business Suite dashboard: draft quotations, sent quotations awaiting an
  answer, quotations expiring within 7 days and quotations accepted this month.
- The quotation list can show sent quotations awaiting an answer, expiring within 7 days or expired, and
  quotations accepted this month, also from a link (`/quotes?status=ExpiringSoon`).
- `SUITE_URL` shows a link back to the suite dashboard.
- Container images for `linux/amd64` and `linux/arm64` on GitHub Container Registry
  (`ghcr.io/jsp-it/quotation-calculator`).

### Changed

- The users table gets a column for the single sign-on subject (migration `SingleSignOn`, applied automatically).
- With single sign-on on, the session cookie is `SameSite=Lax` instead of `Strict`, so that the session started by
  the provider's redirect reaches the first page.
- The Docker image is built on the build machine for every architecture, without emulation.

## [0.1.0] - 2026-12-05

First release.

### Added

- Quotations with automatic numbering, customer, issue date, validity, status (draft, sent, accepted, rejected,
  automatically expired), introduction, terms and internal notes; create, edit, duplicate, search, filter and
  delete.
- Product, material, service and labour rows with quantity, unit, unit cost, VAT rate and row discount; up to 500
  reorderable rows per quotation.
- Pricing by markup on cost, margin on price or fixed price, with conversion between the methods.
- Percentage and fixed-amount quotation discounts, allocated to the rows to the cent.
- Configurable VAT rates with a default rate; VAT totalled per rate; each saved row keeps its rate.
- Live totals excluding and including VAT, cost, profit, margin and markup, with a margin indicator against the
  company's minimum and target margins and below-cost warnings.
- Up to ten pricing scenarios per quotation (cost change, price change, alternative discount), compared with the
  quotation side by side.
- Exact decimal pricing engine with documented rounding rules (`docs/calculations.md`) and server-side validation
  of every amount, quantity and percentage.
- Branded A4 PDF quotations in Finnish or English with logo, accent colour, VAT breakdown, terms and footer.
- Customers with contact details and quotation language.
- Dashboard with status counts, open and won value, recent quotations and quotations below the minimum margin.
- Company settings: details, logo, accent colour, currency and decimals, number prefix, validity, default terms,
  PDF footer, default markup and margin targets.
- Finnish and English user interface with localized numbers and dates; responsive, keyboard-operable layout.
- Sign-in with administrator and user roles, first-run setup, user management, password change, account lockout,
  rate limiting and session revalidation.
- SQLite storage with EF Core migrations, sample data, Docker image and Compose example.
- Calculation, service, component, PDF and HTTP integration tests; GitHub Actions CI with build, tests,
  vulnerable-package check, license check, migration check and Docker smoke test; tag-triggered release workflow.

[Unreleased]: https://github.com/JSP-IT/quotation-calculator/compare/v0.15.0...HEAD
[0.15.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.14.0...v0.15.0
[0.14.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.13.0...v0.14.0
[0.13.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.12.1...v0.13.0
[0.12.1]: https://github.com/JSP-IT/quotation-calculator/compare/v0.12.0...v0.12.1
[0.12.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.11.2...v0.12.0
[0.11.2]: https://github.com/JSP-IT/quotation-calculator/compare/v0.11.1...v0.11.2
[0.11.1]: https://github.com/JSP-IT/quotation-calculator/compare/v0.11.0...v0.11.1
[0.11.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.10.1...v0.11.0
[0.10.1]: https://github.com/JSP-IT/quotation-calculator/compare/v0.10.0...v0.10.1
[0.10.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.9.0...v0.10.0
[0.9.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.7.0...v0.8.0
[0.7.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.6.1...v0.7.0
[0.6.1]: https://github.com/JSP-IT/quotation-calculator/compare/v0.6.0...v0.6.1
[0.6.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.5.1...v0.6.0
[0.5.1]: https://github.com/JSP-IT/quotation-calculator/compare/v0.5.0...v0.5.1
[0.5.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.2.1...v0.3.0
[0.2.1]: https://github.com/JSP-IT/quotation-calculator/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/JSP-IT/quotation-calculator/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/JSP-IT/quotation-calculator/releases/tag/v0.1.0
