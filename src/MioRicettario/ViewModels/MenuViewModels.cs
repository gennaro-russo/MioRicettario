using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Menus;
using MioRicettario.Core.Models;
using MioRicettario.Core.Shopping;
using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario.ViewModels;

internal static class MenuText
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public static string Subtitle(Menu m)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.Occasion)) parts.Add(m.Occasion!);
        if (m.Date is { } d) parts.Add(d.ToString("ddd d MMM yyyy", It));
        if (m.Guests is > 0) parts.Add($"{m.Guests} persone");
        return string.Join(" · ", parts);
    }

    public static string Count(int n) => n == 1 ? "1 ricetta" : $"{n} ricette";
}

// ---------------------------------------------------------------------------
// Elenco dei menu
// ---------------------------------------------------------------------------

public sealed class MenuCard(Menu menu, string? imageUrl)
{
    public Guid Id { get; } = menu.Id;
    public string Name { get; } = menu.Name;
    public string Subtitle { get; } = MenuText.Subtitle(menu);
    public bool HasSubtitle => Subtitle.Length > 0;
    public string Count { get; } = MenuText.Count(menu.Entries.Count);
    public string? ImageUrl { get; } = imageUrl;
    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);
    public bool IsPast { get; } = menu.Date is { } d && d.Date < DateTime.Today;
}

public sealed partial class MenusViewModel(MenuRepository menus, RecipeRepository recipes) : ObservableObject
{
    public ObservableCollection<MenuCard> Menus { get; } = [];
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public async Task LoadAsync()
    {
        var all = await menus.GetMenusAsync();
        var byId = (await recipes.GetAllAsync()).ToDictionary(r => r.Id);
        Menus.Clear();
        foreach (var m in all)
        {
            // Foto del menu: quella della prima ricetta che ne ha una.
            var photo = m.Entries.Select(e => byId.GetValueOrDefault(e.RecipeId)?.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
            Menus.Add(new MenuCard(m, photo));
        }
        IsEmpty = Menus.Count == 0;
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        var name = await Shell.Current.DisplayPromptAsync("Nuovo menu", "Come lo chiami? (es. Natale, Cena con gli amici)", "Crea", "Annulla", "Natale");
        if (string.IsNullOrWhiteSpace(name)) return;
        var menu = new Menu { Name = name.Trim() };
        await menus.SaveAsync(menu);
        await Shell.Current.GoToAsync($"{nameof(MenuDetailPage)}?id={menu.Id}");
    }

    [RelayCommand]
    private Task OpenAsync(MenuCard? card) =>
        card is null ? Task.CompletedTask : Shell.Current.GoToAsync($"{nameof(MenuDetailPage)}?id={card.Id}");

    [RelayCommand]
    private async Task DeleteAsync(MenuCard? card)
    {
        if (card is null) return;
        if (!await Shell.Current.DisplayAlertAsync("Elimina menu", $"Elimino il menu «{card.Name}»? Le ricette restano nel ricettario.", "Elimina", "Annulla")) return;
        await menus.DeleteAsync(card.Id);
        await LoadAsync();
    }
}

// ---------------------------------------------------------------------------
// Dettaglio / modifica di un menu
// ---------------------------------------------------------------------------

public sealed partial class MenuRecipeRow(MenuDetailViewModel owner, MenuEntry entry, Recipe recipe) : ObservableObject
{
    public MenuEntry Entry { get; } = entry;
    public Recipe Recipe { get; } = recipe;
    public string Title => Recipe.Title;
    public string? ImageUrl => Recipe.ImageUrl;
    public bool HasImage => !string.IsNullOrWhiteSpace(Recipe.ImageUrl);

    /// <summary>"8 porzioni" o "dose ×2" (ricette senza porzioni).</summary>
    public string ServingsText
    {
        get
        {
            var s = owner.Menu?.ServingsFor(Entry, Recipe);
            if (Recipe.Servings is > 0) return $"{s ?? Recipe.Servings} porzioni";
            return $"dose ×{s ?? 1}";
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(ServingsText));
}

public sealed class MenuCourseGroup(string name, IEnumerable<MenuRecipeRow> rows) : ObservableCollection<MenuRecipeRow>(rows)
{
    public string Name { get; } = name;
}

public sealed partial class MenuDetailViewModel(MenuRepository menus, RecipeRepository recipes) : ObservableObject, IQueryAttributable
{
    private Guid _id;
    private bool _loading;

