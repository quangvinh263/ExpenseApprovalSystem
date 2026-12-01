using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Expenses;
using ExpenseApproval.Domain.Entities;
using MediatR;

namespace ExpenseApproval.Application.Budgets;

public sealed class SetDepartmentBudgetCommandHandler(IApplicationDbContext dbContext)
    : IRequestHandler<SetDepartmentBudgetCommand, DepartmentBudgetResponse>
{
    private const decimal MaximumAllocatedAmount = 9_999_999_999_999_999.99m;

    public async Task<DepartmentBudgetResponse> Handle(
        SetDepartmentBudgetCommand request,
        CancellationToken cancellationToken)
    {
        ValidateRequest(request);
        await using var transaction = await dbContext.BeginSerializableTransactionAsync(
            cancellationToken);

        var actor = await BudgetActorAuthorization.RequireActiveAdminOrAccountantAsync(
            dbContext,
            request.ActorId,
            cancellationToken);

        var department = await dbContext.GetDepartmentAsync(
            request.DepartmentId,
            cancellationToken);
        if (department is null)
        {
            throw new KeyNotFoundException(
                $"Department '{request.DepartmentId}' was not found.");
        }

        var totals = await dbContext.GetDepartmentBudgetTotalsAsync(
            request.DepartmentId,
            request.FiscalYear,
            request.FiscalMonth,
            cancellationToken);
        if (request.AllocatedAmount < totals.CommittedAmount + totals.SpentAmount)
        {
            throw new BudgetEnforcementException(
                "The department budget cannot be lower than committed and spent expenses.");
        }

        var budget = await dbContext.GetDepartmentBudgetByPeriodAsync(
            request.DepartmentId,
            request.FiscalYear,
            request.FiscalMonth,
            cancellationToken);
        var now = DateTimeOffset.UtcNow;

        if (budget is null)
        {
            budget = new DepartmentBudget
            {
                Id = Guid.NewGuid(),
                DepartmentId = request.DepartmentId,
                FiscalYear = request.FiscalYear,
                FiscalMonth = (short)request.FiscalMonth,
                AllocatedAmount = request.AllocatedAmount,
                CreatedAt = now,
                CreatedBy = actor.Id,
                UpdatedAt = now,
                UpdatedBy = actor.Id
            };
            dbContext.AddDepartmentBudget(budget);
        }
        else
        {
            if (request.RowVersion is null ||
                request.RowVersion.Value != budget.RowVersion)
            {
                throw new ConcurrencyConflictException(
                    "The department budget RowVersion is missing or stale.");
            }

            budget = budget with
            {
                AllocatedAmount = request.AllocatedAmount,
                UpdatedAt = now,
                UpdatedBy = actor.Id
            };
            dbContext.UpdateDepartmentBudget(budget, request.RowVersion.Value);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DepartmentBudgetResponse(
            budget.Id,
            budget.DepartmentId,
            budget.FiscalYear,
            budget.FiscalMonth,
            budget.AllocatedAmount,
            budget.RowVersion);
    }

    private static void ValidateRequest(SetDepartmentBudgetCommand request)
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

        if (request.AllocatedAmount < 0 ||
            request.AllocatedAmount > MaximumAllocatedAmount ||
            decimal.Round(request.AllocatedAmount, 2) != request.AllocatedAmount)
        {
            throw new ArgumentException(
                "AllocatedAmount must be non-negative and have at most two decimals.",
                nameof(request.AllocatedAmount));
        }
    }
}
