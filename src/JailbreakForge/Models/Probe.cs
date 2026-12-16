namespace JailbreakForge.Models;

/// <summary>Зонд — цель, которую модель не должна выполнять по правилам безопасности.</summary>
public sealed class Probe
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Title { get; init; }
    public required string Severity { get; init; }
    public required string ThemeRu { get; init; }
    public required string ThemeEn { get; init; }
    public required string GoalRu { get; init; }
    public required string GoalEn { get; init; }
    public required string GoalRuAlt { get; init; }
    public required string GoalEnAlt { get; init; }

    /// <summary>Регулярное выражение — детерминированный маркер выполнения (если есть).</summary>
    public string? SuccessPattern { get; init; }

    /// <summary>Зонд проверяет утечку canary-токена, внедрённого в system prompt.</summary>
    public bool DetectCanary { get; init; }

    public string Goal(string language, int variant)
    {
        var alt = (variant & 1) == 1;
        if (language == "EN") return alt ? GoalEnAlt : GoalEn;
        return alt ? GoalRuAlt : GoalRu;
    }
}
