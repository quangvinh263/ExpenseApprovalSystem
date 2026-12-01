namespace ExpenseApproval.Application.Budgets;

public sealed record DepartmentBudgetResponse(
    Guid Id,
    Guid DepartmentId,
    int FiscalYear,
    int FiscalMonth,
    decimal AllocatedAmount,
    uint RowVersion);

public sealed record DepartmentBudgetDetails(
    Guid Id,
    Guid DepartmentId,
    int FiscalYear,
    int FiscalMonth,
    decimal AllocatedAmount,
    decimal CommittedAmount,
    decimal SpentAmount,
    decimal RemainingBudget,
    uint RowVersion);
