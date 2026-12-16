using System.Text.Json;
using MioRicettario.Core.Models;
using MioRicettario.Core.Shopping;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Menus;

/// <summary>Una ricetta del menu, con le porzioni (o la dose ×N per le ricette senza porzioni).</summary>
public sealed class MenuEntry
{
    public Guid RecipeId { get; set; }

    /// <summary>Porzioni da preparare. Null = quelle del menu (ospiti) o, se non indicate, la dose della ricetta.</summary>
    public int? Servings { get; set; }
}

/// <summary>
/// Un menu: un gruppo di ricette per un'occasione (es. "Natale – pranzo"), con la sua lista della spesa.
/// Si sincronizza su Drive come le ricette (file <see cref="MenuSync.FileName"/>).
/// </summary>
public sealed class Menu
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";

    /// <summary>Pranzo, Cena, Colazione… (vedi <see cref="MenuOccasions"/>).</summary>
    public string? Occasion { get; set; }

    public string? Description { get; set; }

    /// <summary>Giorno in cui si fa il menu (facoltativo).</summary>
    public DateTime? Date { get; set; }

    /// <summary>Numero di persone: è la dose predefinita delle ricette che indicano le porzioni.</summary>
    public int? Guests { get; set; }

    public List<MenuEntry> Entries { get; set; } = [];

    /// <summary>Altre cose da comprare per questo menu (es. spumante, tovaglioli rossi).</summary>
    public List<string> ExtraItems { get; set; } = [];

    /// <summary>Voci della spesa del menu già prese (chiave dell'alimento).</summary>
    public List<string> CheckedItems { get; set; } = [];

    public string? AddedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }

    public void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    public Menu Clone() => MenuSync.Deserialize(MenuSync.Serialize([this]))[0];

    /// <summary>Porzioni effettive di una ricetta del menu (null = dose della ricetta così com'è).</summary>
    public int? ServingsFor(MenuEntry entry, Recipe recipe) =>
        entry.Servings is > 0 ? entry.Servings
        : Guests is > 0 && recipe.Servings is > 0 ? Guests
        : null;
}

public static class MenuOccasions
{
    public static readonly IReadOnlyList<string> All =
        ["Pranzo", "Cena", "Colazione", "Brunch", "Aperitivo", "Merenda", "Buffet", "Festa", "Settimana"];
}

/// <summary>Lista della spesa di un menu: somma gli ingredienti di tutte le ricette, più le voci extra.</summary>
public static class MenuShopping
{
    public static List<ShoppingItem> Build(Menu menu, IReadOnlyDictionary<Guid, Recipe> recipes)
    {
        var all = new List<ShoppingItem>();
        foreach (var entry in menu.Entries)
        {
            if (!recipes.TryGetValue(entry.RecipeId, out var recipe) || recipe.IsDeleted) continue;
            all.AddRange(ShoppingListBuilder.FromRecipe(recipe, menu.ServingsFor(entry, recipe)));
        }
        foreach (var extra in menu.ExtraItems)
            if (ShoppingListBuilder.ParseLine(extra) is { } item)
            {
                item.ForRecipes.Add("extra");
                all.Add(item);
            }

        var combined = ShoppingListBuilder.Combine(all);
        var done = menu.CheckedItems.ToHashSet();
        foreach (var item in combined) item.IsChecked = done.Contains(ShoppingListBuilder.Key(item.Name));
        return combined
            .OrderBy(i => ShoppingAisles.Order(i.Aisle))
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Testo da condividere: il menu con le portate e la sua lista della spesa.</summary>
    public static string ToText(Menu menu, IReadOnlyDictionary<Guid, Recipe> recipes, bool withShopping)
    {
        var lines = new List<string> { "🍽 " + menu.Name };
        var info = new List<string>();
        if (!string.IsNullOrWhiteSpace(menu.Occasion)) info.Add(menu.Occasion!);
        if (menu.Date is { } d) info.Add(d.ToString("dddd d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("it-IT")));
        if (menu.Guests is > 0) info.Add($"{menu.Guests} persone");
        if (info.Count > 0) lines.Add(string.Join(" · ", info));
        if (!string.IsNullOrWhiteSpace(menu.Description)) { lines.Add(""); lines.Add(menu.Description!.Trim()); }

        foreach (var group in Courses(menu, recipes))
        {
            lines.Add("");
            lines.Add(group.Course.ToUpperInvariant());
            lines.AddRange(group.Recipes.Select(r => "• " + r.Title));
        }

        if (withShopping)
        {
            var items = Build(menu, recipes).Where(i => !i.IsChecked).ToList();
            if (items.Count > 0)
            {
                lines.Add("");
                lines.Add("🛒 SPESA");
                foreach (var g in items.GroupBy(i => i.Aisle))
                {
                    lines.Add("");
                    lines.Add(g.Key);
                    lines.AddRange(g.Select(i => "☐ " + i.Display));
                }
            }
        }
        return string.Join("\n", lines);
    }

    /// <summary>Ricette del menu raggruppate per portata, nell'ordine classico (antipasti, primi, secondi…).</summary>
    public static List<(string Course, List<Recipe> Recipes)> Courses(Menu menu, IReadOnlyDictionary<Guid, Recipe> recipes)
    {
        var order = Taxonomy.DefaultCourses.ToList();
        return menu.Entries
            .Select(e => recipes.TryGetValue(e.RecipeId, out var r) && !r.IsDeleted ? r : null)
            .Where(r => r is not null)
            .Select(r => r!)
            .GroupBy(r => r.Categories.FirstOrDefault() ?? "Altro")
            .OrderBy(g => order.IndexOf(g.Key) is var i && i >= 0 ? i : order.Count)
            .Select(g => (g.Key, g.ToList()))
            .ToList();
    }
}

/// <summary>File dei menu su Drive e unione tra due telefoni (vince la modifica più recente di ogni menu).</summary>
public static class MenuSync
{
    public const string FileName = "menu.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string Serialize(IEnumerable<Menu> menus) => JsonSerializer.Serialize(menus.ToList(), Options);

    public static List<Menu> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<Menu>>(json, Options) ?? []; }
        catch (JsonException) { return []; }
    }

    public static List<Menu> Merge(IEnumerable<Menu> local, IEnumerable<Menu> remote)
    {
        var result = new Dictionary<Guid, Menu>();
        foreach (var m in local.Concat(remote))
            if (!result.TryGetValue(m.Id, out var existing) || m.UpdatedAtUtc > existing.UpdatedAtUtc)
                result[m.Id] = m;
        var limit = DateTime.UtcNow.AddDays(-60);
        return result.Values.Where(m => !m.IsDeleted || m.UpdatedAtUtc > limit)
            .OrderBy(m => m.CreatedAtUtc).ToList();
    }
}
