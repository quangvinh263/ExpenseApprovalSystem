using ExpenseApproval.Api.Auth;
using ExpenseApproval.Api.Contracts;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Application.Expenses;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApproval.Api.Controllers;

[ApiController]
[Route("api/budgets")]
[Authorize(Policy = AuthorizationPolicies.DepartmentBudgetReader)]
public sealed class BudgetsController(ISender sender) : ControllerBase
{
    public sealed record SetDepartmentBudgetRequest(
        Guid DepartmentId,
        int FiscalYear,
        int FiscalMonth,
        decimal AllocatedAmount,
        uint? RowVersion);

    [HttpPut]
    [Authorize(Policy = AuthorizationPolicies.DepartmentBudgetManager)]
    [ProducesResponseType(typeof(ApiResponse<DepartmentBudgetResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Set(
        [FromBody] SetDepartmentBudgetRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.Send(
                new SetDepartmentBudgetCommand(
                    request.DepartmentId,
                    request.FiscalYear,
                    request.FiscalMonth,
                    request.AllocatedAmount,
                    User.GetRequiredUserId(),
                    request.RowVersion),
                cancellationToken);

            return Ok(new ApiResponse<DepartmentBudgetResponse>(result));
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

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<DepartmentBudgetDetails>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        [FromQuery] Guid departmentId,
        [FromQuery] int fiscalYear,
        [FromQuery] int fiscalMonth,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.Send(
                new GetDepartmentBudgetQuery(
                    departmentId,
                    fiscalYear,
                    fiscalMonth,
                    User.GetRequiredUserId()),
                cancellationToken);

            return Ok(new ApiResponse<DepartmentBudgetDetails>(result));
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
    }
}
