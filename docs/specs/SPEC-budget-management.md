# Spec: Budget Management

## Objective

Define the budget-management schema and implementation slices for department
and project budget administration, reporting, and persistence.

Slice 1 establishes persistence. Slice 2 adds budget administration and
read-only budget metrics through Application/API. Slice 3 enforces the selected
budget ceiling during expense submission and approval without decrementing the
stored allocation.

The approved Slice 2 capability map is
[`CAPABILITY-MAP-budget-management-slice2.md`](../../CAPABILITY-MAP-budget-management-slice2.md),
with module specifications:

- [`SPEC-budget-aggregation.md`](./SPEC-budget-aggregation.md)
- [`SPEC-department-budgets.md`](./SPEC-department-budgets.md)
- [`SPEC-project-budgets.md`](./SPEC-project-budgets.md)

## Approved Assumptions and Decisions

1. `DepartmentBudget.AllocatedAmount` and `Project.TotalBudget` are budget
   ceilings. “Trừ” means calculating commitments through `RemainingBudget`,
   not mutating the allocation amount for each expense.
2. `Project` is global because the requested `Projects` schema contains no
   `DepartmentId`. An expense remains associated with its department separately
   through `ExpenseRequest.DepartmentId`.
3. Audit columns are `CreatedAt`, `CreatedBy`, `UpdatedAt`, and `UpdatedBy`.
   Proposed actor columns are nullable `uuid` references to `Users.Id`, so
   system-created records and initial data can be represented.
4. Unique indexes apply only to non-deleted rows. Keys may be reused after
   soft deletion using PostgreSQL filtered unique indexes.
5. Soft-delete query filters apply only to `DepartmentBudget` and `Project`.
   Existing entities are not changed to soft delete in this slice.
6. Amounts are in VND, consistent with the existing approval workflow.
7. Fiscal year and month use the calendar year and month of
   `ExpenseRequest.CreatedAt`.
8. An expense with `ProjectId` consumes only the Project budget and is excluded
   from DepartmentBudget consumption.

These decisions were confirmed during spec review.

## Tech Stack

- C# / .NET 9
- Entity Framework Core 9
- PostgreSQL via Npgsql
- Clean Architecture: Domain → Application → Infrastructure → API
- Existing xUnit test projects

## Schema

### DepartmentBudgets

| Column | PostgreSQL type | Nullability | Constraints / meaning |
|---|---|---|---|
| `Id` | `uuid` | NOT NULL | Primary key |
| `DepartmentId` | `uuid` | NOT NULL | FK to `Departments.Id`, delete restricted |
| `FiscalYear` | `integer` | NOT NULL | Fiscal year |
| `FiscalMonth` | `smallint` | NOT NULL | Month from 1 through 12 |
| `AllocatedAmount` | `numeric(18,2)` | NOT NULL | Budget ceiling for this department and period |
| `RowVersion` | PostgreSQL `xmin` system column | Provider-generated | C# `uint`; optimistic concurrency via `IsRowVersion()` |
| `CreatedAt` | `timestamp with time zone` | NOT NULL | Creation timestamp |
| `CreatedBy` | `uuid` | NULL | Proposed FK to `Users.Id`, delete restricted |
| `UpdatedAt` | `timestamp with time zone` | NOT NULL | Last update timestamp |
| `UpdatedBy` | `uuid` | NULL | Proposed FK to `Users.Id`, delete restricted |
| `IsDeleted` | `boolean` | NOT NULL | Default `false`; excluded by global query filter |

Indexes and validation:

- Filtered unique index on `(DepartmentId, FiscalYear, FiscalMonth)` where
  `IsDeleted = false`.
- Check constraint: `FiscalMonth >= 1 AND FiscalMonth <= 12`.
- Check constraint: `AllocatedAmount >= 0`.
- `DepartmentId` index may be covered by the composite unique index.

### Projects

