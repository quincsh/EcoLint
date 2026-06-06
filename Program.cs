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
        Console.WriteLine("   EcoLint v1.0.0-Beta — Carbon Leak Scan   ");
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

        Console.WriteLine();

        // ── Export JSON report (backward-compatible flat array) ──────────────
        try
        {
            var jsonPath = Path.Combine(Directory.GetCurrentDirectory(), "ecolint-report.json");
            var jsonOptions = new JsonSerializerOptions
            {
                WriteIndented        = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(issues, jsonOptions));

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine($"JSON  report → {jsonPath}");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Failed to export JSON report: {ex.Message}");
            Console.ResetColor();
        }

        // ── Export HTML sustainability dashboard (always-on) ─────────────────
        try
        {
            var htmlPath = HtmlReportGenerator.Generate(issues, targetDirectory);

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"HTML  report → {htmlPath}");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Failed to export HTML dashboard: {ex.Message}");
            Console.ResetColor();
        }

        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine("Open ecolint-report.html in a browser to view the Sustainability Dashboard.");
        Console.ResetColor();
    }
}
