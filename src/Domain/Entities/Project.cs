namespace ExpenseApproval.Domain.Entities;

public record Project
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal TotalBudget { get; init; }
    public DateOnly StartDate { get; init; }
    public DateOnly EndDate { get; init; }
    public bool IsActive { get; init; } = true;
    public uint RowVersion { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public Guid? UpdatedBy { get; init; }
    public bool IsDeleted { get; init; }

    public User? CreatedByUser { get; init; }
    public User? UpdatedByUser { get; init; }
    public ICollection<ExpenseRequest> ExpenseRequests { get; init; } = new List<ExpenseRequest>();
}