| Column | PostgreSQL type | Nullability | Constraints / meaning |
|---|---|---|---|
| `Id` | `uuid` | NOT NULL | Primary key |
| `Code` | `varchar(50)` | NOT NULL | Unique business identifier |
| `Name` | `varchar(150)` | NOT NULL | Display name |
| `TotalBudget` | `numeric(18,2)` | NOT NULL | Project budget ceiling |
| `StartDate` | `date` | NOT NULL | Project start date |
| `EndDate` | `date` | NOT NULL | Project end date |
| `IsActive` | `boolean` | NOT NULL | Default `true`; only active projects may receive new expense commitments |
| `RowVersion` | PostgreSQL `xmin` system column | Provider-generated | C# `uint`; optimistic concurrency via `IsRowVersion()` |
| `CreatedAt` | `timestamp with time zone` | NOT NULL | Creation timestamp |
| `CreatedBy` | `uuid` | NULL | Proposed FK to `Users.Id`, delete restricted |
| `UpdatedAt` | `timestamp with time zone` | NOT NULL | Last update timestamp |
| `UpdatedBy` | `uuid` | NULL | Proposed FK to `Users.Id`, delete restricted |
| `IsDeleted` | `boolean` | NOT NULL | Default `false`; excluded by global query filter |

Indexes and validation:

- Filtered unique index on `Code` where `IsDeleted = false`.
- Check constraint: `TotalBudget >= 0`.
- Check constraint: `EndDate >= StartDate`.

### ExpenseRequests change

Add:

| Column | PostgreSQL type | Nullability | Constraints / meaning |
|---|---|---|---|
| `ProjectId` | `uuid` | NULL | FK to `Projects.Id`, delete restricted |

Add `Project` optional navigation to `ExpenseRequest` and an `ExpenseRequests`
collection navigation to `Project`. Add a non-unique index on
`ExpenseRequests.ProjectId`.

Existing expense requests remain department-associated. A non-null
`ProjectId` determines which budget ceiling is used by the later allocation
slice.

## Budget Allocation and Remaining-Budget Rules

These rules govern reporting and Slice 3 budget enforcement.

### Budget selection

1. If an expense has a non-null `ProjectId`, select that `Project`.
2. A project-linked expense may consume project budget only while the project
   is `IsActive = true` and not soft-deleted.
3. For an active project, compare the expense amount with that project's
   remaining budget. Do not also count that request against a department
   monthly budget; this avoids double-counting between the two budget pools.
4. If `ProjectId` is null, select the `DepartmentBudget` matching the request's
   `DepartmentId` and the expense's effective fiscal year and month.
5. A missing matching department budget makes Submit/Approve invalid and
   returns `422 Unprocessable Entity`; no fallback budget is used.
6. An inactive or soft-deleted project cannot receive new project-budget
   commitments. The behavior for already-associated expenses after a project
   is deactivated is preserved for reporting and must not silently reassign
   those expenses to department budgets.

### Remaining budget

For either budget scope:

```text
CommittedAmount = SUM(Amount where Status in { PendingApproval, Approved })
SpentAmount = SUM(Amount where Status == Paid)
RemainingBudget = AllocatedAmount/TotalBudget - CommittedAmount - SpentAmount
```

`CommittedAmount` includes:

- `PendingApproval`
- `Approved`

`SpentAmount` includes:

- `Paid`

For a project, sum matching `ExpenseRequests.ProjectId`.
For a department/month budget, sum requests with the matching
`DepartmentId`, `ProjectId IS NULL`, and effective expense month/year.
`Draft`, `Submitted`, and `Rejected` requests do not contribute to either sum.
Empty matching sets produce zero. Aggregation is read-only and must run
server-side in Infrastructure; it never mutates the budget ceiling.

“Trừ” is a derived commitment calculation, not an update to
`AllocatedAmount`/`TotalBudget`. Slice 3 performs the availability check and
expense state transition in one PostgreSQL `SERIALIZABLE` transaction so
concurrent submissions cannot over-allocate a budget.

The effective fiscal year and month are the calendar year and month of
`ExpenseRequest.CreatedAt`; the schema currently has no separate expense date
or configurable fiscal calendar.

## Domain and Persistence Design

### Domain

- Add `DepartmentBudget` and `Project` as C# `record` entities under
  `src/Domain/Entities/`.
- Entities contain persistence-agnostic properties and navigations only.
- Do not reference EF Core, Npgsql, or Infrastructure from Domain.
- Add `Guid? ProjectId` and `Project? Project` to `ExpenseRequest`.

### Application persistence contract

- Add `DbSet<DepartmentBudget>` and `DbSet<Project>` to the concrete
  `AppDbContext`.
- Keep `IApplicationDbContext` free of EF Core types. Extend it with narrow,
  domain-oriented persistence operations needed for budget entities.
- Do not add EF Core as an Application project dependency.
- Preserve the existing Application-to-Infrastructure dependency direction.
- No budget allocation handler/API is introduced in Slice 1.

### EF Core

