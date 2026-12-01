using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed record CreateProjectCommand(
    string Code,
    string Name,
    decimal TotalBudget,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsActive,
    Guid ActorId) : IRequest<ProjectBudgetDetails>;
