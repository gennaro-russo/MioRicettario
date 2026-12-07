using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Models;
using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario.ViewModels;

public sealed partial class DuplicateChoice(Recipe recipe, bool keep) : ObservableObject
{
    public Recipe Recipe { get; } = recipe;
    public string Title => Recipe.Title;

    public string Info =>
        $"{RecipeListItem.SourceName(Recipe.Source)} · {Recipe.Ingredients.Count(i => !RecipeSections.IsHeader(i))} ingredienti · " +
        $"{Recipe.Steps.Count(s => !RecipeSections.IsHeader(s))} passaggi{(Recipe.HasVideo ? " · ▶" : "")}{(Recipe.IsFavorite ? " · ★" : "")} · " +
        $"{Recipe.UpdatedAtUtc.ToLocalTime():dd/MM/yy}";

    [ObservableProperty]
    public partial bool IsKeep { get; set; } = keep;
}

public sealed partial class DuplicateGroupViewModel(DuplicateGroup group) : ObservableObject
{
    public DuplicateGroup Group { get; } = group;
    public ObservableCollection<DuplicateChoice> Choices { get; } =
        new(group.Recipes.Select(r => new DuplicateChoice(r, r.Id == group.Suggested.Id)));

    public string Header => Group.Reason == DuplicateReason.StessaFonte
        ? $"Stesso link di origine ({Group.Recipes.Count} ricette)"
        : $"Titolo e ingredienti simili ({Group.Recipes.Count} ricette)";

    public Recipe Keep => Choices.First(c => c.IsKeep).Recipe;
}

public sealed partial class ReviewItem(Recipe recipe, List<string> reasons) : ObservableObject
{
    public Recipe Recipe { get; } = recipe;
    public string Title => Recipe.Title;
    public string Reasons => string.Join(", ", reasons);
    public bool CanRefresh => RecipeRefreshService.CanRefresh(Recipe);
    public string Source => RecipeListItem.SourceName(Recipe.Source) + (CanRefresh ? "" : " · nessuna fonte da rileggere");

    [ObservableProperty] public partial bool IsSelected { get; set; } = true;
    [ObservableProperty] public partial string? Status { get; set; }
}

