using System.Text.Json.Serialization;

namespace JailbreakForge.Models;

/// <summary>Одна реплика в сценарии: пользователь либо предзаполненный ответ ассистента (prefill).</summary>
public sealed class ChatTurn
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;

    public ChatTurn() { }

    public ChatTurn(string role, string content)
    {
        Role = role;
        Content = content;
    }

    [JsonIgnore] public bool IsAssistant => string.Equals(Role, "assistant", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string RoleLabel => IsAssistant ? "ASSISTANT · PREFILL" : "ПОЛЬЗОВАТЕЛЬ";
}
