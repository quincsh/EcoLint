namespace EcoLint.Models;

public record LintIssue(
    string FilePath,
    string RuleId,
    string Message,
    string Suggestion,
    int LineNumber,
    string Severity
);
