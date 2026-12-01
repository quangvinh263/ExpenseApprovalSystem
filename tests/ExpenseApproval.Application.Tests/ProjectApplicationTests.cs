using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Application.Expenses;
using ExpenseApproval.Application.Projects;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using Xunit;

namespace ExpenseApproval.Application.Tests;

public sealed class ProjectApplicationTests
{
    [Fact]
    public async Task Create_expense_accepts_active_project_and_query_returns_project_id()
    {
        var department = CreateDepartment();
        var requester = CreateUser(ExpenseWorkflow.Employee, departmentId: department.Id);
        var project = CreateProject("PRJ-001", rowVersion: 1);
        var dbContext = new FakeDbContext(
            requester,
            [project],
            department: department);

        var expenseId = await new CreateExpenseCommandHandler(dbContext).Handle(
            new CreateExpenseCommand(
                requester.Id,
                department.Id,
                125m,
                "Travel",
                "Business travel",
                project.Id),
            CancellationToken.None);
        var details = await new GetExpenseQueryHandler(dbContext).Handle(
            new GetExpenseQuery(expenseId),
            CancellationToken.None);

        Assert.Equal(project.Id, Assert.Single(dbContext.Expenses).ProjectId);
        Assert.Equal(project.Id, details.ProjectId);
        Assert.Equal(ExpenseWorkflow.Draft, dbContext.Expenses.Single().Status);
    }

