namespace ExpenseApproval.Application.Budgets;

public sealed record BudgetTotals(
    decimal CommittedAmount,
    decimal SpentAmount);

public sealed record ProjectBudgetTotals(
    Guid ProjectId,
    decimal CommittedAmount,
    decimal SpentAmount);
