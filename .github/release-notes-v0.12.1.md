Quotation Calculator 0.12.1 fixes an error that a new person could meet in Business Suite. If you use the app without the suite, you do not need this version.

## Fixed

- When a person opened the dashboard of Business Suite for the very first time, the dashboard could show an error for Quotation Calculator, because several requests tried to add the same new user at once. No data was lost, and the next load of the page worked.

## Upgrading

Pull the new image and restart the container, or replace the application. No new settings and no database changes. Business Suite 0.19 uses the image tag `:0.12`, so `docker compose pull && docker compose up -d` there brings this version.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.12.1.tar.gz` and `quotation-calculator-v0.12.1.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
