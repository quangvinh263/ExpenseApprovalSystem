# Spec: Budget Management — Slice 1: Domain and Persistence Foundation

## Objective

Define the budget-management schema and deliver its first implementation slice:
Domain records, the Application persistence contract, EF Core mappings, and an
EF Core migration for department-month budgets, projects, and optional project
assignment on expense requests.

This slice establishes persistence only. It documents the allocation and
remaining-budget rules that subsequent Application slices must implement; it
does not yet reserve/decrement budgets or expose budget-management APIs.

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

These rules are the source of truth for future budget-enforcement behavior.
They are not executed by this persistence-only slice.

### Budget selection

1. If an expense has a non-null `ProjectId`, select that `Project`.
2. A project-linked expense may consume project budget only while the project
   is `IsActive = true` and not soft-deleted.
3. For an active project, compare the expense amount with that project's
   remaining budget. Do not also count that request against a department
   monthly budget; this avoids double-counting between the two budget pools.
4. If `ProjectId` is null, select the `DepartmentBudget` matching the request's
   `DepartmentId` and the expense's effective fiscal year and month.
5. A missing matching department budget means the request cannot be allocated
   until a later policy explicitly defines a fallback.
6. An inactive or soft-deleted project cannot receive new project-budget
   commitments. The behavior for already-associated expenses after a project
   is deactivated is preserved for reporting and must not silently reassign
   those expenses to department budgets.

### Remaining budget

For either budget scope:

```text
RemainingBudget = TotalBudget - SUM(ExpenseRequest.Amount)
```

Only requests in these statuses contribute:

- `PendingApproval`
- `Approved`
- `Paid`

For a project, sum matching `ExpenseRequests.ProjectId`.
For a department/month budget, sum requests with the matching
`DepartmentId`, `ProjectId IS NULL`, and effective expense month/year.
`Draft` and `Rejected` requests do not consume budget.

“Trừ” is a derived commitment calculation, not an update to
`AllocatedAmount`/`TotalBudget`. Future command handlers must make the
availability check and expense state transition concurrency-safe so concurrent
submissions cannot over-allocate a budget.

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
- `tests/ExpenseApproval.Application.Tests/` — domain/persistence model tests
- `docs/specs/SPEC-budget-management.md` — approved behavior contract

## Code Style

- Follow current entity conventions: `record`, `Guid` keys, `DateTimeOffset`
  audit timestamps, explicit navigations.
- Keep EF configuration exclusively in Infrastructure.
- Use `decimal(18,2)` for money.
- Use async database operations and pass `CancellationToken`.
- Keep record state-changing operations concurrency-aware.

## Testing Strategy

Domain/persistence tests must verify:

- Entity and relationship metadata.
- Unique indexes for department/year/month and project code.
- Monetary precision `(18,2)`.
- Soft-delete global query filters.
- Optional `ExpenseRequest.ProjectId` FK.
- PostgreSQL-compatible RowVersion/concurrency metadata and migration SQL.
- Existing tests remain green.

Verification commands:

```powershell
dotnet restore .\ExpenseApproval.slnx
dotnet build .\ExpenseApproval.slnx --no-restore
dotnet test .\ExpenseApproval.slnx --no-restore
dotnet ef migrations list --project .\src\Infrastructure\ExpenseApproval.Infrastructure.csproj --startup-project .\src\Api\ExpenseApproval.Api.csproj
```

## Boundaries

- Always: implement only the persistence foundation in Slice 1; keep Domain
  provider-independent; preserve existing expense data; verify Npgsql row
  version semantics; run all tests.
- Ask first: changing existing department/project business ownership,
  implementing budget enforcement in command handlers, changing the supplied
  status set, or adding API/UI features.
- Never: mutate allocated budget as a side effect of reading a request, count
  the same expense against both budget pools, hard-delete soft-deleted budget
  records, or introduce Infrastructure dependencies into Domain/Application.

## Success Criteria

1. The schema and rules above are approved.
2. `DepartmentBudget` and `Project` Domain records exist with the specified
   fields and navigations.
3. `ExpenseRequest` has an optional `ProjectId` relationship.
4. Application persistence contract and `AppDbContext` expose both entities.
5. Fluent API contains the required indexes, money precision, soft-delete
   filters, FKs, and provider-correct concurrency configuration.
6. Migration `AddBudgetAndProjectManagement` upgrades and downgrades the schema
   without dropping or rewriting existing expense data.
7. Full solution build and tests pass.

## Open Questions

- None for this slice. Budget enforcement remains a later, separately
  specified Application slice.
