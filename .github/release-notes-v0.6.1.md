Quotation Calculator 0.6.1 is a security update of the .NET packages. No other changes.

## Security

- **ASP.NET Core and Entity Framework Core 10.0.16** packages, and the transitive **Microsoft.Bcl.Cryptography** and **Microsoft.Extensions.Validation** packages pinned to 10.0.16. The earlier versions have denial of service vulnerabilities ([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg), CVE-2026-128145; [GHSA-rqwp-67g9-2w53](https://github.com/advisories/GHSA-rqwp-67g9-2w53), CVE-2026-136568).
- **Container images** for `linux/amd64` and `linux/arm64` with the .NET 10.0.16 runtime: `ghcr.io/jsp-it/quotation-calculator:0.6.1`.

## Upgrading

No settings or database changes. Replace the image or the application and restart. Without the container, install ASP.NET Core Runtime 10.0.16 or later: the same vulnerabilities are fixed in the runtime.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.6.1.tar.gz` and `quotation-calculator-v0.6.1.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10.0.16 or later recommended).
- `SHA256SUMS`: checksums of the archives.
