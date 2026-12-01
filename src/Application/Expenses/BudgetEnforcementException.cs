namespace ExpenseApproval.Application.Expenses;

public sealed class BudgetEnforcementException(string message) : Exception(message);