    public Menu? Menu { get; private set; }
    public ObservableCollection<MenuCourseGroup> Courses { get; } = [];
    public IReadOnlyList<string> Occasions { get; } = MenuOccasions.All;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? Occasion { get; set; }
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial bool HasDate { get; set; }
    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial int Guests { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";

    public string GuestsText => Guests > 0 ? $"{Guests} persone" : "Persone: non indicate";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var id)) _id = id;
    }

    public async Task LoadAsync()
    {
        Menu = await menus.GetAsync(_id);
        if (Menu is null) { await Shell.Current.GoToAsync(".."); return; }

        _loading = true;
        try
        {
            Name = Menu.Name;
            Occasion = Menu.Occasion;
            Description = Menu.Description;
            HasDate = Menu.Date is not null;
            Date = Menu.Date ?? DateTime.Today;
            Guests = Menu.Guests ?? 0;
        }
        finally { _loading = false; }
        OnPropertyChanged(nameof(GuestsText));
        await RebuildAsync();
    }

    private async Task RebuildAsync()
    {
        if (Menu is null) return;
        var byId = (await recipes.GetAllAsync()).ToDictionary(r => r.Id);
        // Le ricette cancellate spariscono anche dal menu.
        Menu.Entries.RemoveAll(e => !byId.TryGetValue(e.RecipeId, out var r) || r.IsDeleted);

        Courses.Clear();
        foreach (var (course, list) in MenuShopping.Courses(Menu, byId))
        {
            var rows = list.Select(r => new MenuRecipeRow(this, Menu.Entries.First(e => e.RecipeId == r.Id), r));
            Courses.Add(new MenuCourseGroup(course, rows));
        }
        IsEmpty = Menu.Entries.Count == 0;
        Summary = MenuText.Count(Menu.Entries.Count);
    }

    private async Task SaveAsync()
    {
        if (Menu is null || _loading) return;
        Menu.Name = string.IsNullOrWhiteSpace(Name) ? "Menu" : Name.Trim();
        Menu.Occasion = string.IsNullOrWhiteSpace(Occasion) ? null : Occasion;
        Menu.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        Menu.Date = HasDate ? Date.Date : null;
        Menu.Guests = Guests > 0 ? Guests : null;
        await menus.SaveAsync(Menu);
    }

    partial void OnOccasionChanged(string? value) => _ = SaveAsync();
    partial void OnHasDateChanged(bool value) => _ = SaveAsync();
    partial void OnDateChanged(DateTime value) => _ = SaveAsync();

    partial void OnGuestsChanged(int value)
    {
        OnPropertyChanged(nameof(GuestsText));
        foreach (var row in Courses.SelectMany(c => c)) row.Refresh();
        _ = SaveAsync();
    }

    /// <summary>Nome e descrizione si salvano quando si esce dalla pagina (non a ogni lettera).</summary>
    public Task SaveTextAsync() => SaveAsync();

    [RelayCommand] private void MoreGuests() => Guests = Math.Min(Guests + 1, 99);
    [RelayCommand] private void FewerGuests() => Guests = Math.Max(Guests - 1, 0);

    [RelayCommand]
    private async Task ChangeServingsAsync(MenuRecipeRow? row)
    {
        if (row is null || Menu is null) return;
        var current = Menu.ServingsFor(row.Entry, row.Recipe) ?? row.Recipe.Servings ?? 1;
        var label = row.Recipe.Servings is > 0 ? "Quante porzioni?" : "Che dose? (1 = ricetta così com'è, 2 = doppia…)";
        var text = await Shell.Current.DisplayPromptAsync(row.Title, label, "OK", "Annulla", keyboard: Keyboard.Numeric,
            initialValue: current.ToString(CultureInfo.InvariantCulture), maxLength: 2);
        if (!int.TryParse(text, out var n) || n <= 0) return;
        row.Entry.Servings = n;
        row.Refresh();
        await SaveAsync();
    }

    [RelayCommand]
    private async Task RemoveAsync(MenuRecipeRow? row)
    {
        if (row is null || Menu is null) return;
        Menu.Entries.Remove(row.Entry);
        await SaveAsync();
        await RebuildAsync();
    }

    [RelayCommand]
    private Task OpenRecipeAsync(MenuRecipeRow? row) =>
        row is null ? Task.CompletedTask : Shell.Current.GoToAsync($"{nameof(RecipeDetailPage)}?id={row.Recipe.Id}");

    [RelayCommand]
    private async Task AddRecipesAsync()
    {
        await SaveAsync();
        await Shell.Current.GoToAsync($"{nameof(MenuRecipePickerPage)}?id={_id}");
    }

