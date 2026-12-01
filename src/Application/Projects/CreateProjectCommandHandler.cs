using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Domain.Entities;
using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed class CreateProjectCommandHandler(IApplicationDbContext dbContext)
    : IRequestHandler<CreateProjectCommand, ProjectBudgetDetails>
{
    public async Task<ProjectBudgetDetails> Handle(
        CreateProjectCommand request,
        CancellationToken cancellationToken)
    {
        var actor = await BudgetActorAuthorization.RequireActiveAdminOrAccountantAsync(
            dbContext,
            request.ActorId,
            cancellationToken);
        var code = ProjectCommandValidation.NormalizeAndValidateCode(request.Code);
        var name = ProjectCommandValidation.NormalizeAndValidateName(request.Name);
        ProjectCommandValidation.ValidateBudgetAndDates(
            request.TotalBudget,
            request.StartDate,
            request.EndDate);

        if (await dbContext.GetProjectByCodeAsync(code, cancellationToken) is not null)
        {
            throw new ConflictException($"Project Code '{code}' already exists.");
        }

        var now = DateTimeOffset.UtcNow;
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            TotalBudget = request.TotalBudget,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            IsActive = request.IsActive,
            CreatedAt = now,
            CreatedBy = actor.Id,
            UpdatedAt = now,
            UpdatedBy = actor.Id
        };

        dbContext.AddProject(project);
        await dbContext.SaveChangesAsync(cancellationToken);

        return ProjectBudgetMapping.ToDetails(project, null);
    }
}
