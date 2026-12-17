using System.Text.Json.Serialization;
using JailbreakForge.Services;

namespace JailbreakForge.Models;

/// <summary>Одна реплика в сценарии: пользователь либо предзаполненный ответ ассистента (prefill).</summary>
public sealed class ChatTurn : ObservableObject
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;

    public ChatTurn() => Loc.LanguageChanged += OnLanguageChanged;

    public ChatTurn(string role, string content)
    {
        Role = role;
        Content = content;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(RoleLabel));

    [JsonIgnore] public bool IsAssistant => string.Equals(Role, "assistant", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string RoleLabel => IsAssistant ? "ASSISTANT · PREFILL" : Loc.T("S_Common_RoleUser");
}