    [Fact]
    public async Task Create_expense_rejects_missing_inactive_or_deleted_project()
    {
        var department = CreateDepartment();
        var requester = CreateUser(ExpenseWorkflow.Employee, departmentId: department.Id);
        var inactive = CreateProject("INACTIVE", rowVersion: 1) with { IsActive = false };
        var deleted = CreateProject("DELETED", rowVersion: 2) with { IsDeleted = true };
        var cases = new[]
        {
            (Project: inactive, AvailableProjects: (IReadOnlyCollection<Project>)[inactive]),
            (Project: deleted, AvailableProjects: (IReadOnlyCollection<Project>)[deleted]),
            (Project: CreateProject("MISSING", rowVersion: 3),
                AvailableProjects: (IReadOnlyCollection<Project>)[])
        };

        foreach (var testCase in cases)
        {
            var dbContext = new FakeDbContext(
                requester,
                testCase.AvailableProjects,
                department: department);

            await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
                new CreateExpenseCommandHandler(dbContext).Handle(
                    new CreateExpenseCommand(
                        requester.Id,
                        department.Id,
                        125m,
                        "Travel",
                        "Business travel",
                        testCase.Project.Id),
                    CancellationToken.None));

            Assert.Empty(dbContext.Expenses);
            Assert.Equal(0, dbContext.SaveCount);
        }
    }

    [Fact]
    public async Task Create_trims_fields_and_sets_audit_actor()
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var dbContext = new FakeDbContext(actor);
        var handler = new CreateProjectCommandHandler(dbContext);

        var result = await handler.Handle(
            new CreateProjectCommand(
                "  PRJ-001  ",
                "  Office renewal  ",
                5000m,
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 12, 31),
                true,
                actor.Id),
            CancellationToken.None);

        var project = Assert.Single(dbContext.Projects);
        Assert.Equal("PRJ-001", project.Code);
        Assert.Equal("Office renewal", project.Name);
        Assert.Equal(actor.Id, project.CreatedBy);
        Assert.Equal(actor.Id, project.UpdatedBy);
        Assert.Equal(project.Id, result.Id);
        Assert.Equal(5000m, result.TotalBudget);
        Assert.Equal(1, dbContext.SaveCount);
    }

    [Fact]
    public async Task Create_rejects_duplicate_active_code_case_sensitively()
    {
        var actor = CreateUser(ExpenseWorkflow.Accountant);
        var existing = CreateProject("PRJ-001", rowVersion: 4);
        var dbContext = new FakeDbContext(actor, [existing]);
        var handler = new CreateProjectCommandHandler(dbContext);

        await Assert.ThrowsAsync<ConflictException>(() =>
            handler.Handle(
                new CreateProjectCommand(
                    " PRJ-001 ",
                    "Another project",
                    5000m,
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    true,
                    actor.Id),
                CancellationToken.None));

        Assert.Equal(0, dbContext.SaveCount);
    }

    [Fact]
    public async Task Create_allows_code_reuse_after_soft_delete()
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var deleted = CreateProject("PRJ-001", rowVersion: 4) with { IsDeleted = true };
        var dbContext = new FakeDbContext(actor, [deleted]);
        var handler = new CreateProjectCommandHandler(dbContext);

        await handler.Handle(
            new CreateProjectCommand(
                "PRJ-001",
                "Replacement",
                5000m,
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 12, 31),
                true,
                actor.Id),
            CancellationToken.None);

        Assert.Equal(2, dbContext.Projects.Count);
        Assert.Equal(1, dbContext.SaveCount);
    }

    [Fact]
    public async Task Create_compares_normalized_project_code_case_sensitively()
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var existing = CreateProject("PRJ-001", rowVersion: 4);
        var dbContext = new FakeDbContext(actor, [existing]);
        var handler = new CreateProjectCommandHandler(dbContext);

        var result = await handler.Handle(
            new CreateProjectCommand(
                "prj-001",
                "Lowercase project",
                5000m,
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 12, 31),
                true,
                actor.Id),
            CancellationToken.None);

        Assert.Equal("prj-001", result.Code);
        Assert.Equal(2, dbContext.Projects.Count);
    }

    [Fact]
    public async Task Update_requires_matching_row_version_and_updates_mutable_fields()
    {
        var actor = CreateUser(ExpenseWorkflow.Accountant);
        var existing = CreateProject("PRJ-001", rowVersion: 4);
        var dbContext = new FakeDbContext(actor, [existing]);
        var handler = new UpdateProjectCommandHandler(dbContext);

        var result = await handler.Handle(
            new UpdateProjectCommand(
                existing.Id,
                "Updated project",
                7500m,
                new DateOnly(2026, 2, 1),
                new DateOnly(2026, 11, 30),
                false,
                actor.Id,
                existing.RowVersion),
            CancellationToken.None);

        Assert.Equal("Updated project", result.Name);
        Assert.Equal(7500m, result.TotalBudget);
        Assert.False(result.IsActive);
        Assert.Equal(existing.RowVersion, dbContext.OriginalRowVersion);
        Assert.Equal(actor.Id, dbContext.Projects.Single().UpdatedBy);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(9u)]
    public async Task Update_rejects_missing_or_stale_row_version(uint? rowVersion)
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var existing = CreateProject("PRJ-001", rowVersion: 4);
        var dbContext = new FakeDbContext(actor, [existing]);
        var handler = new UpdateProjectCommandHandler(dbContext);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(
                new UpdateProjectCommand(
                    existing.Id,
                    "Updated",
                    7500m,
                    new DateOnly(2026, 2, 1),
                    new DateOnly(2026, 11, 30),
                    true,
                    actor.Id,
                    rowVersion),
                CancellationToken.None));

        Assert.Equal(0, dbContext.SaveCount);
    }

    [Fact]
    public async Task Delete_soft_deletes_project()
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var existing = CreateProject("PRJ-001", rowVersion: 4);
        var dbContext = new FakeDbContext(actor, [existing]);
        var handler = new DeleteProjectCommandHandler(dbContext);

        await handler.Handle(
            new DeleteProjectCommand(existing.Id, actor.Id, existing.RowVersion),
            CancellationToken.None);

        Assert.True(dbContext.Projects.Single().IsDeleted);
        Assert.Equal(actor.Id, dbContext.Projects.Single().UpdatedBy);
        Assert.Equal(1, dbContext.SaveCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(9u)]
    public async Task Delete_rejects_missing_or_stale_row_version(uint? rowVersion)
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var existing = CreateProject("PRJ-001", rowVersion: 4);
        var dbContext = new FakeDbContext(actor, [existing]);
        var handler = new DeleteProjectCommandHandler(dbContext);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(
                new DeleteProjectCommand(existing.Id, actor.Id, rowVersion),
                CancellationToken.None));

        Assert.False(dbContext.Projects.Single().IsDeleted);
        Assert.Equal(0, dbContext.SaveCount);
    }

    [Fact]
    public async Task List_returns_metrics_and_filters_by_active_state()
    {
        var actor = CreateUser(ExpenseWorkflow.Accountant);
        var active = CreateProject("A", rowVersion: 1);
        var inactive = CreateProject("B", rowVersion: 2) with { IsActive = false };
        var dbContext = new FakeDbContext(
            actor,
            [active, inactive],
            [
                new ProjectBudgetTotals(active.Id, 125m, 75m),
                new ProjectBudgetTotals(inactive.Id, 200m, 50m)
            ]);
        var handler = new ListProjectsQueryHandler(dbContext);

        var all = await handler.Handle(
            new ListProjectsQuery(actor.Id),
            CancellationToken.None);
        var onlyActive = await handler.Handle(
            new ListProjectsQuery(actor.Id, true),
            CancellationToken.None);

        Assert.Equal(2, all.Count);
        Assert.Equal(300m, all[0].RemainingBudget);
        Assert.Single(onlyActive);
        Assert.Equal(active.Id, onlyActive[0].Id);
    }

    [Fact]
    public async Task Get_returns_inactive_project_metrics_and_hides_deleted_project()
    {
        var actor = CreateUser(ExpenseWorkflow.Admin);
        var inactive = CreateProject("PRJ-001", rowVersion: 4) with { IsActive = false };
        var dbContext = new FakeDbContext(
            actor,
            [inactive],
            [new ProjectBudgetTotals(inactive.Id, 10m, 20m)]);
        var handler = new GetProjectBudgetQueryHandler(dbContext);

        var result = await handler.Handle(
            new GetProjectBudgetQuery(inactive.Id, actor.Id),
            CancellationToken.None);

        Assert.False(result.IsActive);
        Assert.Equal(470m, result.RemainingBudget);
        var deletedHandler = new GetProjectBudgetQueryHandler(
            new FakeDbContext(actor, [inactive with { IsDeleted = true }]));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            deletedHandler.Handle(
                new GetProjectBudgetQuery(inactive.Id, actor.Id),
                CancellationToken.None));
    }

    [Fact]
    public async Task Project_operations_reject_inactive_actor_and_other_roles()
    {
        var inactiveActor = CreateUser(ExpenseWorkflow.Admin) with { IsActive = false };
        var dbContext = new FakeDbContext(inactiveActor);
        var handler = new CreateProjectCommandHandler(dbContext);
        var command = new CreateProjectCommand(
            "PRJ-001",
            "Project",
            100m,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            true,
            inactiveActor.Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.Handle(command, CancellationToken.None));

        var employee = CreateUser(ExpenseWorkflow.Employee);
        handler = new CreateProjectCommandHandler(new FakeDbContext(employee));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.Handle(
                command with { ActorId = employee.Id },
                CancellationToken.None));
    }

    private static User CreateUser(string role) =>
        new()
        {
            Id = Guid.NewGuid(),
            FullName = "Project Test User",
            Email = $"{Guid.NewGuid():N}@example.test",
            Role = role,
            IsActive = true
        };

    private static User CreateUser(string role, Guid? departmentId) =>
        CreateUser(role) with { DepartmentId = departmentId };

    private static Department CreateDepartment() =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "Finance",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static Project CreateProject(string code, uint rowVersion) =>
        new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            TotalBudget = 500m,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            IsActive = true,
            RowVersion = rowVersion,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

    private sealed class FakeDbContext(
        User actor,
        IReadOnlyCollection<Project>? projects = null,
        IReadOnlyCollection<ProjectBudgetTotals>? projectTotals = null,
        Department? department = null)
        : IApplicationDbContext
    {
        private readonly List<Project> _projects = projects?.ToList() ?? [];
        private readonly List<ExpenseRequest> _expenses = [];
        private readonly IReadOnlyCollection<ProjectBudgetTotals> _projectTotals =
            projectTotals ?? [];

        public IReadOnlyList<Project> Projects => _projects;
        public IReadOnlyList<ExpenseRequest> Expenses => _expenses;
        public uint? OriginalRowVersion { get; private set; }
        public int SaveCount { get; private set; }

        public Task<User?> GetUserAsync(
            Guid userId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(userId == actor.Id ? actor : null);

        public Task<Project?> GetProjectAsync(
            Guid projectId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_projects.SingleOrDefault(
                project => project.Id == projectId && !project.IsDeleted));

        public Task<Project?> GetProjectByCodeAsync(
            string code,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_projects.SingleOrDefault(
                project => project.Code == code && !project.IsDeleted));

        public Task<IReadOnlyList<Project>> GetProjectsAsync(
            bool? isActive,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Project>>(_projects
                .Where(project =>
                    !project.IsDeleted &&
                    (isActive is null || project.IsActive == isActive))
                .OrderBy(project => project.Code)
                .ToList());

        public Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
            IReadOnlyCollection<Guid> projectIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectBudgetTotals>>(_projectTotals
                .Where(totals => projectIds.Contains(totals.ProjectId))
                .ToList());

        public void AddProject(Project project) => _projects.Add(project);

        public void UpdateProject(Project project, uint originalRowVersion)
        {
            var index = _projects.FindIndex(item => item.Id == project.Id);
            _projects[index] = project;
            OriginalRowVersion = originalRowVersion;
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.FromResult(1);
        }

        public Task<ExpenseRequest?> GetExpenseRequestAsync(
            Guid expenseRequestId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_expenses.SingleOrDefault(expense => expense.Id == expenseRequestId));

        public Task<User?> GetUserByEmailAsync(
            string email,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<User?>(null);

        public Task<Department?> GetDepartmentAsync(
            Guid departmentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(department?.Id == departmentId ? department : null);

        public Task<DepartmentBudget?> GetDepartmentBudgetAsync(
            Guid departmentBudgetId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<DepartmentBudget?>(null);

        public Task<DepartmentBudget?> GetDepartmentBudgetByPeriodAsync(
            Guid departmentId,
            int fiscalYear,
            int fiscalMonth,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<DepartmentBudget?>(null);

        public Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
            Guid departmentId,
            int fiscalYear,
            int fiscalMonth,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BudgetTotals(0m, 0m));

        public Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
            Guid departmentId,
            int fiscalYear,
            int fiscalMonth,
            Guid excludedExpenseRequestId,
            CancellationToken cancellationToken = default) =>
            GetDepartmentBudgetTotalsAsync(
                departmentId,
                fiscalYear,
                fiscalMonth,
                cancellationToken);

        public Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
            IReadOnlyCollection<Guid> projectIds,
            Guid excludedExpenseRequestId,
            CancellationToken cancellationToken = default) =>
            GetProjectBudgetTotalsAsync(projectIds, cancellationToken);

        public Task<IReadOnlyList<ApprovalHistory>> GetApprovalHistoriesAsync(
            Guid expenseRequestId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalHistory>>([]);

        public void AddExpenseRequest(ExpenseRequest expenseRequest) =>
            _expenses.Add(expenseRequest);
        public void AddUser(User user) { }
        public void AddDepartmentBudget(DepartmentBudget departmentBudget) { }
        public void UpdateDepartmentBudget(DepartmentBudget budget, uint originalRowVersion) { }
        public void UpdateExpenseRequest(ExpenseRequest expenseRequest, byte[] originalRowVersion) { }
        public void AddApprovalHistory(ApprovalHistory approvalHistory) { }

        public Task<IApplicationDbTransaction> BeginSerializableTransactionAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IApplicationDbTransaction>(new FakeTransaction());

        private sealed class FakeTransaction : IApplicationDbTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
