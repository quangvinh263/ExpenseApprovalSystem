using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using Moq;
using Xunit;

namespace ExpenseApproval.Api.Tests;

public sealed class BudgetsControllerIntegrationTests
{
    [Theory]
    [InlineData(ExpenseWorkflow.Admin)]
    [InlineData(ExpenseWorkflow.Accountant)]
    public async Task Admin_or_accountant_can_create_budget_and_actor_comes_from_claim(
        string role)
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var departmentId = Guid.NewGuid();
        var actor = CreateUser(actorId, role, null);
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(actor);
        factory.DbContextMock
            .Setup(context => context.GetDepartmentAsync(
                departmentId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateDepartment(departmentId));
        factory.DbContextMock
            .Setup(context => context.GetDepartmentBudgetByPeriodAsync(
                departmentId,
                2026,
                4,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DepartmentBudget?)null);
        factory.DbContextMock
            .Setup(context => context.GetDepartmentBudgetTotalsAsync(
                departmentId,
                2026,
                4,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExpenseApproval.Application.Budgets.BudgetTotals(0m, 0m));
        factory.DbContextMock
            .Setup(context => context.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        DepartmentBudget? created = null;
        factory.DbContextMock
            .Setup(context => context.AddDepartmentBudget(It.IsAny<DepartmentBudget>()))
            .Callback<DepartmentBudget>(budget => created = budget);

        using var client = factory.CreateAuthenticatedClient(
            role,
            actorId);
        var response = await client.PutAsJsonAsync(
            "/api/budgets",
            new
            {
                departmentId,
                fiscalYear = 2026,
                fiscalMonth = 4,
                allocatedAmount = 12500m
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(created);
        Assert.Equal(actorId, created.CreatedBy);
        Assert.Equal(actorId, created.UpdatedBy);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            departmentId,
            body.RootElement.GetProperty("data").GetProperty("departmentId").GetGuid());
    }

    [Fact]
    public async Task Employee_cannot_write_department_budget()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Employee,
            Guid.NewGuid());

        var response = await client.PutAsJsonAsync(
            "/api/budgets",
            new
            {
                departmentId = Guid.NewGuid(),
                fiscalYear = 2026,
                fiscalMonth = 4,
                allocatedAmount = 100m
            });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Manager_can_read_own_department_budget_and_metrics()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var departmentId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var actor = CreateUser(actorId, ExpenseWorkflow.Manager, departmentId);
        var budget = new DepartmentBudget
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            FiscalYear = 2026,
            FiscalMonth = 4,
            AllocatedAmount = 500m,
            RowVersion = 31,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(actor);
        factory.DbContextMock
            .Setup(context => context.GetDepartmentAsync(
                departmentId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateDepartment(departmentId));
        factory.DbContextMock
            .Setup(context => context.GetDepartmentBudgetByPeriodAsync(
                departmentId,
                2026,
                4,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(budget);
        factory.DbContextMock
            .Setup(context => context.GetDepartmentBudgetTotalsAsync(
                departmentId,
                2026,
                4,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExpenseApproval.Application.Budgets.BudgetTotals(100m, 50m));

        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Manager,
            actorId);
        var response = await client.GetAsync(
            $"/api/budgets?departmentId={departmentId}&fiscalYear=2026&fiscalMonth=4");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(100m, data.GetProperty("committedAmount").GetDecimal());
        Assert.Equal(50m, data.GetProperty("spentAmount").GetDecimal());
        Assert.Equal(350m, data.GetProperty("remainingBudget").GetDecimal());
        Assert.Equal(31u, data.GetProperty("rowVersion").GetUInt32());
    }

    [Fact]
    public async Task Team_lead_cannot_read_another_department_budget()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var actor = CreateUser(actorId, ExpenseWorkflow.TeamLead, Guid.NewGuid());
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(actor);
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.TeamLead,
            actorId);

        var response = await client.GetAsync(
            $"/api/budgets?departmentId={Guid.NewGuid()}&fiscalYear=2026&fiscalMonth=4");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static User CreateUser(Guid id, string role, Guid? departmentId) =>
        new()
        {
            Id = id,
            FullName = "Budget API User",
            Email = $"{Guid.NewGuid():N}@example.test",
            Role = role,
            DepartmentId = departmentId,
            IsActive = true
        };

    private static Department CreateDepartment(Guid id) =>
        new()
        {
            Id = id,
            Name = "Finance",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
}
