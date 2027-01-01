Quotation Calculator 0.13.0 fits Business Suite 0.20.0: an accepted quotation becomes a project and invoice drafts, and customers come from the common customer register. Without the suite it can now import costs from Expense Calculator.

## Added

- **Projects and invoices from accepted quotations** in Business Suite. *Make a project* sends the customer, the dates, the total and the rows that you choose as tasks to Project Management (`SUITE_PROJECT_DRAFT_URL`). *Make an invoice draft* sends the rows that you choose to Invoicing (`SUITE_INVOICE_DRAFT_URL`), with their share of the quotation's discount. Both show first what is sent, and costs, margins and internal notes never are. The quotation links to what was made and marks the rows that have been sent. Trying again after a failure never makes a second one.
- **Customers from several apps.** `SUITE_DIRECTORY_URL` takes several addresses separated by commas, such as Customer Management and Contract Reminder. The results are shown by app, and one that does not answer does not hide the others.
- **Compare a customer with its source.** A customer that was filled in from another app keeps the id of the record there. *Compare with the current details* shows what has changed, and you decide whether to take it. It also tells when the record has been archived or merged into another.
- A customer has a **billing address**, when invoices go to another address.
- Customer Management can show the quotations of a customer (`GET /api/suite/customer-records`), without amounts. The quotations of a customer that was imported there from this app are found also without a business ID. The directory endpoint gives customers also by their ids.
- A contract draft tells Contract Reminder the id of the quotation and of the customer's record. The payments of the contract can then be told apart from those of the quotation in the forecast.
- Drafts of contracts, projects and invoices tell the customer's record also when the customer was typed in this app. Customer Management then shows them for a customer that was imported there from here, also without a business ID.
- The suite export and import keep the new details. Documents of earlier versions import as before.
- **Import costs from Expense Calculator.** A saved draft has the button *Import costs*. It reads a file of unit costs and hourly costs and shows, before anything changes, each cost with its unit, VAT and calculation, and the selling price that it leads to. Add a cost as a new row or update the cost of a row that you choose. The cost goes to the cost of the row; the price still comes from the markup, margin or fixed price. A cost that the quotation already has is left out unless you ask for a second row, and a row remembers where its cost came from. The file is described in [docs/unit-cost-file.md](https://github.com/JSP-IT/quotation-calculator/blob/v0.13.0/docs/unit-cost-file.md).
- The suite export and import keep the source of an imported cost (`costSource`).

## Changed

- The example customers of Business Suite have the same invented business IDs as in Customer Management, which then finds their quotations.

## Upgrading

Take a backup first, as before every update. Then pull the new image and restart the container, or replace the application. The database is updated by itself at the start. The new settings are optional; without them nothing changes.

Business Suite 0.20.0 uses this version. Update there the whole suite as its README tells; an older suite stays with version 0.12.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.13.0.tar.gz` and `quotation-calculator-v0.13.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
