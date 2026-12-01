namespace ExpenseApproval.Application.Abstractions;

public sealed class ConcurrencyConflictException : ConflictException
{
    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
