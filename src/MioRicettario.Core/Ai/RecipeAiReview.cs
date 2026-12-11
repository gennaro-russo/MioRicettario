using MioRicettario.Core.Models;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Ai;

/// <summary>Esito della revisione di una ricetta.</summary>
public sealed record AiReviewOutcome(bool Changed, List<string> Kept);

/// <summary>
/// Applica a una ricetta la revisione fatta dall'AI, con dei controlli per non perdere niente:
/// se l'AI toglie troppo testo o aggiunge ingredienti che non c'erano, quella parte resta com'era.
/// Titolo, foto, preferiti e scelte già fatte (portate, tipologia) non vengono toccati.
/// </summary>
public static class RecipeAiReview
{
    /// <summary>Quota minima di testo del procedimento che deve restare (l'AI non deve riassumere).</summary>
    private const double MinStepTextRatio = 0.75;

    /// <summary>Quota minima delle parole degli ingredienti che devono comparire già nella ricetta originale.</summary>
    private const double MinKnownWordsRatio = 0.85;

    public static AiReviewOutcome Apply(Recipe r, ParsedRecipeText review, TaxonomyLists? lists = null)
    {
        lists ??= TaxonomyLists.Default;
        var before = Fingerprint(r);
        var kept = new List<string>();
        var originalWords = Words(r.Ingredients.Concat(r.Steps).Append(r.Notes ?? "").Append(r.Title));

        var originalIngredients = r.Ingredients.ToList();

        // Ingredienti: niente parole nuove (= niente ingredienti inventati) e la lista non deve sparire.
        var ingredients = Clean(review.Ingredients);
        if (ingredients.Count == 0 && r.Ingredients.Count > 0) kept.Add("ingredienti (l'AI non li ha restituiti)");
        else if (KnownRatio(Words(ingredients), originalWords) < MinKnownWordsRatio) kept.Add("ingredienti (l'AI ha aggiunto cose nuove)");
        else r.Ingredients = ingredients;

        // Passaggi: non devono accorciarsi troppo; se ci sono foto dei passaggi il loro numero non può cambiare.
        var steps = Clean(review.Steps).Select(s => s.Trim()).ToList();
        // Il testo può spostarsi tra ingredienti e passaggi, ma in totale non deve calare troppo.
        var oldTotal = TextLength(originalIngredients) + TextLength(r.Steps);
        var newTotal = TextLength(r.Ingredients) + TextLength(steps);
        if (steps.Count == 0 && r.Steps.Count > 0) kept.Add("procedimento (l'AI non l'ha restituito)");
        else if (oldTotal > 0 && (newTotal < oldTotal * MinStepTextRatio || TextLength(steps) < TextLength(r.Steps) * 0.5))
            kept.Add("procedimento (l'AI l'aveva accorciato)");
        else if (r.StepPhotos.Count > 0 && steps.Count != r.Steps.Count) kept.Add("procedimento (ci sono foto collegate ai passaggi)");
        else r.Steps = steps;

        if (string.IsNullOrWhiteSpace(r.Description) && !string.IsNullOrWhiteSpace(review.Description)) r.Description = review.Description;
        if (r.Servings is null or <= 0 && review.Servings is > 0) r.Servings = review.Servings;
        if (!string.IsNullOrWhiteSpace(review.Notes))
        {
            if (string.IsNullOrWhiteSpace(r.Notes)) r.Notes = review.Notes;
            else if (!TextUtils.NormalizeForSearch(r.Notes).Contains(TextUtils.NormalizeForSearch(review.Notes))) r.Notes = r.Notes.TrimEnd() + "\n\n" + review.Notes;
        }

        // Classificazione: solo dove manca, e solo con i valori degli elenchi.
        if (r.Categories.Count == 0)
            r.SetCategories((review.Courses ?? []).Append(review.Course).Select(c => Taxonomy.MapCourse(c, lists.Courses)));
        if (string.IsNullOrWhiteSpace(r.Diet) && review.Diet is { } diet && lists.Diets.Contains(diet, StringComparer.CurrentCultureIgnoreCase))
            r.Diet = lists.Diets.First(d => string.Equals(d, diet, StringComparison.CurrentCultureIgnoreCase));
        foreach (var tag in review.Tags ?? [])
        {
            var known = lists.Tags.FirstOrDefault(t => string.Equals(t, tag, StringComparison.CurrentCultureIgnoreCase));
            if (known is not null && !r.Tags.Contains(known, StringComparer.CurrentCultureIgnoreCase)) r.Tags.Add(known);
        }

        r.AiReviewedAtUtc = DateTime.UtcNow;
        return new AiReviewOutcome(Fingerprint(r) != before, kept);
    }

    private static List<string> Clean(IEnumerable<string> lines) =>
        lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static int TextLength(IEnumerable<string> lines) =>
        lines.Where(l => !RecipeSections.IsHeader(l)).Sum(l => TextUtils.NormalizeForSearch(l).Replace(" ", "").Length);

    private static HashSet<string> Words(IEnumerable<string> lines) =>
        lines.SelectMany(l => TextUtils.NormalizeForSearch(l).Split([' ', ',', '.', ':', ';', '(', ')', '-', '/', '\''], StringSplitOptions.RemoveEmptyEntries))
            .Where(w => w.Length > 2 && !w.All(char.IsDigit))
            .Select(Stem).ToHashSet();

    // Confronto sulla radice: "pomodori"/"pomodoro", "grattugiato"/"grattugiata".
    private static string Stem(string w) => w.Length > 5 ? w[..^2] : w;

    private static double KnownRatio(HashSet<string> words, HashSet<string> known) =>
        words.Count == 0 ? 1 : (double)words.Count(known.Contains) / words.Count;

    private static string Fingerprint(Recipe r) => string.Join("\u0001", r.Ingredients) + "\u0002" + string.Join("\u0001", r.Steps) +
        "\u0002" + r.Description + r.Servings + r.Notes + string.Join(",", r.Categories) + r.Diet + string.Join(",", r.Tags);
}
