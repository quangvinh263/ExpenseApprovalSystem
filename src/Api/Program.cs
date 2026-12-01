using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using ExpenseApproval.Application.Abstractions;
using ExpenseApproval.Api.Auth;
using ExpenseApproval.Application.Expenses;
using ExpenseApproval.Api.Development;
using ExpenseApproval.Infrastructure.Data;
using ExpenseApproval.Infrastructure.Storage;
using ExpenseApproval.Domain.Workflow;
using Scalar.AspNetCore;
using Microsoft.OpenApi.Models;
using MediatR;

var builder = WebApplication.CreateBuilder(args);

var jwtKey = builder.Configuration["Jwt:Key"];
var isTesting = builder.Environment.IsEnvironment("Testing");
if (string.IsNullOrWhiteSpace(jwtKey) && !isTesting)
{
    throw new InvalidOperationException("Jwt:Key must be configured.");
}

var authenticationBuilder = builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme);
if (!string.IsNullOrWhiteSpace(jwtKey))
{
    authenticationBuilder.AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                System.Text.Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            RoleClaimType = System.Security.Claims.ClaimTypes.Role,
            NameClaimType = System.Security.Claims.ClaimTypes.NameIdentifier
        };
    });
}
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("ExpenseCreator", policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole("Employee", "TeamLead", "Manager", "Accountant", "Admin"));
    options.AddPolicy("ExpenseApprover", policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole("TeamLead", "Manager"));
    options.AddPolicy("ExpensePayer", policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole("Accountant", "Admin"));
    options.AddPolicy(AuthorizationPolicies.DepartmentBudgetReader, policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole(
                ExpenseWorkflow.Admin,
                ExpenseWorkflow.Accountant,
                ExpenseWorkflow.Manager,
                ExpenseWorkflow.TeamLead));
    options.AddPolicy(AuthorizationPolicies.DepartmentBudgetManager, policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole(ExpenseWorkflow.Admin, ExpenseWorkflow.Accountant));
    options.AddPolicy(AuthorizationPolicies.ProjectManager, policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole(ExpenseWorkflow.Admin, ExpenseWorkflow.Accountant));
});

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<IApplicationDbContext>(serviceProvider =>
    serviceProvider.GetRequiredService<AppDbContext>());
builder.Services.AddSingleton<IPasswordHasher<ExpenseApproval.Domain.Entities.User>,
    PasswordHasher<ExpenseApproval.Domain.Entities.User>>();
builder.Services.AddScoped<IPasswordService, PasswordService>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IFileStorageService, LocalFileStorageService>();
builder.Services.AddMediatR(configuration =>
    configuration.RegisterServicesFromAssembly(typeof(CreateExpenseCommand).Assembly));
builder.Services.AddControllers();

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Components ??= new();

        document.Components.SecuritySchemes ??= new Dictionary<string, OpenApiSecurityScheme>();

        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Enter your JWT access token"
        };

        return Task.CompletedTask;
    });

     options.AddOperationTransformer((operation, context, cancellationToken) =>
    {
        var hasAuthorize = context
            .Description
            .ActionDescriptor
            .EndpointMetadata
            .OfType<IAuthorizeData>()
            .Any();

        if (hasAuthorize)
        {
            operation.Security ??= [];

            operation.Security.Add(
                new OpenApiSecurityRequirement
                {
                    [
                        new OpenApiSecurityScheme
                        {
                            Reference = new OpenApiReference
                            {
                                Id = "Bearer",
                                Type = ReferenceType.SecurityScheme
                            }
                        }
                    ] = []
                });
        }

        return Task.CompletedTask;
    });
});

var app = builder.Build();

if (!app.Environment.IsEnvironment("Testing"))
{
    await using var migrationScope = app.Services.CreateAsyncScope();
    var dbContext = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>();
    await dbContext.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    var seedPassword = builder.Configuration["DevelopmentSeed:Password"];
    if (!string.IsNullOrWhiteSpace(seedPassword))
    {
        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await DevelopmentDataSeeder.SeedAsync(dbContext, seedPassword);
    }
}

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.UseExceptionHandler(errorApp =>
    {
        errorApp.Run(async context =>
        {
            var exception = context.Features
                .Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?
                .Error;

            var (statusCode, title) = exception switch
            {
                ArgumentException => (StatusCodes.Status400BadRequest, "Invalid request"),
                UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "Forbidden"),
                KeyNotFoundException => (StatusCodes.Status404NotFound, "Not found"),
                BudgetEnforcementException => (
                    StatusCodes.Status422UnprocessableEntity,
                    "Unprocessable request"),
                InvalidOperationException => (StatusCodes.Status409Conflict, "Conflict"),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred")
            };

            context.Response.StatusCode = statusCode;
            await Results.Problem(
                statusCode: statusCode,
                title: title).ExecuteAsync(context);
        });
    });
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}



app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program { }
