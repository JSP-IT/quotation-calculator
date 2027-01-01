# Security policy

## Reporting a vulnerability

Please **do not open a public issue** for security problems. Report them privately through GitHub's
[private vulnerability reporting](https://github.com/JSP-IT/quotation-calculator/security/advisories/new) for this
repository. Include the affected version, a description and, if possible, steps to reproduce.

We aim to acknowledge reports within 5 business days and will agree on a fix and disclosure timeline with you.

## Supported versions

| Version | Supported |
| --- | --- |
| 0.11.x | Yes |
| < 0.11 | No |

## Scope

Of particular interest: authentication or authorization bypass (including role escalation and access to
quotations, customers or PDFs without signing in), session fixation or theft, cross-site request forgery,
cross-site scripting (including through quotation text, customer details or the logo), SQL injection, information
disclosure (for example costs or margins in the PDF, or data in error messages and logs), calculation errors that
could be triggered on purpose, and denial of service through a single request.

## How the application protects customer and pricing data

- **Authentication:** every page and endpoint except health, sign-in, first-run setup and static assets requires
  a signed-in user. Passwords are hashed with the ASP.NET Core Identity password hasher (PBKDF2 with a per-password
  salt) and must be at least 10 characters. After five failed sign-ins the account is locked for 15 minutes;
  sign-in and setup are limited to 10 attempts per minute per IP address. The response does not reveal whether an
  account exists. With single sign-on (`OIDC_ISSUER`), sign-in uses the OpenID Connect authorization code flow with
  PKCE, `state` and `nonce`, and ID tokens are checked for their signature, issuer, audience, expiry and nonce; the
  suite summary endpoint accepts only signed access tokens whose audience includes the application's client.
- **Calls to other suite apps:** with `SUITE_CATALOG_URL`, `SUITE_CONTRACT_URL`, `SUITE_PROJECT_DRAFT_URL`,
  `SUITE_TIME_PROJECT_URL`, `SUITE_INVOICE_DRAFT_URL` or `SUITE_DIRECTORY_URL` set, the server calls Price List Builder,
  Contract Reminder, Project Management, Timesheet, Invoicing or the directory apps with the signed-in person's own access
  token, and with `SUITE_URL` and single sign-on it asks the suite dashboard for the suite bar the same way
  (`SUITE_INTERNAL_URL`, or `SUITE_URL`; 3-second limit, answers kept for a minute per session, a dismissal only
  from the application's own page: its interactive connection, or a post with the anti-forgery token). The access and refresh tokens are kept in the server's memory only, tied to the
  session by a random id in the encrypted session cookie; they never reach the browser and are never logged. They
  are refreshed at the provider's token endpoint shortly before they expire (one refresh at a time per session) and
  discarded when the person signs out, when the session is invalidated, when the refresh is refused and when the
  session has been idle for 8 hours. A restart forgets them, and the person is asked to sign in again. Calls do not
  follow redirects and time out after 5 seconds. The answers are treated as untrusted input: their shape, types,
  lengths, decimal formats and links (`http`/`https` only) are checked, and the text is shown escaped. The suite
  directory endpoint offers the customers' contact details read only, to signed access tokens of people with a role
  in the application.
- **Suite export and import:** only the `admin` role (from a signed access token) can export all the data or import
  it. An administrator's own session can also download the same document as a file (`GET /settings/export`, never
  cached); other users cannot. The export holds the company's data and the users' email addresses, names and active state, never passwords,
  security stamps or single sign-on subjects. An import goes only into an application without data of its own; the
  whole document is validated before anything is written, in one transaction, and users it creates have no password
  and the lowest role.
- **Sessions:** encrypted, `HttpOnly`, `SameSite=Strict` cookies (`Secure` when
  `QuotationCalculator__SecureCookies=true`), expiring after 8 hours of inactivity. With single sign-on the session
  cookie is `SameSite=Lax`, because the session starts on the provider's cross-site redirect back to the application. Each user has a security stamp
  that changes when their password, role or active state changes; sessions are checked against it on every request
  and every minute in the interactive editor, so they end promptly.
  Signing out at the single sign-on provider ends the sessions that came from there (OpenID Connect Back-Channel Logout).
  `POST /auth/oidc/backchannel-logout` needs no cookie, because the provider's signed logout token is the authorization:
  its signature, issuer, audience, times and event are checked, and an ID token or an access token is refused. The body
  is limited to 64 KB, and a token with an unknown key cannot make the application fetch the provider's keys repeatedly.
- **Authorization:** roles (user, administrator) are checked on the server. Settings, branding, VAT rates and users
  are administrator-only. There is always at least one active administrator.
- **CSRF:** every form carries an anti-forgery token, and cookies are `SameSite=Strict` (`Lax` with single sign-on,
  which still keeps them out of cross-site form posts).
- **Input validation:** every amount, quantity, percentage, VAT rate, text length and email address is validated
  in the service layer before saving. Logos must be PNG or JPEG files (checked by content) of at most 512 KB.
  Database access uses EF Core with parameters only.
- **Output:** Blazor escapes all text. A strict Content-Security-Policy forbids inline scripts and styles, framing
  and third-party resources; other headers disable MIME sniffing and referrers. Redirects after sign-in and
  language changes go to local addresses only.
- **PDF:** the customer PDF contains selling prices only. Costs, margins, markups and internal notes are never
  printed.
- **Storage:** the data directory is created with `0700` permissions on Linux and macOS, and the Docker image runs
  as a non-root user. Cookie encryption keys are stored in the data directory. Nothing is sent to external
  services, and there is no telemetry; the only outgoing calls are to the single sign-on provider and, when
  configured, to the dashboard, Price List Builder, Contract Reminder, Project Management, Invoicing and the directory apps of the same Business Suite.

## Deployment recommendations

- Serve the application only over HTTPS (for example behind Caddy, nginx or Traefik) and set
  `QuotationCalculator__SecureCookies=true`. Set `QuotationCalculator__ForwardedHeaders=true` only when a trusted
  proxy sets `X-Forwarded-For` and `X-Forwarded-Proto`.
- Do not expose the container port directly to the internet; the example `docker-compose.yml` binds to
  `127.0.0.1`.
- Complete the first-run setup immediately after deployment: until the first administrator exists, anyone who can
  reach the application can create it. With single sign-on only (`AUTH_LOCAL_LOGIN=false`) there is no setup page.
- Never enable `SeedDemoData` or use the sample accounts (`*@example.com`) in production.
- Keep the database and its backups on encrypted storage and restrict who can read them. SQLite does not encrypt
  the file itself.
- Keep the .NET runtime and the container base image up to date.

## Known limitations

- The sign-in rate limiter is in memory and per process; it resets on restart. The application is designed to run
  as a single instance.
- There is no multi-factor authentication or single sign-on in v0.1.0.
- There is no per-quotation access control: every signed-in user can read and edit every quotation and customer,
  including costs and margins.
