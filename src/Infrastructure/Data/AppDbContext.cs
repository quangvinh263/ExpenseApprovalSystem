using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Application.Budgets;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ExpenseApproval.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IApplicationDbContext
{
    private const string DepartmentBudgetUniqueIndexName =
        "IX_DepartmentBudgets_DepartmentId_FiscalYear_FiscalMonth";
    private const string ProjectCodeUniqueIndexName = "IX_Projects_Code";

    public DbSet<Department> Departments => Set<Department>();
    public DbSet<User> Users => Set<User>();
    public DbSet<ExpenseRequest> ExpenseRequests => Set<ExpenseRequest>();
    public DbSet<ApprovalHistory> ApprovalHistories => Set<ApprovalHistory>();
    public DbSet<DepartmentBudget> DepartmentBudgets => Set<DepartmentBudget>();
    public DbSet<Project> Projects => Set<Project>();

    public async Task<ExpenseRequest?> GetExpenseRequestAsync(
        Guid expenseRequestId,
        CancellationToken cancellationToken = default) =>
        await ExpenseRequests.AsNoTracking().SingleOrDefaultAsync(
            expenseRequest => expenseRequest.Id == expenseRequestId,
            cancellationToken);

    public async Task<User?> GetUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await Users.AsNoTracking().SingleOrDefaultAsync(
            user => user.Id == userId,
            cancellationToken);

    public async Task<User?> GetUserByEmailAsync(
        string email,
        CancellationToken cancellationToken = default) =>
        await Users.AsNoTracking().SingleOrDefaultAsync(
            user => user.Email == email,
            cancellationToken);

    public async Task<Department?> GetDepartmentAsync(
        Guid departmentId,
        CancellationToken cancellationToken = default) =>
        await Departments.AsNoTracking().SingleOrDefaultAsync(
            department => department.Id == departmentId,
            cancellationToken);

    public async Task<DepartmentBudget?> GetDepartmentBudgetAsync(
        Guid departmentBudgetId,
        CancellationToken cancellationToken = default) =>
        await DepartmentBudgets.AsNoTracking().SingleOrDefaultAsync(
            budget => budget.Id == departmentBudgetId,
            cancellationToken);

    public async Task<DepartmentBudget?> GetDepartmentBudgetByPeriodAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        CancellationToken cancellationToken = default) =>
        await DepartmentBudgets.AsNoTracking().SingleOrDefaultAsync(
            budget =>
                budget.DepartmentId == departmentId &&
                budget.FiscalYear == fiscalYear &&
                budget.FiscalMonth == fiscalMonth,
            cancellationToken);

    public async Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        CancellationToken cancellationToken = default) =>
        await GetDepartmentBudgetTotalsAsync(
            departmentId,
            fiscalYear,
            fiscalMonth,
            excludedExpenseRequestId: null,
            cancellationToken);

    public async Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        Guid excludedExpenseRequestId,
        CancellationToken cancellationToken = default) =>
        await GetDepartmentBudgetTotalsAsync(
            departmentId,
            fiscalYear,
            fiscalMonth,
            (Guid?)excludedExpenseRequestId,
            cancellationToken);

    private async Task<BudgetTotals> GetDepartmentBudgetTotalsAsync(
        Guid departmentId,
        int fiscalYear,
        int fiscalMonth,
        Guid? excludedExpenseRequestId,
        CancellationToken cancellationToken)
    {
        var periodStart = new DateTimeOffset(
            fiscalYear,
            fiscalMonth,
            1,
            0,
            0,
            0,
            TimeSpan.Zero);
        var periodEnd = fiscalYear == 9999 && fiscalMonth == 12
            ? DateTimeOffset.MaxValue
            : periodStart.AddMonths(1);
        var eligibleExpenses = ExpenseRequests.AsNoTracking()
            .Where(request =>
                request.DepartmentId == departmentId &&
                request.ProjectId == null &&
                (!excludedExpenseRequestId.HasValue ||
                 request.Id != excludedExpenseRequestId.Value) &&
                request.CreatedAt >= periodStart &&
                request.CreatedAt < periodEnd &&
                (request.Status == ExpenseWorkflow.PendingApproval ||
                 request.Status == ExpenseWorkflow.Approved ||
                 request.Status == ExpenseWorkflow.Paid));

        return await eligibleExpenses
            .GroupBy(_ => 1)
            .Select(group => new BudgetTotals(
                group
                    .Where(request =>
                        request.Status == ExpenseWorkflow.PendingApproval ||
                        request.Status == ExpenseWorkflow.Approved)
                    .Sum(request => (decimal?)request.Amount) ?? 0m,
                group
                    .Where(request => request.Status == ExpenseWorkflow.Paid)
                    .Sum(request => (decimal?)request.Amount) ?? 0m))
            .SingleOrDefaultAsync(cancellationToken)
            ?? new BudgetTotals(0m, 0m);
    }

    public async Task<Project?> GetProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        await Projects.AsNoTracking().SingleOrDefaultAsync(
            project => project.Id == projectId,
            cancellationToken);

    public async Task<Project?> GetProjectByCodeAsync(
        string code,
        CancellationToken cancellationToken = default) =>
        await Projects.AsNoTracking().SingleOrDefaultAsync(
            project => project.Code == code,
            cancellationToken);

    public async Task<IReadOnlyList<Project>> GetProjectsAsync(
        bool? isActive,
        CancellationToken cancellationToken = default)
    {
        var projects = Projects.AsNoTracking();
        if (isActive.HasValue)
        {
            projects = projects.Where(project => project.IsActive == isActive.Value);
        }

        return await projects
            .OrderBy(project => project.Code)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken cancellationToken = default) =>
        await GetProjectBudgetTotalsAsync(
            projectIds,
            excludedExpenseRequestId: null,
            cancellationToken);

    public async Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
        IReadOnlyCollection<Guid> projectIds,
        Guid excludedExpenseRequestId,
        CancellationToken cancellationToken = default) =>
        await GetProjectBudgetTotalsAsync(
            projectIds,
            (Guid?)excludedExpenseRequestId,
            cancellationToken);

    private async Task<IReadOnlyList<ProjectBudgetTotals>> GetProjectBudgetTotalsAsync(
        IReadOnlyCollection<Guid> projectIds,
        Guid? excludedExpenseRequestId,
        CancellationToken cancellationToken)
    {
        if (projectIds.Count == 0)
        {
            return [];
        }

        return await ExpenseRequests.AsNoTracking()
            .Where(request =>
                request.ProjectId.HasValue &&
                projectIds.Contains(request.ProjectId.Value) &&
                (!excludedExpenseRequestId.HasValue ||
                 request.Id != excludedExpenseRequestId.Value) &&
                (request.Status == ExpenseWorkflow.PendingApproval ||
                 request.Status == ExpenseWorkflow.Approved ||
                 request.Status == ExpenseWorkflow.Paid))
            .GroupBy(request => request.ProjectId!.Value)
            .Select(group => new ProjectBudgetTotals(
                group.Key,
                group
                    .Where(request =>
                        request.Status == ExpenseWorkflow.PendingApproval ||
                        request.Status == ExpenseWorkflow.Approved)
                    .Sum(request => (decimal?)request.Amount) ?? 0m,
                group
                    .Where(request => request.Status == ExpenseWorkflow.Paid)
                    .Sum(request => (decimal?)request.Amount) ?? 0m))
            .OrderBy(totals => totals.ProjectId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IApplicationDbTransaction> BeginSerializableTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        var transaction = await Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        return new ApplicationDbTransaction(transaction);
    }

    public async Task<IReadOnlyList<ApprovalHistory>> GetApprovalHistoriesAsync(
        Guid expenseRequestId,
        CancellationToken cancellationToken = default) =>
        await ApprovalHistories.AsNoTracking()
            .Where(history => history.ExpenseRequestId == expenseRequestId)
            .OrderBy(history => history.CreatedAt)
            .ThenBy(history => history.Id)
            .ToListAsync(cancellationToken);

    public void AddExpenseRequest(ExpenseRequest expenseRequest) => ExpenseRequests.Add(expenseRequest);
    public void AddUser(User user) => Users.Add(user);
    public void AddDepartmentBudget(DepartmentBudget departmentBudget) =>
        DepartmentBudgets.Add(departmentBudget);

    public void UpdateDepartmentBudget(
        DepartmentBudget departmentBudget,
        uint originalRowVersion)
    {
        DepartmentBudgets.Update(departmentBudget);
        Entry(departmentBudget).Property(budget => budget.RowVersion).OriginalValue =
            originalRowVersion;
    }

    public void AddProject(Project project) => Projects.Add(project);

    public void UpdateProject(Project project, uint originalRowVersion)
    {
        Projects.Update(project);
        Entry(project).Property(item => item.RowVersion).OriginalValue = originalRowVersion;
    }

    public void UpdateExpenseRequest(ExpenseRequest expenseRequest, byte[] originalRowVersion)
    {
        ExpenseRequests.Update(expenseRequest);
        Entry(expenseRequest).Property(request => request.RowVersion).OriginalValue = originalRowVersion;
    }
    public void AddApprovalHistory(ApprovalHistory approvalHistory) => ApprovalHistories.Add(approvalHistory);

    public override async Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        var auditMutation = ChangeTracker.Entries<ApprovalHistory>()
            .FirstOrDefault(entry =>
                entry.State is EntityState.Modified or EntityState.Deleted);
        if (auditMutation is not null)
        {
            throw new InvalidOperationException(
                "Approval history is append-only and cannot be modified or deleted.");
        }

        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(
                "The record was modified by another operation.",
                exception);
        }
        catch (Exception exception) when (PostgresSerializationFailure.Is(exception))
        {
            throw new ConflictException(
                "The operation conflicted with a concurrent transaction.",
                exception);
        }
        catch (DbUpdateException exception) when (IsBudgetOrProjectUniqueViolation(exception))
        {
            throw new ConflictException(
                "A department budget for this period or project with this code already exists.",
                exception);
        }
    }

    private static bool IsBudgetOrProjectUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: DepartmentBudgetUniqueIndexName or ProjectCodeUniqueIndexName
        };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Department>(entity =>
        {
            entity.ToTable("Departments");
            entity.HasKey(department => department.Id);
            entity.Property(department => department.Id).HasColumnType("uuid");
            entity.Property(department => department.Name).HasMaxLength(100).IsRequired();
            entity.Property(department => department.MonthlyBudget).HasPrecision(18, 2).IsRequired();
            entity.Property(department => department.IsActive).HasDefaultValue(true).IsRequired();
            entity.Property(department => department.CreatedAt).HasColumnType("timestamp with time zone").IsRequired();
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Id).HasColumnType("uuid");
            entity.Property(user => user.FullName).HasMaxLength(150).IsRequired();
            entity.Property(user => user.Email).HasMaxLength(150).IsRequired();
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.PasswordHash).HasColumnType("text").IsRequired();
            entity.Property(user => user.Role).HasMaxLength(30).IsRequired();
            entity.Property(user => user.DepartmentId).HasColumnType("uuid");
            entity.Property(user => user.IsActive).HasDefaultValue(true).IsRequired();
            entity.Property(user => user.CreatedAt).HasColumnType("timestamp with time zone").IsRequired();

            entity.HasOne(user => user.Department)
                .WithMany(department => department.Users)
                .HasForeignKey(user => user.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExpenseRequest>(entity =>
        {
            entity.ToTable("ExpenseRequests");
            entity.HasKey(request => request.Id);
            entity.Property(request => request.Id).HasColumnType("uuid");
            entity.Property(request => request.RequesterId).HasColumnType("uuid").IsRequired();
            entity.Property(request => request.DepartmentId).HasColumnType("uuid").IsRequired();
            entity.Property(request => request.ProjectId).HasColumnType("uuid");
            entity.Property(request => request.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(request => request.Category).HasMaxLength(50).IsRequired();
            entity.Property(request => request.Reason).HasColumnType("text").IsRequired();
            entity.Property(request => request.ReceiptUrl).HasColumnType("text");
            entity.Property(request => request.Status).HasMaxLength(30).IsRequired();
            entity.Property(request => request.CurrentApproverRole).HasMaxLength(30);
            entity.Property(request => request.CreatedAt).HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(request => request.UpdatedAt).HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(request => request.RowVersion)
                .HasColumnType("bytea")
                .IsRequired()
                .IsConcurrencyToken();

            entity.HasOne(request => request.Requester)
                .WithMany(user => user.ExpenseRequests)
                .HasForeignKey(request => request.RequesterId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(request => request.Department)
                .WithMany(department => department.ExpenseRequests)
                .HasForeignKey(request => request.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(request => request.Project)
                .WithMany(project => project.ExpenseRequests)
                .HasForeignKey(request => request.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ApprovalHistory>(entity =>
        {
            entity.ToTable("ApprovalHistories");
            entity.HasKey(history => history.Id);
            entity.Property(history => history.Id).HasColumnType("uuid");
            entity.Property(history => history.ExpenseRequestId).HasColumnType("uuid").IsRequired();
            entity.Property(history => history.ActionByUserId).HasColumnType("uuid").IsRequired();
            entity.Property(history => history.Action).HasMaxLength(30).IsRequired();
            entity.Property(history => history.FromStatus).HasMaxLength(30).IsRequired();
            entity.Property(history => history.ToStatus).HasMaxLength(30).IsRequired();
            entity.Property(history => history.Comment).HasColumnType("text");
            entity.Property(history => history.CreatedAt).HasColumnType("timestamp with time zone").IsRequired();

            entity.HasOne(history => history.ExpenseRequest)
                .WithMany(request => request.ApprovalHistories)
                .HasForeignKey(history => history.ExpenseRequestId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(history => history.ActionByUser)
                .WithMany(user => user.ApprovalHistories)
                .HasForeignKey(history => history.ActionByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DepartmentBudget>(entity =>
        {
            entity.ToTable("DepartmentBudgets", table =>
            {
                table.HasCheckConstraint(
                    "CK_DepartmentBudgets_FiscalMonth",
                    "\"FiscalMonth\" >= 1 AND \"FiscalMonth\" <= 12");
                table.HasCheckConstraint(
                    "CK_DepartmentBudgets_AllocatedAmount",
                    "\"AllocatedAmount\" >= 0");
            });
            entity.HasKey(budget => budget.Id);
            entity.Property(budget => budget.Id).HasColumnType("uuid");
            entity.Property(budget => budget.DepartmentId).HasColumnType("uuid").IsRequired();
            entity.Property(budget => budget.FiscalYear).IsRequired();
            entity.Property(budget => budget.FiscalMonth).HasColumnType("smallint").IsRequired();
            entity.Property(budget => budget.AllocatedAmount).HasPrecision(18, 2).IsRequired();
            entity.Property(budget => budget.RowVersion).IsRowVersion();
            entity.Property(budget => budget.CreatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();
            entity.Property(budget => budget.CreatedBy).HasColumnType("uuid");
            entity.Property(budget => budget.UpdatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();
            entity.Property(budget => budget.UpdatedBy).HasColumnType("uuid");
            entity.Property(budget => budget.IsDeleted)
                .HasDefaultValue(false)
                .IsRequired();
            entity.HasIndex(budget => new
                {
                    budget.DepartmentId,
                    budget.FiscalYear,
                    budget.FiscalMonth
                })
                .IsUnique()
                .HasFilter("\"IsDeleted\" = false")
                .HasDatabaseName(DepartmentBudgetUniqueIndexName);
            entity.HasQueryFilter(budget => !budget.IsDeleted);

            entity.HasOne(budget => budget.Department)
                .WithMany(department => department.DepartmentBudgets)
                .HasForeignKey(budget => budget.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(budget => budget.CreatedByUser)
                .WithMany()
                .HasForeignKey(budget => budget.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(budget => budget.UpdatedByUser)
                .WithMany()
                .HasForeignKey(budget => budget.UpdatedBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("Projects", table =>
            {
                table.HasCheckConstraint(
                    "CK_Projects_TotalBudget",
                    "\"TotalBudget\" >= 0");
                table.HasCheckConstraint(
                    "CK_Projects_DateRange",
                    "\"EndDate\" >= \"StartDate\"");
            });
            entity.HasKey(project => project.Id);
            entity.Property(project => project.Id).HasColumnType("uuid");
            entity.Property(project => project.Code).HasMaxLength(50).IsRequired();
            entity.Property(project => project.Name).HasMaxLength(150).IsRequired();
            entity.Property(project => project.TotalBudget).HasPrecision(18, 2).IsRequired();
            entity.Property(project => project.StartDate).HasColumnType("date").IsRequired();
            entity.Property(project => project.EndDate).HasColumnType("date").IsRequired();
            entity.Property(project => project.IsActive).HasDefaultValue(true).IsRequired();
            entity.Property(project => project.RowVersion).IsRowVersion();
            entity.Property(project => project.CreatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();
            entity.Property(project => project.CreatedBy).HasColumnType("uuid");
            entity.Property(project => project.UpdatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();
            entity.Property(project => project.UpdatedBy).HasColumnType("uuid");
            entity.Property(project => project.IsDeleted)
                .HasDefaultValue(false)
                .IsRequired();
            entity.HasIndex(project => project.Code)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = false")
                .HasDatabaseName(ProjectCodeUniqueIndexName);
            entity.HasQueryFilter(project => !project.IsDeleted);

            entity.HasOne(project => project.CreatedByUser)
                .WithMany()
                .HasForeignKey(project => project.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(project => project.UpdatedByUser)
                .WithMany()
                .HasForeignKey(project => project.UpdatedBy)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
