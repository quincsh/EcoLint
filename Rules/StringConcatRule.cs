namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public class StringConcatRule : IEcoRule
{
    public string Code => "ECO002";
    public string Description => "String concatenation inside loop constructs.";
    public string Severity => "Medium";

    private static readonly Regex LoopRegex = new Regex(@"^\s*(for|foreach|while)\s*\(", RegexOptions.Compiled);
    private static readonly Regex ConcatRegex = new Regex(@"(\+\s*""|""\s*\+|\+=)", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        
        int braceDepth = 0;
        var loopDepths = new Stack<int>();

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            
            // Skip comments
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*"))
            {
                continue;
            }

            foreach (char c in line)
            {
                if (c == '{') braceDepth++;
                if (c == '}')
                {
                    braceDepth--;
                    if (loopDepths.Count > 0 && loopDepths.Peek() > braceDepth)
                    {
                        loopDepths.Pop();
                    }
                }
            }

            if (LoopRegex.IsMatch(line))
            {
                loopDepths.Push(braceDepth);
            }
            else if (loopDepths.Count > 0)
            {
                // We are inside a loop body
                if (ConcatRegex.IsMatch(line))
                {
                    issues.Add(new LintIssue(
                        FilePath: filePath,
                        RuleId: Code,
                        Message: "String concatenation detected inside a loop.",
                        Suggestion: "Switch to 'StringBuilder' for loop-based string manipulations to nullify unnecessary GC energy draw.",
                        LineNumber: i + 1,
                        Severity: Severity
                    ));
                }
            }
        }

        return issues;
    }
}
