using MediatR;

namespace ExpenseApproval.Application.Budgets;

public sealed record SetDepartmentBudgetCommand(
    Guid DepartmentId,
    int FiscalYear,
    int FiscalMonth,
    decimal AllocatedAmount,
    Guid ActorId,
    uint? RowVersion = null) : IRequest<DepartmentBudgetResponse>;