    [RelayCommand]
    private async Task ShoppingAsync()
    {
        await SaveAsync();
        await Shell.Current.GoToAsync($"{nameof(MenuShoppingPage)}?id={_id}");
    }

    [RelayCommand]
    private async Task ShareAsync()
    {
        if (Menu is null) return;
        await SaveAsync();
        var withShopping = await Shell.Current.DisplayActionSheetAsync("Condividi il menu", "Annulla", null,
            "Solo il menu", "Menu e lista della spesa");
        if (withShopping is null or "Annulla") return;
        var byId = (await recipes.GetAllAsync()).ToDictionary(r => r.Id);
        await Share.Default.RequestAsync(new ShareTextRequest
        {
            Title = Menu.Name,
            Text = MenuShopping.ToText(Menu, byId, withShopping == "Menu e lista della spesa"),
        });
    }

    [RelayCommand]
    private async Task DuplicateAsync()
    {
        if (Menu is null) return;
        await SaveAsync();
        var copy = Menu.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = Menu.Name + " (copia)";
        copy.CheckedItems = [];
        copy.Date = null;
        copy.CreatedAtUtc = DateTime.UtcNow;
        await menus.SaveAsync(copy);
        await Shell.Current.GoToAsync($"../{nameof(MenuDetailPage)}?id={copy.Id}");
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Menu is null) return;
        if (!await Shell.Current.DisplayAlertAsync("Elimina menu", $"Elimino il menu «{Menu.Name}»? Le ricette restano nel ricettario.", "Elimina", "Annulla")) return;
        await menus.DeleteAsync(Menu.Id);
        Menu = null;
        await Shell.Current.GoToAsync("..");
    }
}

// ---------------------------------------------------------------------------
// Scelta delle ricette da aggiungere al menu
// ---------------------------------------------------------------------------

public sealed partial class PickableRecipe(Recipe recipe, bool selected) : ObservableObject
{
    public Recipe Recipe { get; } = recipe;
    public string Title => Recipe.Title;
    public string Subtitle => string.Join(" · ", Recipe.Categories.Append(Recipe.Diet).Where(x => !string.IsNullOrWhiteSpace(x)));
    public string? ImageUrl => Recipe.ImageUrl;
    public bool HasImage => !string.IsNullOrWhiteSpace(Recipe.ImageUrl);
    [ObservableProperty] public partial bool IsSelected { get; set; } = selected;
}

public sealed partial class MenuRecipePickerViewModel(MenuRepository menus, RecipeRepository recipes) : ObservableObject, IQueryAttributable
{
    private Guid _id;
    private List<PickableRecipe> _all = [];

    public ObservableCollection<PickableRecipe> Items { get; } = [];
    [ObservableProperty] public partial string? SearchText { get; set; }
    [ObservableProperty] public partial string ButtonText { get; set; } = "Aggiungi";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var id)) _id = id;
    }

    public async Task LoadAsync()
    {
        var menu = await menus.GetAsync(_id);
        var already = menu?.Entries.Select(e => e.RecipeId).ToHashSet() ?? [];
        _all = (await recipes.GetAllAsync()).Where(r => !r.IsDeleted && !already.Contains(r.Id))
            .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new PickableRecipe(r, false)).ToList();
        Filter();
    }

    partial void OnSearchTextChanged(string? value) => Filter();

    private void Filter()
    {
        var words = Core.Text.TextUtils.NormalizeForSearch(SearchText ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Items.Clear();
        foreach (var p in _all.Where(p => words.All(w =>
                     Core.Text.TextUtils.NormalizeForSearch(p.Title + " " + p.Subtitle + " " + string.Join(' ', p.Recipe.Tags)).Contains(w))))
            Items.Add(p);
    }

    [RelayCommand]
    private void Toggle(PickableRecipe? item)
    {
        if (item is null) return;
        item.IsSelected = !item.IsSelected;
        var n = _all.Count(p => p.IsSelected);
        ButtonText = n == 0 ? "Aggiungi" : $"Aggiungi {MenuText.Count(n)}";
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var picked = _all.Where(p => p.IsSelected).ToList();
        var menu = await menus.GetAsync(_id);
        if (menu is not null && picked.Count > 0)
        {
            menu.Entries.AddRange(picked.Select(p => new MenuEntry { RecipeId = p.Recipe.Id }));
            await menus.SaveAsync(menu);
        }
        await Shell.Current.GoToAsync("..");
    }
}

// ---------------------------------------------------------------------------
// Spesa del menu
// ---------------------------------------------------------------------------

