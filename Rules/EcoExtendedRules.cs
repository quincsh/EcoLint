namespace EcoLint.Rules;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
// ---------- ECO007 ---------
public class LargeStructRule : IEcoRule
{
    public string Code => "ECO007";
    public string Description => "Large struct passed by value without 'in' or 'ref' modifier.";
    public string Severity => "Low";

    private static readonly Regex StructParamRegex = new Regex(@"\b(public|private|internal|protected)\s+.*\s+\w+\(([^)]*)\)", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

            if (StructParamRegex.IsMatch(line) && (line.Contains("Args") || line.Contains("Struct")) && !line.Contains("in ") && !line.Contains("ref "))
            {
                issues.Add(new LintIssue(
                    FilePath: filePath,
                    RuleId: Code,
                    Message: "Potential large struct passed by value without performance modifiers.",
                    Suggestion: "Use the 'in' modifier for large read-only structs to prevent redundant memory copying energy across execution scopes.",
                    LineNumber: i + 1,
                    Severity: Severity
                ));
            }
        }
        return issues;
    }
}
// ---------- ECO008 ---------
public class CancellationTokenRule : IEcoRule
{
    public string Code => "ECO008";
    public string Description => "Asynchronous loop or long-running operation missing CancellationToken.";
    public string Severity => "High";

    private static readonly Regex AsyncLoopRegex = new Regex(@"^\s*while\s*\(\s*(true|.*Async.*)\s*\)", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (AsyncLoopRegex.IsMatch(line))
            {
                bool tokenMonitored = false;
                for (int j = i + 1; j < Math.Min(i + 11, lines.Length); j++)
                {
                    if (lines[j].Contains("CancellationToken") || lines[j].Contains("ThrowIfCancellationRequested"))
                    {
                        tokenMonitored = true;
                        break;
                    }
                }

                if (!tokenMonitored)
                {
                    issues.Add(new LintIssue(
                        FilePath: filePath,
                        RuleId: Code,
                        Message: "Long-running asynchronous loop missing cancellation surveillance.",
                        Suggestion: "Pass and monitor a 'CancellationToken' inside loops to abruptly kill ghost cloud computations when an operation is cancelled by the orchestrator.",
                        LineNumber: i + 1,
                        Severity: Severity
                    ));
                }
            }
        }
        return issues;
    }
}
// ECO009
public class FinalizerRule : IEcoRule
{
    public string Code => "ECO009";
    public string Description => "Class destructor (Finalizer) implementation detected.";
    public string Severity => "Medium";

    private static readonly Regex FinalizerRegex = new Regex(@"^\s*~\s*\w+\s*\(\s*\)", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

            if (FinalizerRegex.IsMatch(line))
            {
                issues.Add(new LintIssue(
                    FilePath: filePath,
                    RuleId: Code,
                    Message: "Class destructor detected. This forces objects into longer GC residency.",
                    Suggestion: "Avoid finalizers entirely. They delay resource garbage collection to Gen 1/2, forcing longer grid residency power. Implement 'IDisposable' for unmanaged disposal instead.",
                    LineNumber: i + 1,
                    Severity: Severity
                ));
            }
        }
        return issues;
    }
}
// ECO010
public class LargeObjectAllocationRule : IEcoRule
{
    public string Code => "ECO010";
    public string Description => "Potential Large Object Heap (LOH) grid exhaustion risk via heavy array instantiation.";
    public string Severity => "High";

    private static readonly Regex LohRegex = new Regex(@"new\s+(byte|char|int)\s*\[\s*(\d{5,}|.+)\s*\]", RegexOptions.Compiled);

    public List<LintIssue> Check(string filePath, string fileContent)
    {
        var issues = new List<LintIssue>();
        var lines = fileContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*")) continue;

            if (LohRegex.IsMatch(line) && !line.Contains("ArrayPool"))
            {
                issues.Add(new LintIssue(
                    FilePath: filePath,
                    RuleId: Code,
                    Message: "Direct heavy array allocation detected (Potential LOH Shock).",
                    Suggestion: "Utilize 'ArrayPool<T>.Shared' to rent and return large execution buffers, completely bypassing destructive Full Gen 2 GC pauses.",
                    LineNumber: i + 1,
                    Severity: Severity
                ));
            }
        }
        return issues;
    }
}