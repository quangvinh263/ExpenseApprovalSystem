using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed class ListProjectsQueryHandler(IApplicationDbContext dbContext)
    : IRequestHandler<ListProjectsQuery, IReadOnlyList<ProjectBudgetDetails>>
{
    public async Task<IReadOnlyList<ProjectBudgetDetails>> Handle(
        ListProjectsQuery request,
        CancellationToken cancellationToken)
    {
        await BudgetActorAuthorization.RequireActiveAdminOrAccountantAsync(
            dbContext,
            request.ActorId,
            cancellationToken);
        var projects = await dbContext.GetProjectsAsync(request.IsActive, cancellationToken);
        var totals = await dbContext.GetProjectBudgetTotalsAsync(
            projects.Select(project => project.Id).ToArray(),
            cancellationToken);
        var totalsByProjectId = totals.ToDictionary(item => item.ProjectId);

        return projects
            .Select(project => ProjectBudgetMapping.ToDetails(
                project,
                totalsByProjectId.GetValueOrDefault(project.Id)))
            .ToArray();
    }
}
