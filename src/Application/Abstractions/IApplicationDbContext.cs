using ExpenseApproval.Domain.Entities;

namespace ExpenseApproval.Application.Abstractions;

public interface IApplicationDbContext
{
    Task<ExpenseRequest?> GetExpenseRequestAsync(
        Guid expenseRequestId,
        CancellationToken cancellationToken = default);

    Task<User?> GetUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<User?> GetUserByEmailAsync(
        string email,
        CancellationToken cancellationToken = default);

    Task<Department?> GetDepartmentAsync(
        Guid departmentId,
        CancellationToken cancellationToken = default);

    Task<DepartmentBudget?> GetDepartmentBudgetAsync(
        Guid departmentBudgetId,
        CancellationToken cancellationToken = default);

    Task<Project?> GetProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApprovalHistory>> GetApprovalHistoriesAsync(
        Guid expenseRequestId,
        CancellationToken cancellationToken = default);

    void AddExpenseRequest(ExpenseRequest expenseRequest);
    void AddUser(User user);
    void AddDepartmentBudget(DepartmentBudget departmentBudget);
    void UpdateDepartmentBudget(DepartmentBudget departmentBudget, uint originalRowVersion);
    void AddProject(Project project);
    void UpdateProject(Project project, uint originalRowVersion);
    void UpdateExpenseRequest(ExpenseRequest expenseRequest, byte[] originalRowVersion);
    void AddApprovalHistory(ApprovalHistory approvalHistory);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
