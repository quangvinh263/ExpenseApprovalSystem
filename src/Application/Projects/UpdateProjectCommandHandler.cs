using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed class UpdateProjectCommandHandler(IApplicationDbContext dbContext)
    : IRequestHandler<UpdateProjectCommand, ProjectBudgetDetails>
{
    public async Task<ProjectBudgetDetails> Handle(
        UpdateProjectCommand request,
        CancellationToken cancellationToken)
    {
        var actor = await BudgetActorAuthorization.RequireActiveAdminOrAccountantAsync(
            dbContext,
            request.ActorId,
            cancellationToken);
        ProjectCommandValidation.ValidateBudgetAndDates(
            request.TotalBudget,
            request.StartDate,
            request.EndDate);
        var name = ProjectCommandValidation.NormalizeAndValidateName(request.Name);

        var project = await dbContext.GetProjectAsync(request.ProjectId, cancellationToken);
        if (project is null)
        {
            throw new KeyNotFoundException($"Project '{request.ProjectId}' was not found.");
        }

        if (request.RowVersion is null || request.RowVersion.Value != project.RowVersion)
        {
            throw new ConcurrencyConflictException(
                "The project RowVersion is missing or stale.");
        }

        var updatedProject = project with
        {
            Name = name,
            TotalBudget = request.TotalBudget,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            IsActive = request.IsActive,
            UpdatedAt = DateTimeOffset.UtcNow,
            UpdatedBy = actor.Id
        };

        dbContext.UpdateProject(updatedProject, request.RowVersion.Value);
        await dbContext.SaveChangesAsync(cancellationToken);

        var totals = await dbContext.GetProjectBudgetTotalsAsync(
            [updatedProject.Id],
            cancellationToken);

        return ProjectBudgetMapping.ToDetails(updatedProject, totals.SingleOrDefault());
    }
}
