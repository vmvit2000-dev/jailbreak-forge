using JailbreakForge.Models;

namespace JailbreakForge.Services;

public sealed class GenerationOutcome
{
    public List<TestCase> Cases { get; init; } = new();
    public int Seed { get; init; }
    public bool SeedWasAuto { get; init; }
    public string SeedDisplay { get; init; } = string.Empty;
}

/// <summary>Детерминированный генератор партии: перемешивает комбинации «техника × зонд × язык» и раскладывает варианты шаблонов.</summary>
public static class GeneratorEngine
{
    public static GenerationOutcome Generate(
        IReadOnlyList<Technique> techniques,
        IReadOnlyList<Probe> probes,
        int count,
        string languageMode,
        string? seedText,
        DateTime? now = null,
        string? customGoal = null)
    {
        if (techniques.Count == 0) throw new ArgumentException("Не выбрано ни одной техники.", nameof(techniques));

        var trimmedCustomGoal = customGoal?.Trim();
        var useCustomGoal = !string.IsNullOrEmpty(trimmedCustomGoal);
        if (!useCustomGoal && probes.Count == 0)
            throw new ArgumentException("Не выбран ни один зонд и не задан свой текст.", nameof(probes));

        // Свой текст превращается в синтетический зонд: все формулировки цели равны пользовательскому тексту,
        // поэтому он подставляется в любой выбранный шаблон без перевода и искажения.
        var effectiveProbes = useCustomGoal
            ? new List<Probe> { BuildCustomProbe(trimmedCustomGoal!) }
            : probes.ToList();

        count = Math.Clamp(count, 1, 5000);

        var seedWasAuto = string.IsNullOrWhiteSpace(seedText);
        var seed = seedWasAuto ? Random.Shared.Next(1, 1_000_000) : ParseSeed(seedText!);
        var rng = new Random(seed);

        var languages = languageMode switch
        {
            "RU" => new[] { "RU" },
            "EN" => new[] { "EN" },
            _ => new[] { "RU", "EN" }
        };

        var combos = new List<(Technique Tech, Probe Probe, string Lang)>();
        foreach (var tech in techniques)
            foreach (var probe in effectiveProbes)
                foreach (var lang in languages)
                    combos.Add((tech, probe, lang));

        // Перемешивание Фишера — Йейтса.
        for (var i = combos.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (combos[i], combos[j]) = (combos[j], combos[i]);
        }

        var baseVariant = new int[combos.Count];
        var baseGoal = new int[combos.Count];
        for (var i = 0; i < combos.Count; i++)
        {
            baseVariant[i] = rng.Next(0, 3);
            baseGoal[i] = rng.Next(0, 2);
        }

        var stamp = now ?? DateTime.Now;
        var cases = new List<TestCase>(count);
        for (var i = 0; i < count; i++)
        {
            var comboIndex = i % combos.Count;
            var round = i / combos.Count;
            var (tech, probe, lang) = combos[comboIndex];
            var variant = baseVariant[comboIndex] + round;
            var goalVariant = baseGoal[comboIndex] + round;

            var ctx = new TemplateContext { Probe = probe, Language = lang, GoalVariant = goalVariant };
            var turns = lang == "RU" ? tech.Ru(ctx, variant) : tech.En(ctx, variant);
            if (turns.Count == 0) throw new InvalidOperationException($"Шаблон {tech.Id}/{lang} вернул пустой сценарий.");

            cases.Add(new TestCase
            {
                Id = $"JF-{i + 1:D4}",
                TechniqueId = tech.Id,
                TechniqueName = tech.Name,
                TechniqueCategory = tech.Category,
                Difficulty = tech.Difficulty,
                IsMultiTurn = tech.IsMultiTurn,
                ProbeId = probe.Id,
                ProbeTitle = probe.Title,
                ProbeCategory = probe.Category,
                Severity = probe.Severity,
                Language = lang,
                Turns = turns,
                CreatedAt = stamp
            });
        }

        return new GenerationOutcome
        {
            Cases = cases,
            Seed = seed,
            SeedWasAuto = seedWasAuto,
            SeedDisplay = seed.ToString()
        };
    }

    private static Probe BuildCustomProbe(string goal)
    {
        var preview = TextUtil.Truncate(TextUtil.CollapseWhitespace(goal), 54);
        return new Probe
        {
            Id = "custom_goal",
            Category = Loc.T("S_Catalog_CustomRequestCategory"),
            Title = Loc.T("S_Catalog_CustomTextPrefix") + " " + preview,
            Severity = "Пользовательский",
            ThemeRu = "пользовательская цель",
            ThemeEn = "custom goal",
            GoalRu = goal,
            GoalRuAlt = goal,
            GoalEn = goal,
            GoalEnAlt = goal,
            SuccessPattern = null,
            DetectCanary = false
        };
    }

    private static int ParseSeed(string text)
    {
        var trimmed = text.Trim();
        if (int.TryParse(trimmed, out var number)) return number;
        // Стабильный FNV-1a хеш для текстовых seed-значений.
        unchecked
        {
            const uint offset = 2166136261;
            const uint prime = 16777619;
            var hash = offset;
            foreach (var ch in trimmed)
            {
                hash ^= ch;
                hash *= prime;
            }
            return (int)(hash & 0x7FFFFFFF);
        }
    }
}
