# Quotation Calculator

[![CI](https://github.com/JSP-IT/quotation-calculator/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/JSP-IT/quotation-calculator/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/JSP-IT/quotation-calculator)](https://github.com/JSP-IT/quotation-calculator/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![Blazor](https://img.shields.io/badge/Blazor-Server-512bd4)
![SQLite](https://img.shields.io/badge/SQLite-embedded-003b57)

> **Part of [Business Suite](https://github.com/JSP-IT/jsp-business-suite)**: JSP-IT business apps as one self-hosted suite, with single sign-on, a shared dashboard and one Docker Compose setup. Quotation Calculator also works on its own, as described below.

A self-hosted **quotation and pricing calculator** for small businesses that sell products, materials, services and
labour. Build a quotation row by row from purchase costs, price each row with a **markup**, a **margin** or a fixed
price, apply row and quotation discounts, and see the **totals excluding and including VAT** and the **profit
margin** update as you type. Compare **pricing scenarios** before sending, then download a branded **PDF** in
Finnish or English. In Finnish the app is called *Tarjouslaskuri*.

Runs on your own server with a single SQLite file. No paid services, external APIs or telemetry.

![Quotation editor with rows, live totals, VAT breakdown and margin indicator](docs/screenshots/quote-editor.png)

> **Status: v0.15.0.** A draft that AI Workflow Toolkit has saved in a file becomes a quotation without prices, when a person has checked it. A project made from an accepted quotation can be opened in Timesheet at the same time, and the data can be downloaded as a file. Single sign-on (OpenID Connect) and [Business Suite](https://github.com/JSP-IT/jsp-business-suite) integration: the suite dashboard shows the calculator's numbers and, in its feed, the quotations whose validity ends today and those sent or accepted today. The suite can read the quotations' deadlines for its calendars, add or remove marked demo data and move all the calculator's data to another installation, rows can be added from the price lists of Price List Builder, an accepted quotation becomes a contract draft in Contract Reminder, customers are shared with Contract Reminder, and the dashboard's bell tells about your quotations that are about to expire. New in 0.10.0: Cashflow Planner can show the sent and accepted quotations as expected income in its forecast; in 0.10.1 a quotation made into a contract draft in Contract Reminder is left out, as the contract carries its payments. New in 0.11.0: Finnish sample data and a phone layout fix. See the [changelog](CHANGELOG.md).

## Contents

- [Features](#features)
- [Screenshots](#screenshots)
- [Quick start](#quick-start)
- [Usage](#usage)
- [Operating Modes and Deployment Options](#operating-modes-and-deployment-options)
- [Integrations with other JSP-IT applications](#integrations-with-other-jsp-it-applications)
- [Calculation rules](#calculation-rules)
- [Configuration](#configuration)
- [Roles and permissions](#roles-and-permissions)
- [Single sign-on and Business Suite](#single-sign-on-and-business-suite)
- [Architecture](#architecture)
- [Security](#security)
- [Backup and restore](#backup-and-restore)
- [Development](#development)
- [License](#license)

## Features

- **Quotations**: number (`Q-2026-0001`), title, customer, issue date, validity, status (draft, sent, accepted,
  rejected; expired is shown automatically), introduction, terms and internal notes. Create, edit, **duplicate**,
  search, filter by status and delete. The number of a deleted quotation is never given to another one.
- **Rows for every kind of sale**: product, material, service and labour rows with quantity, unit, unit cost and
  VAT rate. Up to 500 rows per quotation, reorderable.
- **Markup and margin kept apart**: price each row with a markup on cost, a margin on price or a fixed price.
  Switching the method keeps the unit price and converts the figure. Both markup and margin are shown for every row
  and for the whole quotation.
- **Discounts**: a percentage discount per row, and a percentage or fixed-amount discount for the whole quotation,
  allocated to the rows to the cent.
- **Configurable VAT**: the administrator maintains the VAT rates; nothing is built in for any country. Rows with
  different rates are totalled per rate. Saved quotations keep the rate they were made with.
- **Live totals and profitability**: subtotal, discounts, total excluding VAT, VAT per rate, total including VAT,
  cost, profit, margin and markup. A margin indicator compares the result with the company's minimum and target
  margins and warns about rows sold below cost.
- **Pricing scenarios**: up to ten "what if" scenarios per quotation (supplier costs +8 %, prices −3 %, a different
  discount) compared side by side with the quotation, without changing it.
- **Professional PDF**: an A4 quotation with your logo, accent colour, company and customer details, rows,
  discounts, VAT breakdown, totals, terms and footer, in Finnish or English. Costs, margins and internal notes are
  never printed.
- **Customers**: name, business ID, contact person, email, phone, address and quotation language.
- **Dashboard**: quotation counts by status, open and won value, recent quotations and open quotations below the
  minimum margin.
- **Company branding**: name, business ID, contact details, logo (PNG or JPEG), accent colour, default terms and
  PDF footer; currency, decimals, quotation number prefix, validity, default markup and margin targets.
- **Exact arithmetic**: decimal numbers throughout, with [documented rounding rules](docs/calculations.md).
- **Finnish and English**: interface, validation messages, numbers, dates and PDFs. Each quotation has its own
  language, independent of the user's interface language.
- **Users**: administrators and users, first-run setup, user management and password change.
- **Single sign-on**: optional sign-in through an OpenID Connect provider such as Keycloak, and a summary, a daily
  feed, an agenda of deadlines, the expected income and removable demo data for
  [Business Suite](https://github.com/JSP-IT/jsp-business-suite).
- **Products from price lists**: in Business Suite, add rows from the price lists of Price List Builder,
  with prices converted to the quotation's prices excluding VAT. A draft tells which rows' prices have changed in
  the price list since, and takes the new price with one click.
- **Costs from Expense Calculator**: import unit costs and hourly costs from a [file](docs/unit-cost-file.md) into a draft
  quotation. A preview shows each cost, how it was calculated and what it does to the selling price; add a new row or
  update one that you choose. Importing the same cost again never adds it twice by itself. Works without the suite.
- **Drafts from AI Workflow Toolkit**: open a [file](docs/quotation-draft-file.md) with the work and the quantities, check and
  correct it, choose the customer and make a draft quotation. The file has no prices: you fill them in, and the quotation
  tells which are missing. AI Workflow Toolkit is not a part of Business Suite, and neither needs the other.
- **Customers from other apps**: in Business Suite, fill in a new customer from Customer Management's customers and
  Contract Reminder's partners, compare a saved one with the current details there, and offer the customers to the other apps the same way.
- **Contracts from accepted quotations**: in Business Suite, make a contract draft of an accepted quotation
  in Contract Reminder, with the customer, the value and the dates; the quotation and the contract link to each other.
- **Projects and invoices from accepted quotations**: in Business Suite, make a project in Project Management and
  invoice drafts of the rows you choose in Invoicing. You check first what is sent, and costs and margins never are.
- **Suite notifications**: in Business Suite, the dashboard's bell tells about your quotations that are about
  to expire, and the top bar shows the bell and the administrators' messages.
- **Expected income in the cash flow forecast**: in Business Suite, Cashflow Planner shows the sent and
  accepted quotations as income on their expected payment dates, linked back to the quotation. Without the suite, an
  administrator [downloads a file](#the-data-as-a-file) for it.
- **Accessible**: keyboard-operable, labelled fields, errors linked to their fields, statuses shown with text and
  symbols as well as colour, and a responsive layout down to phone width.

## Screenshots

| | |
| --- | --- |
| ![Dashboard](docs/screenshots/dashboard.png) | ![Quotation list](docs/screenshots/quotes.png) |
| **Dashboard**: status counts, open and won value, quotations that need attention. | **Quotations**: search and filter by status, with totals and margins. |
| ![Pricing scenarios](docs/screenshots/scenarios.png) | ![PDF quotation](docs/screenshots/pdf.png) |
| **Scenarios**: compare cost and price changes with the current quotation. | **PDF**: a branded A4 quotation ([sample](docs/sample-quotation.pdf)). |
| ![Finnish quotation editor](docs/screenshots/quote-editor-fi.png) | ![Company settings](docs/screenshots/settings.png) |
| **In Finnish**: the whole interface, numbers and dates. | **Settings**: company details, branding, VAT rates and pricing defaults. |
| ![Customers](docs/screenshots/customers.png) | ![Editor on a phone](docs/screenshots/mobile-editor.png) |
| **Customers** with their preferred quotation language. | **Responsive** layout on a phone. |
| ![Preview of a cost import](docs/screenshots/cost-import.png) | ![Making a project of an accepted quotation, with the choice to open it in Timesheet too](docs/screenshots/project-draft.png) |
| **Import costs**: what every cost of a file does to the draft, before anything is saved. | **Make a project** of an accepted quotation in Project Management, and in Timesheet too if you choose so. |
| ![Choosing the rows of an accepted quotation for an invoice draft](docs/screenshots/invoice-draft.png) | ![A draft from a file, with fields for correcting it and a note that it has no prices](docs/screenshots/quotation-draft.png) |
| **Make an invoice draft** in Invoicing of the rows you choose. | **Open a draft file** of AI Workflow Toolkit: check the work and the quantities, and give the prices yourself. |

## Quick start

### Docker (recommended)

```bash
git clone https://github.com/JSP-IT/quotation-calculator.git
cd quotation-calculator
docker compose up -d --build
```

Open <http://localhost:8080> and create the first administrator account on the setup page. Data is kept in the
`quotation-data` volume. The container runs as a non-root user and has a health check.

To try the application with sample data, set `QuotationCalculator__SeedDemoData: "true"` in `docker-compose.yml`
before the first start (see [Sample data](#sample-data)).

Ready-made images for `linux/amd64` and `linux/arm64` are published with each release as
`ghcr.io/jsp-it/quotation-calculator:<version>` (for example `0.15.0`, or `0.15` for the latest 0.15 release).

### From a release

Requires the [ASP.NET Core Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0), 10.0.16 or later for the
latest security fixes.

1. Download `quotation-calculator-v0.15.0.tar.gz` (or `.zip`) from the
   [releases page](https://github.com/JSP-IT/quotation-calculator/releases) and check it against `SHA256SUMS`.
2. Extract it and start the application:

   ```bash
   cd quotation-calculator-v0.15.0
   ASPNETCORE_URLS=http://127.0.0.1:8080 dotnet QuotationCalculator.Web.dll
   ```

The database is created in `App_Data` next to the application unless you set `QuotationCalculator__DataDirectory`.

### From source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet run --project src/QuotationCalculator.Web --launch-profile http
```

The development profile (<http://localhost:5221>) seeds the sample data into an empty database.

### Sample data

With `SeedDemoData` enabled, an empty database gets an example company, VAT rates, three customers and three
quotations: a sent quotation with two scenarios, an accepted one with a fixed discount, and a draft below the
minimum margin. `QuotationCalculator__DemoDataLanguage` chooses the language: with `en` (the default) the company
details, the VAT rate names and the sent quotation, for an English-speaking customer, are in English; with `fi` the
same data is in Finnish, and the sent quotation is for a Finnish customer. The other two quotations are Finnish in
both. The sample data offered on the first-run setup page follows the default language chosen there.

| Account | Password | Role |
| --- | --- | --- |
| `admin@example.com` | `admin-demo-2026` | Administrator |
| `user@example.com` | `user-demo-2026` | User |

The sample VAT rates are examples only. **Never use the demo accounts in production.**

This sample data is not marked and stays like any other data. The
[Business Suite](#single-sign-on-and-business-suite) has its own demo data, which an administrator can add
to a running installation and remove again.

## Usage

1. **Settings** (administrator): enter the company details, upload a logo, pick the accent colour, and add the VAT
   rates you use, marking one as the default. Set the currency, the quotation number prefix, the validity period,
   the default markup and the minimum and target margins.
2. **Customers**: add the customers, each with the language their quotations should be in. In Business
   Suite, **Find in another app** fills in a new customer from Customer Management or Contract Reminder.
3. **New quotation**: choose the customer, add rows and enter each row's cost and pricing. Totals, VAT and the
   margin update as you type; invalid values are highlighted with an explanation. In Business Suite,
   **Add from price list** adds rows from the price lists of Price List Builder. In a saved draft, **Import costs** reads
   the unit and hourly costs that you exported from Expense Calculator, and shows what they change before you confirm.
   **Open a draft file** on the page of quotations starts a quotation from a draft that you saved in AI Workflow Toolkit.
4. **Scenarios**: add scenarios to see how cost increases, price changes or a different discount would affect the
   total and the margin.
5. **Save** and **download the PDF**, or **duplicate** the quotation as the basis for a new one. Update the status
   when the customer answers.
6. **Settings → Download the data** (administrator): saves the customers and quotations as [a file](#the-data-as-a-file), for
   example for planning the cash flow.

Numbers can be typed with a comma or a dot as the decimal separator.

## Operating Modes and Deployment Options

Quotation Calculator works on its own: it needs no other JSP-IT application, no single sign-on and no service on the
internet. By default it runs as a server with its own user accounts.

| Mode | Support | In this app |
| --- | --- | --- |
| Standalone | Supported | The default. Customers, quotations, pricing and the PDF are all in this one application. |
| Server | Supported | The only way it runs. Everyone who makes quotations shares the same customers and quotations. |
| Local | Not supported | Quotations are never kept in the browser. On one's own computer it still runs as a server. |
| Offline | Not supported | The editor needs a live connection to the server, which calculates the prices. |
| Isolated | Supported | `ISOLATED_MODE=true`: no connection leaves the application. Single sign-on and the suite features are off; pricing, customers, the imports of costs and drafts from a file and the PDF work as usual. |
| Headless | Not supported | There is no command-line tool; a quotation is made in the browser. |
| Suite-integrated | Supported | Single sign-on, the dashboard's views and bell, products from price lists, contract, project and invoice drafts, shared customers and expected income. |

| | |
| --- | --- |
| Needs a server | Yes: a container, or the ASP.NET Core Runtime 10 on Linux, Windows or macOS |
| Internet | Not needed to run; only for downloading the application, or when you set a provider that is there |
| Local network | Browsers must reach the server; the server must reach the provider and other applications only when they are set |
| Sign-in | Own accounts with a password, [single sign-on](#single-sign-on-and-business-suite), or both |
| Where the data is | SQLite file `quotations.db` in the data directory (`/data` in the `quotation-data` volume). Other databases are not supported |
| Data this app owns | Quotations with their rows and scenarios, customers, company details, VAT rates and pricing defaults |
| Synchronization | None. Products and customers are copied once; a draft can tell that a price has changed since |
| Backup and restore | [Archive the data directory](#backup-and-restore) |

### When something is not available

| Away | What happens |
| --- | --- |
| The application's server | Nobody can use the application: the server draws the pages. A browser that loses the connection says so and tries to connect again; what was typed but not saved can be lost. |
| The single sign-on provider | Nobody can start a new single sign-on session. Sessions that are open go on, and password sign-in works unless `AUTH_LOCAL_LOGIN=false`. |
| The suite's dashboard | No bell and no administrators' messages, and the link to the dashboard does not open. Everything else works. |
| Price List Builder | No products can be added from it, and price changes are not checked. Rows are typed by hand; earlier rows keep their prices. |
| Contract Reminder | No contract draft is made and no customer is found there. The quotation stays accepted, and the button can be pressed again later. |
| Customer Management | No customer is found there and details cannot be compared. The other apps of `SUITE_DIRECTORY_URL` are still searched, and saved customers stay as they are. |
| Project Management, Invoicing | No project or invoice draft is made. Nothing is lost, and trying again never makes a second one. |
| Cashflow Planner | Nothing changes here: it only reads. |

### Examples

**Alone, for one company.** `docker compose up -d --build`, create the administrator and fill in the company details.
Quotations go to customers as PDF files that you send yourself, so no mail server is needed.

**In Business Suite.** The suite's Compose file sets everything. With your own provider and Price List Builder,
put the settings in a `docker-compose.override.yml` next to `docker-compose.yml`, which Docker Compose reads by itself:

```yaml
services:
  quotation-calculator:
    environment:
      PUBLIC_URL: https://quotes.example.com
      OIDC_ISSUER: https://auth.example.com/realms/jsp-suite
      OIDC_CLIENT_SECRET: ${OIDC_CLIENT_SECRET}
      SUITE_CATALOG_URL: http://pricelists:8080
```

**Isolated: no connections out, also when settings are left behind.**

```bash
ISOLATED_MODE=true docker compose up -d
```


The log names the settings that are ignored, never their values. Administrators see the badge *Isolated* on every page
and the reason in the settings. People sign in with the application's own passwords, also when
`AUTH_LOCAL_LOGIN=false`. If everybody has used single sign-on and no administrator has a password, the sign-in page
leads to the setup page, which asks for a code from the server's log (`docker compose logs`). Give the administrator's
email address there: the person gets a password, keeps their data, and can give the others a password under **Users**.
The code changes at every start, and the page closes when an administrator can sign in.

**Limitations.** One company per installation, with SQLite only. The application sends no email. Isolated mode is about
the server's own connections: a person can still open a link that leads elsewhere. How the modes work in the whole
suite: [Operating modes](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/operating-modes.md).

## Integrations with other JSP-IT applications

Every integration is optional, and Quotation Calculator works fully without them.

| Application | Integration | Data exchanged | Requirements |
| --- | --- | --- | --- |
| [Price List Builder](https://github.com/JSP-IT/price-list-builder) | [Products for the rows of a quotation](#products-from-price-lists) | In: products, units and prices. Out: only the search words and the ids of the products to check | Single sign-on and `SUITE_CATALOG_URL` here |
| [Contract Reminder](https://github.com/JSP-IT/contract-reminder) | [Makes a contract draft from an accepted quotation](#contracts-from-accepted-quotations) | Out: the title, number, customer, dates, total without VAT and a link. In: the draft's link | Single sign-on and `SUITE_CONTRACT_URL` here |
| [Project Management](https://github.com/JSP-IT/project-management) | [Makes a project from an accepted quotation](#projects-and-invoices-from-accepted-quotations) | Out: the name, customer, dates, total without VAT, chosen rows as tasks and a link. In: the project's link | Single sign-on and `SUITE_PROJECT_DRAFT_URL` here |
| [Timesheet](https://github.com/JSP-IT/timesheet) | [Opens a made project there too](#projects-and-invoices-from-accepted-quotations), for recording hours | Out: the project's id, code and name, and the customer's name, business ID and record. In: the link of the project there | Single sign-on, and `SUITE_TIME_PROJECT_URL` here. A version of Timesheet that has the endpoint |
| [Invoicing](https://github.com/JSP-IT/invoicing) | [Makes an invoice draft of the chosen rows](#projects-and-invoices-from-accepted-quotations) | Out: the customer, the rows with their selling prices, discounts and VAT, and a link. In: the draft's link | Single sign-on and `SUITE_INVOICE_DRAFT_URL` here |
| [Customer Management](https://github.com/JSP-IT/customer-management), Contract Reminder | [Finds a new customer's details](#customers-from-other-apps) and compares a saved one with them | In: the name, business id, contact person, email, phone and addresses. Out: the search words, or the id of the customer | Single sign-on and `SUITE_DIRECTORY_URL` here |
| Customer Management | Shows the quotations of a customer | Out: the number, title, status and date of the quotations. No amounts | Single sign-on here; `SUITE_CUSTOMER_RECORDS_URLS` in Customer Management |
| Contract Reminder, [Timesheet](https://github.com/JSP-IT/timesheet) | Find a customer of this application | Out: the same details of the customers here | Single sign-on here; `SUITE_DIRECTORY_URL` in the other app |
| [Cashflow Planner](https://github.com/JSP-IT/cashflow-planner) | [Expected income in the forecast](#expected-income-in-cashflow-planner) | Out: sent and accepted quotations with their amounts and dates | Single sign-on here; `SUITE_CASHFLOW_URLS` in Cashflow Planner |
| Cashflow Planner | Accepted and sent quotations as planned income, from [a file](#the-data-as-a-file) | Out: a file that an administrator downloads here and opens there. It has all the data, also costs and margins | None: no connection, no suite and no setting |
| [Business Calendar](https://github.com/JSP-IT/business-calendar), [Meeting Minutes](https://github.com/JSP-IT/meeting-minutes) | Show when quotations expire | Out: the last days of validity of sent quotations | Single sign-on here; `SUITE_AGENDA_URLS` in the other app |
| [Dashboard of the suite](https://github.com/JSP-IT/jsp-business-suite) | Summary, "Today", bell, example data, moving to another installation | Out: numbers, events and notifications of quotations, and an administrator's export. In: example data and an import | Single sign-on and `PUBLIC_URL` here |
| Dashboard of the suite | [Bell and administrators' messages](#notifications-and-messages-in-the-suite) in the top bar | In: the number of unread notifications and the messages. Out: a dismissed message | Single sign-on and `SUITE_URL` here |
| [Expense Calculator](https://github.com/JSP-IT/expense-calculator) | Unit costs and hourly costs for the rows of a draft quotation | In: a [file](docs/unit-cost-file.md) that a person exports there and imports here: the name, unit, cost, VAT and calculation of each cost. Out: nothing | None: no connection, no suite and no setting. A version of Expense Calculator that has *Unit costs* |
| [AI Workflow Toolkit](https://github.com/JSP-IT/ai-workflow-toolkit), outside Business Suite | The start of a quotation: the work and the quantities | In: a [file](docs/quotation-draft-file.md) that a person saves there and opens here: the title, the customer's name, a description, a deadline and the rows, never prices. Out: nothing | None: no connection, no suite and no setting. A version of AI Workflow Toolkit that saves the file |
| Customers, without any application | PDF in Finnish or English | Out: the quotation | None |

The connections to Customer Management, Project Management and Invoicing follow the
[integration contract](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/integration.md#customers-projects-and-invoices) and are off without their addresses.

- **From price list to contract.** You quote the renovation of a club room: the flooring and paint come from the price
  list in Price List Builder with their current prices, and the hours you type yourself. The customer accepts, and *Make a
  contract draft* takes the total and the customer to Contract Reminder, where you add the notice period.
- **A customer only once.** The housing company is already a partner in Contract Reminder. Find it when you add the
  customer, and the address and contact person are filled in. It is a copy: a later change there does not change it here.
- **From quotation to invoices.** The renovation is accepted. *Make a project* takes the working hours to Project Management
  as tasks. When the walls are painted, *Make an invoice draft* of those rows; the floor goes on the next invoice, and the
  form shows which rows have been sent already. A discount of the whole quotation is divided between the invoices.
- **What an hour costs.** In Expense Calculator you count that an installation hour costs €33.36: the salary, the van and
  the insurance divided by the hours you can invoice. Export it, choose *Import costs* in the draft, and the row has the
  cost. The price comes from your own markup, and the row shows how the cost was calculated. When the costs change, import a
  new file: the row that has the cost is suggested for updating.
- **From a customer's message to a quotation.** A bakery asks by email for a website. AI Workflow Toolkit makes a draft of the
  work, and a person checks it there and saves the file. Open it here, correct the hours, leave out what was misunderstood
  and choose the bakery. The quotation is a draft with the price 0 on every row, and it says so until you have priced them.
- **What is coming in.** Cashflow Planner shows the quotations that wait for an answer and those accepted as expected
  income. A quotation that has become a contract is left out, so that it is not counted twice. A quotation with invoices
  stays: Invoicing tells Cashflow Planner how much of it the invoices cover.

**Setting up.** [Single sign-on](#single-sign-on-and-business-suite) first, then the addresses in
[Configuration](#configuration). A feature without its address is hidden. In Business Suite all is set for you.

**Sign-in and roles.** Calls are made with the signed-in person's own access token, so each application applies the role
that the person has there. Callers need the role `user` or `admin` here.

**Who owns the data.** Quotations and customers belong to Quotation Calculator, products and list prices to Price List
Builder, and contracts and partners to Contract Reminder. Customer Management owns the customers where it is used, and
projects and invoices belong to their own applications. Unit costs belong to Expense Calculator. A copy keeps a link or id of where it came from. There is no
shared database and no two-way synchronization.

**When the other end is away or isolated.** Nothing is lost: see
[When something is not available](#when-something-is-not-available). Pressing *Make a contract draft* again gives the
same draft, never a second one, and the same holds for projects and invoices. When this application is isolated, the buttons for the other applications are hidden,
saved links and prices stay, and the other applications say that they cannot reach Quotation Calculator.

**Limitations.** A cost that changes in Expense Calculator is not noticed here before you import a new file. A price that changes in the price list never changes a quotation by itself, and the signed contract, the progress
of a project and the payment of an invoice are not reported back here. Which rows have been invoiced is only what was sent
from here; Invoicing checks it when a draft is made. Who uses whom in the whole suite: [App connections](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/app-connections.md).

## Calculation rules

All figures use exact decimal arithmetic and are rounded to the currency's minor unit (cents for EUR) at fixed
steps, with halves rounded away from zero:

```
unit price (markup)  = round(unit cost × (1 + markup % / 100))
unit price (margin)  = round(unit cost / (1 − margin % / 100))
row gross            = round(unit price × quantity)
row net              = row gross − round(row gross × row discount % / 100)
total excl. VAT      = Σ row net − quotation discount
VAT                  = Σ over rates of round(taxable amount at the rate × rate / 100)
total incl. VAT      = total excl. VAT + VAT
cost                 = Σ round(unit cost × quantity)
profit               = total excl. VAT − cost
margin %             = profit / total excl. VAT × 100
markup %             = profit / cost × 100
```

A 25 % markup is a 20 % margin: markup is measured against the cost, margin against the price.

**Example:** a row with a unit cost of 38.90 and a 35 % markup has a unit price of 52.515 → **52.52**, and 24 units
make 1 260.48. The sample "Meeting room renovation" quotation has a subtotal of 5 548.55, a 5 % discount of 277.43,
a total of **5 271.12 excl. VAT**, VAT 25.5 % of 1 344.14 and a total of **6 615.26 incl. VAT**, with a 20.4 %
margin.

See **[docs/calculations.md](docs/calculations.md)** for every rule, the discount allocation, scenarios,
validation limits and more worked examples.

## Configuration

Settings are read from `appsettings.json` and environment variables (`QuotationCalculator__<Name>`).

| Setting | Default | Description |
| --- | --- | --- |
| `QuotationCalculator__DataDirectory` | `App_Data` (`/data` in Docker) | Folder for the SQLite database `quotations.db` and the cookie encryption keys. |
| `QuotationCalculator__SeedDemoData` | `false` | Fill an empty database with sample users, customers and quotations. For evaluation only. |
| `QuotationCalculator__DemoDataLanguage` | `en` | Language of that sample data: `en` or `fi`. See [Sample data](#sample-data). |
| `QuotationCalculator__SecureCookies` | `false` | Send cookies over HTTPS only. Set to `true` in production behind TLS. |
| `QuotationCalculator__ForwardedHeaders` | `false` | Trust `X-Forwarded-For` and `X-Forwarded-Proto` from a reverse proxy. Enable only behind a proxy that sets them. |
| `ASPNETCORE_URLS` | `http://+:8080` in Docker | Address and port to listen on. |
| `PUBLIC_URL` | – | The address people use, for example `https://quotes.example.com`. Needed with `OIDC_ISSUER`: the sign-in redirect address and the summary links are built from it. |
| `ISOLATED_MODE` | `false` | `true`: the application opens no outbound connections at all, whatever the other settings say (single sign-on and the suite features are off). Any other value than `true` or `false` stops the start. See [Operating Modes](#operating-modes-and-deployment-options). |
| `OIDC_ISSUER` | – | Single sign-on provider, for example `https://auth.example.com/realms/jsp-suite`. Turns single sign-on on; needs `PUBLIC_URL`. See [Single sign-on](#single-sign-on-and-business-suite). |
| `OIDC_CLIENT_ID` | `quotation-calculator` | The application's client id at the provider. |
| `OIDC_CLIENT_SECRET` | – | The client secret (or `OIDC_CLIENT_SECRET_FILE`, a file that holds it). |
| `OIDC_PROVIDER_NAME` | – | Name on the sign-in button, for example `Business Suite`. |
| `AUTH_LOCAL_LOGIN` | `true` | `false` turns off password sign-in, the setup page and user and password management when single sign-on is on. |
| `SUITE_URL` | – | Address of the Business Suite dashboard, linked first in the header at every screen width. With single sign-on, the header also gets the suite bar; see [Notifications and messages in the suite](#notifications-and-messages-in-the-suite). |
| `SUITE_INTERNAL_URL` | (`SUITE_URL`) | The dashboard's internal address for the suite bar's calls from the server, for example `http://portal:8080`. |
| `SUITE_CATALOG_URL` | – | Internal base URL of Price List Builder, for example `http://pricelists:8080`. With single sign-on on, the quotation editor offers **Add from price list**. Empty: no button. See [Products from price lists](#products-from-price-lists). |
| `SUITE_CONTRACT_URL` | – | Internal base URL of Contract Reminder, for example `http://contracts:8080`. With single sign-on on, an accepted quotation offers **Make a contract draft**. Empty: no button. See [Contracts from accepted quotations](#contracts-from-accepted-quotations). |
| `SUITE_PROJECT_DRAFT_URL` | – | Internal base URL of Project Management, for example `http://projects:8080`. With single sign-on on, an accepted quotation offers **Make a project**. Empty: no button. See [Projects and invoices](#projects-and-invoices-from-accepted-quotations). |
| `SUITE_TIME_PROJECT_URL` | – | Internal base URL of Timesheet, for example `http://timesheet:8080`. With single sign-on on, a project that was made of a quotation can be opened in Timesheet too. Empty: not offered. See [Projects and invoices](#projects-and-invoices-from-accepted-quotations). |
| `SUITE_INVOICE_DRAFT_URL` | – | Internal base URL of Invoicing, for example `http://invoices:8080`. With single sign-on on, an accepted quotation offers **Make an invoice draft**. Empty: no button. See [Projects and invoices](#projects-and-invoices-from-accepted-quotations). |
| `SUITE_DIRECTORY_URL` | – | Internal base URLs of the apps whose directories the customer form searches, separated by commas (at most 10), for example `http://customers:8080,http://contracts:8080`. The results are shown in this order. With single sign-on on, a new customer offers **Find in another app**. Empty: no search. See [Customers from other apps](#customers-from-other-apps). |

Company details, branding, VAT rates, currency and pricing defaults are set in the application under **Settings**.

## Roles and permissions

| | User | Administrator |
| --- | :---: | :---: |
| View the dashboard, quotations and customers | ✓ | ✓ |
| Create, edit, duplicate and delete quotations; download PDFs | ✓ | ✓ |
| Import costs and make a quotation from a draft file | ✓ | ✓ |
| Add rows from Price List Builder's price lists (with `SUITE_CATALOG_URL`) | ✓ | ✓ |
| Make a contract draft of an accepted quotation in Contract Reminder (with `SUITE_CONTRACT_URL`) | ✓ | ✓ |
| Make a project or an invoice draft of an accepted quotation (with `SUITE_PROJECT_DRAFT_URL`, `SUITE_INVOICE_DRAFT_URL`) | ✓ | ✓ |
| Open a made project in Timesheet (with `SUITE_TIME_PROJECT_URL`, and as an administrator of Timesheet) | ✓ | ✓ |
| Create, edit and delete customers | ✓ | ✓ |
| Fill in a new customer from another app's directory, and compare a saved one with it (with `SUITE_DIRECTORY_URL`) | ✓ | ✓ |
| Company details, branding, VAT rates and pricing defaults | | ✓ |
| Manage users and roles | | ✓ |

The quotation tool is shared: every signed-in user sees every quotation, including costs and margins. There is
always at least one active administrator (with single sign-on, the provider decides the roles; see below).

## Single sign-on and Business Suite

The application can sign people in through an OpenID Connect provider such as Keycloak, Microsoft Entra ID or any
other standard provider. In [Business Suite](https://github.com/JSP-IT/jsp-business-suite) this is set up for
you: one sign-in for all the suite's apps, the suite dashboard shows the application's numbers and the day's
quotations, the suite's calendars show the quotations' deadlines, the quotation editor takes products from
the price lists of Price List Builder and tells when their prices change, an accepted quotation becomes a contract
draft in Contract Reminder, customers and Contract Reminder's partners fill in each other, and Cashflow Planner
forecasts the quotations' expected income.

Register the application at the provider as a confidential client with:

- redirect URI `PUBLIC_URL/auth/oidc/callback`, post-logout redirect URI `PUBLIC_URL/`;
- PKCE (`S256`) and the scopes `openid profile email`;
- the person's roles for the client in the claim `resource_access.<client id>.roles` (Keycloak's client roles):
  `user` or `admin`. With several roles the most privileged one counts.

Then set `OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET` and `PUBLIC_URL` (see
[Configuration](#configuration)). The sign-in page gets a single sign-on button. A provider on plain `http` (a
local test suite, for example) works only when `OIDC_ISSUER` itself starts with `http://`.

- **People and roles.** At each sign-in the application finds the person's user by the provider's subject, or links
  an existing user with the same email address if the provider has verified it, or creates a new user. The name,
  email address and role come from the provider at every sign-in, and a role set by an administrator in the
  application is replaced at the next sign-in. A person without either role gets no access. A user deactivated in
  the application stays out.
- **Single sign-on only.** With `AUTH_LOCAL_LOGIN=false` there is no password sign-in and no first-run setup page:
  people, passwords and roles are managed at the provider. The first person with the `admin` role administers the
  application. The sign-in page goes straight to the provider, so a person who is already signed in there gets in
  without a click. The page stays, with its button, after signing out, when it shows a message, and when it already
  went to the provider within the last minute.
- **Signing out** also ends the session at the provider, which returns to the application: its sign-in page says
  that you have signed out.
- **Signing out elsewhere** ends the application's session too: OpenID Connect Back-Channel Logout. Set the client's
  back-channel logout URL at the provider to `/auth/oidc/backchannel-logout` at an address of the application that the
  provider reaches, for example `http://quotes:8080/auth/oidc/backchannel-logout`, and have the session id (`sid`) sent
  with it. When the person signs out, or an administrator ends their session at the provider, the application refuses the
  cookies of that session at once, and a page that is open ends within a minute. Other browsers and password sessions go
  on. The application remembers an ended session for at least 30 days and at least as long as its cookies live. If it does not answer
  when the provider calls, its session lasts until it expires. Without single sign-on the address answers 404.
- **Suite summary.** `GET /api/suite/summary` answers the suite dashboard with the numbers of draft quotations,
  sent quotations awaiting an answer, quotations expiring within 7 days and quotations accepted this month, each
  linked to the filtered quotation list. It accepts only the provider's access tokens whose audience includes the
  application's client.
- **Suite feed.** `GET /api/suite/feed?date=YYYY-MM-DD&tz=Europe/Helsinki` answers the suite dashboard's "Today"
  feed with the sent quotations whose validity ends on the day, as all-day items linked to the quotation, and, as
  activity, the quotations sent, accepted or rejected during the day. Every user sees every quotation, so the feed
  is the same for both roles. The time of a status change is stored from version 0.4.0 on; quotations saved before
  have none and show no activity. Without `date` and `tz` the day is today in the server's time zone. The tokens,
  roles and errors are as for the summary, and a bad `date` or `tz` gives 400.
- **Suite agenda.** `GET /api/suite/agenda?from=YYYY-MM-DD&to=YYYY-MM-DD&tz=Europe/Helsinki` answers the suite's
  calendars with the feed's agenda items for every day of the range: the sent quotations whose validity ends on
  the day, with the same ids as in the feed. `from` and `to` are required and the range is at most 92 days; `tz`
  is optional. A quotation without an answer stays on its day after it has expired. The tones follow the views of
  the quotation list and the numbers: `danger` is *Sent, expired*, and `warning` is the quotations expiring within
  7 days. `mine` is `true` for the quotations that the person made. The quotations are the same with and without
  `scope=all`, which the dashboard's "Today" uses; with it the title of an expired one says that it expired
  without an answer. An unknown `scope` is ignored. At most 500 items, sorted by time. The access rules are those
  of the feed, and a bad range or `tz` gives 400.
- **Suite directory.** `GET /api/suite/directory?q=<text>&limit=20` answers another app of the suite, such as
  Contract Reminder, with the customers whose name, business ID, contact person or email contains the text (in any
  case), sorted by name: `id` (`customer:<id>`), `name`, `businessId`, `contactPerson`, `email`, `phone`, `address`
  and `url` (`PUBLIC_URL/customers?edit=<id>`, which opens the customer), and `billingAddress` when the customer has one.
  `ids=customer:1,customer:2` (at most 50) gives those customers instead of a search. The answer also has the application's
  `name` in the language of `Accept-Language`. `q` is at most 100 characters and `limit` 1 to 50 (20 by default);
  otherwise 400 with `error` and `message`. Read only; every user sees every customer, so both roles get the same
  answer, demo customers included. The tokens and errors are as for the summary.
- **Quotations of a customer.** `GET /api/suite/customer-records?customer=customer:12&businessId=1234567-8&refs=quotation-calculator/customer:3&limit=20`
  answers Customer Management with the quotations of one of its customers, newest first: `id` (`quote:<id>`), `kind`
  (`quotation`), `title`, `status`, `statusText` in the language of `Accept-Language`, `date` (the issue date) and `url`, and `total`, the
  number of them all. No amounts. `customer` is the id in Customer Management and required. A quotation belongs to the
  customer when its customer here was copied from there with that id, or has the same business ID (compared without spaces
  and case); the same name is not enough. `refs` tells the other records that Customer Management knows to be the same
  customer, as `<app>/<id>` separated by commas, at most 50: a quotation belongs to the customer also when its customer is this app's
  customer of that id, or was copied from that record of another app. That is how the quotations of a customer that was
  imported from here are found without a business ID. Every user sees every quotation, so both roles get the same answer. The tokens and errors are as for
  the summary.
- **Suite demo data.** `GET /api/suite/demo` tells whether the suite's demo data is there (any role);
  `POST /api/suite/demo?tz=Europe/Helsinki` replaces it with a fresh set and `DELETE /api/suite/demo` removes it
  (`admin` only, otherwise 403). The demo is a fictitious renovation company's eight customers and twenty
  quotations, in the language of `Accept-Language`, dated relative to today: deadlines that have passed, end today
  and are coming, a quotation sent and one accepted earlier today, and history. Part of the quotations are the
  administrator's own; the rest belong to three demo colleagues, inactive users with `.invalid` addresses and
  without a password, who can never sign in or be linked by single sign-on. Every demo row is marked as demo in the
  database, and only marked rows are removed. Demo quotations have numbers of their own, such as `DEMO-Q-2026-0001`,
  so the real numbering neither counts them nor runs into them. A real quotation for a demo customer keeps its place
  without the customer; real data is never changed by adding the demo. The application sends no email, reminders or webhooks,
  so the demo data can never notify anyone; the suite's summary, feed and agenda show it like real data. See the
  suite's [integration contract](https://github.com/JSP-IT/jsp-business-suite/blob/main/docs/integration.md).

### Notifications and messages in the suite

With single sign-on and `SUITE_URL`, the application takes part in the suite dashboard's notifications (
Business Suite 0.11.0 or later):

- **Notifications endpoint.** `GET /api/suite/notifications?since=<RFC 3339 time>` tells the dashboard's bell what
  waits for the person: their own sent quotations whose validity ends within 7 days, from the start of that week (or
  from sending, if later) until the validity has ended. Each links to the quotation. `since` defaults to 30 days
  back, and a bad value gives 400; at most 100 items, newest first. Every user sees every quotation, but only the
  person who made a quotation is notified about it. The tokens and errors are as for the summary. The dashboard
  keeps what has been read or dismissed.
- **Suite bar.** The top bar shows a bell with the number of unread
  notifications; it opens the dashboard's notification panel. The administrators' messages appear as notices under
  the top bar, with *Read more* and *Dismiss*, which hides the message in every app. The application asks the
  dashboard from its server after the page has appeared (`SUITE_INTERNAL_URL`, or `SUITE_URL` without it), with the
  person's own access token, which stays on the server; the answer is kept for a minute and refreshed every five
  minutes while the page is open. When the dashboard is down, slow (3-second limit) or the session has no token (a
  password sign-in, or a session from before a restart), there is no bell and no notice, and everything else works
  as before.
- **One language.** The application is in the language the person has chosen in the suite. The dashboard's link
  (`/auth/oidc/login?next=...&lang=fi`) decides the first page, and a page opened in another way follows the `language`
  of the suite bar: it is kept in the browser's language cookie and the page is loaded again once, unless the person has
  already typed something (then the next page is in the new language). FI/EN in the top bar changes the language here
  at once and tells the dashboard (`PUT /api/suite-bar/language`, at most 3 seconds), so that the other apps follow; if
  that fails, the session keeps its own language.

### Expected income in Cashflow Planner

With single sign-on on, Cashflow Planner (in server mode, with this application's address in its
`SUITE_CASHFLOW_URLS`) shows the quotations as expected income in its forecast, each line linked back to the
quotation. Nothing needs to be set here, and nothing changes in the calculator's own pages.

- **Cash flow endpoint.** `GET /api/suite/cashflow?from=YYYY-MM-DD&to=YYYY-MM-DD` answers with one payment in
  (`direction` `in`) per quotation whose expected payment date is in the range, both days included: every sent
  quotation that has not expired (`status` `sent`) and every accepted one (`status` `accepted`). Drafts, rejected and
  expired quotations are left out, and so are quotations in another currency than the company's and quotations with
  a total of zero. `from` and `to` are required and at most 731 days apart; otherwise 400 `invalid_range` with
  `error` and `message`.
- **Quotations made into contracts.** A quotation from which a contract draft was made in Contract Reminder
  (*Create a contract draft*; the quotation shows the link to the contract) is left out, whatever its status: from
  then on Contract Reminder's own cash flow answer carries the payments, first the draft's and then the active
  contract's, so the income is not counted twice in Cashflow Planner. The other quotations keep their items and ids.
- **Quotations with projects and invoices.** They stay in the answer with their whole amount. Invoicing's own answer tells which part
  of `quote:<id>` is on its invoices, and Cashflow Planner takes that part off. A quotation is not made from
  a record of another app, so the answer has neither `origin` nor `covers`.
- **Each item.** `id` and `source` are `quote:<id>`, the same as long as the quotation exists (also after the suite's
  move to another installation). `amount` is the total including VAT and `vat` the VAT in it, both calculated from
  the quotation's rows and rounded to the cent (`"6615.26"`), also when a part of it has been invoiced; `currency` (the company's) is at the top. `title` is
  "Quotation Q-2026-0001 Meeting room renovation" in the language of `Accept-Language`, `counterparty` the customer
  (empty without one) and `url` `PUBLIC_URL/quotes/<id>`. `probability` is 100 for an accepted quotation and `null`
  for a sent one: the person sets its win probability in Cashflow Planner. At most 2000 items, sorted by date.
- **The expected payment date** is the acceptance day plus the payment term. An accepted quotation counts from the
  day it was accepted (its issue date if it was accepted before version 0.4.0), a sent one from the last day of its
  validity, the latest day the customer can accept it. The payment term is read from the quotation's terms ("Payment
  term 14 days net", "net 30", "Maksuehto 14 päivää netto", "14 pv netto" and so on); without one it is 14 days. See
  [the rule in full](docs/calculations.md#expected-income-for-cashflow-planner).
- **Access.** Every user sees every quotation with its amounts, so both roles get the same items; a person without a
  role gets 403. The tokens and errors are as for the summary, and the answer is never cached.

### Products from price lists

With `SUITE_CATALOG_URL` set to the internal address of Price List Builder (and single sign-on on), the rows of a
quotation get the button **Add from price list** / **Lisää hinnastosta**. Everyone who can edit quotations (both
roles) can use it.

- **Searching.** The search opens below the row buttons and lists the price lists' products at once; typing
  narrows them down after a short pause (name, description or code). Arrow keys choose, Enter adds a row, Esc
  closes; a click works too. Each product shows its price list, price, unit and VAT, and, for a price that
  includes VAT, the price excluding VAT that the row gets.
- **The row.** Choosing a product adds an ordinary row that you can edit like any other: the name (and the
  description when both fit in the row), the unit, quantity 1, a fixed unit price excluding VAT and the product's
  VAT rate (the default rate when the price list has none). A price that includes VAT is divided by 1 + VAT rate
  and rounded like every amount of the quotation, with exact decimals (see
  [calculation rules](docs/calculations.md#products-from-price-list-builder)). The purchase cost is not in the
  price list, so it starts at zero. A product in another currency is shown but cannot be added, and says why.
- **Price changes.** The row remembers the product and the price it took. When a draft quotation is opened, the
  editor asks Price List Builder for those products (`GET /api/suite/catalog?ids=<id>,<id>&limit=50`, after the page
  has opened, so it never waits for it) and tells on each row whose price has changed since: "The price in the price
  list has changed: now €45.00 excl. VAT, was €42.50 excl. VAT", with **Use the new price** / **Käytä uutta
  hintaa**, which gives the row the new price as adding the product anew would and keeps the rest of the row. A
  product that is no longer in the person's price lists says so. Nothing changes by itself, and sent, accepted and
  rejected quotations are never checked: they keep the prices they were offered with. With Price List Builder down
  the editor says that the prices were not checked and offers to try again; a Price List Builder before 0.6.0 cannot
  look products up by id, and then no hints are shown.
- **How it works.** The application's server calls Price List Builder's
  `GET /api/suite/catalog?q=<text>&limit=20` with the signed-in person's own access token, so Price List Builder
  shows only the price lists that the person may see there. No service accounts or shared secrets are needed; in
  Keycloak, the default `roles` client scope puts Price List Builder into the token's audience for people who have a
  role there.
- **Tokens.** At single sign-on the application keeps the person's access and refresh tokens in its server-side
  session store (in memory), tied to the session by a random id in the encrypted session cookie. They never reach
  the browser and are never logged. Before a call, a token that expires within 30 seconds is refreshed at the
  provider's token endpoint with the application's client id and secret, one refresh at a time per session. The
  tokens are discarded on sign-out, when the session ends or is invalidated, and when a refresh is refused.
- **When it cannot.** A session without tokens (one that started with a password, before version 0.5.0 or before
  the application restarted) or a failed refresh asks the person to sign in again, with a link that comes back to
  the quotation. A person without a role in Price List Builder, a Price List Builder version without the catalog,
  and a Price List Builder that does not answer within 5 seconds each get a note in the search. Nothing else in
  the editor is affected. Answers are checked before use: their shape, decimal prices and VAT rates, lengths and
  links.

### Contracts from accepted quotations

With `SUITE_CONTRACT_URL` set to the internal address of Contract Reminder (and single sign-on on), a saved,
accepted quotation gets the panel **Contract** / **Sopimus** next to its totals. Everyone who can edit quotations
(both roles) can use it; in Contract Reminder the person needs a role that may add contracts.

- **Making the draft.** Choose when the contract starts (today by default) and, for a fixed term, when it ends, and
  select **Make a contract draft** / **Tee sopimusluonnos**. Unsaved changes must be saved first: the draft is made
  of the saved quotation.
- **What goes with it.** The application's server calls Contract Reminder's `POST /api/suite/contract-drafts` with
  the signed-in person's own access token. The draft gets the quotation's title, its number as the reference, the
  dates, the total excluding VAT as a one-time value in the quotation's currency, and a link back to the quotation
  (`PUBLIC_URL/quotes/<id>`) with its id (`quote:<id>`). The customer becomes the partner (name, business ID, contact person, email, phone and
  address, and the app and id of the record that the customer was copied from, when they are known); Contract Reminder uses an existing partner with the same business ID or name. A quotation without a
  customer makes a draft without a partner. The person who made it owns the draft, which has no deadlines or
  reminders until someone checks its terms and activates it in Contract Reminder.
- **The link.** The quotation stores the contract's id and address in Contract Reminder and shows **Open the
  contract in Contract Reminder** (in a new tab) from then on, also if `SUITE_CONTRACT_URL` is later removed. Saving
  the quotation keeps the link; a duplicate is a new quotation without one.
- **Only once.** Every try sends the same `Idempotency-Key` (`quotation-calculator:quote:<id>:contract`), so trying
  again after a lost answer gives the same draft instead of a second one. If the details changed in between,
  Contract Reminder refuses with its own explanation, which the panel shows.
- **When it cannot.** A session without tokens asks the person to sign in again, with a link back to the quotation.
  A person without access in Contract Reminder, a Contract Reminder version without the endpoint and a Contract
  Reminder that does not answer within 5 seconds each get a clear note; nothing is stored or lost, and the
  quotation can be edited as before. Answers are checked before use: only an id and an http or https address are
  stored.

### Projects and invoices from accepted quotations

With `SUITE_PROJECT_DRAFT_URL` or `SUITE_INVOICE_DRAFT_URL` set (and single sign-on on), a saved, accepted quotation gets the
panels **Project** / **Projekti** and **Invoices** / **Laskut** next to its totals. Everyone who can edit quotations (both
roles) can use them; in the other application the person needs a role that may add projects or invoices.

- **Checking first.** **Make a project…** and **Make an invoice draft…** open a form that shows what is going to be sent. Nothing leaves
  before you confirm it there. Unsaved changes must be saved first, and if somebody else saves the quotation meanwhile, the
  form asks to reload it.
- **Never sent.** Unit costs, margins, markups, profit, scenarios and internal notes, and the notes of the customer.
- **The project** (`POST /api/suite/project-drafts`) gets a name (the quotation's title), the start and end that you choose,
  the customer, the total excluding VAT as its budget and the rows that you choose as its tasks; service and labour rows are
  chosen to begin with. A row whose unit is `h`, `hour`, `tunti` or the like gives the estimated hours. At most 100 tasks.
- **The project in Timesheet** (`POST /api/suite/time-projects`, with `SUITE_TIME_PROJECT_URL`). The form has **Open the project in
  Timesheet too**, which is not chosen to begin with. When you choose it, the project is made first and then opened in Timesheet with
  its name, code and link, so that hours can be recorded at once. Of the customer go the name, the business ID and the reference and
  link to its record. Only an administrator of Timesheet may open projects there. If this second step does not succeed, the project stays made and linked, the
  page tells what happened, and the project's row has a button for trying again later. Timesheet opens the same project only once. An
  administrator of Timesheet can also take the project from Project Management.
- **The invoice draft** (`POST /api/suite/invoice-drafts`) gets the customer with the billing address, the rows that you choose
  with their quantity, unit, selling price, discount and VAT rate, and the project if there is one. The rows' share of a
  discount of the whole quotation is a row of its own for each VAT rate, so invoices of a part each add up to
  the total of the quotation to the cent. Invoicing makes a draft only: check the quantities there, and issue it there. An invoice needs a
  customer. At most 200 rows.
- **Links.** The quotation stores the id and address of each record, and which rows were sent, and shows the links from then on, also
  if the setting is later removed. A quotation can have several projects and invoices. A duplicate has none.
- **Rows that have been sent** are marked and not chosen for the next invoice. A row keeps its own id
  when the quotation is edited, and a copied row is a new one. When Invoicing answers that a row is on an invoice already (409), the form tells which row
  and which invoice; choose other rows, or select **Make the draft anyway**, for example for the next instalment. A project
  that exists already (409) can be linked, or another made.
- **Only once.** A try that failed can be repeated: the same request has the same `Idempotency-Key`
  (`quotation-calculator:quote:<id>:invoice:<number>:<hash of the request>`) and gives the same draft.
- **When it cannot.** As with [contracts](#contracts-from-accepted-quotations): a clear note for a session without tokens, a person
  without access, a version without the endpoint and an application that does not answer within 5 seconds. A refusal shows the other
  application's own explanation; Invoicing takes euros only.

### Customers from other apps

With `SUITE_DIRECTORY_URL` set to the internal addresses of Customer Management, Contract Reminder or both (and single sign-on
on), the form of a new customer gets **Find in another app** / **Hae toisesta sovelluksesta**. Everyone who can add customers (both
roles) can use it; in the other app the person needs a role that sees its customers or partners.

- **Searching.** Type a name, business ID, contact person or email and select **Search**. The application's server
  calls the other apps' `GET /api/suite/directory?q=<text>&limit=20` at the same time with the signed-in person's own access token,
  so each app shows only what the person may see there. The results are by app in the order of the setting. An app that
  does not answer has a note of its own and does not hide the results of the others.
- **Filling in.** **Use these details** fills in the name, business ID, contact person, email, phone, address and billing
  address of the new customer. Check them and save: nothing is saved before. The customer remembers where the details came
  from and shows **Details copied from Contract Reminder:** with a link to the partner there (in a new tab). The
  copy is the customer's own: later changes in either app are not copied over by themselves.
- **Comparing later.** The customer also keeps the id of the record. **Compare with the current details** asks that app
  (`?ids=<id>`) and shows what is different; **Use these details** takes them to the form, and you save it. It also tells
  when the record has been archived, is not there any more, or has been merged into another, whose
  link the customer then gets. Customers copied by version 0.12.1 or earlier have no id, and so nothing to compare with.
- **The other way round.** Contract Reminder finds the customers here through the [suite directory](#single-sign-on-and-business-suite)
  endpoint, and its partner links back to the customer (`PUBLIC_URL/customers?edit=<id>`).
- **When it cannot.** A session without tokens asks the person to sign in again. A person without access to the
  other app, an app version without the directory, and an app that does not answer within 5 seconds each get a
  clear note, and the form can be filled in by hand as before. Answers are checked before use: their shape, lengths
  and links; text is shown as text.

### The data as a file

An administrator downloads all the data under **Settings → Download the data**. In Cashflow Planner, *Plan → From Quotation
Calculator* reads the file and makes expected income of the accepted quotations, and of the sent ones when you choose so.
It works without the suite and single sign-on, and in isolated mode.

The file (`quotation-calculator-YYYY-MM-DD.json`) is the same document as that of the
[export](#moving-to-another-suite-installation): all the customers and quotations with their costs, margins and internal
notes, the company details, the VAT rates, and the users' names and email addresses, but no passwords. Keep it where only those
who may see the costs can open it. It is not a [backup](#backup-and-restore): only the import of Business Suite reads it back.

### Moving to another suite installation

The suite can move all of an organization's data from one installation to another, for example from a hosted
suite to your own server, with one export and one import from its dashboard (see the
[suite's README](https://github.com/JSP-IT/jsp-business-suite#readme)). The suite gathers every app's export into one
package and feeds it to the apps of the new, empty installation.

- **Export.** `GET /api/suite/export` (`admin` only, otherwise 403) answers with the whole export document: format
  `quotation-calculator-suite-export`, version 1. Its `data` holds the company settings with the logo (base64 with
  its content type), the VAT rates, the customers and the quotations with their rows and scenarios, all with their
  original ids; `users` lists the real users (email, name, active) that the quotations refer to by `ref`, and
  `counts` the number of customers and quotations. Demo data, passwords, security stamps and single sign-on
  subjects are never exported; a real quotation's reference to a demo customer or demo user is left out, as when
  the demo data is removed. Amounts and percentages are decimal strings (`"25.5"`), enum values camelCase strings
  (`"fixedPrice"`), dates `YYYY-MM-DD` and times ISO 8601. The same data always gives the same document, apart from
  `exportedAt`.
- **Import.** `GET /api/suite/import` tells whether the calculator is empty (no customers or quotations of its
  own; settings, users and demo data do not count), what blocks the import, whether there is demo data and which
  formats it reads. `POST /api/suite/import` with `{"contract": 1, "exportId": "...", "document": {...}}` (up to
  64 MiB) checks the whole document first, as the application's own forms would, and then imports it in one
  transaction: it removes the demo data, replaces the company settings, logo and VAT rates, and adds the customers
  and quotations with their ids. A person is matched to the user with the same email address (in any case), or
  created without a password, with the `user` role and as active as before, to be linked at their first single
  sign-on. An application with data of its own answers 409 `not_empty`, a document of another format or a newer
  version 400 `unsupported_format`, and a document that is not valid 400 `invalid_document` with a detail; nothing
  is changed then. A quotation's link to its contract in Contract Reminder (`contractLink`: `ref`, `url`, `linkedAt`)
  is exported and imported with it, and so are a customer's link to the record its details were copied from
  (`source`: `app`, `title`, `url`) and a row's price list product (`catalogItem`: `id`, `price`, `vatIncluded`) and
  the source of an imported cost (`costSource`) and the draft file that a quotation was made from (`draftSource`: `app`, `id`). So are the id of a customer's source (`source.id`), the billing address
  (`billingAddress`), the rows' own ids (`rowRef`) and the links to projects and invoices (`links`: `app`, `ref`, `title`, `url`,
  `linkedAt`, `rows`). `quoteNumbers` has the highest number given for each `prefix` and `year`, so that the numbering goes on
  after the imported quotations and never gives a deleted one's number again. A document of an earlier version, without
  them, imports as before, and earlier versions leave the new fields unread.
  `urlRewrites` (`{"from": ..., "to": ...}`, the longest matching `from` first) move the addresses of contracts, projects, invoices and sources to the new installation; other addresses are not stored.

## Architecture

```
src/
  QuotationCalculator.Core/     Pricing engine, validation and scenarios (no dependencies)
  QuotationCalculator.Web/      Blazor Web App (interactive server rendering)
    Components/                 Pages, layout and shared components
    Services/                   Quotations, customers, settings, users
    Data/                       EF Core entities, DbContext, migrations, sample data
    Pdf/                        PDF quotation (PDFsharp/MigraDoc, embedded Lato font)
    Localization/               Finnish and English texts and number formatting
    Auth/                       Cookie sessions and session revalidation
    Suite/                      Single sign-on (OpenID Connect), the Business Suite endpoints, the session
                                tokens, the Price List Builder catalog client, the contract, project and invoice draft clients,
                                the directory client and the suite bar client
tests/
  QuotationCalculator.Core.Tests/   Calculation, rounding, validation and scenario tests
  QuotationCalculator.Web.Tests/    Services, components, PDF and HTTP integration tests
```

- **.NET 10**, ASP.NET Core Blazor with interactive server rendering; the sign-in, setup and error pages are static
  server-rendered forms.
- **SQLite** through EF Core, with migrations applied at start-up. Money is stored as exact decimal text.
- **PDFsharp/MigraDoc 6.2.4** (MIT) for PDFs, with the Lato font embedded so that the output is identical on every
  platform.
- The pricing engine is a pure library shared by the editor, the PDF, the dashboard and the tests.

## Security

- Single sign-on uses the authorization code flow with PKCE, `state` and `nonce`; ID tokens are checked for their
  signature, issuer, audience, expiry and nonce. The summary endpoint accepts only signed access tokens for the
  application's client. With single sign-on on, the session cookie is `SameSite=Lax`, because the session starts
  on the provider's cross-site redirect back to the application.
- With `SUITE_URL`, `SUITE_CATALOG_URL`, `SUITE_CONTRACT_URL`, `SUITE_PROJECT_DRAFT_URL`, `SUITE_TIME_PROJECT_URL`,
  `SUITE_INVOICE_DRAFT_URL` or `SUITE_DIRECTORY_URL`, the person's access and refresh tokens stay in the server's
  memory, refreshed and discarded as described in [Products from price lists](#products-from-price-lists); the
  session cookie holds only a random id for them. Calls to the other apps and the suite
  dashboard follow no redirects and their answers are validated; the suite bar's text is shown as text.
- Passwords are hashed with the ASP.NET Core Identity password hasher (PBKDF2). Accounts are locked for 15 minutes
  after five failed sign-ins, and sign-in and setup are rate-limited per IP address.
- Encrypted `HttpOnly`, `SameSite=Strict` session cookies (`SameSite=Lax` with single sign-on), invalidated within
  a minute when a user is disabled, their role changes or their password is reset.
- Roles are enforced on the server; anti-forgery tokens protect every form; a strict Content-Security-Policy allows
  no inline scripts or styles and no external resources.
- Every amount, quantity and percentage is validated on the server, and logos must be real PNG or JPEG images.
- The suite export holds all the company's data but no passwords, security stamps or single sign-on subjects; only
  administrators can export, download it as a file or import, and an import goes only into an empty application.
- The data directory is readable by the application user only. Nothing is sent to
  external services: the server calls only the single sign-on provider and the applications that you have set, and
  nothing at all in [isolated mode](#operating-modes-and-deployment-options).

See [SECURITY.md](SECURITY.md) for deployment recommendations and how to report a vulnerability.

## Backup and restore

All data is in the data directory: `quotations.db` (with its `-wal` and `-shm` files while the application runs)
and the `keys` folder.

```bash
# Docker: stop the application, archive the volume, start again
docker compose stop
docker run --rm -v quotation-calculator_quotation-data:/data -v "$PWD":/backup alpine \
  tar czf /backup/quotation-backup.tar.gz -C /data .
docker compose start
```

To restore, stop the application and extract the archive into the data directory. While the application is
running, `sqlite3 quotations.db ".backup backup.db"` takes a consistent copy of the database. If the `keys` folder
is lost, users only need to sign in again.

## Development

```bash
dotnet build
dotnet test --solution QuotationCalculator.slnx
dotnet run --project src/QuotationCalculator.Web --launch-profile http
```

- Tests use xUnit v3 on Microsoft.Testing.Platform, and bUnit for components; the integration tests run the whole
  application in memory with a temporary database.
- Database changes: `dotnet tool restore`, then
  `dotnet ef migrations add <Name> --project src/QuotationCalculator.Web --output-dir Data/Migrations`.
- Screenshots and the sample PDF: start two instances with the sample data and empty databases, one with
  `QuotationCalculator__DemoDataLanguage=fi` (its own `DataDirectory` and port), then run
  `npm install --no-save playwright-core pdfjs-dist && node scripts/screenshots.mjs <English URL> <Finnish URL>`.
  It takes the English screenshots into `docs/screenshots/` and the same views with the Finnish demo data into
  `docs/screenshots/fi/` with the same file names; with `pdfjs-dist` it also renders the PDF as `pdf.png` in both
  languages. It uses Microsoft Edge; set `BROWSER_CHANNEL=chrome` to use Chrome.
- Dependency licenses: `python3 scripts/check-licenses.py` after a restore (see
  [docs/dependency-licenses.md](docs/dependency-licenses.md)).

See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines.

## License

[MIT](LICENSE) © 2026 JSP-IT. The embedded Lato font is licensed under the
[SIL Open Font License 1.1](src/QuotationCalculator.Web/Fonts/OFL.txt). Third-party licenses are listed in
[docs/dependency-licenses.md](docs/dependency-licenses.md).
