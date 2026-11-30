# Implementation Plan: Budget Management — Slice 1

## Goal

Deliver the approved persistence foundation in
[`SPEC-budget-management.md`](../docs/specs/SPEC-budget-management.md): Domain
records, optional project relationship, Clean Architecture persistence
abstraction, PostgreSQL EF Core mappings, and migration
`AddBudgetAndProjectManagement`.

Budget allocation enforcement, APIs, and UI remain outside this slice.

## Decisions to Preserve

- `Project` is global; `ExpenseRequest.DepartmentId` remains the department
  snapshot.
- Audit actor fields are nullable `Guid?` references to `Users`; audit
  timestamps are required.
- Unique indexes are filtered to `IsDeleted = false`.
- Fiscal period derives from calendar year/month of `ExpenseRequest.CreatedAt`.
- Project-linked expenses consume only Project budget, not DepartmentBudget.
- `DbSet<T>` remains on `AppDbContext`; `IApplicationDbContext` must not expose
  EF Core types or add an EF dependency to Application.
- Do not implement budget enforcement in this slice.
- Verify Npgsql's supported row-version mapping before choosing Fluent API.
  Preserve the requested `IsRowVersion()` behavior if compatible; if Npgsql
  requires a provider-specific alternative, stop and request a spec decision
  before applying that deviation.

## Sequence and Dependencies

1. Add focused persistence metadata tests first.
2. Add Domain records and `ExpenseRequest.ProjectId` navigation.
3. Extend the Application persistence abstraction without EF Core types.
4. Configure `AppDbContext`, filters, indexes, constraints, and concurrency.
5. Generate and inspect the migration and model snapshot.
6. Run targeted tests, full solution tests, build, and migration listing.
7. Review dependency direction, migration safety, and the final diff.

Tasks 2 and 3 depend on task 1's test contract. Task 4 depends on 2 and 3.
Migration generation depends on task 4. Final verification depends on all prior
tasks.

## Verification Checkpoints

### Checkpoint A — Domain and contract

- Domain compiles without EF Core or Infrastructure references.
- Application persistence interface contains no `DbSet` or EF Core types.
- Focused persistence tests compile and identify the expected model behavior.

### Checkpoint B — EF model

- Index uniqueness and filter predicates match the spec.
- Money precision is `(18,2)`.
- Query filters exclude soft-deleted budget/project rows.
- `ExpenseRequest.ProjectId` is optional and its FK is restricted.
- Row-version behavior is verified against the installed Npgsql provider.

### Checkpoint C — Migration

- Migration creates the two new tables, adds nullable `ProjectId`, and creates
  all specified constraints/indexes.
- Existing `ExpenseRequests` rows remain valid with `ProjectId = NULL`.
- `Down` removes only migration-introduced schema.
- Migration is listed by EF tooling.

### Checkpoint D — Solution

Run:

```powershell
dotnet restore .\ExpenseApproval.slnx
dotnet build .\ExpenseApproval.slnx --no-restore
dotnet test .\ExpenseApproval.slnx --no-restore
dotnet ef migrations list --project .\src\Infrastructure\ExpenseApproval.Infrastructure.csproj --startup-project .\src\Api\ExpenseApproval.Api.csproj
```

Inspect the final diff and confirm no API/business-enforcement scope leaked into
Slice 1.

## Risks and Mitigations

- **Npgsql row-version semantics:** PostgreSQL does not have SQL Server's
  `rowversion` type. Verify model/provider behavior before migration generation;
  do not introduce a silently non-generated token or unsupported column type.
- **Filtered unique index syntax:** use PostgreSQL-compatible EF index filters
  and assert the resulting migration definition.
- **Audit user foreign keys:** nullable references allow system-created rows;
  use restrictive delete behavior to preserve audit referential integrity.
- **Existing data:** nullable `ProjectId` requires no backfill and must not
  invalidate current expenses.
- **Fiscal-period derivation:** this slice documents `CreatedAt` as the
  current-calendar period; do not build reservation logic here.
