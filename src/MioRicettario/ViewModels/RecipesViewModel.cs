using MioRicettario.Core.Shopping;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario.ViewModels;

public sealed partial class RecipeListItem(Recipe recipe) : ObservableObject
{
    public Recipe Recipe { get; } = recipe;
    public string Title => Recipe.Title;
    public string? ImageUrl => Recipe.ImageUrl;
    public bool HasImage => !string.IsNullOrWhiteSpace(Recipe.ImageUrl);
    public string TagsText => Recipe.Tags.Count == 0 ? "" : string.Join("  ", Recipe.Tags.Select(t => "#" + t));
    public bool HasTags => Recipe.Tags.Count > 0;

    [ObservableProperty]
    public partial bool IsFavorite { get; set; } = recipe.IsFavorite;

    /// <summary>Selezionata nella modalità "Seleziona" (azioni su più ricette).</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (Recipe.Categories.Count > 0) parts.Add(string.Join(", ", Recipe.Categories));
            if (!string.IsNullOrWhiteSpace(Recipe.Diet)) parts.Add(Recipe.Diet!);
            parts.Add(SourceName(Recipe.Source));
            if (Recipe.TotalMinutes is int m) parts.Add($"{m} min");
            if (Recipe.HasVideo) parts.Add("▶ video");
            return string.Join(" · ", parts);
        }
    }

    public static string SourceName(RecipeSource s) => s switch
    {
        RecipeSource.GialloZafferano => "Giallo Zafferano",
        RecipeSource.Instagram => "Instagram",
        RecipeSource.Facebook => "Facebook",
        RecipeSource.YouTube => "YouTube",
        RecipeSource.Web => "Web",
        _ => "Mia",
    };
}

public sealed partial class CategoryChip(string key, string label) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed partial class RecipesViewModel : ObservableObject
{
    // Chiavi dei filtri: "c:" portata, "d:" tipologia, "t:" etichetta, "f:" speciali.
    public const string AllKey = "c:*";
    public const string NoFilterKey = "f:*";
    public const string FavoritesKey = "f:fav";
    public const string VideoKey = "f:video";

    private readonly RecipeRepository _repository;
    private readonly SyncService _sync;
    private readonly GoogleAuthService _auth;
    private readonly SettingsService _settings;
    private List<Recipe> _all = [];
    // Filtri attivi: più portate (basta una), più filtri della seconda riga (devono valere tutti).
    private readonly HashSet<string> _courses = [];
    private readonly HashSet<string> _filters = [];

    public ObservableCollection<RecipeListItem> Recipes { get; } = [];

    /// <summary>Prima riga: portate.</summary>
    public ObservableCollection<CategoryChip> Categories { get; } = [];

