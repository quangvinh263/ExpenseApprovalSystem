using MediatR;

namespace ExpenseApproval.Application.Projects;

public sealed record DeleteProjectCommand(
    Guid ProjectId,
    Guid ActorId,
    uint? RowVersion = null) : IRequest;
