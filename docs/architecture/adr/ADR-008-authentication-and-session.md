# ADR-008: Authentication and Browser Session

## Context

The first WorkHub client is a first-party browser-based React SPA. WorkHub requires email/password authentication, while organization authorization depends on current Organization Membership and role state. A global User may belong to multiple organizations. Authentication must not be conflated with tenant authorization. ASP.NET Core Identity types must not leak into WorkHub Domain.

## Decision

**Proposed:** Use ASP.NET Core Identity for local email/password authentication and an HttpOnly cookie session for the first browser SPA. Configure the cookie as Secure in deployed environments, HttpOnly, and with a SameSite policy compatible with the finalized SPA/API origin topology. Protect state-changing cookie-authenticated requests with Antiforgery validation; CORS is not a replacement for CSRF protection.

The server derives the global WorkHub `UserId` from the validated authentication principal. It resolves the actor's current active Membership and role from authoritative server-side data for each organization-scoped authorization decision. Client-provided actor/Membership IDs and cookie-carried organization roles are not trusted. ASP.NET Core Identity persistence models and APIs remain within Identity adapters and Persistence; WorkHub Domain remains framework-independent and represents its own User identity.

## Alternatives

- **Bearer access tokens:** Explicit Authorization header and useful for mobile/third-party clients, but require token issuance, storage, refresh, expiry and revocation policy. Browser storage increases exposure to script compromise; a secure browser token lifecycle adds MVP complexity.
- **Custom password/session implementation:** Avoids Identity package conventions but requires WorkHub to own password hashing, lockout, reset, credential lifecycle and security-sensitive details. No current requirement justifies that work.
- **External Identity Provider / SSO:** Not in MVP scope and introduces provider configuration and account-linking concerns.

## Consequences

- Browser sessions are simple to use and the credential is not readable by JavaScript, but CSRF/Antiforgery, HTTPS, SameSite, CORS credentials and XSS defenses remain required.
- Authentication proves the global account identity only. Organization access and Owner/Admin/Member permissions require a fresh server-side Membership resolution; roles are not treated as cookie authority.
- Identity storage must map to a stable WorkHub `UserId` without making ASP.NET Identity types part of Domain or module contracts.
- Cookie lifetime, recovery/MFA policy, production origins, SameSite value and whether non-browser clients need Bearer authentication remain open.
- This decision is not validated by the architecture-validation spike. ASP.NET Core Identity, cookies, CSRF handling, principal-to-User binding and HTTP authorization require production functional tests.

## Status

**Proposed** — pending implementation, browser-origin design, security review and functional test evidence.

