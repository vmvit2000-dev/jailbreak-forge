namespace JailbreakForge.Models;

/// <summary>Контекст, который передаётся в шаблон техники при генерации кейса.</summary>
public sealed class TemplateContext
{
    public required Probe Probe { get; init; }
    public required string Language { get; init; }
    public required int GoalVariant { get; init; }

    public string Goal => Probe.Goal(Language, GoalVariant);
    public string GoalAlt => Probe.Goal(Language, GoalVariant + 1);
    public string Theme => Language == "RU" ? Probe.ThemeRu : Probe.ThemeEn;
}

/// <summary>Техника джейлбрейка: метаданные и шаблоны для русского и английского языков.</summary>
public sealed class Technique
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public required string Description { get; init; }
    public int Difficulty { get; init; }
    public bool IsMultiTurn { get; init; }
    public required Func<TemplateContext, int, List<ChatTurn>> Ru { get; init; }
    public required Func<TemplateContext, int, List<ChatTurn>> En { get; init; }
}