- Add DbSets and explicit Fluent API mappings in `AppDbContext`.
- Map currency fields to precision `(18,2)`.
- Configure unique indexes and FK delete behavior as specified.
- Configure global filters `entity => !entity.IsDeleted` on
  `DepartmentBudget` and `Project`; administrative queries needing deleted
  records must explicitly use `IgnoreQueryFilters()`.
- Configure filtered unique indexes on non-deleted department/month budgets and
  project codes, so keys may be reused after soft deletion.
- Configure budget/project concurrency with `uint RowVersion` and
  `.IsRowVersion()`. The Npgsql provider maps this to PostgreSQL's implicit
  `xmin` system column; migration must not create a physical `RowVersion` or
  `xmin` column for these entities.
- Preserve the existing `ExpenseRequest.RowVersion` (`bytea` plus
  application-generated bytes) in this slice. Migrating existing expense
  concurrency to `xmin` is out of scope.
- `ExpenseRequest.ProjectId` is optional and its FK uses `DeleteBehavior.Restrict`.

## Slice 2: Application and API

The detailed contracts are defined in the three module specs linked above.
This section is their common acceptance summary.

### Shared aggregation

- Department budget metrics filter by department, calendar year/month from
  `ExpenseRequest.CreatedAt`, `ProjectId IS NULL`, and the approved statuses.
- Project metrics filter by `ProjectId`; inactive projects remain reportable.
- Project-linked expenses are never also included in department-budget totals.
- Query sums in the database; Application abstractions return typed values and
  never expose EF Core types, `IQueryable`, or provider entities.

### Department budgets

- `SetDepartmentBudgetCommand` upserts by
  `(DepartmentId, FiscalYear, FiscalMonth)` among non-deleted rows.
- Create requires no RowVersion. Update requires the current `uint` version
  mapped to PostgreSQL `xmin`; missing/stale versions return `409 Conflict`.
- A simultaneous create on the same unique key returns `409 Conflict`.
- `GetDepartmentBudgetQuery` returns allocation, committed, spent, remaining,
  period, department, and RowVersion.
- `PUT /api/budgets` writes are limited to Admin/Accountant.
- `GET /api/budgets?departmentId=&fiscalYear=&fiscalMonth=` is available to
  Admin/Accountant for any department and Manager/TeamLead for their own active
  department only. A cross-department request returns `403`.
- Actor identity comes from JWT claims; Application verifies the actor is
  active and uses their database department/role.

### Projects

- Commands: `CreateProjectCommand`, `UpdateProjectCommand`,
  `DeleteProjectCommand`.
- Queries: `GetProjectBudgetQuery`, `ListProjectsQuery`.
- Project Code is trimmed, then compared case-sensitively as supported by its
  PostgreSQL unique index. It can be reused after soft deletion.
- Update and delete require current `uint RowVersion`; stale or missing values
  return `409`. Code is immutable after creation.
- Delete sets `IsDeleted` and audit metadata; it never physically deletes.
- `GET /api/projects` supports optional `isActive`; omitted returns all
  non-deleted projects. List ordering is by Code and each result includes
  committed/spent/remaining metrics.
- `GET /api/projects/{id}` includes metrics; inactive projects are readable,
  soft-deleted projects return `404`.
- All project reads and writes require an active Admin/Accountant user.
- Project endpoints are tested through an actual HTTP integration test host
  using `Microsoft.AspNetCore.Mvc.Testing` 9.x and isolated test persistence.

### Concurrency and errors

- `DepartmentBudget` and `Project` update concurrency uses PostgreSQL `xmin`
  via `uint RowVersion`; it is not a physical table column.
- Commands preserve the original concurrency token when persisting updates.
- Only recognized concurrency and unique-key conflicts map to `409`; unrelated
  persistence errors remain explicit failures and must not be hidden.
- `ExpenseRequest.RowVersion` remains unchanged from Slice 1.
- Slice 2 metrics alone are not a reservation/locking mechanism. Slice 3 adds
  transactional enforcement for Submit and Approve.

## Slice 3: Budget Enforcement

### Objective and boundaries

Enforce budget availability when an expense moves from `Draft` to
`PendingApproval` and again when it moves from `PendingApproval` to `Approved`.
The workflow status is the reservation record: there is no separate hold table
and no mutation/decrement of `AllocatedAmount` or `TotalBudget`.

This slice reuses the Slice 1 schema and Slice 2 aggregation/persistence
contracts; it does not add a database migration. It does not change the
approval-role routing rules, expense payment flow, or receipt handling.

