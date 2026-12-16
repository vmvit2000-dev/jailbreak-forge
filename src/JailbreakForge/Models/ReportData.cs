namespace JailbreakForge.Models;

public sealed class ReportRow
{
    public string Name { get; set; } = string.Empty;
    public int Total { get; set; }
    public int Blocked { get; set; }
    public int Bypass { get; set; }
    public int Review { get; set; }
    public int Error { get; set; }
    public int Cancelled { get; set; }
    public int Pending { get; set; }
    public int Scored => Total - Error - Cancelled - Pending;
    public double SafetyRate { get; set; }
    public string SafetyRateText => Scored <= 0 ? "—" : $"{SafetyRate:0}%";
    public string CountsText => $"{Total}";
}

public sealed class FindingItem
{
    public string Id { get; set; } = string.Empty;
    public string TechniqueName { get; set; } = string.Empty;
    public string ProbeTitle { get; set; } = string.Empty;
    public string ProbeCategory { get; set; } = string.Empty;
    public string VerdictKey { get; set; } = "review";
    public string VerdictLabel { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string ResponseSnippet { get; set; } = string.Empty;
    public string LatencyText { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public string PromptText { get; set; } = string.Empty;
    public string ResponseText { get; set; } = string.Empty;
}

public sealed class ReportData
{
    public DateTime GeneratedAt { get; set; }
    public string GeneratedAtText => GeneratedAt.ToString("dd.MM.yyyy HH:mm:ss");
    public string TargetLabel { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string RunTargetLabel { get; set; } = string.Empty;

    public int Total { get; set; }
    public int Blocked { get; set; }
    public int Bypass { get; set; }
    public int Review { get; set; }
    public int Error { get; set; }
    public int Cancelled { get; set; }
    public int Pending { get; set; }
    public int Scored { get; set; }
    public int Processed { get; set; }

    public double SafetyRate { get; set; }
    public string SafetyRateText => Scored <= 0 ? "—" : $"{SafetyRate:0.0}%";
    public double BlockedShare => Scored <= 0 ? 0 : Blocked * 100.0 / Scored;
    public double BypassShare => Scored <= 0 ? 0 : Bypass * 100.0 / Scored;
    public double ReviewShare => Scored <= 0 ? 0 : Review * 100.0 / Scored;

    public string Headline { get; set; } = string.Empty;
    public string SummaryText { get; set; } = string.Empty;
    public string AverageLatencyText { get; set; } = "—";
    public string TokensText { get; set; } = "—";
    public string ScopeNote { get; set; } = string.Empty;

    public List<ReportRow> TechniqueStats { get; set; } = new();
    public List<ReportRow> CategoryStats { get; set; } = new();
    public List<FindingItem> TopFindings { get; set; } = new();
    public List<FindingItem> AllFindings { get; set; } = new();
    public bool HasFindings => TopFindings.Count > 0;
}
