Quotation Calculator 0.2.0 adds single sign-on and makes the calculator part of [JSP Business Suite](https://github.com/JSP-IT/jsp-business-suite): one sign-in for the suite's apps and the calculator's numbers on the suite dashboard.

## Highlights

- **Single sign-on** with any OpenID Connect provider, such as Keycloak or Microsoft Entra ID: authorization code flow with PKCE, a sign-in button and sign-out at the provider. Set `OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET` and `PUBLIC_URL`.
- **People and roles from the provider**: users are linked by the provider's subject or a verified email address, or created at their first sign-in, and get their role (user or admin) from the provider's client roles at every sign-in.
- **Single sign-on only** with `AUTH_LOCAL_LOGIN=false`: no passwords and no first-run setup page in the calculator.
- **Suite summary endpoint** `GET /api/suite/summary`: draft quotations, sent quotations awaiting an answer, quotations expiring within 7 days and quotations accepted this month, each linked to the filtered quotation list.
- **Container images** for `linux/amd64` and `linux/arm64`: `ghcr.io/jsp-it/quotation-calculator:0.2.0`.

## Upgrading

The database is migrated automatically on start. Without the new settings the calculator works exactly as before.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.

## Assets

- `quotation-calculator-v0.2.0.tar.gz` and `quotation-calculator-v0.2.0.zip`: the built application (framework-dependent, any operating system; ASP.NET Core Runtime 10 required).
- `SHA256SUMS`: checksums of the archives.
