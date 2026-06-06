namespace EcoLint.Engine;

using EcoLint.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

/// <summary>
/// Computes all telemetry metrics from the raw issue list, assembles the
/// ReportEnvelope, and generates the self-contained HTML sustainability dashboard.
/// Zero external dependencies — the entire dashboard is emitted as a single .html file.
/// </summary>
public static class HtmlReportGenerator
{
    // ─── Constants ────────────────────────────────────────────────────────────

    private const string Version = "1.0.0-Beta";

    // Severity penalty weights (Section 2.1.1 of the architectural blueprint)
    private const double WeightHigh   = 3.0;
    private const double WeightMedium = 2.0;
    private const double WeightLow    = 1.0;

    // TDP penalty in milliwatts per issue trigger (Section 3.1 of blueprint)
    private static readonly Dictionary<string, double> TdpPenaltyMap = new()
    {
        ["ECO001"] = 45.0,  // O(N²) nested loop — quadratic core cycling
        ["ECO002"] = 12.0,  // String concat — Gen 0/1 GC CPU interrupts
        ["ECO003"] = 38.0,  // Thread blocking — idle-hot core starvation
        ["ECO004"] =  8.0,  // LINQ Count — unnecessary enumeration
        ["ECO005"] = 22.0,  // HttpClient leak — kernel socket management
        ["ECO006"] = 10.0,  // Heap iteration — memory allocator overhead
        ["ECO007"] =  5.0,  // Large struct — stack frame copy energy
        ["ECO008"] = 50.0,  // Ghost async loop — indefinite core consumption
        ["ECO009"] = 15.0,  // Finalizer — finalization queue CPU cost
        ["ECO010"] = 30.0,  // LOH alloc — Gen 2 full compaction CPU spikes
    };

    // Memory impact factor per rule (Section 3.2 of blueprint)
    private static readonly Dictionary<string, int> MemoryImpactMap = new()
    {
        ["ECO002"] = 15,
        ["ECO006"] = 12,
        ["ECO009"] = 25,
        ["ECO010"] = 35,
        ["ECO007"] =  8,
    };

    // Grid carbon constants (Section 3.3 of blueprint)
    private const double GridCarbonIntensityGco2PerKwh = 475.0;   // IEA 2024 global avg
    private const double PUE                            = 1.58;    // industry average
    private const double ExecutionMultiplier            = 1_000.0; // loops/hour
    private const double LoopDurationMs                = 10.0;    // avg request time
    private const double SmartphoneChargeGco2Eq        = 8.22;    // gCO2eq per charge

    // ─── Public Entry Point ───────────────────────────────────────────────────

    /// <summary>
    /// Generates ecolint-report.html in the current working directory.
    /// Returns the absolute path of the generated file.
    /// </summary>
    public static string Generate(List<LintIssue> issues, string targetDirectory)
    {
        // 1. Count LOC and files in the target directory
        var (totalFiles, totalLoc, locPerFile) = CountLoc(targetDirectory);

        // 2. Compute all metrics
        var summary    = ComputeSummary(issues, totalLoc, totalFiles);
        var telemetry  = ComputeTelemetry(issues);
        var hotspots   = ComputeHotspots(issues, locPerFile);
        var metadata   = new ReportMetadata(
            EcoLintVersion:    Version,
            ScanTimestamp:     DateTime.Now.ToString("o"),
            TargetPath:        Path.GetFullPath(targetDirectory),
            TotalFiles:        totalFiles,
            TotalLinesOfCode:  totalLoc
        );

        var envelope = new ReportEnvelope(metadata, summary, telemetry, hotspots, issues);

        // 3. Serialize envelope to JSON
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented        = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        var reportDataJson = JsonSerializer.Serialize(envelope, jsonOptions);

        // 4. Inject into HTML template and write to disk
        var html     = BuildHtml(reportDataJson);
        var outPath  = Path.Combine(Directory.GetCurrentDirectory(), "ecolint-report.html");
        File.WriteAllText(outPath, html, Encoding.UTF8);

        return outPath;
    }

    // ─── Metric Computation ───────────────────────────────────────────────────

    private static (int files, int totalLoc, Dictionary<string, int> locPerFile) CountLoc(string directory)
    {
        var locPerFile = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(directory))
            return (0, 0, locPerFile);

