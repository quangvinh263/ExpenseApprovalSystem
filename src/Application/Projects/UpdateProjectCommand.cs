using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed record UpdateProjectCommand(
    Guid ProjectId,
    string Name,
    decimal TotalBudget,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsActive,
    Guid ActorId,
    uint? RowVersion) : IRequest<ProjectBudgetDetails>;
