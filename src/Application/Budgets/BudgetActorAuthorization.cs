using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;

namespace ExpenseApproval.Application.Budgets;

internal static class BudgetActorAuthorization
{
    public static async Task<User> RequireActiveAdminOrAccountantAsync(
        IApplicationDbContext dbContext,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var actor = await dbContext.GetUserAsync(actorId, cancellationToken);
        if (actor is null ||
            !actor.IsActive ||
            actor.Role is not (ExpenseWorkflow.Admin or ExpenseWorkflow.Accountant))
        {
            throw new UnauthorizedAccessException(
                "Only active Admin and Accountant users can manage budgets and projects.");
        }

        return actor;
    }
}
