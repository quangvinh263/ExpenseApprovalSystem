using Npgsql;

namespace ExpenseApproval.Infrastructure.Data;

internal static class PostgresSerializationFailure
{
    private const string SerializationFailureSqlState = "40001";

    public static bool Is(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException
                {
                    SqlState: SerializationFailureSqlState
                })
            {
                return true;
            }
        }

        return false;
    }
}
