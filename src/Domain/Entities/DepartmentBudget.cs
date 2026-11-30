namespace ExpenseApproval.Domain.Entities;

public record DepartmentBudget
{
    public Guid Id { get; init; }
    public Guid DepartmentId { get; init; }
    public int FiscalYear { get; init; }
    public short FiscalMonth { get; init; }
    public decimal AllocatedAmount { get; init; }
    public uint RowVersion { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public Guid? UpdatedBy { get; init; }
    public bool IsDeleted { get; init; }

    public Department Department { get; init; } = null!;
    public User? CreatedByUser { get; init; }
    public User? UpdatedByUser { get; init; }
}
