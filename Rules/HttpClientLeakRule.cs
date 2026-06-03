namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public class HttpClientLeakRule : IEcoRule
{
public string Code => "ECO005";
public string Description => "Direct 'new HttpClient()' instantiation detected. Risk of socket exhaustion.";
public string Severity => "High";

private static readonly Regex HttpClientRegex = new Regex(@"new\s+HttpClient\s*\(\s*\)", RegexOptions.Compiled);

public List<LintIssue> Check(string filePath, string fileContent)
{
    var issues = new List<LintIssue>();
    var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

    for (int i = 0; i < lines.Length; i++)
    {
        var line = lines[i];
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

        if (HttpClientRegex.IsMatch(line))
        {
            issues.Add(new LintIssue(
                FilePath: filePath,
                RuleId: Code,
                Message: "Direct HttpClient instantiation detected (Risk of socket exhaustion).",
                Suggestion: "Avoid creating 'new HttpClient()' instances directly inside loops or within 'using' blocks. This practice leads to socket exhaustion as sockets remain in TIME_WAIT status. Use 'IHttpClientFactory' or a singleton HttpClient instance to preserve server resources.",
                LineNumber: i + 1,
                Severity: Severity
            ));
        }
    }
    return issues;
}

}