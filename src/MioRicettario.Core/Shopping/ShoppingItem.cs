using System.Text.Json;
using System.Text.Json.Serialization;

namespace MioRicettario.Core.Shopping;

/// <summary>Una voce della lista della spesa.</summary>
public sealed class ShoppingItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Cosa comprare, es. "farina 00".</summary>
    public string Name { get; set; } = "";

    /// <summary>Quantità leggibile, es. "500 g", "2", "500 g + 1 cucchiaio". Vuota se non serve.</summary>
    public string? Quantity { get; set; }

    /// <summary>Reparto del supermercato (vedi <see cref="ShoppingAisles"/>).</summary>
    public string Aisle { get; set; } = ShoppingAisles.Other;

    /// <summary>Ricette per cui serve (titoli), per ricordarsi il perché.</summary>
    public List<string> ForRecipes { get; set; } = [];

    public bool IsChecked { get; set; }
    public string? AddedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Voce cancellata: resta come "lapide" per propagare la cancellazione all'altro telefono.</summary>
    public bool IsDeleted { get; set; }

    [JsonIgnore]
    public string Display => string.IsNullOrWhiteSpace(Quantity) ? Name : $"{Name} – {Quantity}";

    public void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    public ShoppingItem Clone() => (ShoppingItem)MemberwiseClone() is var c ? WithList(c) : c;
    private ShoppingItem WithList(ShoppingItem c) { c.ForRecipes = [.. ForRecipes]; return c; }
}

/// <summary>File della lista condivisa su Drive e unione tra due copie.</summary>
public static class ShoppingListSync
{
    public const string FileName = "lista-spesa.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string Serialize(IEnumerable<ShoppingItem> items) => JsonSerializer.Serialize(items.ToList(), Options);

    public static List<ShoppingItem> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<ShoppingItem>>(json, Options) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>
    /// Unisce la lista locale e quella remota voce per voce: vince la modifica più recente.
    /// Le lapidi più vecchie di 30 giorni vengono eliminate.
    /// </summary>
    public static List<ShoppingItem> Merge(IEnumerable<ShoppingItem> local, IEnumerable<ShoppingItem> remote)
    {
        var result = new Dictionary<Guid, ShoppingItem>();
        foreach (var item in local.Concat(remote))
        {
            if (!result.TryGetValue(item.Id, out var existing) || item.UpdatedAtUtc > existing.UpdatedAtUtc)
                result[item.Id] = item;
        }
        var limit = DateTime.UtcNow.AddDays(-30);
        return result.Values.Where(i => !i.IsDeleted || i.UpdatedAtUtc > limit)
            .OrderBy(i => i.CreatedAtUtc).ToList();
    }
}
