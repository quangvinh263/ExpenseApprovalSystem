using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed class GetProjectBudgetQueryHandler(IApplicationDbContext dbContext)
    : IRequestHandler<GetProjectBudgetQuery, ProjectBudgetDetails>
{
    public async Task<ProjectBudgetDetails> Handle(
        GetProjectBudgetQuery request,
        CancellationToken cancellationToken)
    {
        await BudgetActorAuthorization.RequireActiveAdminOrAccountantAsync(
            dbContext,
            request.ActorId,
            cancellationToken);
        var project = await dbContext.GetProjectAsync(request.ProjectId, cancellationToken);
        if (project is null)
        {
            throw new KeyNotFoundException($"Project '{request.ProjectId}' was not found.");
        }

        var totals = await dbContext.GetProjectBudgetTotalsAsync(
            [project.Id],
            cancellationToken);

        return ProjectBudgetMapping.ToDetails(project, totals.SingleOrDefault());
    }
}
