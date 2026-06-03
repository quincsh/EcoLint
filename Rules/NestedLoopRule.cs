namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public class NestedLoopRule : IEcoRule
{
    public string Code => "ECO001";
    public string Description => "Nested loops detected which signal O(N^2) or worse complexity.";
    public string Severity => "High";

    private static readonly Regex LoopRegex = new Regex(@"^\s*(for|foreach|while)\s*\(", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        
        int braceDepth = 0;
        var loopDepths = new Stack<int>();

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            
            // Very basic brace depth tracking.
            // Doesn't perfectly handle comments/strings containing braces, but sufficient for beta.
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
                if (loopDepths.Count > 0)
                {
                    issues.Add(new LintIssue(
                        FilePath: filePath,
                        RuleId: Code,
                        Message: "Nested loop detected.",
                        Suggestion: "Optimize the algorithm to linear time O(N) using HashSets or Dictionaries to reduce prolonged CPU TDP load.",
                        LineNumber: i + 1,
                        Severity: Severity
                    ));
                }
                
                // Usually a loop is followed by a block, meaning its depth is the current brace depth
                // If it's a single line loop, this might be slightly inaccurate, but covers most cases
                loopDepths.Push(braceDepth);
            }
        }

        return issues;
    }
}
