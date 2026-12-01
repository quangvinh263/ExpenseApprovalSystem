using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseApproval.Application.Tests;

public sealed class BudgetAggregationPersistenceTests
{
    [Fact]
    public async Task Department_totals_include_only_unassigned_expenses_in_period_and_billable_states()
    {
        await using var context = CreateContext();
        var departmentId = Guid.NewGuid();
        var otherDepartmentId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var periodStart = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        context.ExpenseRequests.AddRange(
            CreateExpense(departmentId, null, "PendingApproval", 10, periodStart),
            CreateExpense(departmentId, null, "Approved", 20, periodStart),
            CreateExpense(departmentId, null, "Paid", 30, periodStart),
            CreateExpense(departmentId, null, "Draft", 40, periodStart),
            CreateExpense(departmentId, null, "Submitted", 50, periodStart),
            CreateExpense(departmentId, null, "Rejected", 60, periodStart),
            CreateExpense(departmentId, projectId, "PendingApproval", 70, periodStart),
            CreateExpense(otherDepartmentId, null, "PendingApproval", 80, periodStart),
            CreateExpense(departmentId, null, "Approved", 90, periodStart.AddMonths(1)));
        await context.SaveChangesAsync();

        var totals = await context.GetDepartmentBudgetTotalsAsync(
            departmentId,
            2026,
            4);

        Assert.Equal(30m, totals.CommittedAmount);
        Assert.Equal(30m, totals.SpentAmount);
    }

    [Fact]
    public async Task Project_totals_include_only_matching_project_and_billable_states()
    {
        await using var context = CreateContext();
        var projectId = Guid.NewGuid();
        var otherProjectId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        context.ExpenseRequests.AddRange(
            CreateExpense(Guid.NewGuid(), projectId, "PendingApproval", 11, createdAt),
            CreateExpense(Guid.NewGuid(), projectId, "Approved", 19, createdAt),
            CreateExpense(Guid.NewGuid(), projectId, "Paid", 25, createdAt),
            CreateExpense(Guid.NewGuid(), projectId, "Draft", 31, createdAt),
            CreateExpense(Guid.NewGuid(), projectId, "Submitted", 37, createdAt),
            CreateExpense(Guid.NewGuid(), projectId, "Rejected", 41, createdAt),
            CreateExpense(Guid.NewGuid(), otherProjectId, "Approved", 100, createdAt));
        await context.SaveChangesAsync();

        var totals = await context.GetProjectBudgetTotalsAsync([projectId]);

        var projectTotals = Assert.Single(totals);
        Assert.Equal(projectId, projectTotals.ProjectId);
        Assert.Equal(30m, projectTotals.CommittedAmount);
        Assert.Equal(25m, projectTotals.SpentAmount);
    }

    [Fact]
    public async Task Empty_project_aggregation_returns_no_rows()
    {
        await using var context = CreateContext();

        var totals = await context.GetProjectBudgetTotalsAsync([]);

        Assert.Empty(totals);
    }

    [Fact]
    public async Task Empty_department_aggregation_returns_zero_totals()
    {
        await using var context = CreateContext();

        var totals = await context.GetDepartmentBudgetTotalsAsync(
            Guid.NewGuid(),
            2026,
            4);

        Assert.Equal(0m, totals.CommittedAmount);
        Assert.Equal(0m, totals.SpentAmount);
    }

    [Fact]
    public async Task Department_totals_can_exclude_the_expense_being_approved()
    {
        await using var context = CreateContext();
        var departmentId = Guid.NewGuid();
        var periodStart = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var current = CreateExpense(departmentId, null, "PendingApproval", 25, periodStart);
        context.ExpenseRequests.AddRange(
            current,
            CreateExpense(departmentId, null, "PendingApproval", 15, periodStart));
        await context.SaveChangesAsync();

        var totals = await context.GetDepartmentBudgetTotalsAsync(
            departmentId,
            2026,
            4,
            current.Id);

        Assert.Equal(15m, totals.CommittedAmount);
        Assert.Equal(0m, totals.SpentAmount);
    }

    [Fact]
    public async Task Project_totals_can_exclude_the_expense_being_approved()
    {
        await using var context = CreateContext();
        var projectId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var current = CreateExpense(Guid.NewGuid(), projectId, "PendingApproval", 25, createdAt);
        context.ExpenseRequests.AddRange(
            current,
            CreateExpense(Guid.NewGuid(), projectId, "Approved", 15, createdAt));
        await context.SaveChangesAsync();

        var totals = await context.GetProjectBudgetTotalsAsync(
            [projectId],
            current.Id);

        var result = Assert.Single(totals);
        Assert.Equal(15m, result.CommittedAmount);
        Assert.Equal(0m, result.SpentAmount);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private static ExpenseRequest CreateExpense(
        Guid departmentId,
        Guid? projectId,
        string status,
        decimal amount,
        DateTimeOffset createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            RequesterId = Guid.NewGuid(),
            DepartmentId = departmentId,
            ProjectId = projectId,
            Amount = amount,
            Category = "Other",
            Reason = "Budget aggregation test",
            Status = status,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
            RowVersion = [1]
        };
}
