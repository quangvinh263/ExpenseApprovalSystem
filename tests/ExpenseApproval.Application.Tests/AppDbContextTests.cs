using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Xunit;
using Microsoft.EntityFrameworkCore.Storage;

namespace ExpenseApproval.Application.Tests;

public sealed class AppDbContextTests
{
    [Fact]
    public async Task Expense_request_can_be_saved_and_queried_without_tracking()
    {
        await using var context = CreateContext();
        var request = CreateRequest();

        context.AddExpenseRequest(request);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var loaded = await context.GetExpenseRequestAsync(request.Id);

        Assert.NotNull(loaded);
        Assert.Equal(request.Id, loaded.Id);
        Assert.DoesNotContain(
            context.ChangeTracker.Entries<ExpenseRequest>(),
            entry => entry.State == EntityState.Unchanged);
    }

    [Fact]
    public async Task Approval_history_is_append_only()
    {
        await using var context = CreateContext();
        var history = new ApprovalHistory
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = Guid.NewGuid(),
            ActionByUserId = Guid.NewGuid(),
            Action = "Submit",
            FromStatus = "Draft",
            ToStatus = "PendingApproval",
            CreatedAt = DateTimeOffset.UtcNow
        };

        context.AddApprovalHistory(history);
        await context.SaveChangesAsync();

        context.Entry(history).State = EntityState.Modified;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.SaveChangesAsync());

        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Approval_histories_are_returned_in_created_order()
    {
        await using var context = CreateContext();
        var expenseRequestId = Guid.NewGuid();
        var later = new ApprovalHistory
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expenseRequestId,
            ActionByUserId = Guid.NewGuid(),
            Action = "Approve",
            FromStatus = "PendingApproval",
            ToStatus = "Approved",
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(1)
        };
        var earlier = new ApprovalHistory
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expenseRequestId,
            ActionByUserId = Guid.NewGuid(),
            Action = "Submit",
            FromStatus = "Draft",
            ToStatus = "PendingApproval",
            CreatedAt = DateTimeOffset.UtcNow
        };

        context.AddApprovalHistory(later);
        context.AddApprovalHistory(earlier);
        await context.SaveChangesAsync();

        var histories = await context.GetApprovalHistoriesAsync(expenseRequestId);

        Assert.Equal([earlier.Id, later.Id], histories.Select(history => history.Id));
    }

    [Fact]
    public void Row_version_is_configured_as_required_concurrency_token()
    {
        using var context = CreateContext();
        var property = context.Model
            .FindEntityType(typeof(ExpenseRequest))!
            .FindProperty(nameof(ExpenseRequest.RowVersion))!;

        Assert.True(property.IsConcurrencyToken);
        Assert.False(property.IsNullable);
    }

    [Theory]
    [InlineData("IX_DepartmentBudgets_DepartmentId_FiscalYear_FiscalMonth")]
    [InlineData("IX_Projects_Code")]
    public async Task Known_unique_index_violations_become_conflicts(string constraintName)
    {
        await using var context = CreateContext(new UniqueViolationInterceptor(constraintName));
        context.AddProject(CreateProject());

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => context.SaveChangesAsync());

        Assert.Contains("already exists", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unrelated_unique_constraint_violation_is_not_hidden()
    {
        await using var context = CreateContext(
            new UniqueViolationInterceptor("IX_Users_Email"));
        context.AddProject(CreateProject());

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Serialization_failure_during_save_becomes_conflict()
    {
        await using var context = CreateContext(new SerializationFailureInterceptor());
        context.AddProject(CreateProject());

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => context.SaveChangesAsync());

        Assert.IsType<DbUpdateException>(exception.InnerException);
    }

    [Fact]
    public async Task Serializable_transaction_maps_commit_failure_to_conflict()
    {
        var inner = new FakeDbContextTransaction
        {
            CommitException = CreateSerializationFailure()
        };
        var transaction = new ApplicationDbTransaction(inner);

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => transaction.CommitAsync());

        Assert.Same(inner.CommitException, exception.InnerException);
    }

    [Fact]
    public async Task Serializable_transaction_disposal_rolls_back_uncommitted_work()
    {
        var inner = new FakeDbContextTransaction();
        var transaction = new ApplicationDbTransaction(inner);

        await transaction.DisposeAsync();

        Assert.True(inner.Disposed);
        Assert.True(inner.RolledBack);
    }

    private static AppDbContext CreateContext(
        IInterceptor? interceptor = null)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString());
        if (interceptor is not null)
        {
            optionsBuilder.AddInterceptors(interceptor);
        }

        return new AppDbContext(optionsBuilder.Options);
    }

    private sealed class UniqueViolationInterceptor(string constraintName)
        : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var postgresException = new PostgresException(
                "duplicate key",
                "ERROR",
                "ERROR",
                PostgresErrorCodes.UniqueViolation,
                constraintName: constraintName);
            var exception = new DbUpdateException("Unique constraint violation.", postgresException);

            return ValueTask.FromException<InterceptionResult<int>>(exception);
        }
    }

    private sealed class SerializationFailureInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromException<InterceptionResult<int>>(
                new DbUpdateException(
                    "Serialization failure.",
                    CreateSerializationFailure()));
    }

    private sealed class FakeDbContextTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public Exception? CommitException { get; init; }
        public bool Disposed { get; private set; }
        public bool RolledBack { get; private set; }
        private bool _committed;

        public void Commit() { }
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (CommitException is not null)
            {
                return Task.FromException(CommitException);
            }

            _committed = true;
            return Task.CompletedTask;
        }

        public void Rollback() { }
        public Task RollbackAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public void Dispose() => Disposed = true;
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            RolledBack = !_committed;
            return ValueTask.CompletedTask;
        }
    }

    private static PostgresException CreateSerializationFailure() =>
        new(
            "could not serialize access due to concurrent update",
            "ERROR",
            "ERROR",
            "40001");

    private static ExpenseRequest CreateRequest() =>
        new()
        {
            Id = Guid.NewGuid(),
            RequesterId = Guid.NewGuid(),
            DepartmentId = Guid.NewGuid(),
            Amount = 100,
            Category = "Travel",
            Reason = "Business travel",
            Status = "Draft",
            RowVersion = [1],
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

    private static Project CreateProject() =>
        new()
        {
            Id = Guid.NewGuid(),
            Code = "PRJ-001",
            Name = "Project",
            TotalBudget = 100m,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
}
