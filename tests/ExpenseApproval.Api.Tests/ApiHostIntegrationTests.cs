using System.Security.Claims;
using System.Text.Encodings.Web;
using ExpenseApproval.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ExpenseApproval.Api.Tests;

public sealed class ApiHostIntegrationTests
{
    [Fact]
    public async Task Protected_expense_endpoint_requires_authentication()
    {
        await using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/expenses/{Guid.NewGuid()}");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

internal sealed class TestApiFactory : WebApplicationFactory<Program>
{
    private readonly Mock<IApplicationDbContext> _dbContext = new();
    private readonly IApplicationDbContext? _testDbContext;

    public TestApiFactory()
    {
        _dbContext
            .Setup(context => context.BeginSerializableTransactionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TestTransaction());
    }

    public TestApiFactory(IApplicationDbContext testDbContext)
    {
        _testDbContext = testDbContext;
    }

    public Mock<IApplicationDbContext> DbContextMock => _dbContext;

    public HttpClient CreateAuthenticatedClient(string role, Guid userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        client.DefaultRequestHeaders.Add("X-Test-User", userId.ToString());
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Host=127.0.0.1;Port=1;Database=isolated-tests;Username=test;Password=test"
            });
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IApplicationDbContext>();
            if (_testDbContext is null)
            {
                services.AddSingleton<IApplicationDbContext>(_dbContext.Object);
            }
            else
            {
                services.AddSingleton(_testDbContext);
            }

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthenticationHandler.TestSchemeName;
                options.DefaultChallengeScheme = TestAuthenticationHandler.TestSchemeName;
                options.DefaultScheme = TestAuthenticationHandler.TestSchemeName;
            }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                TestAuthenticationHandler.TestSchemeName,
                _ => { });
        });
    }

    private sealed class TestTransaction : IApplicationDbTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class TestAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string TestSchemeName = "IntegrationTest";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var role = Request.Headers["X-Test-Role"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(role))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var userId = Request.Headers["X-Test-User"].FirstOrDefault()
            ?? Guid.NewGuid().ToString();
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Role, role)
        };
        var identity = new ClaimsIdentity(claims, TestSchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, TestSchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
