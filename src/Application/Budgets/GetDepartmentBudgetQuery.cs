using MediatR;

namespace ExpenseApproval.Application.Budgets;

public sealed record GetDepartmentBudgetQuery(
    Guid DepartmentId,
    int FiscalYear,
    int FiscalMonth,
    Guid ActorId) : IRequest<DepartmentBudgetDetails>;
