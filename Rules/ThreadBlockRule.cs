namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public class ThreadBlockRule : IEcoRule
{
    public string Code => "ECO003";
    public string Description => "Synchronous blocking forced onto tasks.";
    public string Severity => "High";

    private static readonly Regex BlockRegex = new Regex(@"(\.Result\b|\.Wait\(\))", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            
            // Skip comments
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*"))
            {
                continue;
            }

            if (BlockRegex.IsMatch(line))
            {
                issues.Add(new LintIssue(
                    FilePath: filePath,
                    RuleId: Code,
                    Message: "Synchronous block (.Result or .Wait()) detected.",
                    Suggestion: "Refactor to use proper asynchronous 'await' syntax to free up the thread pool and preserve grid energy.",
                    LineNumber: i + 1,
                    Severity: Severity
                ));
            }
        }

        return issues;
    }
}
