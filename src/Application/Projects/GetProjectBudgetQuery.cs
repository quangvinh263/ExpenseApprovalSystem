using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed record GetProjectBudgetQuery(
    Guid ProjectId,
    Guid ActorId) : IRequest<ProjectBudgetDetails>;
