using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;

namespace ExpenseApproval.Application.Tests;

internal sealed class ExpenseEnforcementTestContext : IApplicationDbContext
{
    private readonly SemaphoreSlim _transactionGate = new(1, 1);

    public ExpenseEnforcementTestContext(
        IReadOnlyCollection<ExpenseRequest>? expenses = null,
        IReadOnlyCollection<User>? users = null,
        IReadOnlyCollection<Department>? departments = null,
        IReadOnlyCollection<DepartmentBudget>? departmentBudgets = null,
        IReadOnlyCollection<Project>? projects = null)
    {
        Expenses = expenses?.ToList() ?? [];
        Users = users?.ToList() ?? [];
        Departments = departments?.ToList() ?? [];
        DepartmentBudgets = departmentBudgets?.ToList() ?? [];
        Projects = projects?.ToList() ?? [];
    }

    public List<ExpenseRequest> Expenses { get; }
    public List<User> Users { get; }
    public List<Department> Departments { get; }
    public List<DepartmentBudget> DepartmentBudgets { get; }
    public List<Project> Projects { get; }
    public List<ApprovalHistory> Histories { get; } = [];
    public int SaveCount { get; private set; }
    public int CommittedTransactions { get; private set; }

    public Task<ExpenseRequest?> GetExpenseRequestAsync(
        Guid expenseRequestId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Expenses.SingleOrDefault(expense => expense.Id == expenseRequestId));

    public Task<User?> GetUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.SingleOrDefault(user => user.Id == userId));

    public Task<User?> GetUserByEmailAsync(
        string email,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.SingleOrDefault(user => user.Email == email));

    public Task<Department?> GetDepartmentAsync(
        Guid departmentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Departments.SingleOrDefault(department => department.Id == departmentId));

    public Task<DepartmentBudget?> GetDepartmentBudgetAsync(
        Guid departmentBudgetId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DepartmentBudgets.SingleOrDefault(budget => budget.Id == departmentBudgetId));

    public Task<DepartmentBudget?> GetDepartmentBudgetByPeriodAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DepartmentBudgets.SingleOrDefault(budget =>
            budget.DepartmentId == departmentId &&
            budget.FiscalYear == fiscalYear &&
            budget.FiscalMonth == fiscalMonth &&
            !budget.IsDeleted));

    public Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DepartmentTotals(departmentId, fiscalYear, fiscalMonth, null));

    public Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        Guid excludedExpenseRequestId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DepartmentTotals(
            departmentId,
            fiscalYear,
            fiscalMonth,
            excludedExpenseRequestId));

    public Task<Project?> GetProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Projects.SingleOrDefault(project =>
            project.Id == projectId &&
            !project.IsDeleted));

    public Task<Project?> GetProjectByCodeAsync(
        string code,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Projects.SingleOrDefault(project =>
            project.Code == code &&
            !project.IsDeleted));

    public Task<IReadOnlyList<Project>> GetProjectsAsync(
        bool? isActive,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Project>>(Projects
            .Where(project =>
                !project.IsDeleted &&
                (isActive is null || project.IsActive == isActive))
            .ToList());

    public Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ProjectTotals(projectIds, null));

    public Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
        IReadOnlyCollection<Guid> projectIds,
        Guid excludedExpenseRequestId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ProjectTotals(projectIds, excludedExpenseRequestId));

    public Task<IReadOnlyList<ApprovalHistory>> GetApprovalHistoriesAsync(
        Guid expenseRequestId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ApprovalHistory>>(Histories
            .Where(history => history.ExpenseRequestId == expenseRequestId)
            .OrderBy(history => history.CreatedAt)
            .ToList());

    public void AddExpenseRequest(ExpenseRequest expenseRequest) =>
        Expenses.Add(expenseRequest);

    public void AddUser(User user) => Users.Add(user);

    public void AddDepartmentBudget(DepartmentBudget departmentBudget) =>
        DepartmentBudgets.Add(departmentBudget);

    public void UpdateDepartmentBudget(DepartmentBudget departmentBudget, uint originalRowVersion)
    {
        var index = DepartmentBudgets.FindIndex(budget => budget.Id == departmentBudget.Id);
        DepartmentBudgets[index] = departmentBudget;
    }

    public void AddProject(Project project) => Projects.Add(project);

    public void UpdateProject(Project project, uint originalRowVersion)
    {
        var index = Projects.FindIndex(existing => existing.Id == project.Id);
        Projects[index] = project;
    }

    public void UpdateExpenseRequest(ExpenseRequest expenseRequest, byte[] originalRowVersion)
    {
        var index = Expenses.FindIndex(existing => existing.Id == expenseRequest.Id);
        Expenses[index] = expenseRequest;
    }

    public void AddApprovalHistory(ApprovalHistory approvalHistory) =>
        Histories.Add(approvalHistory);

    public async Task<IApplicationDbTransaction> BeginSerializableTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        await _transactionGate.WaitAsync(cancellationToken);
        return new TestTransaction(this);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCount++;
        return Task.FromResult(1);
    }

    private BudgetTotals DepartmentTotals(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        Guid? excludedExpenseRequestId)
    {
        var expenses = Expenses.Where(expense =>
            expense.Id != excludedExpenseRequestId &&
            expense.DepartmentId == departmentId &&
            expense.ProjectId is null &&
            expense.CreatedAt.Year == fiscalYear &&
            expense.CreatedAt.Month == fiscalMonth);
        return new BudgetTotals(
            expenses
                .Where(expense =>
                    expense.Status == ExpenseWorkflow.PendingApproval ||
                    expense.Status == ExpenseWorkflow.Approved)
                .Sum(expense => expense.Amount),
            expenses
                .Where(expense => expense.Status == ExpenseWorkflow.Paid)
                .Sum(expense => expense.Amount));
    }

    private IReadOnlyList<ProjectBudgetTotals> ProjectTotals(
        IReadOnlyCollection<Guid> projectIds,
        Guid? excludedExpenseRequestId) =>
        projectIds
            .Select(projectId =>
            {
                var expenses = Expenses.Where(expense =>
                    expense.Id != excludedExpenseRequestId &&
                    expense.ProjectId == projectId);
                return new ProjectBudgetTotals(
                    projectId,
                    expenses
                        .Where(expense =>
                            expense.Status == ExpenseWorkflow.PendingApproval ||
                            expense.Status == ExpenseWorkflow.Approved)
                        .Sum(expense => expense.Amount),
                    expenses
                        .Where(expense => expense.Status == ExpenseWorkflow.Paid)
                        .Sum(expense => expense.Amount));
            })
            .ToList();

    private sealed class TestTransaction(ExpenseEnforcementTestContext owner)
        : IApplicationDbTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            owner.CommittedTransactions++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            owner._transactionGate.Release();
            return ValueTask.CompletedTask;
        }
    }
}
