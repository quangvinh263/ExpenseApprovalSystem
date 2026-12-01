# Spec: Budget Aggregation

## Objective

Define the shared Application/persistence behavior for computing department
monthly and project budget metrics. This module is the dependency provider for
the `department-budgets` and `project-budgets` capabilities in
[`CAPABILITY-MAP-budget-management-slice2.md`](../../CAPABILITY-MAP-budget-management-slice2.md).

It does not create or update budget ceilings, expose API endpoints, or enforce
budget limits during expense submission.

## Approved Scope

- `CommittedAmount` is the sum of expenses with status `PendingApproval` or
  `Approved`.
- `SpentAmount` is the sum of expenses with status `Paid`.
- `RemainingBudget = AllocatedAmount - CommittedAmount - SpentAmount`.
- `Draft`, `Submitted`, and `Rejected` requests do not contribute.
- The expense period is calendar year/month from `ExpenseRequest.CreatedAt`.
- An expense with `ProjectId` contributes only to its Project budget.
- Department-budget aggregation includes only expenses whose `ProjectId` is
  null and whose department and period match.
- Project aggregation matches `ExpenseRequest.ProjectId`; existing expenses
  continue to count for reporting when a project becomes inactive or soft
  deleted.
- Budget totals are derived values; aggregation never mutates
  `AllocatedAmount` or `TotalBudget`.
- Application must not depend on EF Core or Infrastructure.

## Tech Stack

- C# / .NET 9
- MediatR
- EF Core 9 and PostgreSQL in Infrastructure
- xUnit for Application/persistence tests

## Metric Contract

```csharp
public sealed record BudgetUsage(
    decimal CommittedAmount,
    decimal SpentAmount,
    decimal RemainingBudget);
```

For a department budget:

```text
CommittedAmount =
  SUM(Amount where DepartmentId, CreatedAt year/month match,
      ProjectId is null,
      Status in { PendingApproval, Approved })

SpentAmount =
  SUM(Amount where DepartmentId, CreatedAt year/month match,
      ProjectId is null,
      Status == Paid)
```

For a project:

```text
CommittedAmount =
  SUM(Amount where ProjectId matches,
      Status in { PendingApproval, Approved })

SpentAmount =
  SUM(Amount where ProjectId matches, Status == Paid)
```

An empty matching set returns zero for both sums. Amount precision is decimal;
rounding or currency conversion is not performed.

## Persistence Boundary

- Extend `IApplicationDbContext` with domain-oriented asynchronous query
  operations needed by the two consumer modules.
- Do not expose `DbSet`, EF queryables, EF `EntityEntry`, provider types, or
  `IQueryable` from Application abstractions.
- Aggregate query operations accept the relevant department/month or project
  identifier and return typed aggregate values, not EF types.
- All query operations accept `CancellationToken`.
- Infrastructure implements all filtering/aggregation in PostgreSQL so
  expense rows are not loaded into application memory.

## Concurrency Boundary

This provider defines metric calculation only. Upsert/update consumers must
check the client-supplied current `RowVersion` when updating a ceiling and map
stale versions to `409 Conflict`.

The metric query itself is a read operation and does not lock or reserve
budget. Preventing concurrent expense submissions from over-allocating funds is
outside Slice 2 and remains a later enforcement capability.

## Project Structure

- `src/Application/Abstractions/IApplicationDbContext.cs` — typed aggregation
  operations
- `src/Application/Budgets/` — department budget metric/application contracts
- `src/Application/Projects/` — project budget metric/application contracts
- `src/Infrastructure/Data/AppDbContext.cs` — server-side aggregate queries
- `tests/ExpenseApproval.Application.Tests/` — calculation/filter tests

## Code Style

- Use decimal aggregate return types and typed records.
- Centralize status constants from `ExpenseWorkflow`.
- Use `AsNoTracking()` for read-only budget/project/expense queries.
- Use async EF operations and propagate `CancellationToken`.
- Keep API serialization and role authorization outside Domain and persistence
  aggregation.

## Testing Strategy

Application tests must verify:

- PendingApproval and Approved count as committed.
- Paid counts as spent and not committed.
- Draft, Submitted, and Rejected are excluded.
- Department aggregation filters by department, calendar year/month, and
  `ProjectId == null`.
- Project aggregation filters by project regardless of current active status
  for historical spend.
- `RemainingBudget` uses allocated ceiling minus committed and spent.
- Empty results return zero totals.

Infrastructure/query tests must verify aggregation is performed through the
provider query rather than by materializing all expenses in Application.

Verification:

```powershell
dotnet test .\tests\ExpenseApproval.Application.Tests\ExpenseApproval.Application.Tests.csproj --no-restore --filter FullyQualifiedName~BudgetAggregation
dotnet build .\ExpenseApproval.slnx --no-restore
dotnet test .\ExpenseApproval.slnx --no-restore
```

## Boundaries

- Always: query on the database side, use async/cancellation, preserve soft
  delete filters on budget/project entities, and keep project expenses out of
  department budget consumption.
- Ask first: changing included statuses, fiscal period derivation, or project
  versus department budget ownership.
- Never: mutate budget ceilings during aggregation, include drafts/rejections,
  count project expenses against both budget pools, or add EF Core types to
  Application contracts.

## Success Criteria

1. Both budget scopes return the defined committed, spent, and remaining
   amounts.
2. Tests cover relevant statuses, filters, zero results, and formula.
3. Aggregation executes in Infrastructure/database, not in Application memory.
4. Application remains independent of EF Core.
5. Budget and project consumer module specs can depend on this stable contract.

## Open Questions

- None. Department and Project API/authorization contracts are specified in
  their consumer module specs.
