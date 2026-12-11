using System.Text.RegularExpressions;
using MioRicettario.Core.Import;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Models;

public enum DuplicateReason
{
    /// <summary>Stesso link di origine (stesso post Instagram/Facebook, stessa pagina).</summary>
    StessaFonte,
    /// <summary>Titolo uguale o quasi e ingredienti molto simili.</summary>
    StessaRicetta,
}

public sealed record DuplicateGroup(IReadOnlyList<Recipe> Recipes, DuplicateReason Reason, Recipe Suggested)
{
    /// <summary>Chiave stabile del gruppo, per ricordare "non sono doppioni".</summary>
    public string Key => string.Join("|", Recipes.Select(r => r.Id).OrderBy(id => id));
}

/// <summary>Manutenzione del ricettario: doppioni, unione, aggiornamento dalla fonte, ricette da rivedere.</summary>
public static partial class RecipeMaintenance
{
    // ---------- Doppioni ----------

    public static List<DuplicateGroup> FindDuplicates(IEnumerable<Recipe> recipes, ISet<string>? ignoredKeys = null)
    {
        var list = recipes.Where(r => !r.IsDeleted).ToList();
        var parent = Enumerable.Range(0, list.Count).ToArray();
        var reason = new Dictionary<int, DuplicateReason>();

        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        void Union(int a, int b, DuplicateReason why)
        {
            var ra = Find(a); var rb = Find(b);
            if (ra == rb) return;
            parent[rb] = ra;
            // Se in un gruppo c'è almeno una coppia con la stessa fonte, il motivo è "stessa fonte".
            reason[ra] = reason.TryGetValue(ra, out var r1) && r1 == DuplicateReason.StessaFonte || why == DuplicateReason.StessaFonte
                         || reason.TryGetValue(rb, out var r2) && r2 == DuplicateReason.StessaFonte
                ? DuplicateReason.StessaFonte : DuplicateReason.StessaRicetta;
        }

        // 1) Stessa fonte.
        var bySource = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < list.Count; i++)
        {
            var link = SourceDetector.Detect(list[i].SourceUrl);
            if (link is null) continue;
            var key = SourceDetector.Key(link);
            if (bySource.TryGetValue(key, out var j)) Union(j, i, DuplicateReason.StessaFonte);
            else bySource[key] = i;
        }

