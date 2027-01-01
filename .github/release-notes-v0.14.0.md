Quotation Calculator 0.14.0 can open a project in Timesheet at the same time as in Project Management, gives its data as a file for Cashflow Planner, and never gives the same quotation number twice.

## Added

- **Open a made project in Timesheet too.** With `SUITE_TIME_PROJECT_URL`, the form for making a project has a choice that opens the project also in Timesheet, so that hours can be recorded at once. It needs the rights of an administrator there. If it does not succeed, the project is still made and linked, and it can be opened later from its row. The links are in the export and the import, and documents of earlier versions import as before.
- **Download the data as a file.** An administrator has a button for it in the settings. The file has all the customers and quotations, also their costs and margins, and *From Quotation Calculator* in Cashflow Planner reads it. It is the same document as that of the suite's export, and it works also without single sign-on.

## Fixed

- **A quotation number is given only once.** After the newest quotation had been deleted, the next one got its number, although the customer may have had the deleted one and an invoice may have had the number as its reference. The highest number of each prefix and year is now remembered. Upgrading takes it from the quotations that are there. It is also in the suite's export and import, as a field that earlier versions leave unread; documents without it import as before.
- Texts that count something are right also for one: *Make a draft of 1 row*, *1 accepted quotation*.

## Upgrading

Take a backup first, as before every update. Then pull the new image and restart the container, or replace the application. The database is updated by itself at the start. The new setting `SUITE_TIME_PROJECT_URL` is optional; without it nothing changes.

Business Suite 0.21.0 uses this version. Update there the whole suite as its README tells; an older suite stays with version 0.13.



See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.
