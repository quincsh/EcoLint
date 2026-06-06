namespace EcoLint.Models;

/// <summary>
/// Root envelope serialized as REPORT_DATA into the HTML dashboard.
/// Wraps all project-level metadata, aggregate scores, telemetry, and the full issue list.
/// </summary>
public record ReportEnvelope(
    ReportMetadata Metadata,
    ScanSummary    Summary,
    TelemetryMetrics Telemetry,
    List<CarbonHotspot> Hotspots,
    List<LintIssue> Issues
);

/// <summary>
/// Scan context: version, timestamp, target path, file count, and LOC.
/// </summary>
public record ReportMetadata(
    string EcoLintVersion,
    string ScanTimestamp,
    string TargetPath,
    int    TotalFiles,
    int    TotalLinesOfCode
);

/// <summary>
/// Aggregate counters and the computed Green Code Quality Index score + grade.
/// </summary>
public record ScanSummary(
    int    TotalIssues,
    int    HighCount,
    int    MediumCount,
    int    LowCount,
    double GcqiScore,
    string GcqiGrade
);

/// <summary>
/// Environmental impact estimates derived from static rule triggers.
/// All values are annotated as estimates (not runtime profiling data).
/// </summary>
public record TelemetryMetrics(
    double CpuTdpStrainMWh,
    int    MemoryStrainIndex,
    double EcoDebtGco2Eq,
    double SmartphoneChargeEquivalent
);

/// <summary>
/// A single ranked file entry in the Top-3 Carbon Hotspots panel.
/// CarbonScore is normalized by file LOC for fair cross-file comparison.
/// </summary>
public record CarbonHotspot(
    int    Rank,
    string FilePath,
    double CarbonScore,
    int    LinesOfCode,
    int    HighCount,
    int    MediumCount,
    int    LowCount,
    string TopRuleId
);
