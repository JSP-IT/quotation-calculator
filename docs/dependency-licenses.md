# Dependency licenses

Quotation Calculator is released under the [MIT License](../LICENSE). Its dependencies were reviewed for
compatibility with MIT before the first release. CI enforces the review: `scripts/check-licenses.py` fails if a
package that ships with the web application has a license outside the allow-list (MIT, Apache-2.0, BSD, MS-PL,
Zlib, ISC, PostgreSQL, Unlicense, 0BSD).

## Shipped with the application

| Component | Version | License | Purpose |
| --- | --- | --- | --- |
| .NET / ASP.NET Core runtime | 10.0 | MIT | Platform (runtime, Blazor, data protection, password hashing) |
| Microsoft.EntityFrameworkCore.Sqlite (and EF Core packages) | 10.0.15 | MIT | Database access and migrations |
| Microsoft.Data.Sqlite.Core | 10.0.15 | MIT | SQLite driver |
| SQLitePCLRaw (bundle_e_sqlite3, core, provider, lib) | 2.1.13 | Apache-2.0 | Native SQLite library |
| SQLite | bundled | Public domain | Database engine |
| PDFsharp, PDFsharp-MigraDoc | 6.2.4 | MIT | PDF generation |
| Microsoft.AspNetCore.Authentication.OpenIdConnect, Microsoft.AspNetCore.Authentication.JwtBearer | 10.0.15 | MIT | Single sign-on and the suite summary's access tokens |
| Microsoft.IdentityModel (Protocols, Protocols.OpenIdConnect, JsonWebTokens, Tokens, Logging, Abstractions), System.IdentityModel.Tokens.Jwt | 8.19.2 | MIT | Token validation for single sign-on |
| System.Security.Cryptography.Pkcs | 10.0.15 | MIT | Pinned to a patched version (pulled in by PDFsharp) |
| Lato font (Regular, Bold) | 2.015 | SIL Open Font License 1.1 | Embedded in PDFs; license in [`Fonts/OFL.txt`](../src/QuotationCalculator.Web/Fonts/OFL.txt) |

`Microsoft.EntityFrameworkCore.Design` and its dependencies (Roslyn, Humanizer, Mono.TextTemplating,
Newtonsoft.Json, System.Composition; all MIT) are used only at design time to create migrations. They are marked
`PrivateAssets="all"` and are included in the license check anyway.

The Docker image is based on Microsoft's `mcr.microsoft.com/dotnet/aspnet` image (Debian, MIT for .NET; the base
operating system packages have their own licenses).

## PDFsharp is pinned to 6.2.4

PDFsharp and MigraDoc **6.5.0 and later are licensed under AGPL-3.0-only** (with a commercial option) and check
for a license at run time. AGPL is not compatible with distributing this project under MIT. Version 6.2.4 is the
last release under the MIT License, so:

- `Directory.Packages.props` pins `PDFsharp-MigraDoc` to 6.2.4 with a comment;
- Dependabot ignores PDFsharp updates from 6.3.0 on;
- the license check in CI would fail if an AGPL version were restored.

If a newer PDF library is needed in the future, it must have an MIT-compatible license.

## Development and test only

These are not shipped and not part of the release archives or the Docker image:

| Component | License |
| --- | --- |
| xUnit v3, Microsoft.Testing.Platform | Apache-2.0, MIT |
| bUnit | MIT |
| Microsoft.AspNetCore.Mvc.Testing | MIT |
| dotnet-ef (local tool) | MIT |
| Playwright (screenshots, installed on demand with `--no-save`) | Apache-2.0 |
| pdf.js, `pdfjs-dist` (PDF screenshot, installed on demand with `--no-save`) | Apache-2.0 |