public sealed partial class MenuShoppingViewModel(MenuRepository menus, RecipeRepository recipes, ShoppingRepository shopping)
    : ObservableObject, IQueryAttributable
{
    private Guid _id;
    private Menu? _menu;

    public ObservableCollection<ShoppingGroup> Groups { get; } = [];
    [ObservableProperty] public partial string Title { get; set; } = "Spesa del menu";
    [ObservableProperty] public partial string NewItemText { get; set; } = "";
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var id)) _id = id;
    }

    public async Task LoadAsync()
    {
        _menu = await menus.GetAsync(_id);
        if (_menu is null) return;
        Title = "Spesa: " + _menu.Name;
        var items = await BuildAsync();

        Groups.Clear();
        foreach (var g in items.Where(i => !i.IsChecked).GroupBy(i => i.Aisle).OrderBy(g => ShoppingAisles.Order(g.Key)))
            Groups.Add(new ShoppingGroup(g.Key, g.Select(i => new ShoppingRow(i))));
        var done = items.Where(i => i.IsChecked).ToList();
        if (done.Count > 0) Groups.Add(new ShoppingGroup($"Già presi ({done.Count})", done.Select(i => new ShoppingRow(i))));

        var toBuy = items.Count(i => !i.IsChecked);
        IsEmpty = items.Count == 0;
        Summary = items.Count == 0 ? "" : toBuy == 0 ? "Tutto preso! 🎉" : $"{toBuy} da comprare";
    }

    private async Task<List<ShoppingItem>> BuildAsync()
    {
        var byId = (await recipes.GetAllAsync()).ToDictionary(r => r.Id);
        return _menu is null ? [] : MenuShopping.Build(_menu, byId);
    }

    [RelayCommand]
    private async Task ToggleAsync(ShoppingRow? row)
    {
        if (row is null || _menu is null) return;
        var key = ShoppingListBuilder.Key(row.Name);
        if (!_menu.CheckedItems.Remove(key)) _menu.CheckedItems.Add(key);
        await menus.SaveAsync(_menu);
        await LoadAsync();
    }

    /// <summary>Cose in più per il menu (es. spumante): si scrivono come nella lista della spesa.</summary>
    [RelayCommand]
    private async Task AddExtraAsync()
    {
        if (_menu is null || string.IsNullOrWhiteSpace(NewItemText)) return;
        foreach (var piece in NewItemText.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            _menu.ExtraItems.Add(piece);
        NewItemText = "";
        await menus.SaveAsync(_menu);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RemoveAsync(ShoppingRow? row)
    {
        if (row is null || _menu is null) return;
        var key = ShoppingListBuilder.Key(row.Name);
        var removed = _menu.ExtraItems.RemoveAll(x => ShoppingListBuilder.ParseLine(x) is { } p && ShoppingListBuilder.Key(p.Name) == key);
        if (removed == 0)
        {
            // Ingrediente di una ricetta: non lo cancello dalla ricetta, lo segno come "già in casa".
            if (!_menu.CheckedItems.Contains(key)) _menu.CheckedItems.Add(key);
            await CommunityToolkitToast.ShowAsync($"«{row.Name}» segnato come già preso (è un ingrediente delle ricette).");
        }
        await menus.SaveAsync(_menu);
        await LoadAsync();
    }

    /// <summary>Copia le voci ancora da prendere nella lista della spesa di casa (quella condivisa).</summary>
    [RelayCommand]
    private async Task CopyToMainListAsync()
    {
        if (_menu is null) return;
        var items = (await BuildAsync()).Where(i => !i.IsChecked).ToList();
        if (items.Count == 0) return;
        foreach (var i in items)
        {
            i.Id = Guid.NewGuid();
            i.ForRecipes = ["menu " + _menu.Name];
        }
        await shopping.AddAsync(items);
        if (await Shell.Current.DisplayAlertAsync("Lista della spesa", $"Copiate {items.Count} voci nella lista della spesa.", "Apri la lista", "OK"))
            await Shell.Current.GoToAsync("//shopping");
    }

    [RelayCommand]
    private async Task UncheckAllAsync()
    {
        if (_menu is null || _menu.CheckedItems.Count == 0) return;
        _menu.CheckedItems.Clear();
        await menus.SaveAsync(_menu);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ShareAsync()
    {
        if (_menu is null) return;
        var byId = (await recipes.GetAllAsync()).ToDictionary(r => r.Id);
        await Share.Default.RequestAsync(new ShareTextRequest { Title = _menu.Name, Text = MenuShopping.ToText(_menu, byId, withShopping: true) });
    }
}
