namespace ExpenseApproval.Application.Projects;

public sealed record ProjectBudgetDetails(
    Guid Id,
    string Code,
    string Name,
    decimal TotalBudget,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsActive,
    uint RowVersion,
    decimal CommittedAmount,
    decimal SpentAmount,
    decimal RemainingBudget);
