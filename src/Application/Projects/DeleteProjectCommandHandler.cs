using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed class DeleteProjectCommandHandler(IApplicationDbContext dbContext)
    : IRequestHandler<DeleteProjectCommand>
{
    public async Task Handle(
        DeleteProjectCommand request,
        CancellationToken cancellationToken)
    {
        var actor = await BudgetActorAuthorization.RequireActiveAdminOrAccountantAsync(
            dbContext,
            request.ActorId,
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

        var deletedProject = project with
        {
            IsDeleted = true,
            UpdatedAt = DateTimeOffset.UtcNow,
            UpdatedBy = actor.Id
        };

        dbContext.UpdateProject(deletedProject, request.RowVersion.Value);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
