namespace ExpenseApproval.Api.Auth;

public static class AuthorizationPolicies
{
    public const string DepartmentBudgetReader = "DepartmentBudgetReader";
    public const string DepartmentBudgetManager = "DepartmentBudgetManager";
    public const string ProjectManager = "ProjectManager";
}
