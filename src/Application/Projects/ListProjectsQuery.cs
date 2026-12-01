using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed record ListProjectsQuery(
    Guid ActorId,
    bool? IsActive = null) : IRequest<IReadOnlyList<ProjectBudgetDetails>>;
