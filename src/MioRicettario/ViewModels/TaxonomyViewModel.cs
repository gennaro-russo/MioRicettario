using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Models;
using MioRicettario.Services;

namespace MioRicettario.ViewModels;

public enum TaxonomyKind { Portata = 0, Tipologia = 1, Etichetta = 2 }

public sealed record TaxonomyEntry(string Name, int Count)
{
    public string CountText => Count switch { 0 => "nessuna ricetta", 1 => "1 ricetta", _ => $"{Count} ricette" };
}

/// <summary>
/// Gestione di portate, tipologie ed etichette: aggiungere, rinominare (aggiornando le ricette),
/// eliminare, riordinare.
/// </summary>
public sealed partial class TaxonomyViewModel(SettingsService settings, RecipeRepository repository) : ObservableObject
{
    public ObservableCollection<TaxonomyEntry> Entries { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCourses), nameof(IsDiets), nameof(IsTags), nameof(KindLabel))]
    public partial int Tab { get; set; }

    public bool IsCourses => Tab == 0;
    public bool IsDiets => Tab == 1;
    public bool IsTags => Tab == 2;
    private TaxonomyKind Kind => (TaxonomyKind)Tab;
    public string KindLabel => Kind switch { TaxonomyKind.Portata => "portata", TaxonomyKind.Tipologia => "tipologia", _ => "etichetta" };

    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    partial void OnTabChanged(int value) => _ = LoadAsync();

    public async Task LoadAsync()
    {
        var recipes = await repository.GetAllAsync();
        var list = GetList();

        int Count(string name) => Kind switch
        {
            TaxonomyKind.Portata => recipes.Count(r => r.Categories.Any(c => Same(c, name))),
            TaxonomyKind.Tipologia => recipes.Count(r => Same(r.Diet, name)),
            _ => recipes.Count(r => r.Tags.Any(t => Same(t, name))),
        };

        // Valori usati nelle ricette ma assenti dall'elenco (es. scritti a mano): li mostro in fondo.
        var used = Kind switch
        {
            TaxonomyKind.Portata => recipes.SelectMany(r => r.Categories),
            TaxonomyKind.Tipologia => recipes.Select(r => r.Diet),
            _ => recipes.SelectMany(r => r.Tags),
        };
        var extra = used.Where(u => !string.IsNullOrWhiteSpace(u) && !list.Any(l => Same(l, u)))
            .Select(u => u!.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(u => u);

        Entries.Clear();
        foreach (var name in list.Concat(extra)) Entries.Add(new TaxonomyEntry(name, Count(name)));
    }

    [RelayCommand]
    private void ShowTab(string tab) => Tab = int.Parse(tab);

    [RelayCommand]
    private async Task AddAsync()
    {
        var name = await Shell.Current.DisplayPromptAsync($"Nuova {KindLabel}", "Nome", "Aggiungi", "Annulla");
        name = name?.Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(name)) return;
        var list = GetList().ToList();
        if (list.Any(l => Same(l, name))) { Status = $"«{name}» c'è già."; return; }
        list.Add(name);
        SetList(list);
        Status = $"Aggiunta «{name}».";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RenameAsync(TaxonomyEntry entry)
    {
        var name = await Shell.Current.DisplayPromptAsync($"Rinomina {KindLabel}", $"Nuovo nome per «{entry.Name}»",
            "Rinomina", "Annulla", initialValue: entry.Name);
        name = name?.Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(name) || name == entry.Name) return;

        IsBusy = true;
        try
        {
            var list = GetList().ToList();
            var idx = list.FindIndex(l => Same(l, entry.Name));
            var mergeInto = list.Any(l => Same(l, name));
            if (idx >= 0)
            {
                if (mergeInto) list.RemoveAt(idx); else list[idx] = name;
            }
            else if (!mergeInto) list.Add(name);
            SetList(list);

            var changed = await UpdateRecipesAsync(entry.Name, name);
            Status = $"«{entry.Name}» → «{name}»: aggiornate {changed} ricette.";
        }
        finally { IsBusy = false; }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync(TaxonomyEntry entry)
    {
        var fromRecipes = false;
        if (entry.Count > 0)
        {
            var choice = await Shell.Current.DisplayActionSheetAsync($"Elimina «{entry.Name}»", "Annulla", null,
                $"Togli anche dalle {entry.Count} ricette", "Togli solo dall'elenco");
            if (choice is null or "Annulla") return;
            fromRecipes = choice.StartsWith("Togli anche");
        }
        else if (!await Shell.Current.DisplayAlertAsync("Elimina", $"Elimino «{entry.Name}» dall'elenco?", "Elimina", "Annulla"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            SetList(GetList().Where(l => !Same(l, entry.Name)).ToList());
            var changed = fromRecipes ? await UpdateRecipesAsync(entry.Name, null) : 0;
            Status = fromRecipes ? $"Eliminata «{entry.Name}» da {changed} ricette." : $"Eliminata «{entry.Name}» dall'elenco.";
        }
        finally { IsBusy = false; }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task MoveUpAsync(TaxonomyEntry entry)
    {
        var list = GetList().ToList();
        var i = list.FindIndex(l => Same(l, entry.Name));
        if (i <= 0) return;
        (list[i - 1], list[i]) = (list[i], list[i - 1]);
        SetList(list);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (!await Shell.Current.DisplayAlertAsync("Elenchi predefiniti", "Ripristino portate, tipologie ed etichette predefinite? Le ricette non cambiano.", "Ripristina", "Annulla")) return;
        settings.ResetTaxonomy();
        await LoadAsync();
    }

    /// <summary>Completa portata, tipologia ed etichette mancanti nelle ricette già salvate.</summary>
    [RelayCommand]
    private async Task AutoClassifyAsync()
    {
        IsBusy = true;
        try
        {
            var lists = settings.GetTaxonomy();
            var changed = 0;
            foreach (var r in await repository.GetAllAsync())
            {
                var copy = r.Clone();
                if (RecipeMaintenance.NormalizeStructure(copy, lists)) { await repository.SaveAsync(copy); changed++; }
            }
            Status = $"Classificate e sistemate {changed} ricette.";
        }
        finally { IsBusy = false; }
        await LoadAsync();
    }

    /// <summary>Sostituisce (o toglie, se newName è null) un valore in tutte le ricette.</summary>
    private async Task<int> UpdateRecipesAsync(string oldName, string? newName)
    {
        var changed = 0;
        foreach (var r in await repository.GetAllAsync())
        {
            var touched = false;
            switch (Kind)
            {
                case TaxonomyKind.Portata when r.Categories.Any(c => Same(c, oldName)):
                    r.SetCategories(r.Categories.Select(c => Same(c, oldName) ? newName : c));
                    touched = true; break;
                case TaxonomyKind.Tipologia when Same(r.Diet, oldName):
                    r.Diet = newName; touched = true; break;
                case TaxonomyKind.Etichetta when r.Tags.Any(t => Same(t, oldName)):
                    r.Tags = r.Tags.Where(t => !Same(t, oldName)).ToList();
                    if (newName is not null && !r.Tags.Any(t => Same(t, newName))) r.Tags.Add(newName);
                    touched = true; break;
            }
            if (touched) { await repository.SaveAsync(r); changed++; }
        }
        return changed;
    }

    private IReadOnlyList<string> GetList() => Kind switch
    {
        TaxonomyKind.Portata => settings.Courses,
        TaxonomyKind.Tipologia => settings.Diets,
        _ => settings.TagList,
    };

    private void SetList(IReadOnlyList<string> list)
    {
        switch (Kind)
        {
            case TaxonomyKind.Portata: settings.Courses = list; break;
            case TaxonomyKind.Tipologia: settings.Diets = list; break;
            default: settings.TagList = list; break;
        }
    }

    private static bool Same(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.CurrentCultureIgnoreCase);
}
