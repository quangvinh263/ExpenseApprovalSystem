namespace ExpenseApproval.Application.Projects;

internal static class ProjectCommandValidation
{
    private const decimal MaximumBudget = 9_999_999_999_999_999.99m;

    public static string NormalizeAndValidateCode(string code)
    {
        var normalizedCode = code?.Trim() ?? string.Empty;
        if (normalizedCode.Length is 0 or > 50)
        {
            throw new ArgumentException(
                "Project Code is required and must be at most 50 characters.",
                nameof(code));
        }

        return normalizedCode;
    }

    public static string NormalizeAndValidateName(string name)
    {
        var normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length is 0 or > 150)
        {
            throw new ArgumentException(
                "Project Name is required and must be at most 150 characters.",
                nameof(name));
        }

        return normalizedName;
    }

    public static void ValidateBudgetAndDates(
        decimal totalBudget,
        DateOnly startDate,
        DateOnly endDate)
    {
        if (totalBudget < 0 ||
            totalBudget > MaximumBudget ||
            decimal.Round(totalBudget, 2) != totalBudget)
        {
            throw new ArgumentException(
                "TotalBudget must be non-negative and have at most two decimals.",
                nameof(totalBudget));
        }

        if (endDate < startDate)
        {
            throw new ArgumentException(
                "EndDate must be on or after StartDate.",
                nameof(endDate));
        }
    }
}
