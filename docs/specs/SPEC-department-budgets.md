# Spec: Department Budgets

## Objective

Implement administration and read access for monthly department budget
ceilings, using the shared metrics contract from
[`SPEC-budget-aggregation.md`](./SPEC-budget-aggregation.md).

This module provides one upsert endpoint and one lookup endpoint. It does not
reserve budget or reject expense submissions when funds are insufficient.

## Approved Scope

- Write roles: `Admin`, `Accountant`.
- Read roles: `Admin`, `Accountant`, `Manager`, `TeamLead`.
- Admin/Accountant can read any department.
- Manager/TeamLead can read only the department associated with their active
  user record. Requesting another department returns `403 Forbidden`.
- The existing JWT claims provide actor ID and role; Application verifies the
  active database user and department before scoped access.
- Budget uniqueness key is `(DepartmentId, FiscalYear, FiscalMonth)` among
  non-deleted rows.
- Existing decisions from Slice 1 remain: calendar year/month, nullable audit
  actor FK, soft-delete, decimal `(18,2)`, `xmin`/`uint` concurrency.

## API Contract

### Set or update a department-month budget

```http
PUT /api/budgets
Authorization: Bearer <access-token>
Content-Type: application/json
```

Request:

```json
{
  "departmentId": "guid",
  "fiscalYear": 2026,
  "fiscalMonth": 12,
  "allocatedAmount": 10000000.00,
  "rowVersion": 4294967295
}
```

Rules:

- `DepartmentId`, fiscal year/month, and non-negative `AllocatedAmount` are
  required.
- Create when there is no non-deleted record for the key. `RowVersion` is
  ignored/omitted for create.
- Update the existing non-deleted record for the key only when the supplied
  `RowVersion` matches its current `xmin` token.
- `RowVersion` is mandatory for updates; missing or stale value returns
  `409 Conflict`.
- A soft-deleted matching row does not block creating a new active row.
- A simultaneous create for the same key must map the unique-key conflict to
  `409 Conflict`.
- Set audit actor/timestamps from the authenticated user and current clock.
- Return the persisted budget and current `RowVersion`.

Responses:

| Condition | Status |
|---|---:|
| Created/updated | `200 OK` |
| Invalid amount, year, or month | `400 Bad Request` |
| Department does not exist | `404 Not Found` |
| Actor lacks write role | `403 Forbidden` |
| Missing/stale version on update or simultaneous create collision | `409 Conflict` |

### Get a department-month budget and metrics

```http
GET /api/budgets?departmentId={guid}&fiscalYear=2026&fiscalMonth=12
Authorization: Bearer <access-token>
```

- All three query parameters are required.
- Admin/Accountant may request any department.
- Manager/TeamLead may request only their own active department.
- Return `AllocatedAmount`, `CommittedAmount`, `SpentAmount`,
  `RemainingBudget`, period, department, and `RowVersion`.
- Return `404 Not Found` when the department or budget record does not exist.
- Return `400 Bad Request` for invalid period inputs.

## Application Commands and Queries

### `SetDepartmentBudgetCommand`

Input:

- `DepartmentId`
- `FiscalYear`
- `FiscalMonth`
- `AllocatedAmount`
- `ActorId`
- optional/required-by-existing-record `RowVersion`

Handler responsibilities:

1. Validate actor is active and role is `Admin` or `Accountant`.
2. Validate department and fiscal period.
3. Find non-deleted budget by composite key.
4. Create new if missing; set `CreatedAt`/`CreatedBy`, default `IsDeleted=false`.
5. On update, require matching RowVersion; update allocated amount,
   `UpdatedAt`, and `UpdatedBy`.
6. Save asynchronously and map unique/concurrency conflict to `409`.

### `GetDepartmentBudgetQuery`

Input: `DepartmentId`, `FiscalYear`, `FiscalMonth`, `ActorId`.

Handler responsibilities:

1. Validate actor is active.
2. Authorize Admin/Accountant globally; require Manager/TeamLead to match the
   department of their user record.
3. Load non-deleted department budget.
4. Query shared department usage metrics.
5. Return typed DTO containing ceiling, committed, spent, remaining, and
   concurrency token.

## Persistence Boundary

- Keep `IApplicationDbContext` free of EF Core types.
- Use typed methods for composite-key lookup and add/update operations.
- Queries and persistence must be async and accept `CancellationToken`.
- Application must not access the concrete `AppDbContext`.
- Infrastructure translates provider unique/concurrency failures into
  application-level conflict exceptions so the API can return `409`.

## Testing Strategy

Application tests:

- Create new department budget when key is absent.
- Update existing budget with matching version.
- Reject update with missing or stale version.
- Reject unauthorized/ inactive actors and cross-department reads.
- Validate fiscal month/year and negative allocations.
- Return correct metrics, including zero totals.
- Soft-deleted key permits a new active record.
- Concurrent duplicate create conflict maps to 409.

API integration tests:

- PUT success for Admin and Accountant; reject Employee/Manager/TeamLead.
- GET success for Admin/Accountant across departments.
- GET success for Manager/TeamLead on own department.
- GET returns 403 for a different department.
- Verify 400/404/409 response mappings.
- Verify RowVersion is returned and required on update.

## Project Structure

- `src/Application/Budgets/SetDepartmentBudgetCommand.cs`
- `src/Application/Budgets/GetDepartmentBudgetQuery.cs`
- `src/Api/Controllers/BudgetsController.cs`
- `src/Application/Abstractions/IApplicationDbContext.cs`
- `src/Infrastructure/Data/AppDbContext.cs`
- `tests/ExpenseApproval.Application.Tests/`
- `tests/ExpenseApproval.Api.Tests/`

## Code Style

- Use records for commands, queries, and response DTOs.
- Keep controllers limited to claims extraction, MediatR dispatch, and HTTP
  mapping.
- Reuse `ExpenseWorkflow` role constants.
- Never pass EF Core types or `IQueryable` across Application abstractions.
- Preserve `uint` RowVersion for Npgsql `xmin`; serialize it as a JSON number.

## Boundaries

- Always: verify actor status and department scope in Application; validate
  user input; enforce version on updates; use async/cancellation; keep budget
  metrics read-only.
- Ask first: allowing Manager/TeamLead to edit budgets, supporting bulk budget
  creation, or changing fiscal-period rules.
- Never: allow write roles from client-provided fields, expose another
  department's budget to Manager/TeamLead, or update budget ceilings while
  reading metrics.

## Success Criteria

1. Admin/Accountant can upsert a department/month allocation.
2. Existing allocations require a matching RowVersion for update.
3. Admin/Accountant can read any department-month metric.
4. Manager/TeamLead can only read their own department.
5. Metrics follow the approved shared aggregation contract.
6. API integration tests cover role and department boundaries and 400/403/404/409.
7. Solution build and all tests pass.

## Open Questions

- None. This module's contract was approved based on the assumptions above.
