namespace EcoLint.Rules;

using EcoLint.Models;
using System.Collections.Generic;

public interface IEcoRule
{
    string Code { get; }
    string Description { get; }
    string Severity { get; }
    List<LintIssue> Check(string filePath, string fileContent);
}