    /// <summary>Seconda riga: preferite, con video, tipologie ed etichette.</summary>
    public ObservableCollection<CategoryChip> Filters { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial string EmptyMessage { get; set; } = "";

    [ObservableProperty]
    public partial string? SyncStatus { get; set; }

    [ObservableProperty]
    public partial bool IsSelecting { get; set; }

    [ObservableProperty]
    public partial string SelectionText { get; set; } = "";

    private readonly ShoppingRepository _shopping;

    public RecipesViewModel(RecipeRepository repository, SyncService sync, GoogleAuthService auth, SettingsService settings,
        ShoppingRepository shopping)
    {
        _shopping = shopping;
        _repository = repository;
        _sync = sync;
        _auth = auth;
        _settings = settings;
        _repository.Changed += (_, _) => ScheduleReload();
        _sync.StatusChanged += (_, s) => MainThread.BeginInvokeOnMainThread(() => SyncStatus = s);
    }

    private CancellationTokenSource? _reloadCts;

    /// <summary>
    /// Ricarica l'elenco una volta sola dopo una raffica di modifiche (una sincronizzazione salva decine di ricette:
    /// ricaricare a ogni salvataggio bloccava l'app).
    /// </summary>
    private void ScheduleReload()
    {
        _reloadCts?.Cancel();
        var cts = _reloadCts = new CancellationTokenSource();
        _ = Task.Delay(400, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try { await LoadAsync(); }
                catch (Exception ex) { SyncStatus = "Errore nel caricare le ricette: " + ex.Message; }
            });
        }, TaskScheduler.Default);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public async Task LoadAsync()
    {
        _all = await _repository.GetAllAsync();
        BuildChips();
        ApplyFilter();
    }

    private void BuildChips()
    {
        // Mostro solo i valori usati da almeno una ricetta, nell'ordine delle liste delle Impostazioni.
        static IEnumerable<string> Ordered(IEnumerable<string> used, IReadOnlyList<string> order)
        {
            var set = used.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim())
                .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
            return order.Where(o => set.Contains(o, StringComparer.CurrentCultureIgnoreCase))
                .Concat(set.Where(u => !order.Contains(u, StringComparer.CurrentCultureIgnoreCase)).OrderBy(u => u));
        }

        var courses = new List<CategoryChip> { new(AllKey, "Tutte") };
        courses.AddRange(Ordered(_all.SelectMany(r => r.Categories), _settings.Courses).Select(c => new CategoryChip("c:" + c, c)));

        var filters = new List<CategoryChip> { new(FavoritesKey, "★ Preferite"), new(VideoKey, "▶ Con video") };
        filters.AddRange(Ordered(_all.Select(r => r.Diet ?? ""), _settings.Diets).Select(d => new CategoryChip("d:" + d, d)));
        filters.AddRange(Ordered(_all.SelectMany(r => r.Tags), _settings.TagList).Select(t => new CategoryChip("t:" + t, "#" + t)));

        _courses.RemoveWhere(k => courses.All(c => c.Key != k));
        _filters.RemoveWhere(k => filters.All(c => c.Key != k));
        foreach (var c in courses) c.IsSelected = c.Key == AllKey ? _courses.Count == 0 : _courses.Contains(c.Key);
        foreach (var c in filters) c.IsSelected = _filters.Contains(c.Key);

        Categories.Clear();
        foreach (var c in courses) Categories.Add(c);
        Filters.Clear();
        foreach (var c in filters) Filters.Add(c);
    }

    private void ApplyFilter()
    {
        IEnumerable<Recipe> query = _all;

        if (_courses.Count > 0)
        {
            var courses = _courses.Select(k => k[2..]).ToList();
            query = query.Where(r => courses.Any(r.HasCategory));
        }

        foreach (var filter in _filters)
        {
            var f = filter;
            query = f switch
            {
                FavoritesKey => query.Where(r => r.IsFavorite),
                VideoKey => query.Where(r => r.HasVideo),
                _ when f.StartsWith("d:") => query.Where(r => string.Equals(r.Diet, f[2..], StringComparison.CurrentCultureIgnoreCase)),
                _ when f.StartsWith("t:") => query.Where(r => r.Tags.Contains(f[2..], StringComparer.CurrentCultureIgnoreCase)),
                _ => query,
            };
        }

        var search = TextUtils.NormalizeForSearch(SearchText ?? "").Trim();
        if (search.Length > 0)
        {
            var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            query = query.Where(r =>
            {
                var haystack = TextUtils.NormalizeForSearch(string.Join(' ',
                    [r.Title, string.Join(' ', r.Categories), r.Diet ?? "", r.Author ?? "", string.Join(' ', r.Tags), string.Join(' ', r.Ingredients)]));
                return words.All(haystack.Contains);
            });
        }

        Recipes.Clear();
        foreach (var r in query.OrderByDescending(r => r.IsFavorite).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase))
            Recipes.Add(new RecipeListItem(r));

        IsEmpty = Recipes.Count == 0;
        EmptyMessage = _all.Count == 0
            ? "Il ricettario è vuoto.\nCondividi un link da Instagram o Giallo Zafferano e scegli \"Salva nel ricettario\", oppure tocca + per incollarlo o importare una chat WhatsApp."
            : "Nessuna ricetta trovata.";
    }

    /// <summary>Portate: un tocco aggiunge la portata al filtro, un secondo tocco la toglie. "Tutte" azzera.</summary>
    /// <summary>Manda l'app a qualcuno (WhatsApp, SMS…).</summary>
    [RelayCommand]
    private Task ShareAppAsync() => AppShareService.ShareAsync();

    [RelayCommand]
    private void SelectCategory(CategoryChip chip)
    {
        if (chip.Key == AllKey) _courses.Clear();
        else if (!_courses.Remove(chip.Key)) _courses.Add(chip.Key);
        foreach (var c in Categories) c.IsSelected = c.Key == AllKey ? _courses.Count == 0 : _courses.Contains(c.Key);
        ApplyFilter();
    }

    /// <summary>Seconda riga: un tocco attiva il filtro, un secondo tocco lo toglie. Si possono combinare.</summary>
    [RelayCommand]
    private void SelectFilter(CategoryChip chip)
    {
        if (!_filters.Remove(chip.Key)) _filters.Add(chip.Key);
        foreach (var c in Filters) c.IsSelected = _filters.Contains(c.Key);
        ApplyFilter();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            if (_auth.IsConfigured && await _auth.IsSignedInAsync())
                await _sync.SyncNowAsync();
        }
        catch (Exception)
        {
            // Lo stato della sync mostra l'errore.
        }
        finally
        {
            await LoadAsync();
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private async Task OpenRecipeAsync(RecipeListItem? item)
    {
        if (item is null) return;
        if (IsSelecting)
        {
            item.IsSelected = !item.IsSelected;
            UpdateSelectionText();
            return;
        }
        await Shell.Current.GoToAsync($"{nameof(RecipeDetailPage)}?id={item.Recipe.Id}");
    }

    // ---------- Selezione multipla: assegnare categorie ed etichette a più ricette ----------

    [RelayCommand]
    private void ToggleSelecting()
    {
        IsSelecting = !IsSelecting;
        foreach (var r in Recipes) r.IsSelected = false;
        UpdateSelectionText();
    }

    [RelayCommand]
    private void SelectAllVisible()
    {
        var select = Recipes.Any(r => !r.IsSelected);
        foreach (var r in Recipes) r.IsSelected = select;
        UpdateSelectionText();
    }

    private void UpdateSelectionText()
    {
        var n = Recipes.Count(r => r.IsSelected);
        SelectionText = n == 1 ? "1 ricetta selezionata" : $"{n} ricette selezionate";
    }

    private List<Recipe> SelectedRecipes() => Recipes.Where(r => r.IsSelected).Select(r => r.Recipe).ToList();

    [RelayCommand]
    private async Task BulkAssignAsync()
    {
        var selected = SelectedRecipes();
        if (selected.Count == 0) { await Shell.Current.DisplayAlertAsync("Seleziona", "Tocca le ricette da modificare.", "OK"); return; }

        const string course = "Aggiungi portata";
        const string removeCourse = "Togli portata";
        const string shoppingList = "🛒 Aggiungi alla spesa";
        const string diet = "Imposta tipologia";
        const string addTag = "Aggiungi etichetta";
        const string removeTag = "Togli etichetta";
        const string delete = "Elimina";
        var action = await Shell.Current.DisplayActionSheetAsync($"{selected.Count} ricette", "Annulla", delete, shoppingList, course, removeCourse, diet, addTag, removeTag);

        switch (action)
        {
            case course:
            {
                var value = await PickAsync("Portata", _settings.Courses, allowNone: false);
                if (string.IsNullOrEmpty(value)) return;
                await ApplyAsync(selected, r => r.SetCategories(r.Categories.Append(value)));
                break;
            }
            case shoppingList:
            {
                var items = selected.SelectMany(r => ShoppingListBuilder.FromRecipe(r)).ToList();
                await _shopping.AddAsync(items);
                IsSelecting = false;
                await LoadAsync();
                if (await Shell.Current.DisplayAlertAsync("Lista della spesa",
                        $"Aggiunti gli ingredienti di {selected.Count} ricette (le cose uguali sono state sommate).", "Apri la lista", "OK"))
                    await Shell.Current.GoToAsync("//shopping");
                return;
            }
            case removeCourse:
            {
                var used = selected.SelectMany(r => r.Categories).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(t => t).ToList();
                if (used.Count == 0) return;
                var value = await Shell.Current.DisplayActionSheetAsync("Portata da togliere", "Annulla", null, [.. used]);
                if (value is null || value == "Annulla") return;
                await ApplyAsync(selected, r => r.Categories.RemoveAll(c => string.Equals(c, value, StringComparison.CurrentCultureIgnoreCase)));
                break;
            }
            case diet:
            {
                var value = await PickAsync("Tipologia", _settings.Diets, allowNone: true);
                if (value is null) return;
                await ApplyAsync(selected, r => r.Diet = value.Length == 0 ? null : value);
                break;
            }
            case addTag:
            {
                var value = await PickAsync("Etichetta da aggiungere", _settings.TagList, allowNone: false);
                if (string.IsNullOrEmpty(value)) return;
                await ApplyAsync(selected, r => { if (!r.Tags.Contains(value, StringComparer.CurrentCultureIgnoreCase)) r.Tags.Add(value); });
                break;
            }
            case removeTag:
            {
                var used = selected.SelectMany(r => r.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(t => t).ToList();
                if (used.Count == 0) return;
                var value = await Shell.Current.DisplayActionSheetAsync("Etichetta da togliere", "Annulla", null, [.. used]);
                if (value is null || value == "Annulla") return;
                await ApplyAsync(selected, r => r.Tags.RemoveAll(t => string.Equals(t, value, StringComparison.CurrentCultureIgnoreCase)));
                break;
            }
            case delete:
            {
                if (!await Shell.Current.DisplayAlertAsync("Elimina", $"Elimino {selected.Count} ricette?", "Elimina", "Annulla")) return;
                foreach (var r in selected) await _repository.DeleteAsync(r.Id);
                break;
            }
            default:
                return;
        }

        IsSelecting = false;
        await LoadAsync();
    }

    /// <summary>Scelta da un elenco, con la possibilità di crearne una nuova. "" = nessuna, null = annullato.</summary>
    private async Task<string?> PickAsync(string title, IReadOnlyList<string> options, bool allowNone)
    {
        const string none = "— Nessuna —";
        const string create = "+ Nuova…";
        var buttons = new List<string>();
        if (allowNone) buttons.Add(none);
        buttons.AddRange(options);
        buttons.Add(create);

        var choice = await Shell.Current.DisplayActionSheetAsync(title, "Annulla", null, [.. buttons]);
        if (choice is null || choice == "Annulla") return null;
        if (choice == none) return "";
        if (choice != create) return choice;

        var name = (await Shell.Current.DisplayPromptAsync(title, "Nome", "Crea", "Annulla"))?.Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (ReferenceEquals(options, _settings.Courses) || title == "Portata") { if (!_settings.Courses.Contains(name)) _settings.Courses = [.. _settings.Courses, name]; }
        else if (title == "Tipologia") { if (!_settings.Diets.Contains(name)) _settings.Diets = [.. _settings.Diets, name]; }
        else if (!_settings.TagList.Contains(name)) _settings.TagList = [.. _settings.TagList, name];
        return name;
    }

    private async Task ApplyAsync(List<Recipe> recipes, Action<Recipe> change)
    {
        foreach (var r in recipes)
        {
            var fresh = await _repository.GetAsync(r.Id);
            if (fresh is null) continue;
            change(fresh);
            await _repository.SaveAsync(fresh);
        }
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync(RecipeListItem? item)
    {
        if (item is null) return;
        var recipe = await _repository.GetAsync(item.Recipe.Id);
        if (recipe is null) return;
        recipe.IsFavorite = !recipe.IsFavorite;
        await _repository.SaveAsync(recipe);
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        const string paste = "Incolla link dagli appunti";
        const string import = "Importa da link o testo";
        const string empty = "Nuova ricetta vuota";
        const string whatsapp = "Importa da una chat WhatsApp";
        var choice = await Shell.Current.DisplayActionSheetAsync("Aggiungi ricetta", "Annulla", null, paste, import, whatsapp, empty);

        switch (choice)
        {
            case paste:
                var text = Clipboard.Default.HasText ? await Clipboard.Default.GetTextAsync() : null;
                await Shell.Current.GoToAsync(nameof(ImportPage), new Dictionary<string, object> { ["shared"] = text ?? "" });
                break;
            case import:
                await Shell.Current.GoToAsync(nameof(ImportPage));
                break;
            case whatsapp:
                await Shell.Current.GoToAsync(nameof(WhatsAppImportPage));
                break;
            case empty:
                await Shell.Current.GoToAsync(nameof(EditRecipePage));
                break;
        }
    }
}
