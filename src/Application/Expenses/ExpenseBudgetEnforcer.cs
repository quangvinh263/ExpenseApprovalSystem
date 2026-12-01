using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Domain.Entities;

namespace ExpenseApproval.Application.Expenses;

internal static class ExpenseBudgetEnforcer
{
    public static async Task EnsureAvailableAsync(
        IApplicationDbContext dbContext,
        ExpenseRequest expenseRequest,
        bool excludeCurrentExpense,
        CancellationToken cancellationToken)
    {
        decimal ceiling;
        BudgetTotals totals;

        if (expenseRequest.ProjectId is Guid projectId)
        {
            var project = await dbContext.GetProjectAsync(projectId, cancellationToken);
            if (project is null || !project.IsActive)
            {
                throw new BudgetEnforcementException(
                    "The expense project does not exist or is inactive.");
            }

            var projectTotals = excludeCurrentExpense
                ? await dbContext.GetProjectBudgetTotalsAsync(
                    [projectId],
                    expenseRequest.Id,
                    cancellationToken)
                : await dbContext.GetProjectBudgetTotalsAsync(
                    [projectId],
                    cancellationToken);
            var usage = projectTotals.SingleOrDefault();
            ceiling = project.TotalBudget;
            totals = new BudgetTotals(
                usage?.CommittedAmount ?? 0m,
                usage?.SpentAmount ?? 0m);
        }
        else
        {
            var departmentBudget = await dbContext.GetDepartmentBudgetByPeriodAsync(
                expenseRequest.DepartmentId,
                expenseRequest.CreatedAt.Year,
                expenseRequest.CreatedAt.Month,
                cancellationToken);
            if (departmentBudget is null)
            {
                throw new BudgetEnforcementException(
                    "No department budget exists for the expense period.");
            }

            ceiling = departmentBudget.AllocatedAmount;
            totals = excludeCurrentExpense
                ? await dbContext.GetDepartmentBudgetTotalsAsync(
                    expenseRequest.DepartmentId,
                    expenseRequest.CreatedAt.Year,
                    expenseRequest.CreatedAt.Month,
                    expenseRequest.Id,
                    cancellationToken)
                : await dbContext.GetDepartmentBudgetTotalsAsync(
                    expenseRequest.DepartmentId,
                    expenseRequest.CreatedAt.Year,
                    expenseRequest.CreatedAt.Month,
                    cancellationToken);
        }

        var available = ceiling - totals.CommittedAmount - totals.SpentAmount;
        if (expenseRequest.Amount > available)
        {
            throw new BudgetEnforcementException(
                "The expense amount exceeds the remaining budget.");
        }
    }
}
