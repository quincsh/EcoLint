namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public class LinqCountRule : IEcoRule
{
public string Code => "ECO004";
public string Description => "Unnecessary LINQ .Count() usage detected. CPU load risk.";
public string Severity => "Medium";

private static readonly Regex LinqCountRegex = new Regex(@"\.Count\s*\(\s*\)\s*(>|!=)\s*0", RegexOptions.Compiled);

public List<LintIssue> Check(string filePath, string fileContent)
{
    var issues = new List<LintIssue>();
    var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

    for (int i = 0; i < lines.Length; i++)
    {
        var line = lines[i];
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

        if (LinqCountRegex.IsMatch(line))
        {
            issues.Add(new LintIssue(
                FilePath: filePath,
                RuleId: Code,
                Message: "LINQ .Count() was used for collection existence check.",
                Suggestion: "Use '.Any()' instead of '.Count()' to check for the presence of elements. .Any() stops as soon as it finds the first element, saving CPU cycles by avoiding enumerating the entire collection.",
                LineNumber: i + 1,
                Severity: Severity
            ));
        }
    }
    return issues;
}

}