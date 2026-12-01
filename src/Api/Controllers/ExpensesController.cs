using ExpenseApproval.Api.Contracts;
using ExpenseApproval.Api.Auth;
using ExpenseApproval.Application.Expenses;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace ExpenseApproval.Api.Controllers;

[ApiController]
[Route("api/expenses")]
public sealed class ExpensesController(ISender sender) : ControllerBase
{
    private const long MaxReceiptRequestSize = 6 * 1024 * 1024;

    public sealed record CreateExpenseRequest(
        Guid DepartmentId,
        decimal Amount,
        string Category,
        string Reason,
        Guid? ProjectId = null);
    public sealed record SubmitExpenseRequest(byte[] RowVersion);
    public sealed record ExpenseActionRequest(string? Comment, byte[] RowVersion);

    [HttpPost("{id:guid}/receipt")]
    [Authorize(Policy = "ExpenseCreator")]
    [ProducesResponseType(typeof(ApiResponse<string>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [RequestSizeLimit(MaxReceiptRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxReceiptRequestSize)]
    public async Task<IActionResult> UploadReceipt(
        Guid id,
        [FromForm(Name = "file")] IFormFile? file,
        CancellationToken cancellationToken)
    {
        try
        {
            if (file is null)
            {
                return BadRequest(new { error = "Receipt file is required." });
            }

            await using var stream = file.OpenReadStream();
            var receiptUrl = await sender.Send(
                new UploadReceiptCommand(
                    id,
                    User.GetRequiredUserId(),
                    stream,
                    file.FileName,
                    file.ContentType,
                    file.Length),
                cancellationToken);

            return Ok(new ApiResponse<string>(receiptUrl));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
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

    [HttpGet("{id:guid}/receipt")]
    [Authorize(Policy = "ExpenseCreator")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadReceipt(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var receipt = await sender.Send(
                new DownloadReceiptQuery(id, User.GetRequiredUserId()),
                cancellationToken);

            return File(
                receipt.Content,
                receipt.ContentType,
                receipt.FileName,
                enableRangeProcessing: true);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "ExpenseCreator")]
    [ProducesResponseType(typeof(ApiResponse<ExpenseDetailsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var expense = await sender.Send(
                new GetExpenseQuery(id),
                cancellationToken);

            return Ok(new ApiResponse<ExpenseDetailsResponse>(
                new ExpenseDetailsResponse(
                    expense.Id,
                    expense.RequesterId,
                    expense.DepartmentId,
                    expense.ProjectId,
                    expense.Amount,
                    expense.Category,
                    expense.Reason,
                    expense.Status,
                    expense.CurrentApproverRole,
                    expense.CreatedAt,
                    expense.UpdatedAt,
                    Convert.ToBase64String(expense.RowVersion))));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    public sealed record ExpenseDetailsResponse(
        Guid Id,
        Guid RequesterId,
        Guid DepartmentId,
        Guid? ProjectId,
        decimal Amount,
        string Category,
        string Reason,
        string Status,
        string? CurrentApproverRole,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        string RowVersion);

    [HttpGet("{id:guid}/history")]
    [Authorize(Policy = "ExpenseCreator")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApprovalHistoryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApprovalHistory(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var histories = await sender.Send(
                new GetApprovalHistoryQuery(id),
                cancellationToken);

            return Ok(new ApiResponse<IReadOnlyList<ApprovalHistoryResponse>>(
                histories
                    .Select(history => new ApprovalHistoryResponse(
                        history.Id,
                        history.ActionByUserId,
                        history.Action,
                        history.FromStatus,
                        history.ToStatus,
                        history.Comment,
                        history.CreatedAt))
                    .ToList()));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    public sealed record ApprovalHistoryResponse(
        Guid Id,
        Guid ActionByUserId,
        string Action,
        string FromStatus,
        string ToStatus,
        string? Comment,
        DateTimeOffset CreatedAt);

    [HttpPost]
    [Authorize(Policy = "ExpenseCreator")]
    [ProducesResponseType(typeof(ApiResponse<Guid>), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(
        [FromBody] CreateExpenseRequest request,
        CancellationToken cancellationToken)
    {
        var command = new CreateExpenseCommand(
            User.GetRequiredUserId(),
            request.DepartmentId,
            request.Amount,
            request.Category,
            request.Reason,
            request.ProjectId);
        try
        {
            var expenseRequestId = await sender.Send(command, cancellationToken);

            return Created(
                $"/api/expenses/{expenseRequestId}",
                new ApiResponse<Guid>(expenseRequestId));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BudgetEnforcementException exception)
        {
            return UnprocessableEntity(new { error = exception.Message });
        }
    }

    [HttpPost("{id:guid}/submit")]
    [Authorize(Policy = "ExpenseCreator")]
    [ProducesResponseType(typeof(ApiResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Submit(
        Guid id,
        [FromBody] SubmitExpenseRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var expenseRequestId = await sender.Send(
                new SubmitExpenseCommand(id, User.GetRequiredUserId(), request.RowVersion),
                cancellationToken);

            return Ok(new ApiResponse<Guid>(expenseRequestId));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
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

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = "ExpenseApprover")]
    [ProducesResponseType(typeof(ApiResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Approve(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var expenseRequestId = await sender.Send(
                new ApproveExpenseCommand(id, User.GetRequiredUserId(), request.Comment, request.RowVersion),
                cancellationToken);

            return Ok(new ApiResponse<Guid>(expenseRequestId));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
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

    [HttpPost("{id:guid}/pay")]
    [Authorize(Policy = "ExpensePayer")]
    [ProducesResponseType(typeof(ApiResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> MarkPaid(
        Guid id,
        [FromBody] SubmitExpenseRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var expenseRequestId = await sender.Send(
                new MarkExpensePaidCommand(id, User.GetRequiredUserId(), request.RowVersion),
                cancellationToken);

            return Ok(new ApiResponse<Guid>(expenseRequestId));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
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

    [HttpPost("{id:guid}/reject")]
    [Authorize(Policy = "ExpenseApprover")]
    [ProducesResponseType(typeof(ApiResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var expenseRequestId = await sender.Send(
                new RejectExpenseCommand(id, User.GetRequiredUserId(), request.Comment, request.RowVersion),
                cancellationToken);

            return Ok(new ApiResponse<Guid>(expenseRequestId));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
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
}
