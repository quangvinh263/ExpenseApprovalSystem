# Tasks: Budget Management — Slice 1

- [x] Task: Adding budget persistence model tests
  - Acceptance: EF model tests cover unique index definitions and filters,
    money precision, soft-delete filters, optional Project relationship, audit
    fields, and concurrency metadata.
  - Verify: Run the targeted `ExpenseApproval.Application.Tests` project and
    confirm the new assertions fail against the current model before
    implementation.
  - Files: `tests/ExpenseApproval.Application.Tests/AppDbContextTests.cs`

- [x] Task: Adding budget Domain records and project relationship
  - Acceptance: `DepartmentBudget` and `Project` records contain approved
    schema fields/navigations; `ExpenseRequest` has nullable `ProjectId` and
    `Project?` navigation; Domain remains persistence-agnostic.
  - Verify: Build Domain and run targeted model tests.
  - Files: `src/Domain/Entities/DepartmentBudget.cs`,
    `src/Domain/Entities/Project.cs`,
    `src/Domain/Entities/ExpenseRequest.cs`

- [x] Task: Extending the Application persistence boundary
  - Acceptance: `AppDbContext` remains the only layer exposing EF `DbSet`s;
    `IApplicationDbContext` adds narrow methods required for budget persistence
    and does not reference EF Core.
  - Verify: Build Application; inspect project references and public interface
    for EF Core types.
  - Files: `src/Application/Abstractions/IApplicationDbContext.cs`,
    `src/Infrastructure/Data/AppDbContext.cs`

- [x] Task: Mapping budget entities in EF Core
  - Acceptance: Fluent mappings implement all approved FKs, precision,
    constraints, filtered unique indexes, soft-delete query filters, and
    optional Project FK; RowVersion mapping is verified for Npgsql before
    finalizing.
  - Verify: Run persistence model tests and inspect EF model metadata.
  - Files: `src/Infrastructure/Data/AppDbContext.cs`,
    `tests/ExpenseApproval.Application.Tests/AppDbContextTests.cs`

- [x] Task: Generating the budget management migration
  - Acceptance: Migration is named `AddBudgetAndProjectManagement`, includes
    the new tables and nullable `ProjectId`, has safe `Down`, and updates the
    model snapshot.
  - Verify: Inspect migration operations and run `dotnet ef migrations list`
    with Infrastructure as project and API as startup project.
  - Files: `src/Infrastructure/Migrations/` generated migration and snapshot

- [x] Task: Verifying the full solution and slice boundaries
  - Acceptance: All existing and new tests pass, solution builds, migration is
    discoverable, and no budget APIs/allocation handlers are added.
  - Verify: Tests/build passed and final diff/dependency references were
    reviewed. Migration was generated/listed; PostgreSQL was unavailable so
    applied migration state was not queried.
  - Files: Any directly affected files from earlier tasks