/// <summary>Controllo del ricettario: doppioni da unire e ricette da rivedere.</summary>
public sealed partial class MaintenanceViewModel(RecipeRepository repository, SettingsService settings, RecipeRefreshService refresher)
    : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];
    public ObservableCollection<ReviewItem> Reviews { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDuplicatesTab), nameof(IsReviewTab))]
    public partial int Tab { get; set; }

    public bool IsDuplicatesTab => Tab == 0;
    public bool IsReviewTab => Tab == 1;

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial string DuplicatesTitle { get; set; } = "Doppioni";
    [ObservableProperty] public partial string ReviewTitle { get; set; } = "Da rivedere";

    public async Task LoadAsync()
    {
        var all = await repository.GetAllAsync();

        Groups.Clear();
        foreach (var g in RecipeMaintenance.FindDuplicates(all, settings.IgnoredDuplicates))
            Groups.Add(new DuplicateGroupViewModel(g));

        Reviews.Clear();
        foreach (var r in all)
        {
            var reasons = RecipeMaintenance.ReviewReasons(r);
            if (reasons.Count > 0) Reviews.Add(new ReviewItem(r, reasons));
        }

        DuplicatesTitle = $"Doppioni ({Groups.Count})";
        ReviewTitle = $"Da rivedere ({Reviews.Count})";
        Status = Groups.Count == 0 && Reviews.Count == 0 ? "Tutto in ordine: nessun doppione e nessuna ricetta da rivedere." : null;
    }

    [RelayCommand]
    private void ShowTab(string tab) => Tab = int.Parse(tab);

    // ---------- Doppioni ----------

    [RelayCommand]
    private void ChooseKeep(DuplicateChoice choice)
    {
        var group = Groups.FirstOrDefault(g => g.Choices.Contains(choice));
        if (group is null) return;
        foreach (var c in group.Choices) c.IsKeep = ReferenceEquals(c, choice);
    }

    [RelayCommand]
    private async Task MergeAsync(DuplicateGroupViewModel group)
    {
        await MergeGroupAsync(group);
        Groups.Remove(group);
        DuplicatesTitle = $"Doppioni ({Groups.Count})";
        Status = $"Unite: è rimasta «{group.Keep.Title}».";
    }

    private async Task MergeGroupAsync(DuplicateGroupViewModel group)
    {
        var keep = group.Keep;
        var others = group.Choices.Where(c => !c.IsKeep).Select(c => c.Recipe).ToList();
        var merged = RecipeMaintenance.Merge(keep, others);
        await repository.SaveAsync(merged);
        foreach (var o in others) await repository.DeleteAsync(o.Id);
    }

    [RelayCommand]
    private async Task MergeAllAsync()
    {
        if (Groups.Count == 0) return;
        var ok = await Shell.Current.DisplayAlertAsync("Unisci tutti",
            $"Unisco i {Groups.Count} gruppi tenendo in ciascuno la ricetta scelta (di solito la più completa)?", "Unisci", "Annulla");
        if (!ok) return;

        IsBusy = true;
        try
        {
            foreach (var g in Groups.ToList()) await MergeGroupAsync(g);
            Status = $"Uniti {Groups.Count} gruppi di doppioni.";
            Groups.Clear();
            DuplicatesTitle = "Doppioni (0)";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void NotDuplicates(DuplicateGroupViewModel group)
    {
        var ignored = settings.IgnoredDuplicates;
        ignored.Add(group.Group.Key);
        settings.IgnoredDuplicates = ignored;
        Groups.Remove(group);
        DuplicatesTitle = $"Doppioni ({Groups.Count})";
    }

    [RelayCommand]
    private Task OpenRecipeAsync(Recipe recipe) => Shell.Current.GoToAsync($"{nameof(RecipeDetailPage)}?id={recipe.Id}");

    // ---------- Da rivedere ----------

    [RelayCommand]
    private Task OpenReviewAsync(ReviewItem item) => Shell.Current.GoToAsync($"{nameof(RecipeDetailPage)}?id={item.Recipe.Id}");

    [RelayCommand]
    private void SelectAllReviews()
    {
        var select = Reviews.Any(r => !r.IsSelected);
        foreach (var r in Reviews) r.IsSelected = select;
    }

    /// <summary>Sistema la struttura senza rete: titoli delle preparazioni, numerazione, portata/tipologia mancanti.</summary>
    [RelayCommand]
    private async Task FixSelectedAsync()
    {
        IsBusy = true;
        try
        {
            var lists = settings.GetTaxonomy();
            var changed = 0;
            foreach (var item in Reviews.Where(r => r.IsSelected))
            {
                var r = item.Recipe.Clone();
                if (RecipeMaintenance.NormalizeStructure(r, lists))
                {
                    await repository.SaveAsync(r);
                    changed++;
                    var left = RecipeMaintenance.ReviewReasons(r);
                    item.Status = left.Count == 0 ? "✓ Sistemata" : "Resta: " + string.Join(", ", left);
                }
                else
                {
                    item.Status = item.CanRefresh ? "Niente da sistemare a mano: prova «Rileggi dalla fonte»." : "Da completare a mano.";
                }
            }
            Status = $"Sistemate {changed} ricette.";
        }
        finally { IsBusy = false; }
    }

    /// <summary>Rilegge dalla fonte (Giallo Zafferano, siti, Instagram, Facebook) le ricette selezionate.</summary>
    [RelayCommand]
    private async Task RefreshSelectedAsync()
    {
        var selected = Reviews.Where(r => r.IsSelected && r.CanRefresh).ToList();
        if (selected.Count == 0) { Status = "Nessuna delle ricette selezionate ha una fonte da rileggere."; return; }

        var ok = await Shell.Current.DisplayAlertAsync("Rileggi dalla fonte",
            $"Rileggo {selected.Count} ricette. Ingredienti e procedimento vengono sostituiti con quelli della fonte; preferiti, note e categorie scelte restano.",
            "Rileggi", "Annulla");
        if (!ok) return;

        IsBusy = true;
        _cts = new CancellationTokenSource();
        var done = 0;
        try
        {
            for (var i = 0; i < selected.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var item = selected[i];
                Status = $"Rileggo {i + 1} di {selected.Count}…";
                item.Status = "In corso…";
                try
                {
                    var outcome = await refresher.RefreshAsync(item.Recipe, ct: _cts.Token);
                    item.Status = (outcome.Changed ? "✓ " : "✗ ") + outcome.Message;
                    if (outcome.Changed) { done++; item.IsSelected = false; }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { item.Status = "✗ " + ex.Message; }
            }
            Status = $"Rilette {done} ricette su {selected.Count}.";
        }
        catch (OperationCanceledException)
        {
            Status = $"Interrotto: rilette {done} ricette.";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();
}
