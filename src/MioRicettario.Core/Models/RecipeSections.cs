using System.Text.RegularExpressions;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Models;

/// <summary>Una preparazione di una ricetta (es. "Per la frolla"), con i suoi ingredienti e passaggi.</summary>
public sealed record RecipePart(string? Name, List<string> Ingredients, List<string> Steps);

/// <summary>
/// Le ricette con più preparazioni sono salvate in elenchi semplici dove una riga che finisce con ":"
/// (es. "Per la crema:") apre una sezione. Questa classe riconosce i titoli e raggruppa ingredienti
/// e passaggi per preparazione.
/// </summary>
public static partial class RecipeSections
{
    /// <summary>Una riga è un titolo di sezione se è corta e finisce con i due punti.</summary>
    public static bool IsHeader(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        var t = line.Trim();
        return t.EndsWith(':') && t.Length <= 90 && t.Length > 1;
    }

    public static string HeaderName(string line) => line.Trim().TrimEnd(':').Trim();

    /// <summary>
    /// Riconosce i titoli scritti senza due punti ("PER LA FROLLA", "Per la crema") e li normalizza
    /// in "Per la frolla:". Restituisce null se la riga non è un titolo.
    /// </summary>
    public static string? TryNormalizeHeader(string line)
    {
        var t = TextUtils.StripLeadingDecorations(TextUtils.RemoveEmoji(line)).Trim();
        if (t.Length is < 2 or > 50 || t.Any(char.IsDigit)) return null;
        var bare = t.TrimEnd(':', '.', ' ');

        var isPer = PerHeaderRegex().IsMatch(bare);
        if (!isPer) return t.EndsWith(':') ? bare + ":" : null;

        // "PER LA FROLLA" → "Per la frolla"
        var isUpper = bare.Where(char.IsLetter).All(char.IsUpper);
        var name = isUpper ? char.ToUpper(bare[0]) + bare[1..].ToLowerInvariant() : bare;
        return name + ":";
    }

    [GeneratedRegex(@"^(per|x) (il|la|lo|l'|l’|i|gli|le|un|una|uno|la sua|il suo)\b.{1,40}$", RegexOptions.IgnoreCase)]
    private static partial Regex PerHeaderRegex();

    /// <summary>True se la ricetta ha almeno due preparazioni con nome.</summary>
    public static bool HasParts(Recipe r)
    {
        if (!r.Ingredients.Any(IsHeader) && !r.Steps.Any(IsHeader)) return false;
        var parts = Split(r);
        return parts.Count >= 2 && parts.Any(p => p.Name is not null);
    }

    /// <summary>
    /// Raggruppa ingredienti e passaggi per preparazione, abbinando le sezioni con lo stesso nome
    /// ("Per la crema:" negli ingredienti e "Crema:" nei passaggi finiscono nella stessa parte).
    /// </summary>
    public static List<RecipePart> Split(Recipe r)
    {
        var ingGroups = Group(r.Ingredients);
        var stepGroups = Group(r.Steps);
        var parts = new List<RecipePart>();

        foreach (var (name, items) in ingGroups)
        {
            var match = stepGroups.FirstOrDefault(s => SameName(s.Name, name));
            if (match.Items is not null) stepGroups.Remove(match);
            parts.Add(new RecipePart(name, items, match.Items ?? []));
        }

        // Passaggi senza sezione di ingredienti corrispondente.
        foreach (var (name, items) in stepGroups)
        {
            // Passaggi senza titolo: vanno nella parte senza nome, se c'è.
            var unnamed = parts.FindIndex(p => p.Name is null && p.Steps.Count == 0);
            if (name is null && unnamed >= 0)
                parts[unnamed] = parts[unnamed] with { Steps = items };
            else
                parts.Add(new RecipePart(name ?? "Procedimento", [], items));
        }

        parts = parts.Where(p => p.Ingredients.Count > 0 || p.Steps.Count > 0).ToList();

        // Le parti con passaggi seguono l'ordine del procedimento (es. formatura prima del condimento);
        // le parti con soli ingredienti restano dove sono.
        var slots = parts.Select((p, i) => (p, i)).Where(x => x.p.Steps.Count > 0).Select(x => x.i).ToList();
        var ordered = parts.Where(p => p.Steps.Count > 0)
            .OrderBy(p => FirstIndex(r.Steps, p.Steps[0]))
            .ToList();
        for (var k = 0; k < slots.Count; k++) parts[slots[k]] = ordered[k];
        return parts;
    }

    private static int FirstIndex(IReadOnlyList<string> all, string step)
    {
        for (var i = 0; i < all.Count; i++) if (ReferenceEquals(all[i], step) || all[i] == step) return i;
        return int.MaxValue;
    }

    private static List<(string? Name, List<string> Items)> Group(IEnumerable<string> lines)
    {
        var groups = new List<(string? Name, List<string> Items)>();
        (string? Name, List<string> Items) current = (null, []);
        foreach (var line in lines)
        {
            if (IsHeader(line))
            {
                if (current.Name is not null || current.Items.Count > 0) groups.Add(current);
                current = (HeaderName(line), []);
            }
            else
            {
                current.Items.Add(line);
            }
        }
        if (current.Name is not null || current.Items.Count > 0) groups.Add(current);
        return groups;
    }

    /// <summary>"Per la crema" e "Crema" sono la stessa preparazione.</summary>
    internal static bool SameName(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return Key(a) == Key(b);
    }

    private static string Key(string name)
    {
        var n = TextUtils.NormalizeForSearch(name).Trim();
        var paren = n.IndexOf('(');
        if (paren > 0) n = n[..paren];
        n = KeyPrefixRegex().Replace(n, "");
        return n.Trim();
    }

    [GeneratedRegex(@"^(per|x|preparazione( del| della| dello| dei| delle)?|prepara(re)?)\s+(il|la|lo|l'|l’|i|gli|le|un|una|uno)?\s*")]
    private static partial Regex KeyPrefixRegex();
}
