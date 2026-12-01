using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseApproval.Domain.Entities;
using ExpenseApproval.Domain.Workflow;
using Moq;
using Xunit;

namespace ExpenseApproval.Api.Tests;

public sealed class ProjectsControllerIntegrationTests
{
    [Fact]
    public async Task Admin_can_create_project_and_actor_is_claim_derived()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = actorId,
                FullName = "Project API User",
                Email = "admin@example.test",
                Role = ExpenseWorkflow.Admin,
                IsActive = true
            });
        factory.DbContextMock
            .Setup(context => context.GetProjectByCodeAsync(
                "PRJ-2026-001",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Project?)null);
        factory.DbContextMock
            .Setup(context => context.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        Project? created = null;
        factory.DbContextMock
            .Setup(context => context.AddProject(It.IsAny<Project>()))
            .Callback<Project>(project => created = project);

        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Admin,
            actorId);
        var response = await client.PostAsJsonAsync(
            "/api/projects",
            new
            {
                code = " PRJ-2026-001 ",
                name = "Office renewal",
                totalBudget = 50000m,
                startDate = "2026-01-01",
                endDate = "2026-12-31",
                isActive = true,
                actorId = Guid.NewGuid()
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(created);
        Assert.Equal(actorId, created.CreatedBy);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("PRJ-2026-001", body.RootElement.GetProperty("data").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Employee_cannot_list_projects()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Employee,
            Guid.NewGuid());

        var response = await client.GetAsync("/api/projects");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Accountant_can_list_projects_with_budget_metrics()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Code = "PRJ-001",
            Name = "Office renewal",
            TotalBudget = 500m,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            IsActive = true,
            RowVersion = 11
        };
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User
            {
                Id = actorId,
                FullName = "Project API User",
                Email = "accountant@example.test",
                Role = ExpenseWorkflow.Accountant,
                IsActive = true
            });
        factory.DbContextMock
            .Setup(context => context.GetProjectsAsync(
                true,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<Project>)[project]);
        factory.DbContextMock
            .Setup(context => context.GetProjectBudgetTotalsAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(project.Id)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ExpenseApproval.Application.Budgets.ProjectBudgetTotals(
                    project.Id,
                    125m,
                    75m)
            ]);

        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Accountant,
            actorId);
        var response = await client.GetAsync("/api/projects?isActive=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var result = Assert.Single(body.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(300m, result.GetProperty("remainingBudget").GetDecimal());
        Assert.Equal(11u, result.GetProperty("rowVersion").GetUInt32());
    }

    [Fact]
    public async Task Admin_can_update_project_with_current_row_version()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var project = CreateProject(rowVersion: 15);
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateUser(actorId, ExpenseWorkflow.Admin));
        factory.DbContextMock
            .Setup(context => context.GetProjectAsync(
                project.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        factory.DbContextMock
            .Setup(context => context.GetProjectBudgetTotalsAsync(
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ExpenseApproval.Application.Budgets.ProjectBudgetTotals>)[]);
        factory.DbContextMock
            .Setup(context => context.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        Project? updated = null;
        factory.DbContextMock
            .Setup(context => context.UpdateProject(
                It.IsAny<Project>(),
                project.RowVersion))
            .Callback<Project, uint>((value, _) => updated = value);
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Admin,
            actorId);

        var response = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}",
            new
            {
                name = "Updated project",
                totalBudget = 600m,
                startDate = "2026-02-01",
                endDate = "2026-11-30",
                isActive = false,
                rowVersion = project.RowVersion
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(updated);
        Assert.Equal(actorId, updated.UpdatedBy);
        Assert.Equal("Updated project", updated.Name);
    }

    [Fact]
    public async Task Accountant_can_soft_delete_project_with_current_row_version()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var project = CreateProject(rowVersion: 27);
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateUser(actorId, ExpenseWorkflow.Accountant));
        factory.DbContextMock
            .Setup(context => context.GetProjectAsync(
                project.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        factory.DbContextMock
            .Setup(context => context.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        Project? deleted = null;
        factory.DbContextMock
            .Setup(context => context.UpdateProject(
                It.IsAny<Project>(),
                project.RowVersion))
            .Callback<Project, uint>((value, _) => deleted = value);
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Accountant,
            actorId);

        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/projects/{project.Id}")
        {
            Content = JsonContent.Create(new { rowVersion = project.RowVersion })
        };
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(deleted);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(actorId, deleted.UpdatedBy);
    }

    [Fact]
    public async Task Project_update_returns_conflict_for_stale_row_version()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var project = CreateProject(rowVersion: 15);
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateUser(actorId, ExpenseWorkflow.Admin));
        factory.DbContextMock
            .Setup(context => context.GetProjectAsync(
                project.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Admin,
            actorId);

        var response = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}",
            new
            {
                name = "Updated project",
                totalBudget = 600m,
                startDate = "2026-02-01",
                endDate = "2026-11-30",
                isActive = true,
                rowVersion = 2
            });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Accountant_can_get_inactive_project_with_metrics()
    {
        var factory = new TestApiFactory();
        await using var _ = factory;
        var actorId = Guid.NewGuid();
        var project = CreateProject(rowVersion: 35) with { IsActive = false };
        factory.DbContextMock
            .Setup(context => context.GetUserAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateUser(actorId, ExpenseWorkflow.Accountant));
        factory.DbContextMock
            .Setup(context => context.GetProjectAsync(
                project.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        factory.DbContextMock
            .Setup(context => context.GetProjectBudgetTotalsAsync(
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ExpenseApproval.Application.Budgets.ProjectBudgetTotals(
                    project.Id,
                    30m,
                    20m)
            ]);
        using var client = factory.CreateAuthenticatedClient(
            ExpenseWorkflow.Accountant,
            actorId);

        var response = await client.GetAsync($"/api/projects/{project.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = body.RootElement.GetProperty("data");
        Assert.False(data.GetProperty("isActive").GetBoolean());
        Assert.Equal(450m, data.GetProperty("remainingBudget").GetDecimal());
    }

    private static User CreateUser(Guid actorId, string role) =>
        new()
        {
            Id = actorId,
            FullName = "Project API User",
            Email = $"{Guid.NewGuid():N}@example.test",
            Role = role,
            IsActive = true
        };

    private static Project CreateProject(uint rowVersion) =>
        new()
        {
            Id = Guid.NewGuid(),
            Code = "PRJ-001",
            Name = "Office renewal",
            TotalBudget = 500m,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            IsActive = true,
            RowVersion = rowVersion
        };
}
