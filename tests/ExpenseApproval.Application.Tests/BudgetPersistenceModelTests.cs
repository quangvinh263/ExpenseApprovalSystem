using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace ExpenseApproval.Application.Tests;

public sealed class BudgetPersistenceModelTests
{
    [Fact]
    public void Budget_entities_have_filtered_unique_indexes_and_money_precision()
    {
        using var context = CreateContext();
        var model = context.Model;
        var departmentBudget = model.FindEntityType(typeof(DepartmentBudget))!;
        var project = model.FindEntityType(typeof(Project))!;

        var departmentBudgetIndex = Assert.Single(
            departmentBudget.GetIndexes(),
            index => index.Properties.Select(property => property.Name)
                .SequenceEqual(
                [
                    nameof(DepartmentBudget.DepartmentId),
                    nameof(DepartmentBudget.FiscalYear),
                    nameof(DepartmentBudget.FiscalMonth)
                ]));
        var projectCodeIndex = Assert.Single(
            project.GetIndexes(),
            index => index.Properties.Select(property => property.Name)
                .SequenceEqual([nameof(Project.Code)]));

        Assert.True(departmentBudgetIndex.IsUnique);
        Assert.Equal("\"IsDeleted\" = false", departmentBudgetIndex.GetFilter());
        Assert.True(projectCodeIndex.IsUnique);
        Assert.Equal("\"IsDeleted\" = false", projectCodeIndex.GetFilter());
        Assert.Equal(
            (18, 2),
            (
                departmentBudget.FindProperty(nameof(DepartmentBudget.AllocatedAmount))!.GetPrecision(),
                departmentBudget.FindProperty(nameof(DepartmentBudget.AllocatedAmount))!.GetScale()));
        Assert.Equal(
            (18, 2),
            (
                project.FindProperty(nameof(Project.TotalBudget))!.GetPrecision(),
                project.FindProperty(nameof(Project.TotalBudget))!.GetScale()));
    }

    [Fact]
    public async Task Budget_entities_filter_soft_deleted_rows()
    {
        await using var context = CreateContext();
        var department = new Department
        {
            Id = Guid.NewGuid(),
            Name = "Finance",
            MonthlyBudget = 100_000,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        context.Departments.Add(department);
        context.Set<DepartmentBudget>().AddRange(
            CreateBudget(department.Id, isDeleted: false),
            CreateBudget(department.Id, isDeleted: true));
        context.Set<Project>().AddRange(
            CreateProject(isDeleted: false),
            CreateProject(isDeleted: true));
        await context.SaveChangesAsync();

        Assert.Equal(1, await context.Set<DepartmentBudget>().CountAsync());
        Assert.Equal(2, await context.Set<DepartmentBudget>().IgnoreQueryFilters().CountAsync());
        Assert.Equal(1, await context.Set<Project>().CountAsync());
        Assert.Equal(2, await context.Set<Project>().IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public void Expense_request_project_relationship_is_optional_and_restricted()
    {
        using var context = CreateContext();
        var expenseType = context.Model.FindEntityType(typeof(ExpenseRequest))!;
        var projectId = expenseType.FindProperty(nameof(ExpenseRequest.ProjectId))!;
        var projectForeignKey = Assert.Single(
            expenseType.GetForeignKeys(),
            foreignKey => foreignKey.Properties.Contains(projectId));

        Assert.True(projectId.IsNullable);
        Assert.Equal(typeof(Project), projectForeignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, projectForeignKey.DeleteBehavior);
    }

    [Fact]
    public void Budget_row_versions_are_database_generated_concurrency_tokens()
    {
        using var context = CreateContext();

        foreach (var entityType in new[]
                 {
                     context.Model.FindEntityType(typeof(DepartmentBudget))!,
                     context.Model.FindEntityType(typeof(Project))!
                 })
        {
            var property = entityType.FindProperty("RowVersion")!;

            Assert.Equal(typeof(uint), property.ClrType);
            Assert.True(property.IsConcurrencyToken);
            Assert.Equal(ValueGenerated.OnAddOrUpdate, property.ValueGenerated);
        }
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private static DepartmentBudget CreateBudget(Guid departmentId, bool isDeleted) =>
        new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            FiscalYear = 2026,
            FiscalMonth = 11,
            AllocatedAmount = 100_000,
            IsDeleted = isDeleted,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

    private static Project CreateProject(bool isDeleted) =>
        new()
        {
            Id = Guid.NewGuid(),
            Code = Guid.NewGuid().ToString("N"),
            Name = "Test project",
            TotalBudget = 500_000,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            IsActive = true,
            IsDeleted = isDeleted,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
}