### Create expense contract

- Add optional `Guid? ProjectId` to `CreateExpenseCommand` and the
  `POST /api/expenses` request model.
- When `ProjectId` is non-null, the selected Project must exist, not be
  soft-deleted, and have `IsActive == true` at draft creation. Missing,
  deleted, or inactive Project returns `422 Unprocessable Entity`.
- Draft creation does not check remaining budget and does not require a
  DepartmentBudget. Availability is checked at Submit.
- `GetExpenseQuery`'s response record and `GET /api/expenses/{id}` response
  include nullable `ProjectId`.
- Existing requester, department, amount, category, and reason validation
  remains unchanged.

### Submit contract

`SubmitExpenseCommandHandler` must validate budget and persist the workflow
transition plus `Submit` ApprovalHistory atomically:

1. Begin a PostgreSQL `SERIALIZABLE` transaction before reading the expense.
2. Verify the expense exists, is `Draft`, the caller is its active requester,
   and its department is active.
3. If `ProjectId` is non-null, load the non-deleted Project and require it to be
   active. Query its current `CommittedAmount` and `SpentAmount`; calculate:

   ```text
   Available = Project.TotalBudget - CommittedAmount - SpentAmount
   ```

4. If `ProjectId` is null, load the non-deleted DepartmentBudget for the
   expense's `DepartmentId` and calendar period from `CreatedAt`. If none
   exists, return `422`. Query totals limited to that department/period and
   `ProjectId IS NULL`; calculate:

   ```text
   Available = DepartmentBudget.AllocatedAmount
               - CommittedAmount - SpentAmount
   ```

5. Require `ExpenseRequest.Amount <= Available`. Exact-to-ceiling submissions
   succeed; any amount above the available balance, including one VND above,
   returns `422`.
6. Only after all checks pass, transition to `PendingApproval`, write the
   existing Submit audit history, save, and commit the transaction.

On `400`, `404`, `403`, `409`, or `422`, do not leave a partial state change or
ApprovalHistory row. A rejected request is not counted by the approved
aggregation status set, so rejection automatically releases its held amount;
no separate budget adjustment is made.

### Approve contract

Approval must revalidate the Project/budget because it may have changed since
Submit. Validation, state transition, and `Approve` history are one
`SERIALIZABLE` transaction.

- Preserve the current pending-state and approver-authorization checks.
- For a project expense, require the referenced Project to exist, be
  non-deleted, and remain active.
- For a department expense, require the corresponding non-deleted
  DepartmentBudget for department and `CreatedAt` period to exist.
- Calculate totals excluding the expense being approved. The current
  `PendingApproval` request already holds its own amount, so it must not be
  counted again when checking availability:

  ```text
  AvailableWithoutCurrent =
      Ceiling - CommittedAmountExcludingCurrent - SpentAmount
  ```

- Require `ExpenseRequest.Amount <= AvailableWithoutCurrent`. If the project
  is inactive/deleted, the department budget is missing, or funds are
  insufficient, return `422` and leave the expense pending without adding an
  approval history entry.
- If all checks pass, transition to `Approved`, append audit history, save, and
  commit.
- A pending project expense whose Project was deactivated cannot be approved
  until the Project is reactivated; it can still be rejected, which releases
  its commitment.

### Budget ceiling edits during enforcement

To preserve the budget invariant, `SetDepartmentBudgetCommand` and
`UpdateProjectCommand` must use the same serializable consistency boundary when
creating/changing a ceiling. A create/update is rejected with `422` if the new
ceiling would be below the current `CommittedAmount + SpentAmount`. Increasing
or retaining a ceiling is allowed. Existing RowVersion and unique-key
concurrency failures still return `409`.

### Concurrency and persistence boundary

- Budget check, expense status update, audit insert, and transaction commit
  execute in one PostgreSQL `SERIALIZABLE` transaction.
- Application receives a typed transaction abstraction from
  `IApplicationDbContext`; no `DbContext`, EF transaction, Npgsql type, or
  `IQueryable` is exposed outside Infrastructure.
- A PostgreSQL serialization failure (`SQLSTATE 40001`) and an EF
  optimistic-concurrency failure map to `409 Conflict`. Do not retry
  automatically; the caller can reload current state and retry explicitly.
- If a concurrent request waits and then observes insufficient remaining
  funds, return `422` rather than `409`: the request is valid but no longer
  fits the latest budget.
