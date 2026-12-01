using ExpenseApproval.Api.Auth;
using ExpenseApproval.Api.Contracts;
using ExpenseApproval.Application.Expenses;
using ExpenseApproval.Application.Projects;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApproval.Api.Controllers;

[ApiController]
[Route("api/projects")]
[Authorize(Policy = AuthorizationPolicies.ProjectManager)]
public sealed class ProjectsController(ISender sender) : ControllerBase
{
    public sealed record CreateProjectRequest(
        string Code,
        string Name,
        decimal TotalBudget,
        DateOnly StartDate,
        DateOnly EndDate,
        bool IsActive);

    public sealed record UpdateProjectRequest(
        string Name,
        decimal TotalBudget,
        DateOnly StartDate,
        DateOnly EndDate,
        bool IsActive,
        uint? RowVersion);

    public sealed record DeleteProjectRequest(uint? RowVersion);

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<ProjectBudgetDetails>), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(
        [FromBody] CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.Send(
                new CreateProjectCommand(
                    request.Code,
                    request.Name,
                    request.TotalBudget,
                    request.StartDate,
                    request.EndDate,
                    request.IsActive,
                    User.GetRequiredUserId()),
                cancellationToken);

            return CreatedAtAction(
                nameof(Get),
                new { id = result.Id },
                new ApiResponse<ProjectBudgetDetails>(result));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (InvalidOperationException)
        {
            return Conflict();
        }
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ProjectBudgetDetails>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateProjectRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.Send(
                new UpdateProjectCommand(
                    id,
                    request.Name,
                    request.TotalBudget,
                    request.StartDate,
                    request.EndDate,
                    request.IsActive,
                    User.GetRequiredUserId(),
                    request.RowVersion),
                cancellationToken);

            return Ok(new ApiResponse<ProjectBudgetDetails>(result));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (BudgetEnforcementException exception)
        {
            return UnprocessableEntity(new { error = exception.Message });
        }
        catch (InvalidOperationException)
        {
            return Conflict();
        }
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(
        Guid id,
        [FromBody] DeleteProjectRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            await sender.Send(
                new DeleteProjectCommand(
                    id,
                    User.GetRequiredUserId(),
                    request.RowVersion),
                cancellationToken);

            return NoContent();
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException)
        {
            return Conflict();
        }
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ProjectBudgetDetails>>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] bool? isActive,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.Send(
                new ListProjectsQuery(User.GetRequiredUserId(), isActive),
                cancellationToken);

            return Ok(new ApiResponse<IReadOnlyList<ProjectBudgetDetails>>(result));
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ProjectBudgetDetails>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.Send(
                new GetProjectBudgetQuery(id, User.GetRequiredUserId()),
                cancellationToken);

            return Ok(new ApiResponse<ProjectBudgetDetails>(result));
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
