using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Application.Expenses;
using ExpenseApproval.Application.Projects;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using Xunit;

namespace ExpenseApproval.Application.Tests;

public sealed class ExpenseBudgetEnforcementTests
{
    [Fact]
    public async Task Submit_accepts_expense_that_exactly_uses_remaining_department_budget()
    {
        var scenario = CreateDepartmentScenario(expenseAmount: 100m, allocatedAmount: 100m);

        await Submit(scenario.Context, scenario.Expense);

        Assert.Equal(ExpenseWorkflow.PendingApproval, scenario.Context.Expenses.Single().Status);
        Assert.Equal(ExpenseWorkflow.SubmitAction, Assert.Single(scenario.Context.Histories).Action);
        Assert.Equal(1, scenario.Context.CommittedTransactions);
    }

    [Fact]
    public async Task Submit_rejects_expense_one_vnd_over_department_budget_without_audit_or_transition()
    {
        var scenario = CreateDepartmentScenario(expenseAmount: 101m, allocatedAmount: 100m);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            Submit(scenario.Context, scenario.Expense));

        Assert.Equal(ExpenseWorkflow.Draft, scenario.Context.Expenses.Single().Status);
        Assert.Empty(scenario.Context.Histories);
        Assert.Equal(0, scenario.Context.SaveCount);
    }

    [Fact]
    public async Task Submit_rejects_department_expense_when_period_budget_is_missing()
    {
        var scenario = CreateDepartmentScenario(
            expenseAmount: 25m,
            allocatedAmount: null);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            Submit(scenario.Context, scenario.Expense));

        Assert.Equal(ExpenseWorkflow.Draft, scenario.Context.Expenses.Single().Status);
        Assert.Empty(scenario.Context.Histories);
        Assert.Equal(0, scenario.Context.SaveCount);
    }

    [Fact]
    public async Task Submit_rejects_project_expense_if_project_was_deactivated_after_draft_creation()
    {
        var scenario = CreateProjectScenario(
            expenseAmount: 25m,
            totalBudget: 100m,
            isActive: false);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            Submit(scenario.Context, scenario.Expense));

        Assert.Equal(ExpenseWorkflow.Draft, scenario.Context.Expenses.Single().Status);
        Assert.Empty(scenario.Context.Histories);
        Assert.Equal(0, scenario.Context.SaveCount);
    }

    [Fact]
    public async Task Submit_accepts_project_expense_that_exactly_uses_remaining_budget()
    {
        var projectId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var departmentId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 4, 15, 0, 0, 0, TimeSpan.Zero);
        var existingCommitted = CreateExpense(
            30m,
            requesterId,
            departmentId,
            createdAt) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.PendingApproval
        };
        var existingPaid = CreateExpense(
            20m,
            requesterId,
            departmentId,
            createdAt) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.Paid
        };
        var expense = CreateExpense(50m, requesterId, departmentId, createdAt) with
        {
            ProjectId = projectId
        };
        var department = CreateDepartment(departmentId);
        var requester = CreateUser(requesterId, department.Id);
        var project = CreateProject(projectId, 100m, isActive: true);
        var context = new ExpenseEnforcementTestContext(
            expenses: [existingCommitted, existingPaid, expense],
            users: [requester],
            departments: [department],
            projects: [project]);

        await Submit(context, expense);

        Assert.Equal(ExpenseWorkflow.PendingApproval, context.Expenses
            .Single(candidate => candidate.Id == expense.Id).Status);
    }

    [Fact]
    public async Task Submit_rejects_project_expense_one_vnd_over_remaining_budget()
    {
        var projectId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var departmentId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 4, 15, 0, 0, 0, TimeSpan.Zero);
        var existing = CreateExpense(50m, requesterId, departmentId, createdAt) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.Approved
        };
        var expense = CreateExpense(51m, requesterId, departmentId, createdAt) with
        {
            ProjectId = projectId
        };
        var department = CreateDepartment(departmentId);
        var context = new ExpenseEnforcementTestContext(
            expenses: [existing, expense],
            users: [CreateUser(requesterId, department.Id)],
            departments: [department],
            projects: [CreateProject(projectId, 100m, isActive: true)]);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            Submit(context, expense));

        Assert.Equal(ExpenseWorkflow.Draft, context.Expenses
            .Single(candidate => candidate.Id == expense.Id).Status);
        Assert.Empty(context.Histories);
    }

    [Fact]
    public async Task Concurrent_submissions_cannot_commit_more_than_department_budget()
    {
        var first = CreateExpense(amount: 100m);
        var second = CreateExpense(
            amount: 100m,
            requesterId: first.RequesterId,
            departmentId: first.DepartmentId,
            createdAt: first.CreatedAt);
        var department = CreateDepartment(first.DepartmentId);
        var requester = CreateUser(first.RequesterId, department.Id);
        var budget = CreateDepartmentBudget(department.Id, first.CreatedAt, 100m);
        var context = new ExpenseEnforcementTestContext(
            expenses: [first, second],
            users: [requester],
            departments: [department],
            departmentBudgets: [budget]);
        var handler = new SubmitExpenseCommandHandler(context);

        var results = await Task.WhenAll(
            AttemptSubmit(handler, first),
            AttemptSubmit(handler, second));

        Assert.Equal(1, results.Count(result => result is null));
        Assert.Equal(1, results.Count(result => result is BudgetEnforcementException));
        Assert.Equal(
            100m,
            context.Expenses
                .Where(expense => expense.Status == ExpenseWorkflow.PendingApproval)
                .Sum(expense => expense.Amount));
        Assert.Single(context.Histories);
    }

    [Fact]
    public async Task Approve_excludes_its_own_pending_amount_from_department_totals()
    {
        var scenario = CreatePendingApprovalScenario(
            expenseAmount: 100m,
            allocatedAmount: 100m);

        await Approve(scenario.Context, scenario.Expense, scenario.Approver);

        Assert.Equal(ExpenseWorkflow.Approved, scenario.Context.Expenses.Single().Status);
        Assert.Equal(ExpenseWorkflow.ApproveAction, Assert.Single(scenario.Context.Histories).Action);
        Assert.Equal(1, scenario.Context.CommittedTransactions);
    }

    [Fact]
    public async Task Approve_excludes_its_own_pending_amount_from_project_totals()
    {
        var scenario = CreateProjectPendingApprovalScenario(
            expenseAmount: 100m,
            totalBudget: 100m,
            isActive: true);

        await Approve(scenario.Context, scenario.Expense, scenario.Approver);

        Assert.Equal(ExpenseWorkflow.Approved, scenario.Context.Expenses.Single().Status);
        Assert.Equal(1, scenario.Context.CommittedTransactions);
    }

    [Fact]
    public async Task Approve_rejects_insufficient_budget_without_approving_or_adding_history()
    {
        var scenario = CreatePendingApprovalScenario(
            expenseAmount: 50m,
            allocatedAmount: 100m,
            otherCommittedAmount: 60m);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            Approve(scenario.Context, scenario.Expense, scenario.Approver));

        Assert.Equal(ExpenseWorkflow.PendingApproval, scenario.Context.Expenses
            .Single(expense => expense.Id == scenario.Expense.Id).Status);
        Assert.Empty(scenario.Context.Histories);
        Assert.Equal(0, scenario.Context.SaveCount);
    }

    [Fact]
    public async Task Approve_rejects_project_deactivated_after_submit()
    {
        var scenario = CreateProjectPendingApprovalScenario(
            expenseAmount: 25m,
            totalBudget: 100m,
            isActive: false);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            Approve(scenario.Context, scenario.Expense, scenario.Approver));

        Assert.Equal(ExpenseWorkflow.PendingApproval, scenario.Context.Expenses.Single().Status);
        Assert.Empty(scenario.Context.Histories);
    }

    [Fact]
    public async Task Reject_releases_department_commitment_for_the_next_submission()
    {
        var firstExpense = CreateExpense(amount: 100m) with
        {
            Status = ExpenseWorkflow.PendingApproval,
            CurrentApproverRole = ExpenseWorkflow.TeamLead
        };
        var nextExpense = CreateExpense(
            amount: 100m,
            requesterId: firstExpense.RequesterId,
            departmentId: firstExpense.DepartmentId,
            createdAt: firstExpense.CreatedAt);
        var department = CreateDepartment(firstExpense.DepartmentId);
        var requester = CreateUser(firstExpense.RequesterId, department.Id);
        var approver = CreateUser(Guid.NewGuid(), department.Id, ExpenseWorkflow.TeamLead);
        var context = new ExpenseEnforcementTestContext(
            expenses: [firstExpense, nextExpense],
            users: [requester, approver],
            departments: [department],
            departmentBudgets:
            [
                CreateDepartmentBudget(department.Id, firstExpense.CreatedAt, 100m)
            ]);

        await new RejectExpenseCommandHandler(context).Handle(
            new RejectExpenseCommand(
                firstExpense.Id,
                approver.Id,
                "Not eligible",
                firstExpense.RowVersion),
            CancellationToken.None);
        await Submit(context, nextExpense);

        Assert.Equal(ExpenseWorkflow.Rejected, context.Expenses
            .Single(expense => expense.Id == firstExpense.Id).Status);
        Assert.Equal(ExpenseWorkflow.PendingApproval, context.Expenses
            .Single(expense => expense.Id == nextExpense.Id).Status);
        Assert.Equal(
            [ExpenseWorkflow.RejectAction, ExpenseWorkflow.SubmitAction],
            context.Histories.Select(history => history.Action));
    }

    [Fact]
    public async Task Set_department_budget_rejects_ceiling_below_committed_and_spent_amounts()
    {
        var department = CreateDepartment(Guid.NewGuid());
        var actor = CreateUser(Guid.NewGuid(), department.Id, ExpenseWorkflow.Admin);
        var budget = CreateDepartmentBudget(
            department.Id,
            new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero),
            100m) with { RowVersion = 4 };
        var committed = CreateExpense(50m, departmentId: department.Id) with
        {
            Status = ExpenseWorkflow.PendingApproval
        };
        var paid = CreateExpense(20m, departmentId: department.Id) with
        {
            Status = ExpenseWorkflow.Paid
        };
        var context = new ExpenseEnforcementTestContext(
            expenses: [committed, paid],
            users: [actor],
            departments: [department],
            departmentBudgets: [budget]);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            new SetDepartmentBudgetCommandHandler(context).Handle(
                new SetDepartmentBudgetCommand(
                    department.Id,
                    budget.FiscalYear,
                    budget.FiscalMonth,
                    69m,
                    actor.Id,
                    budget.RowVersion),
                CancellationToken.None));

        Assert.Equal(100m, context.DepartmentBudgets.Single().AllocatedAmount);
        Assert.Equal(0, context.SaveCount);
    }

    [Fact]
    public async Task Update_project_allows_ceiling_equal_to_committed_and_spent_amounts()
    {
        var department = CreateDepartment(Guid.NewGuid());
        var actor = CreateUser(Guid.NewGuid(), department.Id, ExpenseWorkflow.Accountant);
        var projectId = Guid.NewGuid();
        var project = CreateProject(projectId, 100m, isActive: true) with { RowVersion = 4 };
        var committed = CreateExpense(50m, departmentId: department.Id) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.Approved
        };
        var paid = CreateExpense(20m, departmentId: department.Id) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.Paid
        };
        var context = new ExpenseEnforcementTestContext(
            expenses: [committed, paid],
            users: [actor],
            departments: [department],
            projects: [project]);

        var result = await new UpdateProjectCommandHandler(context).Handle(
            new UpdateProjectCommand(
                project.Id,
                project.Name,
                70m,
                project.StartDate,
                project.EndDate,
                project.IsActive,
                actor.Id,
                project.RowVersion),
            CancellationToken.None);

        Assert.Equal(70m, result.TotalBudget);
        Assert.Equal(70m, context.Projects.Single().TotalBudget);
        Assert.Equal(1, context.CommittedTransactions);
    }

    [Fact]
    public async Task Update_project_rejects_ceiling_below_committed_and_spent_amounts()
    {
        var department = CreateDepartment(Guid.NewGuid());
        var actor = CreateUser(Guid.NewGuid(), department.Id, ExpenseWorkflow.Admin);
        var projectId = Guid.NewGuid();
        var project = CreateProject(projectId, 100m, isActive: true) with { RowVersion = 4 };
        var committed = CreateExpense(50m, departmentId: department.Id) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.PendingApproval
        };
        var paid = CreateExpense(20m, departmentId: department.Id) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.Paid
        };
        var context = new ExpenseEnforcementTestContext(
            expenses: [committed, paid],
            users: [actor],
            departments: [department],
            projects: [project]);

        await Assert.ThrowsAsync<BudgetEnforcementException>(() =>
            new UpdateProjectCommandHandler(context).Handle(
                new UpdateProjectCommand(
                    project.Id,
                    project.Name,
                    69m,
                    project.StartDate,
                    project.EndDate,
                    project.IsActive,
                    actor.Id,
                    project.RowVersion),
                CancellationToken.None));

        Assert.Equal(100m, context.Projects.Single().TotalBudget);
        Assert.Equal(0, context.SaveCount);
    }

    private static async Task<Guid> Submit(
        ExpenseEnforcementTestContext context,
        ExpenseRequest expense) =>
        await new SubmitExpenseCommandHandler(context).Handle(
            new SubmitExpenseCommand(expense.Id, expense.RequesterId, expense.RowVersion),
            CancellationToken.None);

    private static async Task<Guid> Approve(
        ExpenseEnforcementTestContext context,
        ExpenseRequest expense,
        User approver) =>
        await new ApproveExpenseCommandHandler(context).Handle(
            new ApproveExpenseCommand(
                expense.Id,
                approver.Id,
                null,
                expense.RowVersion),
            CancellationToken.None);

    private static async Task<Exception?> AttemptSubmit(
        SubmitExpenseCommandHandler handler,
        ExpenseRequest expense)
    {
        try
        {
            await handler.Handle(
                new SubmitExpenseCommand(
                    expense.Id,
                    expense.RequesterId,
                    expense.RowVersion),
                CancellationToken.None);
            return null;
        }
        catch (Exception exception) when (
            exception is BudgetEnforcementException or ConflictException)
        {
            return exception;
        }
    }

    private static (ExpenseEnforcementTestContext Context, ExpenseRequest Expense)
        CreateDepartmentScenario(decimal expenseAmount, decimal? allocatedAmount)
    {
        var expense = CreateExpense(expenseAmount);
        var department = CreateDepartment(expense.DepartmentId);
        var requester = CreateUser(expense.RequesterId, department.Id);
        IReadOnlyCollection<DepartmentBudget> budgets = allocatedAmount is decimal amount
            ? [CreateDepartmentBudget(department.Id, expense.CreatedAt, amount)]
            : [];
        return (
            new ExpenseEnforcementTestContext(
                expenses: [expense],
                users: [requester],
                departments: [department],
                departmentBudgets: budgets),
            expense);
    }

    private static (ExpenseEnforcementTestContext Context, ExpenseRequest Expense)
        CreateProjectScenario(decimal expenseAmount, decimal totalBudget, bool isActive)
    {
        var projectId = Guid.NewGuid();
        var expense = CreateExpense(expenseAmount) with { ProjectId = projectId };
        var department = CreateDepartment(expense.DepartmentId);
        var requester = CreateUser(expense.RequesterId, department.Id);
        var project = CreateProject(projectId, totalBudget, isActive);
        return (
            new ExpenseEnforcementTestContext(
                expenses: [expense],
                users: [requester],
                departments: [department],
                projects: [project]),
            expense);
    }

    private static (
        ExpenseEnforcementTestContext Context,
        ExpenseRequest Expense,
        User Approver) CreatePendingApprovalScenario(
            decimal expenseAmount,
            decimal allocatedAmount,
            decimal otherCommittedAmount = 0m)
    {
        var expense = CreateExpense(expenseAmount) with
        {
            Status = ExpenseWorkflow.PendingApproval,
            CurrentApproverRole = ExpenseWorkflow.TeamLead
        };
        var department = CreateDepartment(expense.DepartmentId);
        var requester = CreateUser(expense.RequesterId, department.Id);
        var approver = CreateUser(
            Guid.NewGuid(),
            department.Id,
            ExpenseWorkflow.TeamLead);
        var expenses = new List<ExpenseRequest> { expense };
        if (otherCommittedAmount > 0m)
        {
            expenses.Add(CreateExpense(
                otherCommittedAmount,
                requesterId: requester.Id,
                departmentId: department.Id,
                createdAt: expense.CreatedAt) with
            {
                Status = ExpenseWorkflow.Approved
            });
        }

        return (
            new ExpenseEnforcementTestContext(
                expenses: expenses,
                users: [requester, approver],
                departments: [department],
                departmentBudgets:
                [
                    CreateDepartmentBudget(
                        department.Id,
                        expense.CreatedAt,
                        allocatedAmount)
                ]),
            expense,
            approver);
    }

    private static (
        ExpenseEnforcementTestContext Context,
        ExpenseRequest Expense,
        User Approver) CreateProjectPendingApprovalScenario(
            decimal expenseAmount,
            decimal totalBudget,
            bool isActive)
    {
        var projectId = Guid.NewGuid();
        var expense = CreateExpense(expenseAmount) with
        {
            ProjectId = projectId,
            Status = ExpenseWorkflow.PendingApproval,
            CurrentApproverRole = ExpenseWorkflow.TeamLead
        };
        var department = CreateDepartment(expense.DepartmentId);
        var requester = CreateUser(expense.RequesterId, department.Id);
        var approver = CreateUser(
            Guid.NewGuid(),
            department.Id,
            ExpenseWorkflow.TeamLead);
        return (
            new ExpenseEnforcementTestContext(
                expenses: [expense],
                users: [requester, approver],
                departments: [department],
                projects: [CreateProject(projectId, totalBudget, isActive)]),
            expense,
            approver);
    }

    private static ExpenseRequest CreateExpense(
        decimal amount,
        Guid? requesterId = null,
        Guid? departmentId = null,
        DateTimeOffset? createdAt = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            RequesterId = requesterId ?? Guid.NewGuid(),
            DepartmentId = departmentId ?? Guid.NewGuid(),
            Amount = amount,
            Category = "Travel",
            Reason = "Business travel",
            Status = ExpenseWorkflow.Draft,
            CreatedAt = createdAt ?? new DateTimeOffset(2026, 4, 15, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
            RowVersion = [1]
        };

    private static Department CreateDepartment(Guid id) =>
        new()
        {
            Id = id,
            Name = "Finance",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static User CreateUser(
        Guid id,
        Guid departmentId,
        string role = ExpenseWorkflow.Employee) =>
        new()
        {
            Id = id,
            FullName = "Budget Test User",
            Email = $"{id:N}@example.test",
            Role = role,
            DepartmentId = departmentId,
            IsActive = true
        };

    private static DepartmentBudget CreateDepartmentBudget(
        Guid departmentId,
        DateTimeOffset createdAt,
        decimal amount) =>
        new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            FiscalYear = createdAt.Year,
            FiscalMonth = (short)createdAt.Month,
            AllocatedAmount = amount
        };

    private static Project CreateProject(Guid id, decimal totalBudget, bool isActive) =>
        new()
        {
            Id = id,
            Code = $"PRJ-{id:N}"[..12],
            Name = "Test project",
            TotalBudget = totalBudget,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            IsActive = isActive
        };
}
