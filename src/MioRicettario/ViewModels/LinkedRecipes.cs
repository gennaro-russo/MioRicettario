using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using MioRicettario.Services;

namespace MioRicettario.ViewModels;

/// <summary>Una ricetta collegata, mostrata come voce toccabile.</summary>
public sealed record LinkedRecipeItem(Guid Id, string Title);

/// <summary>Scelta di una ricetta da collegare: prima si cerca per nome, poi si sceglie dall'elenco.</summary>
public static class RecipePicker
{
    private const int MaxResults = 25;

    public static async Task<Recipe?> PickAsync(RecipeRepository repository, Guid excludeId, IEnumerable<Guid> alreadyLinked)
    {
        var search = await Shell.Current.DisplayPromptAsync("Collega una ricetta",
            "Scrivi parte del nome (es. frolla, besciamella). Lascia vuoto per vederle tutte.", "Cerca", "Annulla");
        if (search is null) return null;

        var skip = alreadyLinked.Append(excludeId).ToHashSet();
        var words = TextUtils.NormalizeForSearch(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = (await repository.GetAllAsync())
            .Where(r => !skip.Contains(r.Id))
            .Where(r => words.All(TextUtils.NormalizeForSearch(r.Title).Contains))
            .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (matches.Count == 0)
        {
            await Shell.Current.DisplayAlertAsync("Collega una ricetta", "Nessuna ricetta trovata con questo nome.", "OK");
            return null;
        }

        var shown = matches.Take(MaxResults).ToList();
        // I titoli possono ripetersi: aggiungo un numero per distinguerli.
        var labels = shown.Select((r, i) => shown.Count(x => x.Title == r.Title) > 1 ? $"{r.Title} ({i + 1})" : r.Title).ToArray();
        var title = matches.Count > MaxResults ? $"Prime {MaxResults} di {matches.Count}: affina la ricerca" : "Scegli la ricetta";
        var choice = await Shell.Current.DisplayActionSheetAsync(title, "Annulla", null, labels);
        var index = Array.IndexOf(labels, choice);
        return index >= 0 ? shown[index] : null;
    }
}
