namespace ExpenseApproval.Application.Abstractions;

public class ConflictException : InvalidOperationException
{
    public ConflictException(string message)
        : base(message)
    {
    }

    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
