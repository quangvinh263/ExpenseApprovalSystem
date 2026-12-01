using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Domain.Entities;

namespace ExpenseApproval.Application.Projects;

internal static class ProjectBudgetMapping
{
    public static ProjectBudgetDetails ToDetails(Project project, ProjectBudgetTotals? totals)
    {
        var committedAmount = totals?.CommittedAmount ?? 0m;
        var spentAmount = totals?.SpentAmount ?? 0m;

        return new ProjectBudgetDetails(
            project.Id,
            project.Code,
            project.Name,
            project.TotalBudget,
            project.StartDate,
            project.EndDate,
            project.IsActive,
            project.RowVersion,
            committedAmount,
            spentAmount,
            project.TotalBudget - committedAmount - spentAmount);
    }
}
