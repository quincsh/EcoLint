namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public class SpanOptimizationRule : IEcoRule
{
public string Code => "ECO006";
public string Description => "Heavy loop constructs over standard collections. Heap allocation risk.";
public string Severity => "Medium";

private static readonly Regex LoopRegex = new Regex(@"^\s*foreach\s*\(\s*.*\s+in\s+.*\) ", RegexOptions.Compiled);

public List<LintIssue> Check(string filePath, string fileContent)
{
    var issues = new List<LintIssue>();
    var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

    for (int i = 0; i < lines.Length; i++)
    {
        var line = lines[i];
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

        if (LoopRegex.IsMatch(line))
        {
            issues.Add(new LintIssue(
                FilePath: filePath,
                RuleId: Code,
                Message: "Foreach loop over a standard collection detected.",
                Suggestion: "Consider processing data as 'Span<T>' or 'ReadOnlySpan<T>' to zero out memory allocations in high-frequency or large collection loops. This completely eliminates Garbage Collector overhead.",
                LineNumber: i + 1,
                Severity: Severity
            ));
        }
    }
    return issues;
}

}