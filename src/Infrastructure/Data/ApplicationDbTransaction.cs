using ExpenseApproval.Application.Abstractions;
using Microsoft.EntityFrameworkCore.Storage;

namespace ExpenseApproval.Infrastructure.Data;

internal sealed class ApplicationDbTransaction(IDbContextTransaction transaction)
    : IApplicationDbTransaction
{
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (PostgresSerializationFailure.Is(exception))
        {
            throw new ConflictException(
                "The operation conflicted with a concurrent transaction.",
                exception);
        }
    }

    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
