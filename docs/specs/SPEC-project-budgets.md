# Spec: Project Budgets

## Objective

Provide project administration and budget reporting using the shared metrics
contract from
[`SPEC-budget-aggregation.md`](./SPEC-budget-aggregation.md).

Projects are global system resources in this release. Only Admin and
Accountant roles can read or mutate project records and project budget metrics.
This module does not reserve budgets or reject expenses during submission.

## Approved Scope

- Read and write roles: `Admin`, `Accountant`.
- Project code is trimmed before persistence; uniqueness is case-sensitive,
  matching PostgreSQL's existing unique index on `Code`.
- Unique code applies only to non-deleted projects. A code can be reused after
  soft deletion.
- Update and delete require current `uint RowVersion` mapped to PostgreSQL
  `xmin`; stale/missing version returns `409 Conflict`.
- Create does not require client RowVersion.
- List returns non-deleted projects, supports optional `IsActive` filter, and
  includes committed/spent/remaining metrics.
- Project detail returns the same metrics.
- Existing project expenses contribute to metrics even if the project is
  inactive; soft-deleted projects are excluded from normal reads.

## API Contract

### Create project

```http
POST /api/projects
Authorization: Bearer <access-token>
Content-Type: application/json
```

Request:

```json
{
  "code": "PRJ-2026-001",
  "name": "Office renewal",
  "totalBudget": 50000000.00,
  "startDate": "2026-01-01",
  "endDate": "2026-12-31",
  "isActive": true
}
```

- Trim code/name.
- Code and name are required; code max length 50; name max length 150.
- `TotalBudget >= 0`, `EndDate >= StartDate`.
- Duplicate active code returns `409 Conflict`.
- Return `201 Created` with project details and current RowVersion.

### Update project

```http
PUT /api/projects/{id}
```

Request includes `Name`, `TotalBudget`, `StartDate`, `EndDate`, `IsActive`, and
required `RowVersion`. Project `Code` is immutable after creation.

- Validate fields as for create.
- Missing project returns `404`.
- Missing/stale version returns `409`.
- Successful update refreshes `UpdatedAt` and `UpdatedBy`.
- Return updated details with the new RowVersion.

### Soft-delete project

```http
DELETE /api/projects/{id}
Content-Type: application/json
```

Request contains required `RowVersion`.

- Set `IsDeleted = true`, `UpdatedAt`, and `UpdatedBy`.
- Do not physically delete project or expense rows.
- Missing project returns `404`.
- Missing/stale version returns `409`.
- Successful delete returns `204 No Content`.

### List projects

```http
GET /api/projects?isActive=true
```

- `isActive` is optional: omitted returns active and inactive non-deleted
  projects; `true` or `false` filters accordingly.
- Return project identity/details, `TotalBudget`, `CommittedAmount`,
  `SpentAmount`, `RemainingBudget`, and `RowVersion`.
- Results have deterministic ordering by `Code`.
- Only Admin/Accountant may access the endpoint.

### Get project budget/details

```http
GET /api/projects/{id}
```

- Return project details and metrics.
- Inactive projects remain readable to Admin/Accountant.
- Soft-deleted or unknown projects return `404`.

## Commands and Queries

### `CreateProjectCommand`

Input: code, name, total budget, dates, active flag, actor ID.

Handler:

1. Validate actor is active and role is Admin/Accountant.
2. Normalize code/name by trimming.
3. Validate lengths, required values, budget, and date range.
4. Check for an existing non-deleted project with exact normalized code.
5. Add new active/non-deleted project with audit fields.
6. Map database unique-key race to `409 Conflict`.

### `UpdateProjectCommand`

Input: project ID, name, total budget, dates, active flag, actor ID, required
RowVersion.

Handler validates actor and input, loads the non-deleted project, requires
version equality, updates mutable fields and audit metadata, and persists with
optimistic concurrency.

### `DeleteProjectCommand`

Input: project ID, actor ID, required RowVersion.

Handler validates actor, loads the non-deleted project, checks version, sets
soft delete and audit fields, and persists.

### `GetProjectBudgetQuery` and `ListProjectsQuery`

Both require an active Admin/Accountant actor. They return typed response
records with the shared metrics. `ListProjectsQuery` accepts nullable
`IsActive`; all aggregation remains database-side.

## Persistence and Concurrency

