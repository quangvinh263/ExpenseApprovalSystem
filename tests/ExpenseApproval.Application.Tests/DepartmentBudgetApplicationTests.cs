using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using Xunit;

namespace ExpenseApproval.Application.Tests;

public sealed class DepartmentBudgetApplicationTests
{
    [Fact]
    public async Task Set_creates_budget_and_records_actor_audit()
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Admin, department.Id);
        var dbContext = new FakeDbContext(actor, department);
        var handler = new SetDepartmentBudgetCommandHandler(dbContext);

        var result = await handler.Handle(
            new SetDepartmentBudgetCommand(
                department.Id,
                2026,
                4,
                1250m,
                actor.Id),
            CancellationToken.None);

        Assert.Equal(department.Id, result.DepartmentId);
        Assert.Equal(1250m, result.AllocatedAmount);
        Assert.Equal(actor.Id, dbContext.Budget!.CreatedBy);
        Assert.Equal(actor.Id, dbContext.Budget.UpdatedBy);
        Assert.Equal(1, dbContext.SaveCount);
    }

    [Fact]
    public async Task Set_updates_budget_when_row_version_matches()
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Accountant, department.Id);
        var existing = CreateBudget(department.Id, 125);
        var dbContext = new FakeDbContext(actor, department, existing);
        var handler = new SetDepartmentBudgetCommandHandler(dbContext);

        var result = await handler.Handle(
            new SetDepartmentBudgetCommand(
                department.Id,
                existing.FiscalYear,
                existing.FiscalMonth,
                2400m,
                actor.Id,
                existing.RowVersion),
            CancellationToken.None);

        Assert.Equal(existing.Id, result.Id);
        Assert.Equal(2400m, result.AllocatedAmount);
        Assert.Equal(existing.RowVersion, dbContext.OriginalRowVersion);
        Assert.Equal(actor.Id, dbContext.Budget!.UpdatedBy);
        Assert.Equal(1, dbContext.SaveCount);
    }

    [Fact]
    public async Task Set_creates_new_active_row_when_matching_budget_is_soft_deleted()
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Admin, department.Id);
        var deleted = CreateBudget(department.Id, 125) with { IsDeleted = true };
        var dbContext = new FakeDbContext(actor, department, deleted);
        var handler = new SetDepartmentBudgetCommandHandler(dbContext);

        var result = await handler.Handle(
            new SetDepartmentBudgetCommand(
                department.Id,
                deleted.FiscalYear,
                deleted.FiscalMonth,
                2400m,
                actor.Id),
            CancellationToken.None);

        Assert.NotEqual(deleted.Id, result.Id);
        Assert.False(dbContext.Budget!.IsDeleted);
        Assert.Equal(1, dbContext.SaveCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(126u)]
    public async Task Set_rejects_missing_or_stale_row_version(uint? rowVersion)
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Admin, department.Id);
        var existing = CreateBudget(department.Id, 125);
        var dbContext = new FakeDbContext(actor, department, existing);
        var handler = new SetDepartmentBudgetCommandHandler(dbContext);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(
                new SetDepartmentBudgetCommand(
                    department.Id,
                    existing.FiscalYear,
                    existing.FiscalMonth,
                    2400m,
                    actor.Id,
                    rowVersion),
                CancellationToken.None));

        Assert.Equal(0, dbContext.SaveCount);
    }

    [Fact]
    public async Task Set_rejects_inactive_or_non_admin_actor()
    {
        var department = CreateDepartment();
        var inactiveActor = CreateUser(ExpenseWorkflow.Admin, department.Id) with
        {
            IsActive = false
        };
        var dbContext = new FakeDbContext(inactiveActor, department);
        var handler = new SetDepartmentBudgetCommandHandler(dbContext);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.Handle(
                new SetDepartmentBudgetCommand(
                    department.Id,
                    2026,
                    4,
                    100m,
                    inactiveActor.Id),
                CancellationToken.None));

        var employee = CreateUser(ExpenseWorkflow.Employee, department.Id);
        dbContext = new FakeDbContext(employee, department);
        handler = new SetDepartmentBudgetCommandHandler(dbContext);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.Handle(
                new SetDepartmentBudgetCommand(
                    department.Id,
                    2026,
                    4,
                    100m,
                    employee.Id),
                CancellationToken.None));
    }

    [Theory]
    [InlineData(-1, 2026, 4)]
    [InlineData(100, 2026, 0)]
    [InlineData(100, 10000, 4)]
    public async Task Set_rejects_invalid_budget_or_period(
        decimal amount,
        int fiscalYear,
        int fiscalMonth)
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Admin, department.Id);
        var dbContext = new FakeDbContext(actor, department);
        var handler = new SetDepartmentBudgetCommandHandler(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            handler.Handle(
                new SetDepartmentBudgetCommand(
                    department.Id,
                    fiscalYear,
                    fiscalMonth,
                    amount,
                    actor.Id),
                CancellationToken.None));

        Assert.Equal(0, dbContext.SaveCount);
    }

    [Fact]
    public async Task Get_returns_accurate_usage_and_remaining_budget()
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Manager, department.Id);
        var budget = CreateBudget(department.Id, 125) with
        {
            AllocatedAmount = 500m
        };
        var dbContext = new FakeDbContext(
            actor,
            department,
            budget,
            new BudgetTotals(120m, 80m));
        var handler = new GetDepartmentBudgetQueryHandler(dbContext);

        var result = await handler.Handle(
            new GetDepartmentBudgetQuery(
                department.Id,
                budget.FiscalYear,
                budget.FiscalMonth,
                actor.Id),
            CancellationToken.None);

        Assert.Equal(120m, result.CommittedAmount);
        Assert.Equal(80m, result.SpentAmount);
        Assert.Equal(300m, result.RemainingBudget);
    }

    [Fact]
    public async Task Get_forbids_manager_from_reading_another_department()
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.TeamLead, Guid.NewGuid());
        var dbContext = new FakeDbContext(actor, department);
        var handler = new GetDepartmentBudgetQueryHandler(dbContext);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.Handle(
                new GetDepartmentBudgetQuery(
                    department.Id,
                    2026,
                    4,
                    actor.Id),
                CancellationToken.None));
    }

    [Fact]
    public async Task Get_returns_zero_usage_when_no_expenses_are_found()
    {
        var department = CreateDepartment();
        var actor = CreateUser(ExpenseWorkflow.Accountant, department.Id);
        var budget = CreateBudget(department.Id, 125) with
        {
            AllocatedAmount = 500m
        };
        var dbContext = new FakeDbContext(
            actor,
            department,
            budget,
            new BudgetTotals(0m, 0m));
        var handler = new GetDepartmentBudgetQueryHandler(dbContext);

        var result = await handler.Handle(
            new GetDepartmentBudgetQuery(
                department.Id,
                budget.FiscalYear,
                budget.FiscalMonth,
                actor.Id),
            CancellationToken.None);

        Assert.Equal(0m, result.CommittedAmount);
        Assert.Equal(0m, result.SpentAmount);
        Assert.Equal(500m, result.RemainingBudget);
    }

    private static Department CreateDepartment() =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "Finance",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static User CreateUser(string role, Guid? departmentId) =>
        new()
        {
            Id = Guid.NewGuid(),
            FullName = "Budget Test User",
            Email = $"{Guid.NewGuid():N}@example.test",
            Role = role,
            DepartmentId = departmentId,
            IsActive = true
        };

    private static DepartmentBudget CreateBudget(Guid departmentId, uint rowVersion) =>
        new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            FiscalYear = 2026,
            FiscalMonth = 4,
            AllocatedAmount = 1000m,
            RowVersion = rowVersion,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

    private sealed class FakeDbContext(
        User actor,
        Department department,
        DepartmentBudget? existingBudget = null,
        BudgetTotals? usage = null)
        : IApplicationDbContext
    {
        public DepartmentBudget? Budget { get; private set; } = existingBudget;
        public uint? OriginalRowVersion { get; private set; }
        public int SaveCount { get; private set; }

        public Task<User?> GetUserAsync(
            Guid userId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(userId == actor.Id ? actor : null);

        public Task<Department?> GetDepartmentAsync(
            Guid departmentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(departmentId == department.Id ? department : null);

        public Task<DepartmentBudget?> GetDepartmentBudgetByPeriodAsync(
            Guid departmentId,
            int fiscalYear,
            int fiscalMonth,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                Budget is { IsDeleted: false } budget &&
                budget.DepartmentId == departmentId &&
                budget.FiscalYear == fiscalYear &&
                budget.FiscalMonth == fiscalMonth
                    ? budget
                    : null);

        public Task<DepartmentBudget?> GetDepartmentBudgetAsync(
            Guid departmentBudgetId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Budget?.Id == departmentBudgetId ? Budget : null);

        public Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
            Guid departmentId,
            int fiscalYear,
            int fiscalMonth,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(usage ?? new BudgetTotals(0m, 0m));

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

        public void AddDepartmentBudget(DepartmentBudget departmentBudget) =>
            Budget = departmentBudget;

        public void UpdateDepartmentBudget(
            DepartmentBudget departmentBudget,
            uint originalRowVersion)
        {
            Budget = departmentBudget;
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
            Task.FromResult<ExpenseRequest?>(null);

        public Task<User?> GetUserByEmailAsync(
            string email,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<User?>(null);

        public Task<Project?> GetProjectAsync(
            Guid projectId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Project?>(null);

        public Task<Project?> GetProjectByCodeAsync(
            string code,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Project?>(null);

        public Task<IReadOnlyList<Project>> GetProjectsAsync(
            bool? isActive,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Project>>([]);

        public Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
            IReadOnlyCollection<Guid> projectIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectBudgetTotals>>([]);

        public Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
            IReadOnlyCollection<Guid> projectIds,
            Guid excludedExpenseRequestId,
            CancellationToken cancellationToken = default) =>
            GetProjectBudgetTotalsAsync(projectIds, cancellationToken);

        public Task<IReadOnlyList<ApprovalHistory>> GetApprovalHistoriesAsync(
            Guid expenseRequestId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalHistory>>([]);

        public void AddExpenseRequest(ExpenseRequest expenseRequest) { }
        public void AddUser(User user) { }
        public void AddProject(Project project) { }
        public void UpdateProject(Project project, uint originalRowVersion) { }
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
