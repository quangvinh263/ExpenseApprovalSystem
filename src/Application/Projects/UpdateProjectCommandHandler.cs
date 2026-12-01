using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Application.Expenses;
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
        await using var transaction = await dbContext.BeginSerializableTransactionAsync(
            cancellationToken);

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

        var totals = await dbContext.GetProjectBudgetTotalsAsync(
            [project.Id],
            cancellationToken);
        var usage = totals.SingleOrDefault();
        if (request.TotalBudget <
            (usage?.CommittedAmount ?? 0m) + (usage?.SpentAmount ?? 0m))
        {
            throw new BudgetEnforcementException(
                "The project budget cannot be lower than committed and spent expenses.");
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
        await transaction.CommitAsync(cancellationToken);

        return ProjectBudgetMapping.ToDetails(updatedProject, totals.SingleOrDefault());
    }
}