- Keep Application free of EF Core and `IQueryable`.
- Add typed project find-by-ID, find-by-code, list, add, update, and soft-delete
  persistence operations to `IApplicationDbContext`.
- Persist audit actor IDs from JWT-derived actor identity, never request body.
- Updates/deletes compare client `uint RowVersion` with the loaded Npgsql `xmin`
  and preserve EF's original concurrency value.
- Infrastructure maps `DbUpdateConcurrencyException` and unique index
  violations to application conflict exceptions; unrelated database errors
  must not be hidden as `409`.

## API Authorization

- Use a named policy for project management/read (`Admin` or `Accountant`).
- Apply it to every projects endpoint.
- Independently verify the user exists, is active, and has the expected role in
  Application to prevent stale JWT role/disabled-user access.
- Do not permit Employee, TeamLead, or Manager project access in this slice.

## Testing Strategy

Application tests:

- Create success and duplicate code conflict.
- Trim code and required/length/date/budget validation.
- Reuse a code after the old project is soft-deleted.
- Update with valid, missing, and stale RowVersion.
- Delete is soft-only and checks RowVersion.
- List filters active/inactive and returns project usage metrics.
- Detail for inactive project works; deleted project behaves as not found.
- Reject inactive actor and unauthorized roles.

API integration tests must exercise the real HTTP pipeline with
`WebApplicationFactory`/`TestServer` or an equivalent host:

- POST/PUT/DELETE success and authorization failures.
- GET list/detail with role policy enforcement.
- Verify API actor ID is derived from authenticated claims, not request data.
- Verify `400`, `403`, `404`, `409`, `201`, and `204` contracts.
- Use an isolated test persistence implementation/database; tests must not
  require a running developer PostgreSQL instance or apply migrations to it.

Verification:

```powershell
dotnet test .\tests\ExpenseApproval.Application.Tests\ExpenseApproval.Application.Tests.csproj --no-restore --filter FullyQualifiedName~Project
dotnet test .\tests\ExpenseApproval.Api.Tests\ExpenseApproval.Api.Tests.csproj --no-restore --filter FullyQualifiedName~Projects
dotnet build .\ExpenseApproval.slnx --no-restore
dotnet test .\ExpenseApproval.slnx --no-restore
```

## Project Structure

- `src/Application/Projects/CreateProjectCommand.cs`
- `src/Application/Projects/UpdateProjectCommand.cs`
- `src/Application/Projects/DeleteProjectCommand.cs`
- `src/Application/Projects/GetProjectBudgetQuery.cs`
- `src/Application/Projects/ListProjectsQuery.cs`
- `src/Api/Controllers/ProjectsController.cs`
- `tests/ExpenseApproval.Application.Tests/`
- `tests/ExpenseApproval.Api.Tests/`

## Code Style

- Use records for request contracts, commands, queries, and response DTOs.
- Keep controllers thin; dispatch through MediatR.
- Use centralized role constants and `CancellationToken`.
- Return RowVersion as JSON `uint`, consistent with PostgreSQL `xmin`.
- Preserve soft-delete global query filters; do not materialize all expenses to
  compute metrics.

## Boundaries

- Always: enforce Admin/Accountant roles in API and Application; validate
  inputs; require RowVersion on updates/deletes; query metrics in the database;
  test actual HTTP authorization.
- Ask first: make code case-insensitive, make Project department-scoped, allow
  edits to Project Code, or allow other roles to view projects.
- Never: physically delete projects, expose soft-deleted projects through
  normal queries, or trust actor IDs/roles from request payload.

## Success Criteria

1. Admin/Accountant can create, update, soft-delete, list, and view projects.
2. Other roles receive `403` for all Project endpoints.
3. Duplicate active code is rejected; code can be reused after soft deletion.
4. Update/delete require a current RowVersion and stale versions map to `409`.
5. List/detail return metrics matching the shared aggregation spec.
6. API integration tests exercise authenticated HTTP requests and role claims.
7. All tests pass and the solution builds.

## Approved Decisions

- Add `Microsoft.AspNetCore.Mvc.Testing` 9.x to support actual HTTP integration
  tests. Tests use an isolated test host and must not connect to the developer
  PostgreSQL database.
- Project code uniqueness is case-sensitive after trimming, matching the
  existing PostgreSQL unique index.

## Open Questions

- None for this module.
