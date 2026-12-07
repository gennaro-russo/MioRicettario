using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MioRicettario.Core.Models;

public static class RecipeJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(Recipe recipe) => JsonSerializer.Serialize(recipe, Options);

    public static Recipe? Deserialize(string json) => JsonSerializer.Deserialize<Recipe>(json, Options);

    public static string SerializeMany(IEnumerable<Recipe> recipes) =>
        JsonSerializer.Serialize(new RecipeBackup { Recipes = recipes.ToList() }, Options);

    public static List<Recipe> DeserializeMany(string json)
    {
        var trimmed = json.TrimStart();
        if (trimmed.StartsWith('['))
            return JsonSerializer.Deserialize<List<Recipe>>(json, Options) ?? [];
        return JsonSerializer.Deserialize<RecipeBackup>(json, Options)?.Recipes ?? [];
    }

    private sealed class RecipeBackup
    {
        public string App { get; set; } = "MioRicettario";
        public int Version { get; set; } = 1;
        public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
        public List<Recipe> Recipes { get; set; } = [];
    }
}
