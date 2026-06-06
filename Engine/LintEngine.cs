namespace EcoLint.Engine;

using EcoLint.Models;
using EcoLint.Rules;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public class LintEngine
{
    private readonly List<IEcoRule> _rules;

    public LintEngine()
    {
        _rules = new List<IEcoRule>
        {
            new NestedLoopRule(),
            new StringConcatRule(),
            new ThreadBlockRule(),
            new LinqCountRule(),          // ECO004
            new HttpClientLeakRule(),     // ECO005
            new SpanOptimizationRule(),    // ECO006
            new LargeStructRule(),         // ECO007
            new CancellationTokenRule(),   // ECO008
            new FinalizerRule(),           // ECO009
            new LargeObjectAllocationRule()// ECO010
        };
    }

    public List<LintIssue> AnalyzeProject(string directoryPath)
    {
        var allIssues = new List<LintIssue>();

        if (!Directory.Exists(directoryPath))
        {
            Console.WriteLine($"Directory not found: {directoryPath}");
            return allIssues;
        }

        var sourceFiles = Directory.GetFiles(directoryPath, "*.cs", SearchOption.AllDirectories);

       foreach (var file in sourceFiles)
        {

            var pathParts = file.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
                                .Select(p => p.ToLower())
                                .ToList();
            if (pathParts.Contains("rules") || 
                pathParts.Contains("engine") || 
                pathParts.Contains("bin") || 
                pathParts.Contains("obj"))
            {
                continue;
            }

            try
            {
                var content = File.ReadAllText(file);
                foreach (var rule in _rules)
                {
                    var ruleIssues = rule.Check(file, content);
                    allIssues.AddRange(ruleIssues);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error analyzing file {file}: {ex.Message}");
            }
        }

        // Return issues sorted by file path and then line number
        return allIssues
            .OrderBy(i => i.FilePath)
            .ThenBy(i => i.LineNumber)
            .ToList();
    }
}