        // 2) Titolo simile + ingredienti simili.
        var titles = list.Select(r => TitleTokens(r.Title)).ToList();
        var ingredients = list.Select(r => IngredientTokens(r)).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            for (var j = i + 1; j < list.Count; j++)
            {
                if (Find(i) == Find(j)) continue;
                var t = Jaccard(titles[i], titles[j]);
                if (t < 0.6) continue;
                var bothHaveIngredients = ingredients[i].Count > 0 && ingredients[j].Count > 0;
                var ing = bothHaveIngredients ? Jaccard(ingredients[i], ingredients[j]) : 0;
                var sameTitle = t >= 0.999;
                // Titolo identico: basta che gli ingredienti non siano molto diversi (o che manchino in una delle due).
                if ((sameTitle && (!bothHaveIngredients || ing >= 0.4)) || (t >= 0.75 && ing >= 0.6) || (t >= 0.6 && ing >= 0.8))
                    Union(i, j, DuplicateReason.StessaRicetta);
            }
        }

        var groups = Enumerable.Range(0, list.Count)
            .GroupBy(Find)
            .Where(g => g.Count() > 1)
            .Select(g =>
            {
                var items = g.Select(i => list[i]).OrderByDescending(Score).ToList();
                return new DuplicateGroup(items, reason.GetValueOrDefault(g.Key, DuplicateReason.StessaRicetta), items[0]);
            })
            .Where(g => ignoredKeys is null || !ignoredKeys.Contains(g.Key))
            .OrderBy(g => g.Suggested.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return groups;
    }

    /// <summary>Quanto è "completa" una ricetta: la più completa (e poi la più recente) è quella da tenere.</summary>
    public static double Score(Recipe r) =>
        r.Ingredients.Count(i => !RecipeSections.IsHeader(i)) * 2 +
        r.Steps.Count(s => !RecipeSections.IsHeader(s)) * 2 +
        (r.HasVideo ? 3 : 0) + (string.IsNullOrWhiteSpace(r.ImageUrl) ? 0 : 2) +
        (r.IsFavorite ? 2 : 0) + (r.Categories.Count == 0 ? 0 : 1) +
        (string.IsNullOrWhiteSpace(r.Notes) ? 0 : 1) +
        r.UpdatedAtUtc.Ticks / (double)TimeSpan.TicksPerDay / 1e6; // a parità, la più recente

    /// <summary>
    /// Unisce le ricette doppie in quella scelta: tiene il suo contenuto e completa i campi vuoti con
    /// quelli delle altre (video, foto, porzioni, tempi, note), unisce etichette e preferito.
    /// Restituisce la ricetta da salvare; le altre vanno eliminate.
    /// </summary>
    public static Recipe Merge(Recipe keep, IEnumerable<Recipe> others)
    {
        var result = keep.Clone();
        foreach (var o in others.Where(o => o.Id != keep.Id))
        {
            result.IsFavorite |= o.IsFavorite;
            result.Tags = result.Tags.Concat(o.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
            if (result.Ingredients.Count == 0) result.Ingredients = o.Ingredients.ToList();
            if (result.Steps.Count == 0) result.Steps = o.Steps.ToList();
            result.VideoUrl ??= o.VideoUrl;
            if (string.IsNullOrWhiteSpace(result.VideoUrl)) result.VideoEmbedUrl ??= o.VideoEmbedUrl;
            result.ImageUrl ??= o.ImageUrl;
            result.Description ??= o.Description;
            result.Servings ??= o.Servings;
            result.PrepMinutes ??= o.PrepMinutes;
            result.CookMinutes ??= o.CookMinutes;
            result.SetCategories(result.Categories.Concat(o.Categories));
            result.LinkedRecipeIds = result.LinkedRecipeIds.Concat(o.LinkedRecipeIds).Where(id => id != result.Id && id != o.Id).Distinct().ToList();
            result.Diet ??= o.Diet;
            result.Author ??= o.Author;
            result.SourceUrl ??= o.SourceUrl;
            result.SourceText ??= o.SourceText;
            result.AddedBy ??= o.AddedBy;
            if (!string.IsNullOrWhiteSpace(o.Notes) && (result.Notes is null || !result.Notes.Contains(o.Notes.Trim())))
                result.Notes = string.IsNullOrWhiteSpace(result.Notes) ? o.Notes : result.Notes + "\n" + o.Notes;
            if (o.CreatedAtUtc < result.CreatedAtUtc) result.CreatedAtUtc = o.CreatedAtUtc;
        }
        return result;
    }

    /// <summary>
    /// Aggiorna una ricetta già salvata con una versione appena riletta dalla fonte: sostituisce
    /// ingredienti, passaggi e dati della fonte, ma conserva id, preferito, note personali, data di
    /// creazione, autore dell'inserimento e le classificazioni scelte a mano.
    /// </summary>
    public static Recipe UpdateFromSource(Recipe existing, Recipe fresh)
    {
        var r = existing.Clone();
        if (!string.IsNullOrWhiteSpace(fresh.Title)) r.Title = fresh.Title;
        r.Description = fresh.Description ?? r.Description;
        if (fresh.Ingredients.Count > 0) r.Ingredients = fresh.Ingredients.ToList();
        if (fresh.Steps.Count > 0) r.Steps = fresh.Steps.ToList();
        r.Servings = fresh.Servings ?? r.Servings;
        r.PrepMinutes = fresh.PrepMinutes ?? r.PrepMinutes;
        r.CookMinutes = fresh.CookMinutes ?? r.CookMinutes;
        r.ImageUrl = fresh.ImageUrl ?? r.ImageUrl;
        if (fresh.HasVideo) { r.VideoUrl = fresh.VideoUrl; r.VideoEmbedUrl = fresh.VideoEmbedUrl; }
        r.Author = fresh.Author ?? r.Author;
        r.SourceUrl = fresh.SourceUrl ?? r.SourceUrl;
        r.SourceText = fresh.SourceText ?? r.SourceText;
        if (fresh.Source != RecipeSource.Manuale) r.Source = fresh.Source;
        if (r.Categories.Count == 0) r.SetCategories(fresh.Categories);
        r.Diet = string.IsNullOrWhiteSpace(r.Diet) ? fresh.Diet : r.Diet;
        r.Tags = r.Tags.Concat(fresh.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!string.IsNullOrWhiteSpace(fresh.Notes) && (r.Notes is null || !r.Notes.Contains(fresh.Notes.Trim())))
            r.Notes = string.IsNullOrWhiteSpace(r.Notes) ? fresh.Notes : r.Notes + "\n" + fresh.Notes;
        return r;
    }

    // ---------- Ricette da rivedere ----------

    /// <summary>Motivi per cui una ricetta andrebbe rivista (vuoto = a posto).</summary>
    public static List<string> ReviewReasons(Recipe r)
    {
        var reasons = new List<string>();
        if (r.Ingredients.Count == 0) reasons.Add("senza ingredienti");
        if (r.Steps.Count == 0) reasons.Add("senza procedimento");
        if (r.Categories.Count == 0) reasons.Add("senza portata");
        if (string.IsNullOrWhiteSpace(r.Diet)) reasons.Add("senza tipologia");
        if (r.Ingredients.Any(i => RecipeSections.TryNormalizeHeader(i) is { } h && !RecipeSections.IsHeader(i)) ||
            r.Steps.Any(s => RecipeSections.TryNormalizeHeader(s) is { } h2 && !RecipeSections.IsHeader(s)))
            reasons.Add("preparazioni da separare");
        if (r.Steps.Count == 1 && r.Steps[0].Length > 400) reasons.Add("procedimento tutto in un blocco");
        if (r.Ingredients.Any(i => !RecipeSections.IsHeader(i) && Shopping.ShoppingListBuilder.LooksLikeInstruction(i)))
            reasons.Add("passaggi tra gli ingredienti");
        if (r.Steps.Any(s => LeadingNumberRegex().IsMatch(s))) reasons.Add("numerazione nei passaggi");
        return reasons;
    }

    /// <summary>
    /// Sistema la struttura senza rileggere la fonte: titoli delle preparazioni, numeri iniziali dei passaggi,
    /// procedimento in un unico blocco, portata/tipologia/etichette mancanti. Restituisce true se ha cambiato qualcosa.
    /// </summary>
    public static bool NormalizeStructure(Recipe r, TaxonomyLists? lists = null)
    {
        var before = Fingerprint(r);

        r.Ingredients = r.Ingredients.Select(i => RecipeSections.TryNormalizeHeader(i) is { } h && !LooksLikeQuantity(i) ? h : i.Trim())
            .Where(i => i.Length > 0).ToList();
        r.Steps = r.Steps.Select(s => RecipeSections.TryNormalizeHeader(s) is { } h && s.Length <= 50 ? h : LeadingNumberRegex().Replace(s.Trim(), ""))
            .Where(s => s.Length > 0).ToList();
        if (r.Steps.Count == 1 && r.Steps[0].Length > 400) r.Steps = TextUtils.SplitIntoSentenceGroups(r.Steps[0]);

        // Passaggi finiti tra gli ingredienti: li sposto in testa al procedimento (se non ci sono già).
        var misplaced = r.Ingredients.Where(i => !RecipeSections.IsHeader(i) && Shopping.ShoppingListBuilder.LooksLikeInstruction(i)).ToList();
        if (misplaced.Count > 0)
        {
            var known = r.Steps.Select(TextUtils.NormalizeForSearch).ToList();
            var moved = misplaced.Select(m => LeadingNumberRegex().Replace(m, ""))
                .Where(m => !known.Any(k => k.Contains(TextUtils.NormalizeForSearch(m)))).ToList();
            r.Ingredients = r.Ingredients.Except(misplaced).ToList();
            r.Steps = moved.Concat(r.Steps).ToList();
        }

        if (r.Source == RecipeSource.GialloZafferano) r.Steps = GialloZafferano.RemovePhotoReferences(r.Steps);

        var copy = r.Clone();
        Taxonomy.Apply(copy, lists);
        if (r.Categories.Count == 0) r.SetCategories(copy.Categories);
        if (string.IsNullOrWhiteSpace(r.Diet)) r.Diet = copy.Diet;
        r.Tags = r.Tags.Concat(copy.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

        return Fingerprint(r) != before;
    }

    private static bool LooksLikeQuantity(string line) => line.Any(char.IsDigit);

    private static string Fingerprint(Recipe r) =>
        string.Join("\u0001", r.Ingredients) + "\u0002" + string.Join("\u0001", r.Steps) + "\u0002" + string.Join(",", r.Categories) + r.Diet + string.Join(",", r.Tags);

    [GeneratedRegex(@"^\s*(\d{1,2}|step\s*\d{1,2}|passo\s*\d{1,2})\s*[.)\-:°]\s+", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingNumberRegex();

    // ---------- Somiglianza ----------

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "il", "lo", "la", "i", "gli", "le", "un", "una", "uno", "di", "del", "della", "dello", "dei", "delle", "degli",
        "da", "dal", "dalla", "in", "con", "per", "e", "ed", "al", "alla", "allo", "ai", "alle", "a", "su", "ricetta",
        "ricette", "facile", "veloce", "perfetta", "perfetto", "originale", "classica", "classico", "the", "of", "and",
    };

    internal static HashSet<string> TitleTokens(string title) =>
        Tokens(TextUtils.RemoveEmoji(title)).Where(t => !StopWords.Contains(t)).Select(Stem).ToHashSet();

    private static HashSet<string> IngredientTokens(Recipe r)
    {
        var set = new HashSet<string>();
        foreach (var line in r.Ingredients.Where(i => !RecipeSections.IsHeader(i)))
        {
            // La parola principale dell'ingrediente: la prima parola "lunga" senza numeri e unità.
            var word = Tokens(line).FirstOrDefault(t => t.Length > 3 && !t.Any(char.IsDigit) && !Units.Contains(t) && !StopWords.Contains(t));
            if (word is not null) set.Add(Stem(word));
        }
        return set;
    }

    private static readonly HashSet<string> Units = new(StringComparer.Ordinal)
    {
        "grammi", "gr", "kg", "ml", "litri", "litro", "cucchiai", "cucchiaio", "cucchiaini", "cucchiaino", "tazza", "tazze",
        "pizzico", "q.b.", "circa", "fresco", "fresca", "freschi", "intero", "intera", "tritato", "tritata",
    };

    private static IEnumerable<string> Tokens(string text) =>
        WordRegex().Matches(TextUtils.NormalizeForSearch(text)).Select(m => m.Value);

    // "spaghetto"/"spaghetti", "zucchina"/"zucchine": tolgo la vocale finale.
    private static string Stem(string w) => w.Length > 4 && "aeiou".Contains(w[^1]) ? w[..^1] : w;

    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 && b.Count == 0) return 0;
        var inter = a.Count(b.Contains);
        return (double)inter / (a.Count + b.Count - inter);
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();
}

/// <summary>Foto caricate dall'utente, salvate dentro la ricetta come "data:image/jpeg;base64,…".</summary>
public static class RecipePhotos
{
    public const string DataPrefix = "data:image/";

    public static bool IsEmbedded(string? photo) => photo?.StartsWith(DataPrefix, StringComparison.OrdinalIgnoreCase) == true;

    public static string ToDataUri(byte[] jpeg) => "data:image/jpeg;base64," + Convert.ToBase64String(jpeg);

    public static byte[]? FromDataUri(string? photo)
    {
        if (!IsEmbedded(photo)) return null;
        var comma = photo!.IndexOf(',');
        if (comma < 0) return null;
        try { return Convert.FromBase64String(photo[(comma + 1)..]); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// Dopo una modifica dei passaggi riassegna le foto: segue il testo del passaggio se si è spostato,
    /// altrimenti tiene la stessa posizione se esiste ancora.
    /// </summary>
    public static Dictionary<int, string> Remap(IReadOnlyList<string> oldSteps, IReadOnlyList<string> newSteps, Dictionary<int, string> photos)
    {
        var result = new Dictionary<int, string>();
        foreach (var (oldIndex, photo) in photos)
        {
            if (oldIndex < 0 || oldIndex >= oldSteps.Count) continue;
            var text = oldSteps[oldIndex].Trim();
            var newIndex = -1;
            for (var i = 0; i < newSteps.Count; i++)
                if (!result.ContainsKey(i) && string.Equals(newSteps[i].Trim(), text, StringComparison.Ordinal)) { newIndex = i; break; }
            if (newIndex < 0 && oldIndex < newSteps.Count && !result.ContainsKey(oldIndex)) newIndex = oldIndex;
            if (newIndex >= 0) result[newIndex] = photo;
        }
        return result;
    }
}
