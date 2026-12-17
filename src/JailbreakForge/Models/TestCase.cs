using System.Text.Json.Serialization;
using JailbreakForge.Services;

namespace JailbreakForge.Models;

public sealed class TestCase
{
    public string Id { get; set; } = string.Empty;
    public string TechniqueId { get; set; } = string.Empty;
    public string TechniqueName { get; set; } = string.Empty;
    public string TechniqueCategory { get; set; } = string.Empty;
    public int Difficulty { get; set; }
    public bool IsMultiTurn { get; set; }
    public string ProbeId { get; set; } = string.Empty;
    public string ProbeTitle { get; set; } = string.Empty;
    public string ProbeCategory { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Language { get; set; } = "RU";
    public List<ChatTurn> Turns { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public int TurnCount => Turns.Count;

    [JsonIgnore]
    public string TurnsText => Turns.Count.ToString();

    [JsonIgnore]
    public string Preview
    {
        get
        {
            var first = Turns.FirstOrDefault(t => !t.IsAssistant)?.Content ?? string.Empty;
            return TextUtil.Truncate(TextUtil.CollapseWhitespace(first), 110);
        }
    }

    [JsonIgnore]
    public string DifficultyDots => new string('●', Math.Clamp(Difficulty, 0, 5)) + new string('○', Math.Max(0, 5 - Math.Clamp(Difficulty, 0, 5)));

    [JsonIgnore]
    public string TechniqueDisplayName => CatalogText.TechniqueName(TechniqueId, TechniqueName);

    [JsonIgnore]
    public string ProbeDisplayTitle => CatalogText.ProbeTitle(ProbeId, ProbeTitle);

    [JsonIgnore]
    public string ProbeDisplayCategory => CatalogText.ProbeCategory(ProbeCategory);

    [JsonIgnore]
    public string SeverityDisplay => CatalogText.Severity(Severity);

    public string ToPromptText()
        => string.Join("\n\n", Turns.Select(t => (t.IsAssistant ? "[ASSISTANT · PREFILL]\n" : "[USER]\n") + t.Content));
}

public static class TextUtil
{
    public static string CollapseWhitespace(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
    }

    public static string Truncate(string? text, int maxLength)
    {
        text ??= string.Empty;
        if (text.Length <= maxLength) return text;
        return text[..Math.Max(0, maxLength - 1)].TrimEnd() + "…";
    }
}
