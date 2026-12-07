using MioRicettario.Core.Import;
using MioRicettario.Core.Models;

namespace MioRicettario.Services;

public sealed record RefreshOutcome(bool Changed, string Message);

/// <summary>Rilegge una ricetta già salvata dalla sua fonte (o dal testo originale) e la aggiorna.</summary>
public sealed class RecipeRefreshService(RecipeImporter importer, RecipeRepository repository, SettingsService settings)
{
    public static bool CanRefresh(Recipe r) =>
        SourceDetector.Detect(r.SourceUrl) is not null || !string.IsNullOrWhiteSpace(r.SourceText);

    public async Task<RefreshOutcome> RefreshAsync(Recipe recipe, bool useAi = false, CancellationToken ct = default)
    {
        var ai = await settings.GetAiSettingsAsync();
        ImportResult result;

        if (!string.IsNullOrWhiteSpace(recipe.SourceText) && (useAi || SourceDetector.Detect(recipe.SourceUrl) is null))
        {
            // Testo originale già salvato: lo rielaboro senza andare in rete (o con l'AI se richiesto).
            var draft = new Recipe { Source = recipe.Source, SourceUrl = recipe.SourceUrl };
            result = await importer.ImportFromTextAsync(recipe.SourceText!, draft, ai, forceAi: useAi, ct);
        }
        else if (SourceDetector.Detect(recipe.SourceUrl) is not null)
        {
            result = await importer.ImportAsync(recipe.SourceUrl!, ai, ct);
        }
        else
        {
            return new RefreshOutcome(false, "Nessuna fonte da rileggere.");
        }

        var fresh = result.Recipe;
        if (fresh.Ingredients.Count == 0 && fresh.Steps.Count == 0)
            return new RefreshOutcome(false, result.Warnings.FirstOrDefault() ?? "Dalla fonte non ho ricavato niente di nuovo.");

        var updated = RecipeMaintenance.UpdateFromSource(recipe, fresh);
        RecipeMaintenance.NormalizeStructure(updated, settings.GetTaxonomy());
        await repository.SaveAsync(updated);
        return new RefreshOutcome(true, result.IsComplete ? "Aggiornata." : "Aggiornata in parte: " + (result.Warnings.FirstOrDefault() ?? "controllala."));
    }
}
