using System.Globalization;
using System.Text.RegularExpressions;

namespace MioRicettario.Core.Shopping;

/// <summary>
/// Trasforma una frase detta a voce in voci della lista:
/// "aggiungi due litri di latte, il pane e mezzo chilo di patate" → latte 2 l, pane, patate 500 g.
/// </summary>
public static partial class VoiceShoppingParser
{
    private static readonly Dictionary<string, string> Numbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["un"] = "1", ["uno"] = "1", ["una"] = "1", ["un'"] = "1", ["due"] = "2", ["tre"] = "3", ["quattro"] = "4", ["cinque"] = "5",
        ["sei"] = "6", ["sette"] = "7", ["otto"] = "8", ["nove"] = "9", ["dieci"] = "10", ["undici"] = "11", ["dodici"] = "12",
        ["quindici"] = "15", ["venti"] = "20", ["trenta"] = "30", ["quaranta"] = "40", ["cinquanta"] = "50", ["cento"] = "100",
        ["duecento"] = "200", ["trecento"] = "300", ["quattrocento"] = "400", ["cinquecento"] = "500", ["mille"] = "1000",
        ["mezzo"] = "0.5", ["mezza"] = "0.5", ["paio"] = "2", ["dozzina"] = "12",
    };

    [GeneratedRegex(@"\s*(?:,|;|\bpoi\b|\banche\b|\be poi\b|\binoltre\b|\b(?<!\bsale\s)e\b(?!\s+pepe\b))\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Separators();

    [GeneratedRegex(@"^(?:(?:per favore|ok|ehi|allora|ricordami di|ricorda(?:mi)? di)\s+)*(?:(?:aggiungi|aggiungere|metti|mettere|segna|scrivi|compra|comprare|prendi|prendere|devo comprare|dobbiamo comprare|bisogna comprare|mi serve|mi servono|ci serve|ci servono|serve|servono|manca|mancano|è finito|è finita|sono finiti|sono finite)\s+)+", RegexOptions.IgnoreCase)]
    private static partial Regex Verbs();

    [GeneratedRegex(@"\s+(?:alla|nella|in)\s+(?:mia\s+)?lista(?:\s+della\s+spesa)?.*$|\s+per favore$", RegexOptions.IgnoreCase)]
    private static partial Regex Trailer();

    [GeneratedRegex(@"^(?:il|lo|la|i|gli|le|l'|l’|del|dello|della|dei|degli|delle|dell'|dell’|qualche|un po' di|un po’ di|po' di)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Article();

    public static List<ShoppingItem> Parse(string? spoken)
    {
        var result = new List<ShoppingItem>();
        if (string.IsNullOrWhiteSpace(spoken)) return result;

        var text = Trailer().Replace(Verbs().Replace(spoken.Trim(), ""), "");
        // "un chilo e mezzo" → "1,5 chilo", prima di dividere sulle "e".
        text = Regex.Replace(text, @"\b(\S+)\s+(chil[oi]|kg|litr[oi]|etti|etto)\s+e\s+mezz[oa]\b", m =>
        {
            var n = Numbers.TryGetValue(m.Groups[1].Value, out var w) ? w : m.Groups[1].Value;
            return double.TryParse(n.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? $"{(v + 0.5).ToString("0.#", CultureInfo.InvariantCulture)} {m.Groups[2].Value}"
                : m.Value;
        }, RegexOptions.IgnoreCase);
        foreach (var raw in Separators().Split(text))
        {
            var piece = Verbs().Replace(raw.Trim(), "");
            piece = Article().Replace(piece, "");
            if (piece.Length == 0) continue;
            piece = SpokenQuantities(piece);
            if (ShoppingListBuilder.ParseLine(piece) is { } item) ShoppingListBuilder.AddOrMerge(result, item);
        }
        return result;
    }

    /// <summary>"mezzo chilo di patate" → "500 g di patate", "due etti di prosciutto" → "200 g di prosciutto".</summary>
    private static string SpokenQuantities(string piece)
    {
        var words = piece.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count >= 2 && words[0].Equals("un", StringComparison.OrdinalIgnoreCase) && words[1].Equals("paio", StringComparison.OrdinalIgnoreCase))
            words.RemoveAt(0);
        if (words.Count >= 2 && words[0].Equals("una", StringComparison.OrdinalIgnoreCase) && words[1].Equals("dozzina", StringComparison.OrdinalIgnoreCase))
            words.RemoveAt(0);
        if (words.Count >= 2 && words[0].StartsWith("un'", StringComparison.OrdinalIgnoreCase)) { words[0] = words[0][3..]; words.Insert(0, "1"); }

        if (words.Count > 1 && Numbers.TryGetValue(words[0], out var n)) words[0] = n;

        var joined = string.Join(' ', words);
        // Etti e mezzi chili diventano grammi, più naturale sulla lista.
        joined = Regex.Replace(joined, @"^(\d+(?:[.,]\d+)?)\s+(?:etti|etto)\b",
            m => $"{double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * 100:0} g", RegexOptions.IgnoreCase);
        joined = Regex.Replace(joined, @"^0[.,]5\s+(?:chilo|chili|kg)\b", "500 g", RegexOptions.IgnoreCase);
        joined = Regex.Replace(joined, @"^0[.,]5\s+(?:litro|litri|l)\b", "500 ml", RegexOptions.IgnoreCase);
        return joined;
    }
}
