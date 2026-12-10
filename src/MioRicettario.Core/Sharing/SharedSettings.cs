using System.Text.Json;
using System.Text.Json.Serialization;
using MioRicettario.Core.Ai;

namespace MioRicettario.Core.Sharing;

/// <summary>
/// Impostazioni di chi ha creato il ricettario condiviso, salvate nella sua cartella su Drive
/// (file <see cref="FileName"/>): chi è invitato usa in automatico la stessa AI.
/// La cartella è visibile solo alle persone invitate.
/// </summary>
public sealed class SharedSettings
{
    public const string FileName = "impostazioni-condivise.json";

    [JsonPropertyName("ownerName")] public string? OwnerName { get; set; }
    [JsonPropertyName("ownerEmail")] public string? OwnerEmail { get; set; }
    [JsonPropertyName("aiProvider")] public AiProvider AiProvider { get; set; }
    [JsonPropertyName("aiMode")] public AiMode AiMode { get; set; } = AiMode.SeServe;
    [JsonPropertyName("aiKey")] public string? AiKey { get; set; }
    [JsonPropertyName("aiModel")] public string? AiModel { get; set; }
    [JsonPropertyName("updatedAtUtc")] public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static SharedSettings FromAi(AiSettings ai, string? ownerName, string? ownerEmail) => new()
    {
        OwnerName = ownerName,
        OwnerEmail = ownerEmail,
        AiProvider = string.IsNullOrWhiteSpace(ai.ApiKey) ? AiProvider.Nessuno : ai.Provider,
        AiMode = ai.Mode,
        AiKey = string.IsNullOrWhiteSpace(ai.ApiKey) ? null : ai.ApiKey.Trim(),
        AiModel = string.IsNullOrWhiteSpace(ai.Model) ? null : ai.Model.Trim(),
    };

    public bool HasAi => AiProvider != AiProvider.Nessuno && !string.IsNullOrWhiteSpace(AiKey);

    public AiSettings ToAi() => new(AiProvider, AiKey ?? "", AiModel, AiMode);

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static SharedSettings? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<SharedSettings>(json, Options); }
        catch (JsonException) { return null; }
    }
}