        var csFiles = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories);
        foreach (var file in csFiles)
        {
            var parts = file
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                       StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.ToLowerInvariant())
                .ToList();

            if (parts.Contains("rules") || parts.Contains("engine") ||
                parts.Contains("bin")   || parts.Contains("obj"))
                continue;

            try
            {
                var lines = File.ReadAllLines(file).Length;
                locPerFile[file] = lines;
            }
            catch { /* skip unreadable files */ }
        }

        return (locPerFile.Count, locPerFile.Values.Sum(), locPerFile);
    }

    private static ScanSummary ComputeSummary(List<LintIssue> issues, int totalLoc, int fileCount)
    {
        int high   = issues.Count(i => i.Severity.Equals("High",   StringComparison.OrdinalIgnoreCase));
        int medium = issues.Count(i => i.Severity.Equals("Medium", StringComparison.OrdinalIgnoreCase));
        int low    = issues.Count(i => i.Severity.Equals("Low",    StringComparison.OrdinalIgnoreCase));

        // GCQI formula (Section 2.1 of blueprint)
        double penaltyPoints       = (high * WeightHigh) + (medium * WeightMedium) + (low * WeightLow);
        double normalizationFactor = Math.Max(1.0, totalLoc / 100.0) + (fileCount * 0.5);
        double weightedPenalty     = (penaltyPoints / normalizationFactor) * 100.0;
        double gcqiScore           = Math.Max(0.0, Math.Round(100.0 - weightedPenalty, 1));

        string grade = gcqiScore >= 95 ? "A+" :
                       gcqiScore >= 80 ? "A"  :
                       gcqiScore >= 60 ? "B"  :
                       gcqiScore >= 40 ? "C"  : "F";

        return new ScanSummary(issues.Count, high, medium, low, gcqiScore, grade);
    }

    private static TelemetryMetrics ComputeTelemetry(List<LintIssue> issues)
    {
        // CPU TDP Strain — Section 3.1
        double tdpMw = issues.Sum(i =>
            TdpPenaltyMap.TryGetValue(i.RuleId, out var penalty) ? penalty : 0.0);
        double loopDurationH   = LoopDurationMs / 3_600_000.0;
        double tdpStrainMWh     = Math.Round(
            (tdpMw * ExecutionMultiplier * loopDurationH / 1000.0) * 1000.0, 4);

        // Memory Allocation Strain Index — Section 3.2
        int rawMasi = issues.Sum(i =>
            MemoryImpactMap.TryGetValue(i.RuleId, out var impact) ? impact : 0);
        int masi = Math.Min(100, rawMasi);

        // EcoDebt — Section 3.3
        double wastedEnergyKwh = (tdpStrainMWh / 1000.0) * 1_000_000.0 * loopDurationH / 1000.0;
        double grossEnergyKwh  = wastedEnergyKwh * PUE;
        double ecoDebt         = Math.Round(grossEnergyKwh * GridCarbonIntensityGco2PerKwh, 4);
        double phoneCharges    = Math.Round(ecoDebt / SmartphoneChargeGco2Eq, 2);

        return new TelemetryMetrics(tdpStrainMWh, masi, ecoDebt, phoneCharges);
    }

    private static List<CarbonHotspot> ComputeHotspots(
        List<LintIssue> issues,
        Dictionary<string, int> locPerFile)
    {
        // Group issues by normalized file path, compute per-file score (Section 4.2)
        var groups = issues
            .GroupBy(i => i.FilePath, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                int h = g.Count(i => i.Severity.Equals("High",   StringComparison.OrdinalIgnoreCase));
                int m = g.Count(i => i.Severity.Equals("Medium", StringComparison.OrdinalIgnoreCase));
                int l = g.Count(i => i.Severity.Equals("Low",    StringComparison.OrdinalIgnoreCase));

                double penalty  = (h * WeightHigh) + (m * WeightMedium) + (l * WeightLow);

                // Attempt to match the issue file path against absolute LOC keys
                int loc = locPerFile
                    .FirstOrDefault(kv =>
                        kv.Key.EndsWith(g.Key.Replace('\\', Path.DirectorySeparatorChar),
                                        StringComparison.OrdinalIgnoreCase))
                    .Value;
                if (loc == 0) loc = 1; // guard

                double score = Math.Round(penalty / Math.Max(1.0, loc / 100.0), 2);

                string topRule = g
                    .GroupBy(i => i.RuleId)
                    .OrderByDescending(rg => rg.Count())
                    .First().Key;

                return new { FilePath = g.Key, Score = score, LOC = loc, H = h, M = m, L = l, TopRule = topRule };
            })
            .OrderByDescending(x => x.Score)
            .Take(3)
            .ToList();

        return groups
            .Select((x, idx) => new CarbonHotspot(
                Rank:          idx + 1,
                FilePath:      x.FilePath,
                CarbonScore:   x.Score,
                LinesOfCode:   x.LOC,
                HighCount:     x.H,
                MediumCount:   x.M,
                LowCount:      x.L,
                TopRuleId:     x.TopRule))
            .ToList();
    }

    // ─── HTML Template ────────────────────────────────────────────────────────

    private static string BuildHtml(string reportDataJson) =>
        GetHtmlTemplate().Replace("__REPORT_DATA__", reportDataJson);

    private static string GetHtmlTemplate() => """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<meta name="description" content="EcoLint v1.0.0-Beta — Green Software Static Analysis Dashboard. Detect carbon leaks and energy inefficiencies in .NET source code.">
<meta name="robots" content="noindex, nofollow">
<title>EcoLint v1.0.0-Beta — Sustainability Dashboard</title>
<style>
/* ═══════════════════════════════════════════════════════
   ECOLINT v1.0.0-Beta — ENTERPRISE DESIGN SYSTEM
   System font stack · Zero external dependencies
   ═══════════════════════════════════════════════════════ */

/* ─── CSS Custom Properties (Design Tokens) ─── */
:root {
  /* Backgrounds */
  --bg-primary:          #09090b;
  --bg-surface:          #111113;
  --bg-surface-elevated: #1a1a1f;
  --bg-surface-inset:    #0c0c0e;

  /* Borders */
  --border-default: #27272a;
  --border-subtle:  #1e1e21;

  /* Typography */
  --text-primary:   #fafafa;
  --text-secondary: #a1a1aa;
  --text-tertiary:  #71717a;
  --text-muted:     #52525b;

  /* Severity Semantic Colors */
  --sev-high-fg:    #ef4444;
  --sev-high-bg:    rgba(239,68,68,0.08);
  --sev-high-badge: rgba(239,68,68,0.15);
  --sev-med-fg:     #f59e0b;
  --sev-med-bg:     rgba(245,158,11,0.08);
  --sev-med-badge:  rgba(245,158,11,0.15);
  --sev-low-fg:     #3b82f6;
  --sev-low-bg:     rgba(59,130,246,0.08);
  --sev-low-badge:  rgba(59,130,246,0.15);
  --sev-clean-fg:   #10b981;
  --sev-clean-bg:   rgba(16,185,129,0.08);
  --sev-clean-badge:rgba(16,185,129,0.15);

  /* Typography */
  --font-sans: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif;
  --font-mono: Consolas, 'Courier New', monospace;

  /* Spacing */
  --space-1:  4px;
  --space-2:  8px;
  --space-3:  12px;
  --space-4:  16px;
  --space-6:  24px;
  --space-8:  32px;
  --space-12: 48px;

  /* Radii */
  --radius-sm: 4px;
  --radius-md: 6px;

  /* Transitions */
  --t-fast:   120ms ease;
  --t-normal: 200ms ease;
  --t-slow:   250ms ease;
}

/* ─── Reset & Base ─── */
*, *::before, *::after { box-sizing: border-box; margin: 0; padding: 0; }

html { scroll-behavior: smooth; }

body {
  font-family: var(--font-sans);
  font-size: 13px;
  line-height: 1.5;
  background: var(--bg-primary);
  color: var(--text-secondary);
  min-height: 100vh;
  -webkit-font-smoothing: antialiased;
}

/* ─── Layout ─── */
.container {
  max-width: 1280px;
  margin: 0 auto;
  padding: 0 var(--space-6);
}

/* ─── Header ─── */
.site-header {
  border-bottom: 1px solid var(--border-default);
  background: var(--bg-surface);
  position: sticky;
  top: 0;
  z-index: 100;
}
.header-inner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: var(--space-4) 0;
  gap: var(--space-4);
  flex-wrap: wrap;
}
.logo {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}
.logo-icon {
  width: 28px; height: 28px;
  color: var(--sev-clean-fg);
  flex-shrink: 0;
}
.logo-wordmark {
  font-size: 18px;
  font-weight: 700;
  color: var(--text-primary);
  letter-spacing: -0.01em;
}
.logo-version {
  font-size: 11px;
  font-weight: 600;
  color: var(--sev-clean-fg);
  background: var(--sev-clean-bg);
  border: 1px solid rgba(16,185,129,0.25);
  border-radius: var(--radius-sm);
  padding: 2px 7px;
  letter-spacing: 0.03em;
  text-transform: uppercase;
}
.header-meta {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-4);
  align-items: center;
}
.meta-item {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
}
.meta-label {
  font-size: 10px;
  font-weight: 600;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.06em;
}
.meta-value {
  font-size: 12px;
  color: var(--text-secondary);
  font-family: var(--font-mono);
}
.meta-divider {
  width: 1px;
  height: 28px;
  background: var(--border-default);
}

/* ─── Main Content ─── */
main { padding: var(--space-8) 0 var(--space-12); }

/* ─── Section ─── */
.section { margin-bottom: var(--space-12); }
.section-header {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  margin-bottom: var(--space-6);
  padding-bottom: var(--space-4);
  border-bottom: 1px solid var(--border-subtle);
}
.section-title {
  font-size: 15px;
  font-weight: 600;
  color: var(--text-primary);
  letter-spacing: -0.01em;
}
.section-subtitle {
  font-size: 12px;
  color: var(--text-tertiary);
  margin-left: auto;
}
.section-icon {
  width: 16px; height: 16px;
  color: var(--text-muted);
  flex-shrink: 0;
}

/* ─── Card ─── */
.card {
  background: var(--bg-surface);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  padding: var(--space-6);
  transition: background-color var(--t-fast);
}
.card:hover { background: var(--bg-surface-elevated); }
.card-title {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.06em;
  margin-bottom: var(--space-3);
}

/* ─── Summary Strip ─── */
.summary-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: var(--space-4);
}
.metric-card {
  background: var(--bg-surface);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  padding: var(--space-6);
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  transition: background-color var(--t-fast), border-color var(--t-fast);
}
.metric-card:hover { background: var(--bg-surface-elevated); }
.metric-card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.metric-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.06em;
}
.metric-icon {
  width: 18px; height: 18px;
  color: var(--text-muted);
}
.metric-value {
  font-size: 38px;
  font-weight: 700;
  color: var(--text-primary);
  letter-spacing: -0.03em;
  line-height: 1.0;
}
.metric-value.color-high   { color: var(--sev-high-fg); }
.metric-value.color-med    { color: var(--sev-med-fg); }
.metric-value.color-clean  { color: var(--sev-clean-fg); }
.metric-sub {
  font-size: 11px;
  color: var(--text-tertiary);
  margin-top: 2px;
}

/* ─── GCQI Widget ─── */
.gcqi-card {
  background: var(--bg-surface);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  padding: var(--space-6);
  display: flex;
  align-items: center;
  gap: var(--space-6);
  transition: background-color var(--t-fast);
}
.gcqi-card:hover { background: var(--bg-surface-elevated); }
.gcqi-ring-wrap {
  flex-shrink: 0;
  position: relative;
  width: 120px; height: 120px;
}
.gcqi-svg { width: 120px; height: 120px; transform: rotate(-90deg); }
.gcqi-track {
  fill: none;
  stroke: var(--border-default);
  stroke-width: 9;
}
.gcqi-arc {
  fill: none;
  stroke-width: 9;
  stroke-linecap: butt;
  transition: stroke-dashoffset 800ms cubic-bezier(0.4, 0, 0.2, 1);
}
.gcqi-center {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 2px;
}
.gcqi-score-num {
  font-size: 28px;
  font-weight: 700;
  color: var(--text-primary);
  letter-spacing: -0.03em;
  line-height: 1.0;
}
.gcqi-grade-badge {
  font-size: 10px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 3px;
  text-transform: uppercase;
  letter-spacing: 0.04em;
}
.gcqi-info { flex: 1; min-width: 0; }
.gcqi-title {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.06em;
  margin-bottom: var(--space-2);
}
.gcqi-headline {
  font-size: 18px;
  font-weight: 600;
  color: var(--text-primary);
  letter-spacing: -0.01em;
  margin-bottom: var(--space-2);
}
.gcqi-desc {
  font-size: 12px;
  color: var(--text-tertiary);
  line-height: 1.5;
}
.gcqi-formula {
  margin-top: var(--space-3);
  font-size: 11px;
  color: var(--text-muted);
  font-family: var(--font-mono);
}

/* ─── Telemetry Row ─── */
.telemetry-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
  gap: var(--space-4);
}

/* MASI gauge bar */
.masi-bar-container {
  margin-top: var(--space-4);
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}
.masi-track {
  position: relative;
  height: 8px;
  background: var(--border-default);
  border-radius: 2px;
  overflow: hidden;
}
.masi-segments {
  display: flex;
  height: 100%;
  width: 100%;
  position: absolute;
  inset: 0;
}
.masi-seg {
  height: 100%;
  opacity: 0.25;
}
.masi-seg-1 { background: var(--sev-clean-fg); }
.masi-seg-2 { background: var(--sev-med-fg); }
.masi-seg-3 { background: #f97316; }
.masi-seg-4 { background: var(--sev-high-fg); }
.masi-fill {
  position: absolute;
  inset: 0;
  height: 100%;
  border-radius: 2px;
  transition: width 700ms cubic-bezier(0.4,0,0.2,1);
}
.masi-labels {
  display: flex;
  justify-content: space-between;
  font-size: 10px;
  color: var(--text-muted);
  letter-spacing: 0.03em;
}
.masi-value-row {
  display: flex;
  align-items: baseline;
  gap: var(--space-2);
  margin-bottom: var(--space-2);
}
.masi-value {
  font-size: 32px;
  font-weight: 700;
  color: var(--text-primary);
  letter-spacing: -0.03em;
  line-height: 1.0;
}
.masi-unit {
  font-size: 12px;
  color: var(--text-tertiary);
}
.masi-sub-row {
  display: flex;
  gap: var(--space-4);
  margin-top: var(--space-3);
}
.masi-sub-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
}
.masi-sub-label { font-size: 10px; color: var(--text-muted); text-transform: uppercase; letter-spacing: 0.05em; }
.masi-sub-val   { font-size: 13px; font-weight: 600; color: var(--text-secondary); }

/* Severity Distribution */
.sev-dist-bar {
  display: flex;
  height: 20px;
  border-radius: var(--radius-sm);
  overflow: hidden;
  margin: var(--space-4) 0 var(--space-3);
  background: var(--border-default);
}
.sev-dist-seg {
  height: 100%;
  transition: width 600ms cubic-bezier(0.4,0,0.2,1);
}
.sev-dist-legend {
  display: flex;
  gap: var(--space-4);
  flex-wrap: wrap;
}
.legend-item {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  font-size: 12px;
  color: var(--text-secondary);
}
.legend-dot {
  width: 8px; height: 8px;
  border-radius: 2px;
  flex-shrink: 0;
}

/* ─── Hotspots ─── */
.hotspots-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
  gap: var(--space-4);
}
.hotspot-card {
  background: var(--bg-surface);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  padding: var(--space-6);
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  transition: background-color var(--t-fast), border-color var(--t-fast);
  position: relative;
}
.hotspot-card:hover { background: var(--bg-surface-elevated); }
.hotspot-card.rank-1 { border-top: 2px solid var(--sev-high-fg); }
.hotspot-card.rank-2 { border-top: 2px solid var(--sev-med-fg); }
.hotspot-card.rank-3 { border-top: 2px solid var(--sev-low-fg); }
.hotspot-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-3);
}
.hotspot-rank-badge {
  width: 24px; height: 24px;
  border-radius: 50%;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 11px;
  font-weight: 700;
  flex-shrink: 0;
}
.rank-1 .hotspot-rank-badge { background: var(--sev-high-badge); color: var(--sev-high-fg); }
.rank-2 .hotspot-rank-badge { background: var(--sev-med-badge);  color: var(--sev-med-fg); }
.rank-3 .hotspot-rank-badge { background: var(--sev-low-badge);  color: var(--sev-low-fg); }
.hotspot-score {
  font-size: 22px;
  font-weight: 700;
  letter-spacing: -0.02em;
  line-height: 1.0;
}
.rank-1 .hotspot-score { color: var(--sev-high-fg); }
.rank-2 .hotspot-score { color: var(--sev-med-fg); }
.rank-3 .hotspot-score { color: var(--sev-low-fg); }
.hotspot-path {
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-primary);
  word-break: break-all;
  line-height: 1.5;
}
.hotspot-bars { display: flex; flex-direction: column; gap: 6px; }
.hotspot-bar-row {
  display: flex;
  align-items: center;
  gap: var(--space-2);
}
.hotspot-bar-label {
  font-size: 10px;
  font-weight: 600;
  width: 36px;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.04em;
}
.hotspot-bar-track {
  flex: 1;
  height: 4px;
  background: var(--border-default);
  border-radius: 2px;
  overflow: hidden;
}
.hotspot-bar-fill { height: 100%; border-radius: 2px; }
.hotspot-bar-count {
  font-size: 11px;
  font-weight: 600;
  width: 20px;
  text-align: right;
}
.hotspot-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-top: var(--space-3);
  border-top: 1px solid var(--border-subtle);
}
.hotspot-footer-label {
  font-size: 10px;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.05em;
}
.hotspot-loc {
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-tertiary);
}
.no-hotspots {
  grid-column: 1 / -1;
  padding: var(--space-8);
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
  border: 1px dashed var(--border-default);
  border-radius: var(--radius-md);
}
.no-hotspots-icon {
  font-size: 32px;
  margin-bottom: var(--space-3);
  display: block;
}

/* ─── Issues Table ─── */
.table-controls {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  margin-bottom: var(--space-4);
  flex-wrap: wrap;
}
.search-wrap {
  position: relative;
  flex: 1;
  min-width: 200px;
}
.search-icon {
  position: absolute;
  left: 10px;
  top: 50%;
  transform: translateY(-50%);
  width: 14px; height: 14px;
  color: var(--text-muted);
  pointer-events: none;
}
.search-input {
  width: 100%;
  background: var(--bg-surface);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  color: var(--text-primary);
  font-family: var(--font-sans);
  font-size: 13px;
  padding: 8px 12px 8px 34px;
  outline: none;
  transition: border-color var(--t-fast);
}
.search-input:focus { border-color: var(--text-muted); }
.search-input::placeholder { color: var(--text-muted); }
.filter-tabs {
  display: flex;
  gap: 2px;
  background: var(--bg-surface);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  padding: 3px;
}
.filter-tab {
  background: transparent;
  border: none;
  border-radius: 4px;
  color: var(--text-secondary);
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 500;
  padding: 5px 12px;
  cursor: pointer;
  transition: background-color var(--t-fast), color var(--t-fast);
  white-space: nowrap;
}
.filter-tab:hover { background: var(--bg-surface-elevated); color: var(--text-primary); }
.filter-tab.active {
  background: var(--bg-surface-elevated);
  color: var(--text-primary);
  font-weight: 600;
}
.filter-tab.active[data-sev="High"]   { color: var(--sev-high-fg); }
.filter-tab.active[data-sev="Medium"] { color: var(--sev-med-fg); }
.filter-tab.active[data-sev="Low"]    { color: var(--sev-low-fg); }
.results-count {
  font-size: 12px;
  color: var(--text-muted);
  white-space: nowrap;
}
.issues-table-wrap {
  border: 1px solid var(--border-default);
  border-radius: var(--radius-md);
  overflow: hidden;
}
.issues-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}
.issues-table thead th {
  background: var(--bg-surface);
  color: var(--text-muted);
  font-weight: 600;
  font-size: 10px;
  text-transform: uppercase;
  letter-spacing: 0.06em;
  padding: 10px 14px;
  text-align: left;
  border-bottom: 1px solid var(--border-default);
  white-space: nowrap;
  user-select: none;
}
.issues-table tbody tr.issue-row {
  cursor: pointer;
  transition: background-color var(--t-fast);
  border-bottom: 1px solid var(--border-subtle);
}
.issues-table tbody tr.issue-row:hover {
  background: var(--bg-surface-elevated);
}
.issues-table tbody tr.issue-row.expanded {
  background: var(--bg-surface-elevated);
}
.issues-table tbody tr.issue-row:last-child {
  border-bottom: none;
}
.issues-table td {
  padding: 10px 14px;
  vertical-align: middle;
}
td.td-file {
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-primary);
  max-width: 320px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
td.td-line {
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-tertiary);
  white-space: nowrap;
}
td.td-rule {
  white-space: nowrap;
}
td.td-message {
  color: var(--text-secondary);
  max-width: 360px;
}
td.td-expand {
  width: 28px;
  text-align: center;
  color: var(--text-muted);
}
.expand-icon {
  width: 14px; height: 14px;
  transition: transform var(--t-normal);
  display: inline-block;
}
.expanded .expand-icon { transform: rotate(180deg); }
.rule-badge {
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 600;
  padding: 2px 6px;
  border-radius: 3px;
  letter-spacing: 0.02em;
  display: inline-block;
}
.sev-badge {
  font-size: 10px;
  font-weight: 700;
  padding: 2px 8px;
  border-radius: 3px;
  text-transform: uppercase;
  letter-spacing: 0.05em;
  display: inline-block;
}
.sev-High   { background: var(--sev-high-badge);  color: var(--sev-high-fg); }
.sev-Medium { background: var(--sev-med-badge);   color: var(--sev-med-fg); }
.sev-Low    { background: var(--sev-low-badge);   color: var(--sev-low-fg); }
.rule-badge.sev-High   { background: var(--sev-high-badge);  color: var(--sev-high-fg); }
.rule-badge.sev-Medium { background: var(--sev-med-badge);   color: var(--sev-med-fg); }
.rule-badge.sev-Low    { background: var(--sev-low-badge);   color: var(--sev-low-fg); }

/* ─── Remediation Card (expanded row) ─── */
.remediation-row td {
  padding: 0;
  border-bottom: 1px solid var(--border-default);
}
.remediation-card {
  overflow: hidden;
  max-height: 0;
  transition: max-height var(--t-slow) ease;
}
.remediation-card.open { max-height: 600px; }
.remediation-inner {
  padding: var(--space-6);
  background: var(--bg-surface-inset);
  border-top: 1px solid var(--border-subtle);
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.rem-header {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.rem-desc {
  font-size: 13px;
  color: var(--text-secondary);
  line-height: 1.55;
}
.rem-code-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: var(--space-4);
}
@media (max-width: 680px) { .rem-code-grid { grid-template-columns: 1fr; } }
.rem-code-panel {
  border-radius: var(--radius-sm);
  overflow: hidden;
  border: 1px solid var(--border-default);
}
.rem-code-header {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  padding: 8px 12px;
  font-size: 11px;
  font-weight: 600;
  border-bottom: 1px solid var(--border-default);
}
.rem-code-header.leak  { background: var(--sev-high-bg);  color: var(--sev-high-fg); border-top: 2px solid var(--sev-high-fg); }
.rem-code-header.fix   { background: var(--sev-clean-bg); color: var(--sev-clean-fg); border-top: 2px solid var(--sev-clean-fg); }
.rem-code-body {
  background: var(--bg-surface-inset);
  padding: var(--space-4);
  font-family: var(--font-mono);
  font-size: 11.5px;
  line-height: 1.65;
  color: var(--text-secondary);
  white-space: pre;
  overflow-x: auto;
  min-height: 80px;
}
.rem-telemetry {
  display: flex;
  gap: var(--space-6);
  flex-wrap: wrap;
  padding: var(--space-3) var(--space-4);
  background: var(--bg-surface);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  font-size: 12px;
}
.rem-tel-item { display: flex; flex-direction: column; gap: 2px; }
.rem-tel-label { font-size: 10px; color: var(--text-muted); text-transform: uppercase; letter-spacing: 0.05em; }
.rem-tel-val   { font-weight: 600; color: var(--text-secondary); font-family: var(--font-mono); font-size: 12px; }

/* ─── No Issues State ─── */
.no-issues {
  padding: var(--space-12);
  text-align: center;
  color: var(--text-muted);
  font-size: 14px;
}
.no-issues-icon {
  width: 48px; height: 48px;
  color: var(--sev-clean-fg);
  margin: 0 auto var(--space-4);
}

/* ─── Footer ─── */
.site-footer {
  border-top: 1px solid var(--border-default);
  background: var(--bg-surface);
  padding: var(--space-6) 0;
}
.footer-inner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: var(--space-4);
}
.footer-left {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}
.footer-logo {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
}
.footer-right {
  font-size: 11px;
  color: var(--text-muted);
  font-family: var(--font-mono);
}

/* ─── Scrollbar ─── */
::-webkit-scrollbar { width: 6px; height: 6px; }
::-webkit-scrollbar-track { background: var(--bg-primary); }
::-webkit-scrollbar-thumb { background: var(--border-default); border-radius: 3px; }
::-webkit-scrollbar-thumb:hover { background: var(--text-muted); }

/* ─── Utility ─── */
.hidden { display: none !important; }
.text-high   { color: var(--sev-high-fg); }
.text-med    { color: var(--sev-med-fg); }
.text-low    { color: var(--sev-low-fg); }
.text-clean  { color: var(--sev-clean-fg); }
</style>
</head>
<body>

<!-- ═══════════════════════════════════════════════ HEADER -->
<header class="site-header">
  <div class="container">
    <div class="header-inner">
      <div class="logo">
        <svg class="logo-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
          <path d="M12 22s8-5 8-12a8 8 0 0 0-16 0c0 7 8 12 8 12z"/>
          <path d="M12 8v4l3 3"/>
        </svg>
        <span class="logo-wordmark">EcoLint</span>
        <span class="logo-version">v1.0.0</span>
      </div>
      <div class="header-meta" id="header-meta">
        <!-- Populated by JS -->
      </div>
    </div>
  </div>
</header>

<!-- ═══════════════════════════════════════════════ MAIN -->
<main>
  <div class="container">

    <!-- ── Section 1: Summary Strip ── -->
    <section class="section" id="section-summary" aria-labelledby="summary-heading">
      <div class="section-header">
        <svg class="section-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="3" width="7" height="7"/><rect x="14" y="3" width="7" height="7"/><rect x="3" y="14" width="7" height="7"/><rect x="14" y="14" width="7" height="7"/></svg>
        <h2 class="section-title" id="summary-heading">Carbon Health Summary</h2>
        <span class="section-subtitle" id="scan-ts"></span>
      </div>
      <div class="summary-grid" id="summary-grid">
        <!-- Populated by JS -->
      </div>
    </section>

    <!-- ── Section 2: Telemetry ── -->
    <section class="section" id="section-telemetry" aria-labelledby="telemetry-heading">
      <div class="section-header">
        <svg class="section-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M22 12h-4l-3 9L9 3l-3 9H2"/></svg>
        <h2 class="section-title" id="telemetry-heading">Telemetry Simulation</h2>
        <span class="section-subtitle">Estimated · Non-runtime extrapolation</span>
      </div>
      <div class="telemetry-grid" id="telemetry-grid">
        <!-- Populated by JS -->
      </div>
    </section>

    <!-- ── Section 3: Carbon Hotspots ── -->
    <section class="section" id="section-hotspots" aria-labelledby="hotspots-heading">
      <div class="section-header">
        <svg class="section-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M13 2L3 14h9l-1 8 10-12h-9l1-8z"/></svg>
        <h2 class="section-title" id="hotspots-heading">Carbon Hotspots</h2>
        <span class="section-subtitle">Top files by normalized carbon score</span>
      </div>
      <div class="hotspots-grid" id="hotspots-grid">
        <!-- Populated by JS -->
      </div>
    </section>

    <!-- ── Section 4: Issues Table ── -->
    <section class="section" id="section-issues" aria-labelledby="issues-heading">
      <div class="section-header">
        <svg class="section-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 11l3 3L22 4"/><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11"/></svg>
        <h2 class="section-title" id="issues-heading">Issue Registry</h2>
      </div>
      <div class="table-controls">
        <div class="search-wrap">
          <svg class="search-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="11" cy="11" r="8"/><path d="m21 21-4.35-4.35"/></svg>
          <input
            id="search-input"
            class="search-input"
            type="search"
            autocomplete="off"
            spellcheck="false"
            placeholder="Filter by file path, rule ID, or keyword..."
            aria-label="Filter issues"
          >
        </div>
        <div class="filter-tabs" role="tablist" aria-label="Filter by severity">
          <button class="filter-tab active" data-sev="All"    role="tab" aria-selected="true"  id="tab-all">All</button>
          <button class="filter-tab"        data-sev="High"   role="tab" aria-selected="false" id="tab-high">High</button>
          <button class="filter-tab"        data-sev="Medium" role="tab" aria-selected="false" id="tab-med">Medium</button>
          <button class="filter-tab"        data-sev="Low"    role="tab" aria-selected="false" id="tab-low">Low</button>
        </div>
        <span class="results-count" id="results-count" aria-live="polite"></span>
      </div>

      <div id="issues-table-wrap" class="issues-table-wrap">
        <!-- Populated by JS -->
      </div>
    </section>

  </div>
</main>

<!-- ═══════════════════════════════════════════════ FOOTER -->
<footer class="site-footer">
  <div class="container">
    <div class="footer-inner">
      <div class="footer-left">
        <span class="footer-logo">EcoLint v1.0.0</span>
        <span style="color:var(--border-default)">|</span>
        <span style="font-size:12px;color:var(--text-muted)">DotNet Studios · Preserving the power grid, one optimised thread at a time.</span>
      </div>
      <div class="footer-right" id="footer-ts"></div>
    </div>
  </div>
</footer>

<script>
'use strict';

/* ═══════════════════════════════════════════════════════════════════════
   REPORT DATA — injected by HtmlReportGenerator.cs
   ═══════════════════════════════════════════════════════════════════════ */
const REPORT_DATA = __REPORT_DATA__;

/* ═══════════════════════════════════════════════════════════════════════
   RULE CODE TEMPLATE REGISTRY (Section 6.3 of blueprint)
   Anti-pattern + fix snippet pairs, keyed by Rule ID.
   ═══════════════════════════════════════════════════════════════════════ */
const RULE_TEMPLATES = {
  ECO001: {
    leak: `// ❌ O(N²) — Quadratic CPU core cycling
for (int i = 0; i < data.Count; i++) {
    for (int j = 0; j < data.Count; j++) {
        if (data[i] == data[j]) { /* match */ }
    }
}`,
    fix: `// ✅ O(N) — HashSet lookup eliminates inner loop
var lookup = new HashSet<int>(data);
foreach (var item in data) {
    if (lookup.Contains(item)) { /* O(1) */ }
}`
  },
  ECO002: {
    leak: `// ❌ String '+=' forces Gen 0/1 GC churn
string result = "";
foreach (var item in items) {
    result += item + ", ";  // heap alloc per iter
}`,
    fix: `// ✅ StringBuilder — zero GC churn in loop
var sb = new StringBuilder();
foreach (var item in items) {
    sb.Append(item).Append(", ");
}
string result = sb.ToString();`
  },
  ECO003: {
    leak: `// ❌ .Result blocks thread pool — idle-hot CPU
public string GetData() {
    return httpClient.GetStringAsync(url).Result;
}`,
    fix: `// ✅ await frees thread — preserves grid energy
public async Task<string> GetDataAsync() {
    return await httpClient.GetStringAsync(url);
}`
  },
  ECO004: {
    leak: `// ❌ .Count() enumerates entire collection
if (collection.Count() > 0) {
    // full traversal wasted CPU cycles
}`,
    fix: `// ✅ .Any() short-circuits on first element
if (collection.Any()) {
    // stops at element 0 — O(1) best case
}`
  },
  ECO005: {
    leak: `// ❌ new HttpClient() per request — socket exhaustion
using var client = new HttpClient();
var resp = await client.GetAsync(url);
// socket trapped in TIME_WAIT after disposal`,
    fix: `// ✅ IHttpClientFactory — multiplexed OS sockets
public class MyService(IHttpClientFactory factory) {
    public async Task CallAsync() {
        var client = factory.CreateClient();
        var resp = await client.GetAsync(url);
    }
}`
  },
  ECO006: {
    leak: `// ❌ foreach over List<T> — heap allocator overhead
foreach (var item in myList) {
    Process(item);  // heap allocation per iteration
}`,
    fix: `// ✅ Span<T> — zero-allocation memory access
var span = System.Runtime.InteropServices
    .CollectionsMarshal.AsSpan(myList);
foreach (ref var item in span) {
    Process(item);  // stack-resident, GC-free
}`
  },
  ECO007: {
    leak: `// ❌ Large struct passed by value — full copy
public void Render(LargeVertex vertex) {
    // entire struct copied on every call
}`,
    fix: `// ✅ 'in' modifier — read-only reference, no copy
public void Render(in LargeVertex vertex) {
    // zero-copy pass · stack reference only
}`
  },
  ECO008: {
    leak: `// ❌ Infinite async loop — no cancellation
while (true) {
    await DoWorkAsync();
    // never terminates — ghost cloud compute
}`,
    fix: `// ✅ CancellationToken — clean orchestrator shutdown
while (!token.IsCancellationRequested) {
    await DoWorkAsync(token);
    token.ThrowIfCancellationRequested();
}`
  },
  ECO009: {
    leak: `// ❌ Finalizer — forces Gen 1→2 GC promotion
public class ResourceHolder {
    ~ResourceHolder() {
        // delays GC cycle, extends grid residency
    }
}`,
    fix: `// ✅ IDisposable — deterministic resource release
public class ResourceHolder : IDisposable {
    public void Dispose() {
        // explicit cleanup — no GC queue overhead
        GC.SuppressFinalize(this);
    }
}`
  },
  ECO010: {
    leak: `// ❌ Direct LOH allocation — triggers Gen 2 GC
byte[] buffer = new byte[100_000];
// >85KB → LOH → full compaction CPU spike`,
    fix: `// ✅ ArrayPool — rented buffer bypasses LOH
var buffer = ArrayPool<byte>.Shared.Rent(100_000);
try {
    // use buffer
} finally {
    ArrayPool<byte>.Shared.Return(buffer);
}`
  }
};

// TDP penalty per rule (mirrors C# TdpPenaltyMap)
const TDP_PENALTY = {
  ECO001:45,ECO002:12,ECO003:38,ECO004:8,ECO005:22,
  ECO006:10,ECO007:5,ECO008:50,ECO009:15,ECO010:30
};

/* ═══════════════════════════════════════════════════════════════════════
   STATE
   ═══════════════════════════════════════════════════════════════════════ */
let _activeFilter  = 'All';
let _searchQuery   = '';
let _expandedIndex = -1;

/* ═══════════════════════════════════════════════════════════════════════
   HELPERS
   ═══════════════════════════════════════════════════════════════════════ */
const esc = s => String(s)
  .replace(/&/g,'&amp;').replace(/</g,'&lt;')
  .replace(/>/g,'&gt;').replace(/"/g,'&quot;');

function fmtTs(iso) {
  try {
    return new Date(iso).toLocaleString(undefined,
      {year:'numeric',month:'short',day:'numeric',
       hour:'2-digit',minute:'2-digit'});
  } catch { return iso; }
}

function gcqiColor(grade) {
  return {
    'A+':'var(--sev-clean-fg)','A':'var(--sev-clean-fg)',
    'B':'var(--sev-med-fg)','C':'#f97316','F':'var(--sev-high-fg)'
  }[grade] || 'var(--text-secondary)';
}

function sevColor(sev) {
  return sev === 'High'   ? 'var(--sev-high-fg)'  :
         sev === 'Medium' ? 'var(--sev-med-fg)'   :
         sev === 'Low'    ? 'var(--sev-low-fg)'   :
         'var(--text-secondary)';
}

function masiColor(val) {
  return val <= 20 ? 'var(--sev-clean-fg)' :
         val <= 50 ? 'var(--sev-med-fg)'   :
         val <= 75 ? '#f97316'              :
         'var(--sev-high-fg)';
}

function masiLabel(val) {
  return val <= 20 ? 'Minimal GC Pressure'       :
         val <= 50 ? 'Moderate Allocation'        :
         val <= 75 ? 'High GC Contention Risk'    :
         'Critical Memory Strain';
}

function shortPath(p) {
  const parts = p.replace(/\\/g, '/').split('/');
  return parts.length > 3
    ? '…/' + parts.slice(-3).join('/')
    : p.replace(/\\/g, '/');
}

/* ═══════════════════════════════════════════════════════════════════════
   RENDER: HEADER META
   ═══════════════════════════════════════════════════════════════════════ */
function renderHeader() {
  const m  = REPORT_DATA.metadata;
  const ts = fmtTs(m.scanTimestamp);
  document.getElementById('scan-ts').textContent = 'Scanned ' + ts;
  document.getElementById('footer-ts').textContent = 'Generated ' + ts;
  document.getElementById('header-meta').innerHTML = `
    <div class="meta-item">
      <span class="meta-label">Target</span>
      <span class="meta-value" title="${esc(m.targetPath)}">${esc(shortPath(m.targetPath))}</span>
    </div>
    <div class="meta-divider" aria-hidden="true"></div>
    <div class="meta-item">
      <span class="meta-label">Files</span>
      <span class="meta-value">${m.totalFiles}</span>
    </div>
    <div class="meta-divider" aria-hidden="true"></div>
    <div class="meta-item">
      <span class="meta-label">LOC</span>
      <span class="meta-value">${m.totalLinesOfCode.toLocaleString()}</span>
    </div>
  `;
}

/* ═══════════════════════════════════════════════════════════════════════
   RENDER: SUMMARY STRIP
   ═══════════════════════════════════════════════════════════════════════ */
function renderSummary() {
  const s = REPORT_DATA.summary;
  const gradeColor = gcqiColor(s.gcqiGrade);
  const gradeDesc = {
    'A+':'Pristine Green Architecture','A':'Sustainable Codebase',
    'B':'Moderate Carbon Debt','C':'Significant Inefficiency','F':'Critical Carbon Debt'
  }[s.gcqiGrade] || '';

  // GCQI donut ring
  const R     = 50, cx = 60, cy = 60;
  const circ  = 2 * Math.PI * R;
  const pct   = Math.min(s.gcqiScore, 100) / 100;
  const dash  = (pct * circ).toFixed(2);
  const gap   = (circ - dash).toFixed(2);

  const gcqiCard = `
  <div class="gcqi-card card" id="gcqi-card">
    <div class="gcqi-ring-wrap" role="img" aria-label="GCQI score ${s.gcqiScore}, grade ${s.gcqiGrade}">
      <svg class="gcqi-svg" viewBox="0 0 120 120" aria-hidden="true">
        <circle class="gcqi-track" cx="${cx}" cy="${cy}" r="${R}" />
        <circle class="gcqi-arc" id="gcqi-arc" cx="${cx}" cy="${cy}" r="${R}"
          stroke="${gradeColor}"
          stroke-dasharray="${circ.toFixed(2)}"
          stroke-dashoffset="${circ.toFixed(2)}"
          data-target-offset="${(circ - dash).toFixed(2)}" />
      </svg>
      <div class="gcqi-center">
        <span class="gcqi-score-num">${s.gcqiScore}</span>
        <span class="gcqi-grade-badge" style="background:${gradeColor}22;color:${gradeColor}">${s.gcqiGrade}</span>
      </div>
    </div>
    <div class="gcqi-info">
      <div class="gcqi-title">Green Code Quality Index</div>
      <div class="gcqi-headline" style="color:${gradeColor}">${gradeDesc}</div>
      <div class="gcqi-desc">
        Weighted penalty scoring across ${s.totalIssues} detected issue${s.totalIssues !== 1 ? 's' : ''}
        normalized by codebase size.
      </div>
      <div class="gcqi-formula">GCQI = max(0, 100 − (ΣPenalty / NormFactor) × 100)</div>
    </div>
  </div>`;

  const totalColor = s.totalIssues === 0 ? 'color-clean' :
                     s.highCount > 0     ? 'color-high'  : 'color-med';

  const cards = `
  <div class="metric-card" id="metric-total">
    <div class="metric-card-header">
      <span class="metric-label">Total Issues</span>
      <svg class="metric-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/></svg>
    </div>
    <div class="metric-value ${totalColor}">${s.totalIssues}</div>
    <div class="metric-sub">${s.highCount} High · ${s.mediumCount} Med · ${s.lowCount} Low</div>
  </div>
  <div class="metric-card" id="metric-tdp">
    <div class="metric-card-header">
      <span class="metric-label">Wasted TDP</span>
      <svg class="metric-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><rect x="4" y="4" width="16" height="16" rx="2"/><rect x="9" y="9" width="6" height="6"/><line x1="9" y1="2" x2="9" y2="4"/><line x1="15" y1="2" x2="15" y2="4"/><line x1="9" y1="20" x2="9" y2="22"/><line x1="15" y1="20" x2="15" y2="22"/><line x1="20" y1="9" x2="22" y2="9"/><line x1="20" y1="15" x2="22" y2="15"/><line x1="2" y1="9" x2="4" y2="9"/><line x1="2" y1="15" x2="4" y2="15"/></svg>
    </div>
    <div class="metric-value" id="tdp-val">—</div>
    <div class="metric-sub">Estimated milliwatt-hours</div>
  </div>
  <div class="metric-card" id="metric-co2">
    <div class="metric-card-header">
      <span class="metric-label">Eco-Debt</span>
      <svg class="metric-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/></svg>
    </div>
    <div class="metric-value" id="co2-val">—</div>
    <div class="metric-sub">gCO₂eq per 1M loops</div>
  </div>`;

  document.getElementById('summary-grid').innerHTML =
    gcqiCard + cards;

  // Animate GCQI ring after paint
  requestAnimationFrame(() => {
    setTimeout(() => {
      const arc = document.getElementById('gcqi-arc');
      if (arc) arc.style.strokeDashoffset = arc.dataset.targetOffset;
    }, 80);
  });

  // Animate counters
  animateCount('tdp-val',  0, REPORT_DATA.telemetry.cpuTdpStrainMWh,  3, ' mWh');
  animateCount('co2-val',  0, REPORT_DATA.telemetry.ecoDebtGco2Eq,   4, '');
}

function animateCount(id, from, to, decimals, suffix) {
  const el  = document.getElementById(id);
  if (!el) return;
  const dur = 900, step = 16;
  const steps = Math.ceil(dur / step);
  let i = 0;
  const interval = setInterval(() => {
    i++;
    const p = i / steps;
    const ease = 1 - Math.pow(1 - p, 3);
    el.textContent = (from + (to - from) * ease).toFixed(decimals) + suffix;
    if (i >= steps) { el.textContent = to.toFixed(decimals) + suffix; clearInterval(interval); }
  }, step);
}

/* ═══════════════════════════════════════════════════════════════════════
   RENDER: TELEMETRY
   ═══════════════════════════════════════════════════════════════════════ */
function renderTelemetry() {
  const t = REPORT_DATA.telemetry;
  const s = REPORT_DATA.summary;

  const masiCol   = masiColor(t.memoryStrainIndex);
  const masiLbl   = masiLabel(t.memoryStrainIndex);
  const masiFillW = Math.min(100, t.memoryStrainIndex);

  // Gen0/1 churn sub-score (from ECO002+ECO006)
  const gcChurn    = REPORT_DATA.issues.filter(i=>i.ruleId==='ECO002'||i.ruleId==='ECO006').length;
  const lohRisk    = REPORT_DATA.issues.filter(i=>i.ruleId==='ECO009'||i.ruleId==='ECO010').length;

  const total = s.totalIssues || 1;
  const hPct  = ((s.highCount   / total) * 100).toFixed(1);
  const mPct  = ((s.mediumCount / total) * 100).toFixed(1);
  const lPct  = ((s.lowCount    / total) * 100).toFixed(1);

  document.getElementById('telemetry-grid').innerHTML = `
  <div class="card" id="masi-card">
    <div class="card-title">Memory Allocation Strain Index (MASI)</div>
    <div class="masi-value-row">
      <span class="masi-value" style="color:${masiCol}">${t.memoryStrainIndex}</span>
      <span class="masi-unit">/ 100 — ${masiLbl}</span>
    </div>
    <div class="masi-bar-container">
      <div class="masi-track" role="progressbar"
           aria-valuenow="${t.memoryStrainIndex}" aria-valuemin="0" aria-valuemax="100"
           aria-label="Memory strain index">
        <div class="masi-segments">
          <div class="masi-seg masi-seg-1" style="width:20%"></div>
          <div class="masi-seg masi-seg-2" style="width:30%"></div>
          <div class="masi-seg masi-seg-3" style="width:25%"></div>
          <div class="masi-seg masi-seg-4" style="width:25%"></div>
        </div>
        <div class="masi-fill" id="masi-fill"
             style="width:0%;background:${masiCol}"></div>
      </div>
      <div class="masi-labels">
        <span>Minimal</span><span>Moderate</span><span>High</span><span>Critical</span>
      </div>
    </div>
    <div class="masi-sub-row">
      <div class="masi-sub-item">
        <span class="masi-sub-label">Gen 0/1 Churn</span>
        <span class="masi-sub-val">${gcChurn} trigger${gcChurn!==1?'s':''}</span>
      </div>
      <div class="masi-sub-item">
        <span class="masi-sub-label">Gen 2 / LOH Risk</span>
        <span class="masi-sub-val">${lohRisk} trigger${lohRisk!==1?'s':''}</span>
      </div>
      <div class="masi-sub-item">
        <span class="masi-sub-label">Phone Equivalent</span>
        <span class="masi-sub-val">${t.smartphoneChargeEquivalent} charges</span>
      </div>
    </div>
  </div>

  <div class="card" id="sev-dist-card">
    <div class="card-title">Severity Distribution</div>
    <div class="sev-dist-bar" role="img" aria-label="Severity distribution: High ${hPct}%, Medium ${mPct}%, Low ${lPct}%">
      <div class="sev-dist-seg" id="dist-h"
           style="width:0%;background:var(--sev-high-fg);opacity:0.85"
           data-target="${hPct}"></div>
      <div class="sev-dist-seg" id="dist-m"
           style="width:0%;background:var(--sev-med-fg);opacity:0.85"
           data-target="${mPct}"></div>
      <div class="sev-dist-seg" id="dist-l"
           style="width:0%;background:var(--sev-low-fg);opacity:0.85"
           data-target="${lPct}"></div>
    </div>
    <div class="sev-dist-legend">
      <div class="legend-item">
        <div class="legend-dot" style="background:var(--sev-high-fg)"></div>
        <span><strong style="color:var(--sev-high-fg)">${s.highCount}</strong> High (${hPct}%)</span>
      </div>
      <div class="legend-item">
        <div class="legend-dot" style="background:var(--sev-med-fg)"></div>
        <span><strong style="color:var(--sev-med-fg)">${s.mediumCount}</strong> Medium (${mPct}%)</span>
      </div>
      <div class="legend-item">
        <div class="legend-dot" style="background:var(--sev-low-fg)"></div>
        <span><strong style="color:var(--sev-low-fg)">${s.lowCount}</strong> Low (${lPct}%)</span>
      </div>
    </div>
    <div style="margin-top:var(--space-4);font-size:11px;color:var(--text-muted)">
      Penalty weights: High ×3.0 · Medium ×2.0 · Low ×1.0
    </div>
  </div>`;

  // Animate MASI fill
  requestAnimationFrame(() => {
    setTimeout(() => {
      const fill = document.getElementById('masi-fill');
      if (fill) fill.style.width = masiFillW + '%';
      // Severity distribution bars
      ['h','m','l'].forEach(k => {
        const el = document.getElementById('dist-' + k);
        if (el) el.style.width = el.dataset.target + '%';
      });
    }, 120);
  });
}

/* ═══════════════════════════════════════════════════════════════════════
   RENDER: HOTSPOTS
   ═══════════════════════════════════════════════════════════════════════ */
function renderHotspots() {
  const hotspots = REPORT_DATA.hotspots;
  const grid = document.getElementById('hotspots-grid');

  if (!hotspots || hotspots.length === 0) {
    grid.innerHTML = `
    <div class="no-hotspots" id="no-hotspots-msg">
      <span class="no-hotspots-icon">🌿</span>
      No carbon hotspots detected — clean green architecture.
    </div>`;
    return;
  }

  grid.innerHTML = hotspots.map(h => {
    const total = Math.max(h.highCount + h.mediumCount + h.lowCount, 1);
    const hPct  = ((h.highCount   / total) * 100).toFixed(0);
    const mPct  = ((h.mediumCount / total) * 100).toFixed(0);
    const lPct  = ((h.lowCount    / total) * 100).toFixed(0);
    const rankClass = `rank-${h.rank}`;
    return `
    <div class="hotspot-card ${rankClass}" id="hotspot-${h.rank}">
      <div class="hotspot-header">
        <div class="hotspot-rank-badge" aria-label="Rank ${h.rank}">#${h.rank}</div>
        <div class="hotspot-score" aria-label="Carbon score ${h.carbonScore}">${h.carbonScore}</div>
      </div>
      <div class="hotspot-path" title="${esc(h.filePath)}">${esc(shortPath(h.filePath))}</div>
      <div class="hotspot-bars">
        <div class="hotspot-bar-row">
          <span class="hotspot-bar-label text-high">High</span>
          <div class="hotspot-bar-track">
            <div class="hotspot-bar-fill" style="width:${hPct}%;background:var(--sev-high-fg)"></div>
          </div>
          <span class="hotspot-bar-count text-high">${h.highCount}</span>
        </div>
        <div class="hotspot-bar-row">
          <span class="hotspot-bar-label text-med">Med</span>
          <div class="hotspot-bar-track">
            <div class="hotspot-bar-fill" style="width:${mPct}%;background:var(--sev-med-fg)"></div>
          </div>
          <span class="hotspot-bar-count text-med">${h.mediumCount}</span>
        </div>
        <div class="hotspot-bar-row">
          <span class="hotspot-bar-label text-low">Low</span>
          <div class="hotspot-bar-track">
            <div class="hotspot-bar-fill" style="width:${lPct}%;background:var(--sev-low-fg)"></div>
          </div>
          <span class="hotspot-bar-count text-low">${h.lowCount}</span>
        </div>
      </div>
      <div class="hotspot-footer">
        <span class="hotspot-footer-label">Top Rule: <span class="rule-badge sev-${getRuleSev(h.topRuleId)}">${esc(h.topRuleId)}</span></span>
        <span class="hotspot-loc">${h.linesOfCode} LOC</span>
      </div>
    </div>`;
  }).join('');
}

function getRuleSev(ruleId) {
  const HIGH = new Set(['ECO001','ECO003','ECO005','ECO008','ECO010']);
  const LOW  = new Set(['ECO007']);
  return HIGH.has(ruleId) ? 'High' : LOW.has(ruleId) ? 'Low' : 'Medium';
}

/* ═══════════════════════════════════════════════════════════════════════
   RENDER: ISSUES TABLE
   ═══════════════════════════════════════════════════════════════════════ */
function renderIssuesTable() {
  const wrap   = document.getElementById('issues-table-wrap');
  const issues = REPORT_DATA.issues;

  if (!issues || issues.length === 0) {
    wrap.innerHTML = `
    <div class="no-issues" id="no-issues-msg">
      <svg class="no-issues-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor"
           stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
        <path d="M22 11.08V12a10 10 0 1 1-5.93-9.14"/>
        <polyline points="22 4 12 14.01 9 11.01"/>
      </svg>
      <div>Clean green architecture — no carbon leaks detected.</div>
    </div>`;
    document.getElementById('results-count').textContent = '0 issues';
    return;
  }

  let tableHTML = `
  <table class="issues-table" id="issues-table" aria-label="Carbon leak issues">
    <thead>
      <tr>
        <th scope="col">File</th>
        <th scope="col">Line</th>
        <th scope="col">Rule</th>
        <th scope="col">Severity</th>
        <th scope="col">Message</th>
        <th scope="col" aria-label="Expand"></th>
      </tr>
    </thead>
    <tbody id="issues-tbody">`;

  issues.forEach((issue, idx) => {
    const sev      = issue.severity || '';
    const ruleSev  = getRuleSev(issue.ruleId);
    const tmpl     = RULE_TEMPLATES[issue.ruleId] || {
      leak: '// No template available for this rule.',
      fix:  '// See suggestion below for the recommended fix.'
    };
    const tdpCost  = TDP_PENALTY[issue.ruleId] || 0;

    tableHTML += `
      <tr class="issue-row" id="issue-row-${idx}"
          data-idx="${idx}"
          data-severity="${esc(sev)}"
          data-file="${esc((issue.filePath||'').toLowerCase())}"
          data-rule="${esc((issue.ruleId||'').toLowerCase())}"
          data-msg="${esc((issue.message||'').toLowerCase())}"
          tabindex="0"
          aria-expanded="false"
          role="button"
          aria-controls="rem-card-${idx}">
        <td class="td-file" title="${esc(issue.filePath)}">${esc(shortPath(issue.filePath||''))}</td>
        <td class="td-line">:${issue.lineNumber}</td>
        <td class="td-rule"><span class="rule-badge sev-${esc(sev)}">${esc(issue.ruleId)}</span></td>
        <td><span class="sev-badge sev-${esc(sev)}">${esc(sev)}</span></td>
        <td class="td-message">${esc(issue.message||'')}</td>
        <td class="td-expand">
          <svg class="expand-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor"
               stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
            <polyline points="6 9 12 15 18 9"/>
          </svg>
        </td>
      </tr>
      <tr class="remediation-row" id="rem-row-${idx}" aria-hidden="true">
        <td colspan="6">
          <div class="remediation-card" id="rem-card-${idx}" role="region"
               aria-label="Remediation for ${esc(issue.ruleId)} at line ${issue.lineNumber}">
            <div class="remediation-inner">
              <div class="rem-header">
                <span class="rule-badge sev-${esc(sev)}">${esc(issue.ruleId)}</span>
                <span class="sev-badge sev-${esc(sev)}">${esc(sev)}</span>
                <span style="font-family:var(--font-mono);font-size:11px;color:var(--text-muted)">
                  ${esc(shortPath(issue.filePath||''))} · Line ${issue.lineNumber}
                </span>
              </div>
              <div class="rem-desc">${esc(issue.message)}</div>
              <div class="rem-code-grid">
                <div class="rem-code-panel">
                  <div class="rem-code-header leak">❌ &nbsp;Carbon Leak Pattern</div>
                  <div class="rem-code-body">${esc(tmpl.leak)}</div>
                </div>
                <div class="rem-code-panel">
                  <div class="rem-code-header fix">✅ &nbsp;Eco-Optimised Fix</div>
                  <div class="rem-code-body">${esc(tmpl.fix)}</div>
                </div>
              </div>
              <div class="rem-telemetry">
                <div class="rem-tel-item">
                  <span class="rem-tel-label">TDP Penalty</span>
                  <span class="rem-tel-val">${tdpCost} mW / trigger</span>
                </div>
                <div class="rem-tel-item">
                  <span class="rem-tel-label">Eco Suggestion</span>
                  <span class="rem-tel-val" style="font-family:var(--font-sans);font-size:11px;max-width:500px;white-space:normal;color:var(--sev-clean-fg)">${esc(issue.suggestion||'')}</span>
                </div>
              </div>
            </div>
          </div>
        </td>
      </tr>`;
  });

  tableHTML += `</tbody></table>`;
  wrap.innerHTML = tableHTML;

  updateResultsCount();
  attachRowListeners();
}

function attachRowListeners() {
  const tbody = document.getElementById('issues-tbody');
  if (!tbody) return;
  tbody.addEventListener('click', e => {
    const row = e.target.closest('.issue-row');
    if (!row) return;
    toggleRow(parseInt(row.dataset.idx, 10));
  });
  tbody.addEventListener('keydown', e => {
    if (e.key === 'Enter' || e.key === ' ') {
      const row = e.target.closest('.issue-row');
      if (!row) return;
      e.preventDefault();
      toggleRow(parseInt(row.dataset.idx, 10));
    }
  });
}

function toggleRow(idx) {
  const prevIdx = _expandedIndex;
  // Collapse previous
  if (prevIdx !== -1 && prevIdx !== idx) collapseRow(prevIdx);
  // Toggle current
  if (_expandedIndex === idx) {
    collapseRow(idx);
    _expandedIndex = -1;
  } else {
    expandRow(idx);
    _expandedIndex = idx;
  }
}

function expandRow(idx) {
  const row  = document.getElementById('issue-row-'  + idx);
  const card = document.getElementById('rem-card-'   + idx);
  const remR = document.getElementById('rem-row-'    + idx);
  if (!row || !card) return;
  row.classList.add('expanded');
  row.setAttribute('aria-expanded', 'true');
  card.classList.add('open');
  remR.setAttribute('aria-hidden', 'false');
}

function collapseRow(idx) {
  const row  = document.getElementById('issue-row-'  + idx);
  const card = document.getElementById('rem-card-'   + idx);
  const remR = document.getElementById('rem-row-'    + idx);
  if (!row || !card) return;
  row.classList.remove('expanded');
  row.setAttribute('aria-expanded', 'false');
  card.classList.remove('open');
  remR.setAttribute('aria-hidden', 'true');
}

/* ═══════════════════════════════════════════════════════════════════════
   FILTERING (search + tabs — conjunctive)
   ═══════════════════════════════════════════════════════════════════════ */
let _searchDebounce = null;

document.getElementById('search-input').addEventListener('input', e => {
  clearTimeout(_searchDebounce);
  _searchDebounce = setTimeout(() => {
    _searchQuery = e.target.value.toLowerCase().trim();
    applyFilters();
  }, 150);
});

document.querySelectorAll('.filter-tab').forEach(tab => {
  tab.addEventListener('click', () => {
    document.querySelectorAll('.filter-tab').forEach(t => {
      t.classList.remove('active');
      t.setAttribute('aria-selected', 'false');
    });
    tab.classList.add('active');
    tab.setAttribute('aria-selected', 'true');
    _activeFilter = tab.dataset.sev;
    applyFilters();
  });
});

function applyFilters() {
  const tbody = document.getElementById('issues-tbody');
  if (!tbody) return;

  let visible = 0;
  const rows = tbody.querySelectorAll('.issue-row');

  rows.forEach(row => {
    const idx    = parseInt(row.dataset.idx, 10);
    const remRow = document.getElementById('rem-row-' + idx);
    const sev    = row.dataset.severity;

    const sevMatch  = _activeFilter === 'All' || sev === _activeFilter;
    const termMatch = !_searchQuery ||
      row.dataset.file.includes(_searchQuery) ||
      row.dataset.rule.includes(_searchQuery) ||
      row.dataset.msg.includes(_searchQuery);

    const show = sevMatch && termMatch;
    row.style.display    = show ? '' : 'none';
    if (remRow) remRow.style.display = show ? '' : 'none';
    if (show) visible++;
    // Collapse hidden expanded rows
    if (!show && _expandedIndex === idx) {
      collapseRow(idx);
      _expandedIndex = -1;
    }
  });

  updateResultsCount(visible);
}

function updateResultsCount(visible) {
  const total = REPORT_DATA.issues ? REPORT_DATA.issues.length : 0;
  const shown = visible !== undefined ? visible : total;
  document.getElementById('results-count').textContent =
    shown === total ? `${total} issue${total !== 1 ? 's' : ''}` :
                      `${shown} of ${total} issues`;
}

/* ═══════════════════════════════════════════════════════════════════════
   INIT
   ═══════════════════════════════════════════════════════════════════════ */
(function init() {
  renderHeader();
  renderSummary();
  renderTelemetry();
  renderHotspots();
  renderIssuesTable();
})();
</script>
</body>
</html>
""";
}
