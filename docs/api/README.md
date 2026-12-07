# WorkHub API Reference

This reference describes the REST endpoints currently mapped by `WorkHub.Api`. It is not a generated OpenAPI document. Authentication uses the ASP.NET Core Identity cookie; the authenticated user ID is resolved by the server from the principal. Organization IDs in routes do not grant access by themselves.

## Antiforgery flow

For browser requests that modify state, first request `GET /api/auth/antiforgery` with credentials included. The response contains `requestToken`; send it as `X-WorkHub-CSRF` on the subsequent POST, PUT, or PATCH request. The browser must retain the antiforgery cookie returned by the API. Do not expose session cookies to JavaScript.

## Authentication

| Method | Path | Access | Purpose |
| --- | --- | --- | --- |
| GET | `/api/auth/antiforgery` | Anonymous | Issues antiforgery cookie and request token. |
| POST | `/api/auth/register` | Anonymous + rate limit + antiforgery | Creates an account. |
| POST | `/api/auth/login` | Anonymous + rate limit + antiforgery | Starts a cookie session. |
| POST | `/api/auth/logout` | Authenticated + antiforgery | Ends the current session. |
| GET | `/api/auth/me` | Authenticated | Returns the current user profile. |

Registration body:

```json
{
  "displayName": "Taylor Example",
  "email": "taylor@example.test",
  "password": "a-long-example-password"
}
```

Login body:

```json
{
  "email": "taylor@example.test",
  "password": "a-long-example-password"
}
```

## Organizations

All organization routes require authentication.

| Method | Path | Purpose |
| --- | --- | --- |
| POST | `/api/organizations` | Creates an organization and its initial owner membership. |
| GET | `/api/organizations` | Lists organizations available to the current user. |
| GET | `/api/organizations/{organizationId}` | Returns organization details if accessible. |

Create body: `{"name":"Product Team"}`.

## Projects and tasks

All project and task routes require authentication and organization-scoped authorization.

| Method | Path | Purpose |
| --- | --- | --- |
| POST | `/api/organizations/{organizationId}/projects` | Creates a project. |
| GET | `/api/organizations/{organizationId}/projects` | Lists projects. |
| GET | `/api/organizations/{organizationId}/projects/{projectId}` | Gets project details. |
| POST | `/api/organizations/{organizationId}/projects/{projectId}/tasks` | Creates a task. |
| GET | `/api/organizations/{organizationId}/projects/{projectId}/tasks` | Lists project tasks. |
| GET | `/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}` | Gets task details. |
| PUT | `/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}` | Edits task title, description, and priority. |
| PATCH | `/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}/status` | Changes task status. |
| PUT | `/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}/assignee` | Changes the assignee. |

Task status values are `Todo`, `InProgress`, and `Done`; priorities are `Low`, `Medium`, `High`, and `Urgent`. Update requests include a `version` value. A stale version returns a conflict response so the client can ask the user to reload or resolve the newer state.

## Health

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/health/live` | Process liveness check. |
| GET | `/health/ready` | Readiness check, including required dependencies. |

## Response behavior

The API uses standard HTTP success and error status codes. Validation failures use `ValidationProblem`; inaccessible or missing organization-scoped resources follow the endpoint's authorization/not-found policy; stale task updates return `409 Conflict`. The exact response schema may evolve; clients should not infer unlisted endpoints or product capabilities from this guide.
