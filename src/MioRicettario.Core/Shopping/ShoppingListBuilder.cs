using System.Globalization;
using System.Text.RegularExpressions;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Shopping;

/// <summary>Trasforma gli ingredienti delle ricette (o una frase) in voci della lista e le unisce senza doppioni.</summary>
public static partial class ShoppingListBuilder
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private const string Units =
        @"kg|kilo|chili|chilo|g|gr|grammi|grammo|hg|etti|etto|l|lt|litri|litro|ml|cl|dl|" +
        @"cucchiai|cucchiaio|cucchiaini|cucchiaino|bicchieri|bicchiere|tazze|tazza|tazzine|tazzina|pizzichi|pizzico|" +
        @"spicchi|spicchio|foglie|foglia|rametti|rametto|ciuffo|mazzetto|mazzo|bustine|bustina|buste|busta|" +
        @"confezioni|confezione|pacchi|pacco|pacchetti|pacchetto|vasetti|vasetto|scatole|scatola|scatolette|scatoletta|" +
        @"barattoli|barattolo|bottiglie|bottiglia|lattine|lattina|cubetti|cubetto|fette|fetta|pezzi|pezzo|panetti|panetto|" +
        @"teste|testa|cespi|cespo|gambi|gambo|noce|noci|rotoli|rotolo|vaschette|vaschetta|n\.";

    private const string Qty = @"(?:\d+\s+\d+/\d+|\d+\s*[½¼¾⅓⅔]|\d+/\d+|\d+(?:[.,]\d+)?|[½¼¾⅓⅔])";

    [GeneratedRegex(@"^(?<q>" + Qty + @"(?:\s*(?:-|–|o)\s*\d+(?:[.,]\d+)?)?)\s*(?<u>(?:" + Units + @")\b\.?)?\s*(?:di\s+|d'|d’)?(?<name>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingQuantity();

    [GeneratedRegex(@"^(?<name>.+?)[\s:]+(?<q>" + Qty + @"(?:\s*(?:-|–)\s*\d+(?:[.,]\d+)?)?)\s*(?<u>(?:" + Units + @")\b\.?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingQuantity();

    [GeneratedRegex(@"\b(q\.?\s?b\.?|quanto basta|a piacere|facoltativ[oa]|per (?:ungere|spolverizzare|decorare|guarnire|la teglia))\b\.?", RegexOptions.IgnoreCase)]
    private static partial Regex AsNeeded();

    [GeneratedRegex(@"^acqua(\s+(fredda|tiepida|calda|bollente|fresca|a temperatura ambiente|del rubinetto|per .*))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Water();

    // Prima parola tipica di un passaggio del procedimento (imperativo, infinito o avverbio di tempo).
    [GeneratedRegex(@"^(?:\d+\s*[.)\-]\s*)?(?:mescol\w*|impast\w*|aggiung\w*|unit[ea]|unire|unisci|vers[ae]\w*|cuoc\w*|cuoci\w*|lascia\w*|inforn\w*|sforn\w*|sbatt\w*|mont[ae]\w*|frull\w*|trit[ae]\w*|tritare|tagli[ae]\w*|tagliare|stend\w*|formate|formare|copri\w*|mett\w*|portate|portare|scald\w*|riscald\w*|fate|fare|prepar\w*|sciogl\w*|setacci\w*|lavor\w*|spennell\w*|farcit\w*|farcire|farcisci|decorate|decorare|servite|servire|accend\w*|preriscald\w*|rimuov\w*|togli\w*|ponete|porre|dispon\w*|sistem\w*|spolver\w*|friggi\w*|frigg\w*|impiatt\w*|ricopr\w*|chiud\w*|avvolg\w*|arrotol\w*|divid\w*|schiacci\w*|bagnate|bagnare|condite|condire|lessate|lessare|scolate|scolare|rosolate|rosolare|soffrigg\w*|sfumate|sfumare|guarnite|guarnire|completate|completare|procedete|procedere|ripetete|ripetere|continuate|continuare|trasferite|trasferire|stendete|spegnete|spegnere|quando|dopo|poi|infine|intanto|trascors\w*|appena|una volta|nel frattempo|a questo punto|in una|in un|nella|nel)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InstructionStart();

    [GeneratedRegex(@"\b(minut[oi]|°\s?C?|gradi|forno|ore\b|ora\b|frigo(rifero)?\b|fino a (quando|che|ottenere))", RegexOptions.IgnoreCase)]
    private static partial Regex InstructionWords();

    /// <summary>
    /// True se la riga sembra un passaggio del procedimento finito per errore tra gli ingredienti
    /// (capita con le ricette importate da didascalie scritte in modo libero).
    /// </summary>
    public static bool LooksLikeInstruction(string line)
    {
        var text = TextUtils.StripLeadingDecorations(line ?? "").Trim();
        if (text.Length == 0) return false;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words > 14) return true;
        if (InstructionStart().IsMatch(text)) return true;
        // Più frasi nella stessa riga: "Impastate. Lasciate riposare."
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"[a-zà-ù]\.\s+[A-ZÀ-Ù]")) return true;
        var hasQuantity = LeadingQuantity().IsMatch(text) || TrailingQuantity().IsMatch(text);
        return !hasQuantity && words > 5 && InstructionWords().IsMatch(text);
    }

    /// <summary>Voci della lista per una ricetta, con le quantità ricalcolate sulle porzioni scelte.</summary>
    public static List<ShoppingItem> FromRecipe(Recipe recipe, int? servings = null)
    {
        // Senza porzioni indicate la ricetta vale "dose ×1": servings è allora il moltiplicatore (×2, ×3…).
        var baseServings = recipe.Servings is > 0 ? recipe.Servings.Value : 1;
        var factor = servings is > 0 ? (double)servings.Value / baseServings : 1;
        // Nella lista si vede per quante persone (o per quale dose) si sta comprando.
        var label = factor == 1 ? recipe.Title
            : recipe.Servings is > 0 ? $"{recipe.Title} ({servings} porz.)" : $"{recipe.Title} ×{servings}";
        var items = new List<ShoppingItem>();
        foreach (var raw in recipe.Ingredients)
        {
            if (RecipeSections.IsHeader(raw) || LooksLikeInstruction(raw)) continue;
            var item = ParseLine(IngredientScaler.Scale(raw, factor));
            if (item is null) continue;
            item.ForRecipes.Add(label);
            items.Add(item);
        }
        return Combine(items);
    }

    /// <summary>"200 g di farina 00" → farina 00 / 200 g. Null per righe vuote o per l'acqua del rubinetto.</summary>
    public static ShoppingItem? ParseLine(string line)
    {
        var text = TextUtils.StripLeadingDecorations(line ?? "").Trim().TrimEnd('.', ';', ',');
        if (text.Length == 0) return null;

        string name = text, quantity = "";
        var m = LeadingQuantity().Match(text);
        if (!m.Success || m.Groups["name"].Value.Trim().Length == 0) m = TrailingQuantity().Match(text);
        if (m.Success && m.Groups["name"].Value.Trim().Length > 0)
        {
            name = m.Groups["name"].Value;
            var q = m.Groups["q"].Value;
            if (IngredientScaler.TryParseQuantity(q, out var qv)) q = Num(qv);
            quantity = (q + " " + NormalizeUnit(m.Groups["u"].Value)).Trim();
        }

        name = AsNeeded().Replace(name, "");
        name = Regex.Replace(name, @"\s{2,}", " ").Trim(' ', ',', ':', '-', '–', '.');
        if (name.Length == 0) return null;
        if (Water().IsMatch(name)) return null;
        name = char.ToLower(name[0], It) + name[1..];

        return new ShoppingItem { Name = name, Quantity = quantity.Length == 0 ? null : NormalizeQuantity(quantity), Aisle = ShoppingAisles.Guess(name) };
    }

    /// <summary>Unisce le voci uguali: "200 g farina" + "300 g farina" → "500 g".</summary>
    public static List<ShoppingItem> Combine(IEnumerable<ShoppingItem> items)
    {
        var result = new List<ShoppingItem>();
        foreach (var item in items) AddOrMerge(result, item);
        return result;
    }

    /// <summary>
    /// Aggiunge una voce alla lista: se c'è già la stessa cosa da comprare (non spuntata) somma le quantità.
    /// Restituisce la voce nuova o quella aggiornata.
    /// </summary>
    public static ShoppingItem AddOrMerge(List<ShoppingItem> list, ShoppingItem item)
    {
        var key = Key(item.Name);
        var existing = list.FirstOrDefault(i => !i.IsDeleted && !i.IsChecked && Key(i.Name) == key);
        if (existing is null)
        {
            list.Add(item);
            return item;
        }

        existing.Quantity = SumQuantities(existing.Quantity, item.Quantity);
        foreach (var r in item.ForRecipes)
            if (!existing.ForRecipes.Contains(r, StringComparer.CurrentCultureIgnoreCase)) existing.ForRecipes.Add(r);
        existing.Touch();
        return existing;
    }

    /// <summary>Chiave per riconoscere lo stesso alimento: minuscole, senza accenti, parentesi e plurali più comuni.</summary>
    public static string Key(string name)
    {
        var n = TextUtils.NormalizeForSearch(Regex.Replace(name, @"\(.*?\)", " "));
        var words = n.Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).Select(Singular);
        return string.Join(' ', words);
    }

    private static string Singular(string w) => w.Length <= 3 ? w : w switch
    {
        "uova" => "uovo",
        _ when w.EndsWith("che") => w[..^3] + "ca",
        _ when w.EndsWith("ghe") => w[..^3] + "ga",
        _ when w.EndsWith("chi") => w[..^3] + "co",
        _ when w.EndsWith('e') || w.EndsWith('i') || w.EndsWith('a') || w.EndsWith('o') => w[..^1],
        _ => w,
    };

    // ---------- Quantità ----------

    private sealed record Part(double Value, string Unit);

    public static string? SumQuantities(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a)) return string.IsNullOrWhiteSpace(b) ? null : b;
        if (string.IsNullOrWhiteSpace(b)) return a;

        var parts = new List<Part>();
        var texts = new List<string>();
        foreach (var piece in (a + " + " + b).Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParsePart(piece, out var p))
            {
                var same = parts.FindIndex(x => x.Unit == p.Unit);
                if (same >= 0) parts[same] = parts[same] with { Value = parts[same].Value + p.Value };
                else parts.Add(p);
            }
            else if (!texts.Contains(piece, StringComparer.CurrentCultureIgnoreCase)) texts.Add(piece);
        }
        return string.Join(" + ", parts.Select(FormatPart).Concat(texts));
    }

    /// <summary>"1000 g" → "1 kg", "1500 ml" → "1,5 l"; il resto resta com'è.</summary>
    public static string NormalizeQuantity(string quantity) =>
        TryParsePart(quantity, out var p) ? FormatPart(p) : quantity;

    private static bool TryParsePart(string text, out Part part)
    {
        part = new Part(0, "");
        var m = Regex.Match(text.Trim(), @"^(?<n>" + Qty + @")\s*(?<u>.*)$");
        if (!m.Success || !IngredientScaler.TryParseQuantity(m.Groups["n"].Value, out var v))
            return false;
        var unit = NormalizeUnit(m.Groups["u"].Value);
        // Porto tutto all'unità base così 1 kg + 500 g si sommano.
        (v, unit) = unit switch
        {
            "kg" => (v * 1000, "g"),
            "hg" => (v * 100, "g"),
            "l" => (v * 1000, "ml"),
            "cl" => (v * 10, "ml"),
            "dl" => (v * 100, "ml"),
            _ => (v, unit),
        };
        part = new Part(v, unit);
        return true;
    }

    private static string FormatPart(Part p) => p.Unit switch
    {
        "g" when p.Value >= 1000 => $"{Num(p.Value / 1000)} kg",
        "ml" when p.Value >= 1000 => $"{Num(p.Value / 1000)} l",
        "" => Num(p.Value),
        _ => $"{Num(p.Value)} {p.Unit}",
    };

    private static string Num(double v) => Math.Round(v, 2).ToString("0.##", It);

    /// <summary>Uniforma le unità: "grammi" → "g", "chili" → "kg", "litro" → "l"…</summary>
    public static string NormalizeUnit(string unit)
    {
        var u = unit.Trim().TrimEnd('.').ToLowerInvariant();
        return u switch
        {
            "gr" or "grammi" or "grammo" => "g",
            "kilo" or "chili" or "chilo" => "kg",
            "etti" or "etto" => "hg",
            "lt" or "litri" or "litro" => "l",
            "n" => "",
            _ => u,
        };
    }
}
