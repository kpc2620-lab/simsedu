# SIMS REST API (v1)

The API runs inside the same web app as the MVC pages — same services, same CSV data, same Permission Matrix.
Nothing extra has to be started: press F5 as usual and the API is at `/api/v1/...`.

## 1. One-time setup: the signing key

Tokens are signed with `Jwt:Key`. Keep it out of the code (user-secrets), at least 32 characters:

```powershell
dotnet user-secrets set "Jwt:Key" "<at least 32 random characters>"
```

Run it inside the project folder. Without it the app makes a temporary key on each start (a warning is logged),
so tokens stop working after every restart.

Optional settings (appsettings.json, section `Jwt`): `Issuer` (default `SIMS`), `Audience` (default `SIMS.Api`),
`ExpiresMinutes` (default 60).

## 2. Signing in

Two ways, both use the normal web username/password:

| Caller | How | Writes (POST/PUT/DELETE) |
|---|---|---|
| Mobile app, Postman, another server | `POST /api/v1/auth/login` → `token`, then header `Authorization: Bearer <token>` | no extra step |
| JavaScript on the SIMS web pages | already signed in by the web cookie | send header `RequestVerificationToken` from `GET /api/v1/auth/antiforgery` (CSRF protection) |

```http
POST /api/v1/auth/login
Content-Type: application/json

{ "username": "...", "password": "..." }
```

The response is `{ token, tokenType: "Bearer", expiresAtUtc, user }`. A locked account, or one whose role changed,
is refused on the next call even if its token has not expired.

## 3. Swagger

In Development: `https://localhost:<port>/swagger`. Call login, click **Authorize**, paste the token, then try any endpoint.

## 4. Endpoints (Phase 1: read data)

Shared (any signed-in role)

- `GET /api/v1/auth/me` — signed-in user
- `GET /api/v1/auth/antiforgery` — CSRF token for cookie callers
- `GET /api/v1/semesters` — semesters and the current one
- `GET /api/v1/notifications?unreadOnly=true`
- `POST /api/v1/notifications/{id}/read`, `POST /api/v1/notifications/read-all`

Admin (`/api/v1/admin`)

- `GET students?search=&major=&className=&page=1&pageSize=50`, `GET students/{studentCode}`
- `GET lecturers`, `GET courses?search=`
- `GET sections?semester=&facultyCode=&courseCode=&status=`, `GET sections/{sectionCode}/students`
- `GET users?search=&role=&page=&pageSize=` (never includes password hashes)
- `GET audit-logs?username=&action=&severity=&from=&to=&page=&pageSize=`
- `GET tuition/debtors`, `GET tuition/{studentCode}`
- `GET results/{studentCode}`

Teacher (`/api/v1/teacher`) — only the lecturer's own sections; any other section answers 404

- `GET sections?semester=` (empty = current semester, `all` = every semester)
- `GET sections/{sectionCode}` — details, course weights, roster
- `GET sections/{sectionCode}/attendance`
- `GET sections/{sectionCode}/grades`
- `GET sections/{sectionCode}/assignments`, `GET assignments/{id}/submissions`
- `GET sections/{sectionCode}/materials`

Student (`/api/v1/student`) — always the signed-in student's own data

- `GET profile`
- `GET registration` — registration board with the same eligibility checks as the web
- `GET schedule?semester=` (empty = current, `all` = every semester)
- `GET results` — published (locked) grades, GPA, CPA
- `GET attendance`, `GET assignments?sectionCode=`, `GET materials?sectionCode=`
- `GET tuition`

## 5. Responses and errors

- Success: JSON (camelCase). Lists that can grow are paged: `{ total, page, pageSize, items }` (pageSize max 200).
- Errors use RFC 7807 ProblemDetails (`{ status, title, detail }`):
  `400` invalid request / missing CSRF token, `401` not signed in or bad/expired token,
  `403` wrong role or permission turned off in the Permission Matrix, `404` not found (or not yours).
- API sign-ins appear in the audit log with details starting `[API]`.

## 6. Rules for adding endpoints later (so existing ones never need changes)

1. New controller in `Backend/Api`, inheriting `ApiControllerBase`, route under `api/v1/...`.
2. Same role and the same `[RequirePermission("Module", "Action")]` as the matching web page.
3. Business logic lives in a service shared with the web page (never copied into the API controller).
4. Return DTO records from `ApiDtos.cs`, never models.
5. A breaking change goes to `/api/v2`; v1 keeps working.

Planned next phases: move write logic (register/cancel, attendance, grade entry, assignments, admin CRUD) from the
MVC controllers into shared services, then expose those writes in the API.
