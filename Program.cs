namespace EcoLint;

using EcoLint.Engine;
using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

class Program
{
    static void Main(string[] args)
    {
        Console.WriteLine("========================================");
        Console.WriteLine("  EcoLint v1.0.0-Beta - Carbon Leaks    ");
        Console.WriteLine("========================================");
        Console.WriteLine();

        string targetDirectory = args.Length > 0 ? args[0] : AppContext.BaseDirectory;
        Console.WriteLine($"Scanning directory: {targetDirectory}");
        Console.WriteLine();

        var engine = new LintEngine();
        var issues = engine.AnalyzeProject(targetDirectory);

        if (issues.Count == 0)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("✔ EcoLint: Clean green architecture! No carbon leaks found.");
            Console.ResetColor();
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("⚠ EcoLint Found Potential Carbon Leaks:");
            Console.WriteLine("----------------------------------------");
            Console.ResetColor();

            foreach (var issue in issues)
            {
                var severityColor = issue.Severity.Equals("High", StringComparison.OrdinalIgnoreCase) 
                    ? ConsoleColor.Red 
                    : ConsoleColor.DarkYellow;

                Console.ForegroundColor = ConsoleColor.White;
                Console.Write($"{issue.FilePath}");
                Console.ForegroundColor = ConsoleColor.Gray;
                Console.Write($" (Line {issue.LineNumber}) ");
                
                Console.ForegroundColor = severityColor;
                Console.Write($"[{issue.RuleId} - {issue.Severity}]");
                Console.ResetColor();
                
                Console.WriteLine();
                
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.WriteLine($"  Issue:      {issue.Message}");
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"  Suggestion: {issue.Suggestion}");
                Console.ResetColor();
                Console.WriteLine();
            }

            Console.WriteLine($"Total issues found: {issues.Count}");
        }

        // Export to JSON
        try
        {
            var exportPath = Path.Combine(Directory.GetCurrentDirectory(), "ecolint-report.json");
            var options = new JsonSerializerOptions 
            { 
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            var jsonString = JsonSerializer.Serialize(issues, options);
            File.WriteAllText(exportPath, jsonString);
            
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine($"Report exported to: {exportPath}");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Failed to export report: {ex.Message}");
            Console.ResetColor();
        }
    }
}