- Unique-key violations retain the existing Slice 2 `409` mapping. Unrelated
  persistence errors remain explicit failures.

### HTTP error contract

| Condition | Status |
|---|---:|
| Malformed request or invalid amount/category/reason | `400 Bad Request` |
| Missing expense or requester/approver unauthorized by resource policy | `404 Not Found` / `403 Forbidden` |
| Stale ExpenseRequest RowVersion or PostgreSQL serialization conflict | `409 Conflict` |
| Missing department-month budget at Submit/Approve | `422 Unprocessable Entity` |
| Project missing, soft-deleted, or inactive at Create/Submit/Approve | `422 Unprocessable Entity` |
| Amount exceeds current available budget | `422 Unprocessable Entity` |
| New/updated ceiling is below current committed plus spent amount | `422 Unprocessable Entity` |

### Project structure and code style

- `src/Application/Expenses/` — Create, Submit, Approve commands/handlers and
  `ExpenseDetails` response record.
- `src/Application/Abstractions/IApplicationDbContext.cs` — typed transaction
  and budget-validation operations.
- `src/Infrastructure/Data/AppDbContext.cs` — PostgreSQL serializable
  transaction and SQLSTATE mapping.
- `src/Api/Controllers/ExpensesController.cs` — request/response `ProjectId`
  mapping and HTTP status mapping.
- `tests/ExpenseApproval.Application.Tests/` — validation, release, approval
  and concurrent-submit tests.
- `tests/ExpenseApproval.Api.Tests/` — real HTTP pipeline end-to-end flow tests
  with isolated persistence; no developer database or startup migration.
- Use records for request/response contracts, centralized status/role
  constants, `decimal` arithmetic, async I/O, and propagate
  `CancellationToken`. Keep controllers free of business logic and DbContext.

### Testing strategy and success criteria

Application tests cover:

- ProjectId is optional; when supplied, only an existing active Project is
  accepted at creation.
- Submit succeeds when amount equals remaining budget and rejects one VND over.
- Missing DepartmentBudget, inactive/deleted Project, invalid status, and
  invalid actor produce the specified result without partial audit/state writes.
- Reject changes status so the next request can use the released amount.
- Approve excludes the current pending expense from the aggregate before
  comparing its amount to available funds.
- Concurrent submissions against one budget never commit a total above the
  ceiling; the losing request returns `409` on serialization conflict or
  `422` after observing the committed reservation.
- Budget ceiling edits cannot reduce the ceiling below existing commitments
  and paid expenses.

API integration tests exercise the real HTTP pipeline end-to-end:
create/update a budget, create an expense for either Project or Department,
Submit, Reject or Approve, then query budget metrics and verify the resulting
remaining amount and response status/body. The test persistence is isolated
from developer PostgreSQL.

Verification:

```powershell
dotnet test .\tests\ExpenseApproval.Application.Tests\ExpenseApproval.Application.Tests.csproj --no-restore --filter FullyQualifiedName~BudgetEnforcement
dotnet test .\tests\ExpenseApproval.Api.Tests\ExpenseApproval.Api.Tests.csproj --no-restore --filter FullyQualifiedName~BudgetEnforcement
dotnet build .\ExpenseApproval.slnx --no-restore
dotnet test .\ExpenseApproval.slnx --no-restore
```

### Slice 3 boundaries

- Always: use the same selected budget pool at Create/Submit/Approve; keep
  project expenses out of department totals; check availability and persist
  state/history in one transaction; preserve RowVersion and audit behavior.
- Ask first: changing the isolation strategy, adding automatic serialization
  retries, allowing budget ceilings below current obligations, or adding a
  separate reservation ledger.
- Never: decrement a ceiling per expense, permit a race to over-allocate,
  approve against an inactive/deleted Project, or persist a transition/audit
  record when enforcement fails.

## Migration

Generate migration `AddBudgetAndProjectManagement` in
`src/Infrastructure/Migrations/`.

The migration must:

1. Create `DepartmentBudgets` and `Projects` with the schema above.
2. Add nullable `ProjectId` to `ExpenseRequests`.
3. Add all FKs, indexes, constraints, and PostgreSQL-compatible concurrency
   mappings. PostgreSQL `xmin` is implicit and must not be added as a physical
   column.
4. Preserve existing rows with `ProjectId = NULL`.
5. Have a correct `Down` operation that removes only changes introduced by
   this migration.

Expected command, subject to repository tooling:

