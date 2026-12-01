using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using Xunit;

namespace ExpenseApproval.Api.Tests;

public sealed class BudgetEnforcementApiTests
{
    [Fact]
    public async Task Budget_constraints_return_422_without_persisting_expense_changes()
    {
        var departmentId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var inactiveProject = new Project
        {
            Id = Guid.NewGuid(),
            Code = "PRJ-INACTIVE",
            Name = "Inactive project",
            TotalBudget = 100m,
            StartDate = DateOnly.FromDateTime(now.UtcDateTime.Date),
            EndDate = DateOnly.FromDateTime(now.UtcDateTime.Date.AddDays(1)),
            IsActive = false
        };
        var committedExpense = new ExpenseRequest
        {
            Id = Guid.NewGuid(),
            RequesterId = employeeId,
            DepartmentId = departmentId,
            Amount = 10m,
            Category = "Travel",
            Reason = "Already committed",
            Status = ExpenseWorkflow.PendingApproval,
            CurrentApproverRole = ExpenseWorkflow.TeamLead,
            CreatedAt = now,
            UpdatedAt = now,
            RowVersion = [1]
        };
        var draftExpense = new ExpenseRequest
        {
            Id = Guid.NewGuid(),
            RequesterId = employeeId,
            DepartmentId = departmentId,
            Amount = 6m,
            Category = "Travel",
            Reason = "Exceeds remaining",
            Status = ExpenseWorkflow.Draft,
            CreatedAt = now,
            UpdatedAt = now,
            RowVersion = [1]
        };
        var budget = new DepartmentBudget
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            FiscalYear = now.Year,
            FiscalMonth = (short)now.Month,
            AllocatedAmount = 15m,
            RowVersion = 2,
            CreatedAt = now,
            UpdatedAt = now
        };
        var context = new BudgetEnforcementApiContext(
            users:
            [
                CreateUser(employeeId, ExpenseWorkflow.Employee, departmentId),
                CreateUser(adminId, ExpenseWorkflow.Admin, departmentId: null)
            ],
            departments: [CreateDepartment(departmentId)]);
        context.Projects.Add(inactiveProject);
        context.Expenses.AddRange([committedExpense, draftExpense]);
        context.DepartmentBudgets.Add(budget);
        await using var factory = new TestApiFactory(context);
        using var employee = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Employee,
            employeeId);
        using var admin = factory.CreateAuthenticatedClient(ExpenseWorkflow.Admin, adminId);

        var createInactiveProject = await employee.PostAsJsonAsync(
            "/api/expenses",
            new
            {
                departmentId,
                amount = 5m,
                category = "Travel",
                reason = "Inactive project",
                projectId = inactiveProject.Id
            });
        var submitOverBudget = await employee.PostAsJsonAsync(
            $"/api/expenses/{draftExpense.Id}/submit",
            new { rowVersion = Convert.ToBase64String(draftExpense.RowVersion) });
        var lowerBudget = await admin.PutAsJsonAsync(
            "/api/budgets",
            new
            {
                departmentId,
                fiscalYear = now.Year,
                fiscalMonth = now.Month,
                allocatedAmount = 9m,
                rowVersion = budget.RowVersion
            });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, createInactiveProject.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, submitOverBudget.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lowerBudget.StatusCode);
        Assert.Equal(ExpenseWorkflow.Draft, context.Expenses
            .Single(expense => expense.Id == draftExpense.Id).Status);
        Assert.Empty(context.ApprovalHistories);
        Assert.Equal(15m, context.DepartmentBudgets.Single().AllocatedAmount);
    }

    [Fact]
    public async Task Project_and_department_expenses_enforce_budget_across_http_workflows()
    {
        var departmentId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var teamLeadId = Guid.NewGuid();
        var accountantId = Guid.NewGuid();
        var fiscalYear = DateTimeOffset.UtcNow.Year;
        var fiscalMonth = DateTimeOffset.UtcNow.Month;
        var persistence = new BudgetEnforcementApiContext(
            users:
            [
                CreateUser(adminId, ExpenseWorkflow.Admin, departmentId: null),
                CreateUser(employeeId, ExpenseWorkflow.Employee, departmentId),
                CreateUser(teamLeadId, ExpenseWorkflow.TeamLead, departmentId),
                CreateUser(accountantId, ExpenseWorkflow.Accountant, departmentId: null)
            ],
            departments: [CreateDepartment(departmentId)]);
        await using var factory = new TestApiFactory(persistence);
        using var admin = factory.CreateAuthenticatedClient(ExpenseWorkflow.Admin, adminId);
        using var employee = factory.CreateAuthenticatedClient(ExpenseWorkflow.Employee, employeeId);
        using var approver = factory.CreateAuthenticatedClient(ExpenseWorkflow.TeamLead, teamLeadId);
        using var accountant = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Accountant,
            accountantId);

        var projectCreate = await admin.PostAsJsonAsync(
            "/api/projects",
            new
            {
                code = "PRJ-BUDGET-1",
                name = "Project budget test",
                totalBudget = 100m,
                startDate = "2026-01-01",
                endDate = "2026-12-31",
                isActive = true
            });
        Assert.Equal(HttpStatusCode.Created, projectCreate.StatusCode);
        var projectId = await ReadGuid(projectCreate, "data", "id");

        var departmentBudgetSet = await admin.PutAsJsonAsync(
            "/api/budgets",
            new
            {
                departmentId,
                fiscalYear,
                fiscalMonth,
                allocatedAmount = 120m
            });
        Assert.Equal(HttpStatusCode.OK, departmentBudgetSet.StatusCode);

        var projectExpenseId = await CreateExpense(employee, departmentId, 60m, projectId);
        var createResponse = await employee.GetAsync($"/api/expenses/{projectExpenseId}");
        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        using (var createdExpense = JsonDocument.Parse(
                   await createResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal(
                projectId,
                createdExpense.RootElement.GetProperty("data").GetProperty("projectId").GetGuid());
        }

        var submitProjectExpense = await Submit(employee, projectExpenseId, createResponse);
        Assert.Equal(HttpStatusCode.OK, submitProjectExpense.StatusCode);
        Assert.Equal(
            40m,
            await ReadDecimal(
                await accountant.GetAsync($"/api/projects/{projectId}"),
                "data",
                "remainingBudget"));

        var pendingExpense = await employee.GetAsync($"/api/expenses/{projectExpenseId}");
        var approveResponse = await approver.PostAsJsonAsync(
            $"/api/expenses/{projectExpenseId}/approve",
            new
            {
                comment = "Approved",
                rowVersion = await ReadString(pendingExpense, "data", "rowVersion")
            });
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        Assert.Equal(
            40m,
            await ReadDecimal(
                await accountant.GetAsync($"/api/projects/{projectId}"),
                "data",
                "remainingBudget"));

        var departmentExpenseId = await CreateExpense(employee, departmentId, 75m, null);
        var departmentDraft = await employee.GetAsync($"/api/expenses/{departmentExpenseId}");
        var submitDepartmentExpense = await Submit(
            employee,
            departmentExpenseId,
            departmentDraft);
        Assert.Equal(HttpStatusCode.OK, submitDepartmentExpense.StatusCode);
        Assert.Equal(
            45m,
            await ReadDecimal(
                await accountant.GetAsync(
                    $"/api/budgets?departmentId={departmentId}&fiscalYear={fiscalYear}&fiscalMonth={fiscalMonth}"),
                "data",
                "remainingBudget"));

        var departmentPending = await employee.GetAsync($"/api/expenses/{departmentExpenseId}");
        var rejectResponse = await approver.PostAsJsonAsync(
            $"/api/expenses/{departmentExpenseId}/reject",
            new
            {
                comment = "Rejected",
                rowVersion = await ReadString(departmentPending, "data", "rowVersion")
            });
        Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);
        Assert.Equal(
            120m,
            await ReadDecimal(
                await accountant.GetAsync(
                    $"/api/budgets?departmentId={departmentId}&fiscalYear={fiscalYear}&fiscalMonth={fiscalMonth}"),
                "data",
                "remainingBudget"));
    }

    private static async Task<Guid> CreateExpense(
        HttpClient client,
        Guid departmentId,
        decimal amount,
        Guid? projectId)
    {
        var response = await client.PostAsJsonAsync(
            "/api/expenses",
            new
            {
                departmentId,
                amount,
                category = "Travel",
                reason = "Business travel",
                projectId
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadGuid(response, "data");
    }

    private static async Task<HttpResponseMessage> Submit(
        HttpClient client,
        Guid expenseId,
        HttpResponseMessage expenseResponse) =>
        await client.PostAsJsonAsync(
            $"/api/expenses/{expenseId}/submit",
            new
            {
                rowVersion = await ReadString(expenseResponse, "data", "rowVersion")
            });

    private static async Task<Guid> ReadGuid(
        HttpResponseMessage response,
        params string[] path)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var element = Navigate(document.RootElement, path);
        return element.GetGuid();
    }

    private static async Task<string> ReadString(
        HttpResponseMessage response,
        params string[] path)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Navigate(document.RootElement, path).GetString()!;
    }

    private static async Task<decimal> ReadDecimal(
        HttpResponseMessage response,
        params string[] path)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Navigate(document.RootElement, path).GetDecimal();
    }

    private static JsonElement Navigate(JsonElement element, IEnumerable<string> path)
    {
        foreach (var segment in path)
        {
            element = element.GetProperty(segment);
        }

        return element;
    }

    private static User CreateUser(Guid id, string role, Guid? departmentId) =>
        new()
        {
            Id = id,
            FullName = "Budget flow user",
            Email = $"{id:N}@example.test",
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
