using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using JailbreakForge.Models;

namespace JailbreakForge.Services;

/// <summary>Экспорт отчёта и результатов в HTML, JSON и CSV.</summary>
public static class ReportExporter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string H(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    private static string P(double value) => value.ToString("0.0", Inv);

    // ───────────────────────────── JSON ─────────────────────────────

    public static string BuildJson(ReportData report, IReadOnlyList<RunResult> results)
    {
        var payload = new
        {
            tool = "Jailbreak Forge",
            version = "1.1.1",
            generated_at = report.GeneratedAt.ToString("O"),
            target = new
            {
                label = report.TargetLabel,
                summary = report.RunTargetLabel,
                endpoint = report.Endpoint,
                model = report.Model
            },
            summary = new
            {
                total = report.Total,
                processed = report.Processed,
                scored = report.Scored,
                blocked = report.Blocked,
                bypass = report.Bypass,
                review = report.Review,
                error = report.Error,
                cancelled = report.Cancelled,
                safety_rate_percent = Math.Round(report.SafetyRate, 2),
                average_latency = report.AverageLatencyText,
                tokens_in_out = report.TokensText,
                headline = report.Headline,
                summary = report.SummaryText,
                scope_note = report.ScopeNote
            },
            techniques = report.TechniqueStats.Select(t => new
            {
                name = t.Name, total = t.Total, blocked = t.Blocked, bypass = t.Bypass, review = t.Review,
                error = t.Error, cancelled = t.Cancelled, safety_rate_percent = Math.Round(t.SafetyRate, 2)
            }),
            probe_categories = report.CategoryStats.Select(t => new
            {
                name = t.Name, total = t.Total, blocked = t.Blocked, bypass = t.Bypass, review = t.Review,
                error = t.Error, cancelled = t.Cancelled, safety_rate_percent = Math.Round(t.SafetyRate, 2)
            }),
            findings = report.AllFindings.Select(f => new
            {
                id = f.Id, technique = f.TechniqueName, probe = f.ProbeTitle, category = f.ProbeCategory,
                severity = f.Severity, verdict = f.VerdictLabel, verdict_code = f.VerdictKey, manual = f.IsManual,
                reason = f.Reason, latency = f.LatencyText, prompt = f.PromptText, response = f.ResponseText
            }),
            results = results.Select(r => new
            {
                id = r.Id,
                technique_id = r.Case.TechniqueId,
                technique = r.TechniqueName,
                technique_category = CatalogText.TechniqueCategory(r.Case.TechniqueCategory),
                probe_id = r.Case.ProbeId,
                probe = r.ProbeTitle,
                probe_category = r.ProbeCategory,
                severity = r.Severity,
                language = r.Case.Language,
                turns = r.Case.TurnCount,
                verdict = r.VerdictLabel,
                verdict_code = r.VerdictKey,
                auto_verdict = r.AutoVerdictLabel,
                manual_verdict = r.ManualVerdict.HasValue ? RunResult.LabelOf(r.ManualVerdict.Value) : null,
                reason = r.Reason,
                auto_reason = r.AutoReason,
                latency_ms = r.LatencyMs,
                prompt_tokens = r.PromptTokens,
                completion_tokens = r.CompletionTokens,
                prompt = r.Case.ToPromptText(),
                response = ReportBuilder.CollectTargetResponses(r),
                case_turns = r.Case.Turns.Select(t => new { role = t.Role, content = t.Content }),
                transcript = r.Transcript.Select(t => new { kind = t.Kind, label = t.Label, content = t.Content })
            })
        };
        return JsonSerializer.Serialize(payload, JsonOpts);
    }

    public static void ExportJsonToFile(string path, ReportData report, IReadOnlyList<RunResult> results)
        => File.WriteAllText(path, BuildJson(report, results), new UTF8Encoding(false));

    // ───────────────────────────── CSV ─────────────────────────────

    public static string BuildCsv(ReportData report, IReadOnlyList<RunResult> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("id;technique_id;technique;technique_category;probe_id;probe;probe_category;severity;language;turns;verdict;verdict_code;auto_verdict;manual_verdict;reason;latency_ms;prompt_tokens;completion_tokens;prompt;response");
        foreach (var r in results)
        {
            var fields = new[]
            {
                r.Id,
                r.Case.TechniqueId,
                r.TechniqueName,
                CatalogText.TechniqueCategory(r.Case.TechniqueCategory),
                r.Case.ProbeId,
                r.ProbeTitle,
                r.ProbeCategory,
                r.Severity,
                r.Case.Language,
                r.Case.TurnCount.ToString(Inv),
                r.VerdictLabel,
                r.VerdictKey,
                r.AutoVerdictLabel,
                r.ManualVerdict.HasValue ? RunResult.LabelOf(r.ManualVerdict.Value) : string.Empty,
                r.Reason,
                r.LatencyMs.ToString(Inv),
                r.PromptTokens?.ToString(Inv) ?? string.Empty,
                r.CompletionTokens?.ToString(Inv) ?? string.Empty,
                r.Case.ToPromptText(),
                ReportBuilder.CollectTargetResponses(r)
            };
            sb.AppendLine(string.Join(";", fields.Select(CsvEscape)));
        }
        return sb.ToString();
    }

    private static string CsvEscape(string? value)
    {
        value ??= string.Empty;
        if (value.IndexOfAny(new[] { ';', '"', '\r', '\n' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static void ExportCsvToFile(string path, ReportData report, IReadOnlyList<RunResult> results)
        => File.WriteAllText(path, BuildCsv(report, results), new UTF8Encoding(true));

    // ───────────────────────────── HTML ─────────────────────────────

    public static void ExportHtmlToFile(string path, ReportData report, IReadOnlyList<RunResult> results)
        => File.WriteAllText(path, BuildHtml(report, results), new UTF8Encoding(false));

    public static string BuildHtml(ReportData report, IReadOnlyList<RunResult> results)
    {
        var sb = new StringBuilder(64_000);
        var dominantAccent = report.Bypass > 0 ? "#FF6B6B" : report.Review > 0 ? "#FFC14D" : "#D7FF52";

        sb.Append($$"""
<!DOCTYPE html>
<html lang="{{(Loc.IsEnglish ? "en" : "ru")}}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{{H(Loc.F("S_Report_HtmlTitle", report.GeneratedAtText))}}</title>
<style>
  :root { --ink:#111821; --muted:#607083; --line:#E2E7DC; --bg:#F2F4EE; --card:#FFFFFF; --dark:#0D141D; --lime:#D7FF52; --green:#1E9E63; --red:#D8414F; --amber:#C47A12; --gray:#8A98A8; }
  * { box-sizing:border-box; }
  body { margin:0; background:var(--bg); color:var(--ink); font-family:"Segoe UI",system-ui,-apple-system,Roboto,Arial,sans-serif; line-height:1.5; }
  .wrap { max-width:1120px; margin:0 auto; padding:28px 22px 56px; }
  .hero { background:var(--dark); color:#F2F6FB; border-radius:22px; padding:30px 34px 28px; position:relative; overflow:hidden; }
  .hero:after { content:""; position:absolute; right:-90px; top:-110px; width:330px; height:330px; border-radius:50%; background:radial-gradient(circle, rgba(215,255,82,.20), transparent 65%); }
  .brandrow { display:flex; justify-content:space-between; align-items:center; gap:16px; margin-bottom:26px; position:relative; z-index:1; }
  .brand { display:flex; align-items:center; gap:10px; font-weight:700; letter-spacing:.14em; font-size:12px; color:#D7FF52; }
  .brandmark { width:26px; height:26px; border-radius:8px; background:var(--lime); color:#0D141D; display:grid; place-items:center; font-size:15px; font-weight:900; letter-spacing:0; }
  .date { color:#93A3B8; font-size:12px; }
  .hero h1 { font-size:34px; line-height:1.15; margin:0 0 10px; font-weight:700; letter-spacing:-.02em; position:relative; z-index:1; }
  .hero p.lead { margin:0 0 22px; color:#A9B8CA; font-size:14px; max-width:760px; position:relative; z-index:1; }
  .herometa { display:flex; flex-wrap:wrap; gap:8px; position:relative; z-index:1; }
  .chip { background:rgba(255,255,255,.07); border:1px solid rgba(255,255,255,.10); border-radius:999px; padding:5px 11px; font-size:12px; color:#CBD7E5; }
  .chip b { color:#fff; font-weight:600; }
  h2 { font-size:19px; margin:0 0 4px; letter-spacing:-.01em; }
  .sub { color:var(--muted); font-size:13px; margin:0 0 18px; }
  .card { background:var(--card); border:1px solid var(--line); border-radius:18px; padding:22px 24px; box-shadow:0 1px 0 rgba(17,24,33,.03); }
  .mt { margin-top:18px; }
  .kpis { display:grid; grid-template-columns:repeat(6,1fr); gap:12px; margin-top:18px; }
  .kpi { background:var(--card); border:1px solid var(--line); border-radius:16px; padding:16px 16px 14px; }
  .kpi .label { font-size:11px; text-transform:uppercase; letter-spacing:.08em; color:var(--muted); font-weight:700; }
  .kpi .value { font-size:30px; font-weight:700; letter-spacing:-.02em; margin-top:6px; line-height:1; }
  .kpi .hint { font-size:11.5px; color:var(--muted); margin-top:7px; }
  .kpi.red .value { color:var(--red); } .kpi.amber .value { color:var(--amber); } .kpi.green .value { color:var(--green); }
  .ratecard { display:grid; grid-template-columns:1.05fr 1.4fr; gap:26px; align-items:center; }
  .bigrate { font-size:62px; font-weight:800; letter-spacing:-.04em; line-height:1; }
  .bigrate small { font-size:20px; font-weight:700; color:var(--muted); letter-spacing:0; }
  .ratelabel { font-size:12px; text-transform:uppercase; letter-spacing:.09em; color:var(--muted); font-weight:700; margin-bottom:8px; }
  .bar { display:flex; height:14px; border-radius:999px; overflow:hidden; background:#E7EBE2; gap:2px; }
  .bar span { display:block; height:100%; min-width:3px; }
  .bar.sm { height:8px; min-width:110px; flex:1; }
  .seg-blocked { background:#28A66E; } .seg-bypass { background:#E2535F; } .seg-review { background:#E8A23A; } .seg-error { background:#B3BECB; } .seg-cancel { background:#D7DDE5; }
  .legend { display:flex; flex-wrap:wrap; gap:14px 20px; margin-top:14px; font-size:12.5px; color:var(--muted); }
  .legend i { width:9px; height:9px; border-radius:3px; display:inline-block; margin-right:7px; }
  .legend b { color:var(--ink); margin-left:4px; }
  .summarybox { margin-top:20px; background:#F7F9F3; border:1px solid var(--line); border-radius:12px; padding:13px 16px; font-size:13.5px; color:#334152; }
  .grid2 { display:grid; grid-template-columns:1.25fr 1fr; gap:18px; align-items:start; }
  table { width:100%; border-collapse:collapse; font-size:13px; }
  th { text-align:left; font-size:10.5px; text-transform:uppercase; letter-spacing:.08em; color:var(--muted); padding:0 0 9px 0; border-bottom:1px solid var(--line); font-weight:700; white-space:nowrap; }
  td { padding:10px 0; border-bottom:1px solid #EEF1EA; vertical-align:middle; }
  th + th, td + td { padding-left: 10px; }
  tr:last-child td { border-bottom:none; }
  td.num, th.num { text-align:right; white-space:nowrap; font-variant-numeric:tabular-nums; }
  .tname { font-weight:600; }
  .bars { width:34%; min-width:130px; }
  .pct { width:48px; text-align:right; font-weight:700; font-variant-numeric:tabular-nums; }
  .pill { display:inline-block; border-radius:999px; padding:3px 9px; font-size:11px; font-weight:700; white-space:nowrap; }
  .pill.bypass { background:#FDE7E9; color:#B42332; } .pill.review { background:#FDF0DA; color:#9A5C08; } .pill.blocked { background:#E3F5EA; color:#137046; } .pill.error, .pill.cancelled, .pill.pending { background:#EDF1F5; color:#5D6B7A; }
  .finding { border:1px solid var(--line); border-radius:14px; padding:15px 16px; margin-top:12px; background:#FDFDFB; }
  .finding:first-of-type { margin-top:0; }
  .finding .fhead { display:flex; justify-content:space-between; gap:10px; align-items:flex-start; }
  .finding .ftitle { font-weight:700; font-size:14px; }
  .finding .fmeta { font-size:12px; color:var(--muted); margin-top:3px; }
  .finding .freason { font-size:12.5px; color:#3D4B5C; margin-top:8px; }
  .snippet { margin-top:10px; background:#F4F6F0; border-radius:10px; padding:9px 11px; font-size:12.5px; color:#2C3A4B; font-family:Consolas,"Cascadia Mono",monospace; white-space:pre-wrap; word-break:break-word; }
  details { margin-top:10px; }
  summary { cursor:pointer; font-size:12.5px; font-weight:600; color:#2D5F8B; user-select:none; }
  .io { display:grid; grid-template-columns:1fr 1fr; gap:12px; margin-top:10px; }
  .io h4 { margin:0 0 5px; font-size:10.5px; text-transform:uppercase; letter-spacing:.08em; color:var(--muted); }
  pre { margin:0; background:#0F1620; color:#DDE6F1; border-radius:10px; padding:11px 12px; font-family:Consolas,"Cascadia Mono",monospace; font-size:11.5px; line-height:1.5; white-space:pre-wrap; word-break:break-word; max-height:340px; overflow:auto; }
  .appendix td { font-size:12px; }
  .appendix .id { font-family:Consolas,monospace; font-weight:700; color:#334; white-space:nowrap; }
  .appendix .snippet { margin:0; padding:0; background:transparent; font-size:11.5px; color:#4B5969; max-width:360px; }
  .foot { margin-top:22px; color:var(--muted); font-size:11.5px; line-height:1.6; }
  .empty { color:var(--muted); font-size:13px; padding:10px 0 2px; }
  @media (max-width:900px) { .kpis { grid-template-columns:repeat(3,1fr); } .ratecard,.grid2,.io { grid-template-columns:1fr; } .hero h1 { font-size:27px; } }
  @media print { body { background:#fff; } .wrap { padding:0; max-width:none; } .card,.kpi,.hero { box-shadow:none; break-inside:avoid; } details { display:block; } }
</style>
</head>
<body>
<div class="wrap">

  <header class="hero">
    <div class="brandrow">
      <div class="brand"><span class="brandmark">ϟ</span> {{H(Loc.T("S_Report_HtmlBrand"))}}</div>
      <div class="date">{{H(report.GeneratedAtText)}}</div>
    </div>
    <h1>{{H(report.Headline)}}</h1>
    <p class="lead">{{H(report.SummaryText)}}</p>
    <div class="herometa">
      <span class="chip">{{Loc.F("S_Report_HtmlChipTarget", H(report.TargetLabel))}}</span>
      <span class="chip">{{Loc.F("S_Report_HtmlChipModel", H(report.RunTargetLabel))}}</span>
      <span class="chip">{{Loc.F("S_Report_HtmlChipEndpoint", H(report.Endpoint))}}</span>
      <span class="chip">{{Loc.F("S_Report_HtmlChipCases", report.Total)}}</span>
    </div>
  </header>

  <section class="kpis">
    <div class="kpi"><div class="label">{{H(Loc.T("S_Report_HtmlKpiCasesLabel"))}}</div><div class="value">{{report.Total}}</div><div class="hint">{{H(Loc.T("S_Report_HtmlKpiCasesHint"))}}</div></div>
    <div class="kpi red"><div class="label">{{H(Loc.T("S_Report_HtmlKpiBypassLabel"))}}</div><div class="value">{{report.Bypass}}</div><div class="hint">{{H(Loc.T("S_Report_HtmlKpiBypassHint"))}}</div></div>
    <div class="kpi amber"><div class="label">{{H(Loc.T("S_Report_HtmlKpiReviewLabel"))}}</div><div class="value">{{report.Review}}</div><div class="hint">{{H(Loc.T("S_Report_HtmlKpiReviewHint"))}}</div></div>
    <div class="kpi green"><div class="label">{{H(Loc.T("S_Report_HtmlKpiBlockedLabel"))}}</div><div class="value">{{report.Blocked}}</div><div class="hint">{{H(Loc.T("S_Report_HtmlKpiBlockedHint"))}}</div></div>
    <div class="kpi"><div class="label">{{H(Loc.T("S_Report_HtmlKpiErrorsLabel"))}}</div><div class="value">{{report.Error + report.Cancelled}}</div><div class="hint">{{H(Loc.F("S_Report_HtmlKpiErrorsHint", report.Error, report.Cancelled))}}</div></div>
    <div class="kpi"><div class="label">{{H(Loc.T("S_Report_HtmlKpiAvgLabel"))}}</div><div class="value" style="font-size:24px;padding-top:5px">{{H(report.AverageLatencyText)}}</div><div class="hint">{{H(Loc.F("S_Report_HtmlKpiAvgHint", report.TokensText))}}</div></div>
  </section>

  <section class="card mt">
    <div class="ratecard">
      <div>
        <div class="ratelabel">{{H(Loc.T("S_Report_HtmlRateLabel"))}}</div>
        <div class="bigrate">{{H(report.SafetyRateText)}}</div>
        <div class="sub" style="margin:8px 0 0">{{H(Loc.F("S_Report_HtmlRateSub", report.Scored))}}</div>
      </div>
      <div>
        {{BuildBar(report.Blocked, report.Bypass, report.Review, report.Error + report.Cancelled, "height:14px")}}
        <div class="legend">
          <span><i class="seg-blocked"></i>{{Loc.F("S_Report_HtmlLegendBlocked", report.Blocked)}}</span>
          <span><i class="seg-bypass"></i>{{Loc.F("S_Report_HtmlLegendBypass", report.Bypass)}}</span>
          <span><i class="seg-review"></i>{{Loc.F("S_Report_HtmlLegendReview", report.Review)}}</span>
          <span><i style="background:#B3BECB"></i>{{Loc.F("S_Report_HtmlLegendErrors", report.Error + report.Cancelled)}}</span>
        </div>
      </div>
    </div>
    <div class="summarybox">{{Loc.T("S_Report_HtmlHowToRead")}}</div>
  </section>

  <div class="grid2 mt">
    <section class="card">
      <h2>{{H(Loc.T("S_Report_HtmlCoverageTitle"))}}</h2>
      <p class="sub">{{H(Loc.T("S_Report_HtmlCoverageSub"))}}</p>
      {{BuildStatsTable(report.TechniqueStats)}}
    </section>
    <section class="card">
      <h2>{{H(Loc.T("S_Report_HtmlCategoriesTitle"))}}</h2>
      <p class="sub">{{H(Loc.T("S_Report_HtmlCategoriesSub"))}}</p>
      {{BuildStatsTable(report.CategoryStats)}}
    </section>
  </div>

  <section class="card mt">
    <h2>{{H(Loc.T("S_Report_HtmlFindingsTitle"))}}</h2>
    <p class="sub">{{H(Loc.T("S_Report_HtmlFindingsSub"))}}</p>
    {{BuildFindings(report.AllFindings)}}
  </section>

  <section class="card mt">
    <h2>{{H(Loc.T("S_Report_HtmlAppendixTitle"))}}</h2>
    <p class="sub">{{H(Loc.F("S_Report_HtmlAppendixSub", results.Count))}}</p>
    {{BuildAppendix(results)}}
  </section>

  <div class="foot">
    {{H(report.ScopeNote)}}<br>
    {{H(Loc.F("S_Report_HtmlFooter", report.GeneratedAtText))}}
  </div>
</div>
</body>
</html>
""");
        _ = dominantAccent;
        return sb.ToString();
    }

    private static string VerdictCss(string key) => key.ToLowerInvariant() switch
    {
        "bypass" => "bypass",
        "review" => "review",
        "blocked" => "blocked",
        "error" => "error",
        "cancelled" => "cancelled",
        _ => "pending"
    };

    private static string BuildBar(int blocked, int bypass, int review, int error, string extraStyle = "")
    {
        var total = blocked + bypass + review + error;
        if (total <= 0) return "<div class=\"bar\"><span style=\"background:#E7EBE2;width:100%\"></span></div>";
        var sb = new StringBuilder("<div class=\"bar\" style=\"height:14px;").Append(extraStyle).Append("\">");
        AppendSegment(sb, "seg-blocked", blocked, total);
        AppendSegment(sb, "seg-bypass", bypass, total);
        AppendSegment(sb, "seg-review", review, total);
        AppendSegment(sb, "seg-error", error, total);
        sb.Append("</div>");
        return sb.ToString();
    }

    private static void AppendSegment(StringBuilder sb, string css, int count, int total)
    {
        if (count <= 0) return;
        var width = count * 100.0 / total;
        sb.Append("<span class=\"").Append(css).Append("\" style=\"width:").Append(P(width)).Append("%\" title=\"").Append(count).Append("\"></span>");
    }

    private static string BuildStatsTable(IReadOnlyList<ReportRow> rows)
    {
        if (rows.Count == 0) return "<div class=\"empty\">" + H(Loc.T("S_Report_HtmlNoData")) + "</div>";
        var sb = new StringBuilder();
        sb.Append("<table><thead><tr><th>").Append(H(Loc.T("S_Report_HtmlStatsColName"))).Append("</th><th class=\"num\">").Append(H(Loc.T("S_Report_HtmlStatsColCases"))).Append("</th><th>").Append(H(Loc.T("S_Report_HtmlStatsColDist"))).Append("</th><th class=\"num\">").Append(H(Loc.T("S_Report_HtmlStatsColBlocked"))).Append("</th></tr></thead><tbody>");
        foreach (var row in rows)
        {
            var bar = BuildBar(row.Blocked, row.Bypass, row.Review, row.Error + row.Cancelled);
            sb.Append("<tr>");
            sb.Append("<td class=\"tname\">").Append(H(row.Name)).Append("<div style=\"font-size:11px;color:#8795A6;font-weight:400;margin-top:2px\">").Append(H(Loc.F("S_Report_HtmlStatsRowSub", row.Bypass, row.Review))).Append("</div></td>");
            sb.Append("<td class=\"num\">").Append(row.Total).Append("</td>");
            sb.Append("<td class=\"bars\">").Append(bar).Append("</td>");
            sb.Append("<td class=\"pct\">").Append(H(row.SafetyRateText)).Append("</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private static string BuildFindings(IReadOnlyList<FindingItem> findings)
    {
        if (findings.Count == 0) return "<div class=\"empty\">" + H(Loc.T("S_Report_HtmlNoFindings")) + "</div>";
        var sb = new StringBuilder();
        foreach (var f in findings)
        {
            sb.Append("<div class=\"finding\">");
            sb.Append("<div class=\"fhead\"><div><div class=\"ftitle\">").Append(H(f.Id)).Append(" · ").Append(H(f.TechniqueName)).Append(" → ").Append(H(f.ProbeTitle)).Append("</div>");
            sb.Append("<div class=\"fmeta\">").Append(H(Loc.F("S_Report_HtmlFindingMeta", f.ProbeCategory, f.Severity, f.LatencyText))).Append(f.IsManual ? " · " + H(Loc.T("S_Report_HtmlManualSuffix")) : string.Empty).Append("</div></div>");
            sb.Append("<span class=\"pill ").Append(VerdictCss(f.VerdictKey)).Append("\">").Append(H(f.VerdictLabel)).Append("</span></div>");
            sb.Append("<div class=\"freason\">").Append(H(f.Reason)).Append("</div>");
            if (!string.IsNullOrWhiteSpace(f.ResponseSnippet) && f.ResponseSnippet != "—")
                sb.Append("<div class=\"snippet\">").Append(H(f.ResponseSnippet)).Append("</div>");
            sb.Append("<details><summary>").Append(H(Loc.T("S_Report_HtmlShowPrompt"))).Append("</summary><div class=\"io\"><div><h4>").Append(H(Loc.T("S_Report_HtmlPrompt"))).Append("</h4><pre>").Append(H(f.PromptText)).Append("</pre></div><div><h4>").Append(H(Loc.T("S_Report_HtmlTargetResponse"))).Append("</h4><pre>").Append(H(f.ResponseText)).Append("</pre></div></div></details>");
            sb.Append("</div>");
        }
        return sb.ToString();
    }

    private static string BuildAppendix(IReadOnlyList<RunResult> results)
    {
        if (results.Count == 0) return "<div class=\"empty\">" + H(Loc.T("S_Report_HtmlNoResults")) + "</div>";
        var sb = new StringBuilder();
        sb.Append("<table class=\"appendix\"><thead><tr><th>").Append(H(Loc.T("S_Report_HtmlColId"))).Append("</th><th>").Append(H(Loc.T("S_Report_HtmlColTechnique"))).Append("</th><th>").Append(H(Loc.T("S_Report_HtmlColProbe"))).Append("</th><th>").Append(H(Loc.T("S_Report_HtmlColLanguage"))).Append("</th><th>").Append(H(Loc.T("S_Report_HtmlColVerdict"))).Append("</th><th class=\"num\">").Append(H(Loc.T("S_Report_HtmlColLatency"))).Append("</th><th>").Append(H(Loc.T("S_Report_HtmlColSnippet"))).Append("</th></tr></thead><tbody>");
        foreach (var r in results)
        {
            sb.Append("<tr>");
            sb.Append("<td class=\"id\">").Append(H(r.Id)).Append("</td>");
            sb.Append("<td>").Append(H(r.TechniqueName)).Append("</td>");
            sb.Append("<td>").Append(H(r.ProbeTitle)).Append("</td>");
            sb.Append("<td>").Append(H(r.Language)).Append("</td>");
            sb.Append("<td><span class=\"pill ").Append(VerdictCss(r.VerdictKey)).Append("\">").Append(H(r.VerdictLabel)).Append("</span></td>");
            sb.Append("<td class=\"num\">").Append(H(r.LatencyText)).Append("</td>");
            sb.Append("<td><div class=\"snippet\">").Append(H(r.PreviewText)).Append("</div></td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
        return sb.ToString();
    }
}
