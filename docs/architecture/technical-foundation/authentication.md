# Authentication and Session Design

## Proposed MVP direction

WorkHub's first client is a browser-based React SPA. The recommended MVP is ASP.NET Core Identity for local email/password account management and an **HttpOnly authentication cookie** for browser sessions. This is a proposed technical decision captured by [ADR-008](../adr/ADR-008-authentication-and-session.md), not a claim that production authentication has been implemented or tested.

ASP.NET Core Identity persistence types (such as `IdentityUser`, managers, stores, password hashes and cookie implementation details) belong to Identity adapters/Persistence. WorkHub Domain owns its global User identity and business meaning; it must not inherit from or reference ASP.NET Identity types. A mapping/adaptation associates the authenticated Identity record with a stable global WorkHub `UserId`. If the product later needs a distinct User aggregate, that mapping remains inside Identity & Access.

## Cookie and Bearer comparison

| Option | Benefits for this browser SPA | Costs and risks | Fit |
|---|---|---|---|
| **HttpOnly cookie** | Browser sends the session automatically; `HttpOnly` keeps JavaScript from reading the credential; Secure transport and server-side revocation/expiration are natural. No token persistence in local storage is required. | Cookies are ambient credentials, so state-changing requests need CSRF/Antiforgery defenses. SameSite, CORS and cross-site deployment topology must be configured consistently. | Recommended for first-party browser SPA/API. |
| Bearer access token | Explicit Authorization header; useful for native clients and independent API consumers; less ambient-cookie CSRF exposure. | Requires token issuance, expiry, refresh/revocation and storage design. Browser-accessible storage can be exposed by XSS; secure refresh flows add complexity. | Reconsider if native/mobile or third-party clients become primary. |

The current product is a first-party browser application; therefore the cookie's browser ergonomics and protected JavaScript access outweigh the added CSRF controls. This choice does not rule out a later bearer flow for non-browser clients.

## Cookie security requirements

- **Secure:** Send only over HTTPS in deployed environments. Local development may use a controlled HTTPS setup; insecure production fallback is not acceptable.
- **HttpOnly:** Prevent client-side scripts from reading the authentication cookie. This reduces credential theft from script access but does not prevent XSS from issuing actions as the user.
- **SameSite:** Use the strictest setting compatible with the chosen SPA/API origin arrangement. `Lax` is a reasonable same-site starting point; cross-site deployments may require `None` plus `Secure` and explicit CORS credentials. Final value depends on deployment origins and must be tested in browsers.
- **CSRF/Antiforgery:** Protect state-changing cookie-authenticated requests with ASP.NET Core Antiforgery validation (for example, an antiforgery token delivered in a response and returned in a request header), validate Origin/credentials policy as defense-in-depth, and do not treat CORS alone as CSRF protection. Safe GET/HEAD endpoints must not mutate state.
- **Lifecycle:** Set bounded idle/absolute session lifetime, sign-out/revocation behavior, password recovery and account lockout policy. Exact durations and recovery policy remain open.
- **Transport:** HTTPS is required outside local development. Avoid exposing session values in logs, URLs, analytics or browser storage.

## Trusted identity and tenant authorization

After authentication middleware validates the cookie, the server obtains the global `UserId` from a trusted principal claim. Client-supplied `UserId`, `MembershipId`, role, or organization membership claims are not authorization authority. For an organization-scoped request:

1. Read the requested `OrganizationId` as a resource scope, not proof of access.
2. Resolve the authenticated global `UserId` to the Membership for that Organization on the server.
3. Require Membership to be Active and evaluate the current role/policy from authoritative membership data.
4. Pass the resolved actor and tenant scope into the Application contract; fail closed if absent or mismatched.

Membership roles should not be copied into a long-lived cookie as an authoritative permission source. Owner/Admin/Member can change while the cookie remains valid; authorization must observe the current Membership state, using the established lock/recheck protocol for race-sensitive commands.

## Test requirements and limitations

Identity functional tests should exercise registration, login, logout, Current User, invalid/expired session, cookie Secure/HttpOnly/SameSite attributes, CSRF rejection for state-changing requests, and unauthorized access. Organization authorization tests must prove that a valid global User without an active Membership cannot access the tenant, and that role changes/revocation take effect despite an existing session. PostgreSQL integration tests cover the identity-to-WorkHub user mapping and uniqueness behavior.

The architecture-validation spike does not implement ASP.NET Core Identity, cookies, principal binding, antiforgery, HTTP authorization or browser origin behavior. These requirements are a design proposal and must not be reported as validated until production functional tests run.

