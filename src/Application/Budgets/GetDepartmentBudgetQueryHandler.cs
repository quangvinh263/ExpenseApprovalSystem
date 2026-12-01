using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Domain.Workflow;
using MediatR;

namespace ExpenseApproval.Application.Budgets;

public sealed class GetDepartmentBudgetQueryHandler(IApplicationDbContext dbContext)
    : IRequestHandler<GetDepartmentBudgetQuery, DepartmentBudgetDetails>
{
    public async Task<DepartmentBudgetDetails> Handle(
        GetDepartmentBudgetQuery request,
        CancellationToken cancellationToken)
    {
        ValidateRequest(request);

        var actor = await dbContext.GetUserAsync(request.ActorId, cancellationToken);
        if (actor is null || !actor.IsActive)
        {
            throw new UnauthorizedAccessException("The budget reader is not active.");
        }

        if (actor.Role is ExpenseWorkflow.Manager or ExpenseWorkflow.TeamLead)
        {
            if (actor.DepartmentId != request.DepartmentId ||
                actor.DepartmentId is null)
            {
                throw new UnauthorizedAccessException(
                    "The budget reader can only access their own department.");
            }

            var actorDepartment = await dbContext.GetDepartmentAsync(
                actor.DepartmentId.Value,
                cancellationToken);
            if (actorDepartment is null || !actorDepartment.IsActive)
            {
                throw new UnauthorizedAccessException(
                    "The budget reader must belong to an active department.");
            }
        }
        else if (actor.Role is not (ExpenseWorkflow.Admin or ExpenseWorkflow.Accountant))
        {
            throw new UnauthorizedAccessException(
                "The user is not authorized to view department budgets.");
        }

        var department = await dbContext.GetDepartmentAsync(
            request.DepartmentId,
            cancellationToken);
        if (department is null)
        {
            throw new KeyNotFoundException(
                $"Department '{request.DepartmentId}' was not found.");
        }

        var budget = await dbContext.GetDepartmentBudgetByPeriodAsync(
            request.DepartmentId,
            request.FiscalYear,
            request.FiscalMonth,
            cancellationToken);
        if (budget is null)
        {
            throw new KeyNotFoundException("The department budget was not found.");
        }

        var totals = await dbContext.GetDepartmentBudgetTotalsAsync(
            request.DepartmentId,
            request.FiscalYear,
            request.FiscalMonth,
            cancellationToken);

        return new DepartmentBudgetDetails(
            budget.Id,
            budget.DepartmentId,
            budget.FiscalYear,
            budget.FiscalMonth,
            budget.AllocatedAmount,
            totals.CommittedAmount,
            totals.SpentAmount,
            budget.AllocatedAmount - totals.CommittedAmount - totals.SpentAmount,
            budget.RowVersion);
    }

    private static void ValidateRequest(GetDepartmentBudgetQuery request)
    {
        if (request.DepartmentId == Guid.Empty)
        {
            throw new ArgumentException("DepartmentId is required.", nameof(request.DepartmentId));
        }

        if (request.FiscalYear is < 1 or > 9999)
        {
            throw new ArgumentException("FiscalYear is invalid.", nameof(request.FiscalYear));
        }

        if (request.FiscalMonth is < 1 or > 12)
        {
            throw new ArgumentException("FiscalMonth must be between 1 and 12.", nameof(request.FiscalMonth));
        }
    }
}
