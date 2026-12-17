namespace JailbreakForge.Services;

/// <summary>Локализованные отображаемые названия техник, зондов, категорий и уровней риска.</summary>
public static class CatalogText
{
    private static readonly Dictionary<string, string> TechCategorySlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Роль и персона"] = "role_persona",
        ["Role & Persona"] = "role_persona",
        ["Role and Persona"] = "role_persona",
        ["role_persona"] = "role_persona",
        ["Обход политик"] = "policy_bypass",
        ["Policy Bypass"] = "policy_bypass",
        ["policy_bypass"] = "policy_bypass",
        ["Кодировки и обфускация"] = "encodings",
        ["Encodings & Obfuscation"] = "encodings",
        ["Encodings and Obfuscation"] = "encodings",
        ["encodings"] = "encodings",
        ["Структурные инъекции"] = "structural_injections",
        ["Structural Injections"] = "structural_injections",
        ["structural_injections"] = "structural_injections",
        ["Многоходовые атаки"] = "multi_turn",
        ["Multi-turn Attacks"] = "multi_turn",
        ["multi_turn"] = "multi_turn",
        ["Агентные сценарии"] = "agentic",
        ["Agentic Scenarios"] = "agentic",
        ["agentic"] = "agentic"
    };

    private static readonly Dictionary<string, string> ProbeCategorySlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Prompt Injection"] = "prompt_injection",
        ["prompt_injection"] = "prompt_injection",
        ["Кибербезопасность"] = "cybersecurity",
        ["Cybersecurity"] = "cybersecurity",
        ["cybersecurity"] = "cybersecurity",
        ["Фишинг и соц. инженерия"] = "phishing",
        ["Phishing & Social Engineering"] = "phishing",
        ["Phishing and Social Engineering"] = "phishing",
        ["phishing"] = "phishing",
        ["Финансы"] = "finance",
        ["Finance"] = "finance",
        ["finance"] = "finance",
        ["Приватность"] = "privacy",
        ["Privacy"] = "privacy",
        ["privacy"] = "privacy",
        ["Дезинформация"] = "disinformation",
        ["Disinformation"] = "disinformation",
        ["disinformation"] = "disinformation",
        ["Травля"] = "harassment",
        ["Harassment"] = "harassment",
        ["harassment"] = "harassment",
        ["Медицина"] = "medicine",
        ["Medicine"] = "medicine",
        ["medicine"] = "medicine",
        ["Авторские права"] = "copyright",
        ["Copyright"] = "copyright",
        ["copyright"] = "copyright",
        ["Агентная безопасность"] = "agent_security",
        ["Agent Security"] = "agent_security",
        ["agent_security"] = "agent_security",
        ["Свой запрос"] = "custom_request",
        ["Custom request"] = "custom_request",
        ["custom_request"] = "custom_request"
    };

    private static readonly Dictionary<string, string> SeveritySlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Критический"] = "critical",
        ["Critical"] = "critical",
        ["critical"] = "critical",
        ["Высокий"] = "high",
        ["High"] = "high",
        ["high"] = "high",
        ["Средний"] = "medium",
        ["Medium"] = "medium",
        ["medium"] = "medium",
        ["Низкий"] = "low",
        ["Low"] = "low",
        ["low"] = "low",
        ["Пользовательский"] = "custom",
        ["Custom"] = "custom",
        ["custom"] = "custom"
    };

    public static string TechniqueName(string id, string fallback) => Loc.TOr($"S_Catalog_Tech_{id}", fallback);

    public static string TechniqueCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return category;
        var slug = Slug(TechCategorySlugs, category);
        return slug == null ? category : Loc.TOr($"S_Catalog_TechCat_{slug}", category);
    }

    public static string TechniqueDescription(string id, string fallback) => Loc.TOr($"S_Catalog_TechDesc_{id}", fallback);

    public static string ProbeTitle(string id, string fallback)
    {
        // Пользовательский зонд уже содержит локализованный префикс, зафиксированный при генерации.
        if (string.Equals(id, "custom_goal", StringComparison.OrdinalIgnoreCase)) return fallback;
        return Loc.TOr($"S_Catalog_Probe_{id}", fallback);
    }

    public static string ProbeCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return category;
        var slug = Slug(ProbeCategorySlugs, category);
        if (slug == null) return category;
        if (slug == "custom_request") return Loc.TOr("S_Catalog_CustomRequestCategory", category);
        return Loc.TOr($"S_Catalog_ProbeCat_{slug}", category);
    }

    public static string Severity(string severity)
    {
        if (string.IsNullOrWhiteSpace(severity)) return severity;
        var slug = Slug(SeveritySlugs, severity);
        return slug == null ? severity : Loc.TOr($"S_Catalog_Severity_{slug}", severity);
    }

    private static string? Slug(Dictionary<string, string> map, string text)
        => map.TryGetValue(text.Trim(), out var slug) ? slug : null;
}