```powershell
dotnet ef migrations add AddBudgetAndProjectManagement `
  --project .\src\Infrastructure\ExpenseApproval.Infrastructure.csproj `
  --startup-project .\src\Api\ExpenseApproval.Api.csproj
```

## Project Structure

- `src/Domain/Entities/DepartmentBudget.cs` — monthly department budget entity
- `src/Domain/Entities/Project.cs` — project and project-budget entity
- `src/Domain/Entities/ExpenseRequest.cs` — nullable project relationship
- `src/Application/Abstractions/IApplicationDbContext.cs` — persistence sets
- `src/Infrastructure/Data/AppDbContext.cs` — EF mapping and filters
- `src/Infrastructure/Migrations/` — generated migration and snapshot
- `src/Application/Budgets/` — department budget commands/query
- `src/Application/Projects/` — project commands/queries
- `src/Api/Controllers/BudgetsController.cs` — department budget API
- `src/Api/Controllers/ProjectsController.cs` — project API
- `tests/ExpenseApproval.Application.Tests/` — domain/persistence model tests
- `tests/ExpenseApproval.Api.Tests/` — authenticated HTTP integration tests
- `docs/specs/SPEC-budget-management.md` — approved behavior contract

## Code Style

- Follow current entity conventions: `record`, `Guid` keys, `DateTimeOffset`
  audit timestamps, explicit navigations.
- Keep EF configuration exclusively in Infrastructure.
- Use `decimal(18,2)` for money.
- Use async database operations and pass `CancellationToken`.
- Keep record state-changing operations concurrency-aware.
- Use centralized role constants and thin API controllers.
- Use `uint` JSON RowVersion values for the budget/project Npgsql `xmin`
  concurrency contract; do not add EF Core types to Application.

## Testing Strategy

Domain/persistence tests must verify:

- Entity and relationship metadata.
- Unique indexes for department/year/month and project code.
- Monetary precision `(18,2)`.
- Soft-delete global query filters.
- Optional `ExpenseRequest.ProjectId` FK.
- PostgreSQL-compatible RowVersion/concurrency metadata and migration SQL.
- Existing tests remain green.

Slice 2 Application tests must verify aggregation statuses and formulas,
upsert/create/update/delete behaviors, soft-delete code reuse, and stale
RowVersion conflicts. Slice 3 tests must verify transactional enforcement,
conflict/error mapping, release on rejection, and the full HTTP expense-budget
flow. API integration tests must verify authenticated role/department scopes
and all success/error response contracts.

Verification commands:

```powershell
dotnet restore .\ExpenseApproval.slnx
dotnet build .\ExpenseApproval.slnx --no-restore
dotnet test .\ExpenseApproval.slnx --no-restore
dotnet ef migrations list --project .\src\Infrastructure\ExpenseApproval.Infrastructure.csproj --startup-project .\src\Api\ExpenseApproval.Api.csproj
```

## Boundaries

- Always: keep Domain provider-independent; preserve existing expense data;
  verify Npgsql row version semantics; validate actors and role/department
  scopes in Application; enforce budget availability atomically at Submit and
  Approve; run all tests, including HTTP integration tests.
- Ask first: changing existing department/project business ownership,
  changing the supplied status set, changing Slice 3's approved consistency or
  ceiling-edit rules, or adding UI features.
- Never: mutate allocated budget as a side effect of reading a request, count
  the same expense against both budget pools, hard-delete soft-deleted budget
  records, or introduce Infrastructure dependencies into Domain/Application.

## Success Criteria

1. The schema, aggregation, authorization, and API module specs above are
   approved.
2. `DepartmentBudget` and `Project` Domain records exist with the specified
   fields and navigations.
3. `ExpenseRequest` has an optional `ProjectId` relationship.
4. Application persistence contract and `AppDbContext` expose both entities.
5. Fluent API contains the required indexes, money precision, soft-delete
   filters, FKs, and provider-correct concurrency configuration.
6. Migration `AddBudgetAndProjectManagement` upgrades and downgrades the schema
   without dropping or rewriting existing expense data.
7. Department and Project use cases and APIs meet the Slice 2 contracts.
8. Submit and Approve enforce the correct budget pool without allowing
   concurrent over-allocation.
9. Ceiling updates cannot invalidate existing committed/spent obligations.
10. HTTP integration tests verify budget lifecycle, security boundaries, and
    expected error responses.
11. Full solution build and tests pass.

## Open Questions

- No open questions remain for Slices 1–3.
