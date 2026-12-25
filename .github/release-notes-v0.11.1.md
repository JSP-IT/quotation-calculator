Quotation Calculator 0.11.1 shows the new apps of JSP-IT Business Suite by their names. Updating is worth it if you use the suite with JSP-StaffManager or JSP-Timesheet; otherwise it can wait.

## Changed

- The new apps of JSP-IT Business Suite are shown by their names, JSP-StaffManager and JSP-Timesheet, and not by their ids.

## Upgrading

Pull the new image and restart the container, or replace the application. No new settings and no database changes. JSP-IT Business Suite uses the image tag `:0.11`, so `docker compose pull && docker compose up -d` there brings this version.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.11.1.tar.gz` and `quotation-calculator-v0.11.1.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
