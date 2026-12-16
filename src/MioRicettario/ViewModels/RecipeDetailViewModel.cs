using MioRicettario.Core.Shopping;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using MioRicettario.Core.Video;
using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario.ViewModels;

public sealed partial class IngredientItem(string text, bool inSection = false) : ObservableObject
{
    /// <summary>True se l'ingrediente appartiene a una preparazione con titolo (va indentato).</summary>
    public bool InSection { get; } = inSection;

    [ObservableProperty]
    public partial string Text { get; set; } = text;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    /// <summary>Titolo di preparazione, es. "Per la crema:".</summary>
    public bool IsHeader => RecipeSections.IsHeader(Text);
    public bool IsItem => !IsHeader;
}

public sealed record StepItem(int Number, string Text, bool InSection = false, int Index = -1, string? Photo = null)
{
    public bool HasPhoto => !string.IsNullOrWhiteSpace(Photo);
    public bool CanHavePhoto => !IsHeader && Index >= 0;
    public bool IsHeader => RecipeSections.IsHeader(Text);
    public string NumberText => IsHeader ? "" : Number.ToString();
    public string DisplayText => IsHeader ? RecipeSections.HeaderName(Text) : Text;
}

/// <summary>Una preparazione mostrata come piccola ricetta: i suoi ingredienti e i suoi passaggi.</summary>
public sealed record PartView(string Title, List<IngredientItem> Ingredients, List<StepItem> Steps)
{
    public bool HasIngredients => Ingredients.Count > 0;
    public bool HasSteps => Steps.Count > 0;
}

public sealed partial class RecipeDetailViewModel(RecipeRepository repository, RecipeShareService shareService, RecipeRefreshService refresher,
    PhotoService photos, ShoppingRepository shopping, AiReviewService aiReview, MenuRepository menus)
    : ObservableObject, IQueryAttributable
{
    private Guid _id;
    private Dictionary<string, bool> _checked = [];

    public ObservableCollection<IngredientItem> Ingredients { get; } = [];
    public ObservableCollection<StepItem> Steps { get; } = [];
    public ObservableCollection<PartView> Parts { get; } = [];

    [ObservableProperty]
    public partial bool HasParts { get; set; }

    /// <summary>Ricette collegate (es. la frolla della crostata): un tocco le apre.</summary>
    public ObservableCollection<LinkedRecipeItem> LinkedRecipes { get; } = [];

    [ObservableProperty]
    public partial bool HasLinkedRecipes { get; set; }

    /// <summary>Avvisa la pagina che deve (ri)caricare il video.</summary>
    public event EventHandler<VideoContent?>? VideoChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(InfoText), nameof(HasVideo), nameof(HasNotes), nameof(HasDescription),
        nameof(HasSource), nameof(ServingsText), nameof(IsFavorite), nameof(ClassificationText), nameof(HasClassification),
        nameof(Photo), nameof(HasPhoto))]
    public partial Recipe? Recipe { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ServingsText))]
    public partial int Servings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIngredientsTab), nameof(IsStepsTab), nameof(IsNotesTab), nameof(IsPartsTab), nameof(ShowIngredients))]
    public partial int SelectedTab { get; set; }

    /// <summary>Schermo largo (tablet): ingredienti sempre visibili in una colonna a sinistra, schede a destra.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIngredients), nameof(ShowIngredientsTabButton))]
    public partial bool IsWide { get; set; }

    public bool ShowIngredients => IsWide || IsIngredientsTab;
    public bool ShowIngredientsTabButton => !IsWide;

    partial void OnIsWideChanged(bool value)
    {
        if (value && SelectedTab == 0) SelectedTab = HasParts ? 3 : 1;
    }

    [ObservableProperty]
    public partial bool IsVideoVisible { get; set; } = true;

    public string Title => Recipe?.Title ?? "";

    public string ClassificationText => Recipe is null
        ? ""
        : string.Join(" · ", Recipe.Categories.Append(Recipe.Diet).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!)
            .Concat(Recipe.Tags.Count == 0 ? [] : [string.Join(" ", Recipe.Tags.Select(t => "#" + t))]));

    public bool HasClassification => !string.IsNullOrWhiteSpace(ClassificationText);
    public bool IsFavorite => Recipe?.IsFavorite == true;
    public bool HasVideo => Recipe?.HasVideo == true;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Recipe?.Notes);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Recipe?.Description);
    public bool HasSource => !string.IsNullOrWhiteSpace(Recipe?.SourceUrl);
    public bool IsIngredientsTab => SelectedTab == 0;
    public bool IsStepsTab => SelectedTab == 1;
    public bool IsNotesTab => SelectedTab == 2;
    public bool IsPartsTab => SelectedTab == 3;

    private int BaseServings => Recipe?.Servings is > 0 ? Recipe.Servings!.Value : 1;
    private bool KnowsServings => Recipe?.Servings is > 0;

    public string ServingsText => KnowsServings
        ? $"{Servings} {(Servings == 1 ? "porzione" : "porzioni")}"
        : $"Dose ×{Servings}";

    public string InfoText
    {
        get
        {
            if (Recipe is null) return "";
            var parts = new List<string> { RecipeListItem.SourceName(Recipe.Source) };
            if (!string.IsNullOrWhiteSpace(Recipe.Author)) parts.Add(Recipe.Source == RecipeSource.Instagram ? "@" + Recipe.Author : Recipe.Author!);
            if (Recipe.PrepMinutes is int p) parts.Add($"prep. {p} min");
            if (Recipe.CookMinutes is int c) parts.Add($"cottura {c} min");
            if (!string.IsNullOrWhiteSpace(Recipe.AddedBy)) parts.Add("aggiunta da " + Recipe.AddedBy!.Split('@')[0]);
            return string.Join(" · ", parts);
        }
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var id))
            _id = id;
    }

    public async Task LoadAsync()
    {
        var recipe = await repository.GetAsync(_id);
        if (recipe is null)
        {
            await Shell.Current.GoToAsync("..");
            return;
        }

        var firstLoad = Recipe is null;
        var videoChanged = firstLoad || Recipe!.VideoUrl != recipe.VideoUrl || Recipe.VideoEmbedUrl != recipe.VideoEmbedUrl;
        var servingsChanged = Recipe?.Servings != recipe.Servings;
        Recipe = recipe;
        HasParts = RecipeSections.HasParts(recipe);
        if (servingsChanged || Servings == 0) Servings = BaseServings;

        RebuildIngredients();
        RebuildSteps();
        RebuildParts();
        await RebuildLinksAsync();

        // Le ricette con più preparazioni si aprono sulla vista "per preparazione".
        if (firstLoad && HasParts) SelectedTab = 3;
        if (!HasParts && SelectedTab == 3) SelectedTab = IsWide ? 1 : 0;

        if (videoChanged) VideoChanged?.Invoke(this, VideoPresenter.For(recipe));
    }

    /// <summary>Mette nella lista della spesa gli ingredienti per le porzioni scelte (e, se vuoi, quelli delle ricette collegate).</summary>
    [RelayCommand]
    private async Task AddToShoppingAsync()
    {
        if (Recipe is null) return;
        var items = ShoppingListBuilder.FromRecipe(Recipe, Servings > 0 ? Servings : null);
        var titles = new List<string> { Recipe.Title };

        if (LinkedRecipes.Count > 0)
        {
            var names = string.Join(", ", LinkedRecipes.Select(l => l.Title));
            if (await Shell.Current.DisplayAlertAsync("Lista della spesa", $"Aggiungo anche gli ingredienti delle ricette collegate ({names})?", "Sì", "No"))
            {
                foreach (var link in LinkedRecipes)
                    if (await repository.GetAsync(link.Id) is { IsDeleted: false } linked)
                    {
                        items.AddRange(ShoppingListBuilder.FromRecipe(linked));
                        titles.Add(linked.Title);
                    }
            }
        }

        if (items.Count == 0)
        {
            await Shell.Current.DisplayAlertAsync("Lista della spesa", "Questa ricetta non ha ingredienti da aggiungere.", "OK");
            return;
        }
        await shopping.AddAsync(items);
        // Un solo tocco: niente domande, solo un avviso in basso.
        await CommunityToolkitToast.ShowAsync($"🛒 {items.Count} ingredienti di {string.Join(", ", titles)} aggiunti alla lista della spesa");
    }

    /// <summary>
    /// Salva una sola modifica partendo dalla versione più recente nel database: la ricetta aperta
    /// può essere vecchia (es. aggiornata dalla sincronizzazione mentre la pagina era aperta).
    /// </summary>
    private async Task SaveFieldAsync(Action<Recipe> change)
    {
        if (Recipe is null) return;
        var fresh = await repository.GetAsync(Recipe.Id) ?? Recipe;
        change(fresh);
        await repository.SaveAsync(fresh);
    }

    /// <summary>Aggiunge la ricetta a un menu esistente o a uno nuovo.</summary>
    [RelayCommand]
    private async Task AddToMenuAsync()
    {
        if (Recipe is null) return;
        const string create = "+ Nuovo menu…";
        var all = await menus.GetMenusAsync();
        var names = all.Select(m => m.Name).Append(create).ToArray();
        var choice = await Shell.Current.DisplayActionSheetAsync("Aggiungi a un menu", "Annulla", null, names);
        if (choice is null or "Annulla") return;

        Core.Menus.Menu? menu;
        if (choice == create)
        {
            var name = await Shell.Current.DisplayPromptAsync("Nuovo menu", "Come lo chiami?", "Crea", "Annulla", "Natale");
            if (string.IsNullOrWhiteSpace(name)) return;
            menu = new Core.Menus.Menu { Name = name.Trim() };
        }
        else menu = all.FirstOrDefault(m => m.Name == choice);
        if (menu is null) return;

        if (menu.Entries.All(e => e.RecipeId != Recipe.Id))
            menu.Entries.Add(new Core.Menus.MenuEntry { RecipeId = Recipe.Id, Servings = Servings != BaseServings && Servings > 0 ? Servings : null });
        await menus.SaveAsync(menu);
        await CommunityToolkitToast.ShowAsync($"«{Recipe.Title}» aggiunta al menu «{menu.Name}»");
    }

    /// <summary>Riordina questa ricetta con l'AI (anche se era già stata revisionata).</summary>
    [RelayCommand]
    private async Task AiReviewAsync()
    {
        if (Recipe is null) return;
        IsRefreshing = true;
        try
        {
            var outcome = await aiReview.ReviewNowAsync(Recipe);
            await LoadAsync();
            var msg = outcome.Changed ? "Ricetta sistemata con l'AI. Se non ti piace, dal menu ⋮ scegli «Annulla revisione AI»." : "L'AI non ha trovato niente da cambiare.";
            if (outcome.Kept.Count > 0) msg += "\nLasciati com'erano: " + string.Join("; ", outcome.Kept) + ".";
            await Shell.Current.DisplayAlertAsync("Revisione AI", msg, "OK");
        }
        catch (Exception ex) { await Shell.Current.DisplayAlertAsync("Revisione AI", ex.Message, "OK"); }
        finally { IsRefreshing = false; }
    }

    [RelayCommand]
    private async Task UndoAiReviewAsync()
    {
        if (Recipe is null) return;
        if (!aiReview.HasBackup(Recipe.Id))
        {
            await Shell.Current.DisplayAlertAsync("Annulla revisione AI", "Su questo telefono non c'è una versione precedente della ricetta.", "OK");
            return;
        }
        if (!await Shell.Current.DisplayAlertAsync("Annulla revisione AI", "Riporto ingredienti e passaggi a com'erano prima della revisione?", "Ripristina", "No")) return;
        await aiReview.UndoAsync(Recipe.Id);
        await LoadAsync();
    }

    private async Task RebuildLinksAsync()
    {
        LinkedRecipes.Clear();
        foreach (var id in Recipe?.LinkedRecipeIds ?? [])
            if (await repository.GetAsync(id) is { IsDeleted: false } r) LinkedRecipes.Add(new LinkedRecipeItem(r.Id, r.Title));
        HasLinkedRecipes = LinkedRecipes.Count > 0;
    }

    [RelayCommand]
    private Task OpenLinkedAsync(LinkedRecipeItem? item) =>
        item is null ? Task.CompletedTask : Shell.Current.GoToAsync($"{nameof(RecipeDetailPage)}?id={item.Id}");

    /// <summary>Collega al volo un'altra ricetta (il collegamento vale nei due sensi).</summary>
    [RelayCommand]
    private async Task AddLinkAsync()
    {
        if (Recipe is null) return;
        var picked = await RecipePicker.PickAsync(repository, Recipe.Id, Recipe.LinkedRecipeIds);
        if (picked is null) return;
        var fresh = await repository.GetAsync(Recipe.Id) ?? Recipe;
        var before = fresh.LinkedRecipeIds.ToList();
        if (!fresh.LinkedRecipeIds.Contains(picked.Id)) fresh.LinkedRecipeIds.Add(picked.Id);
        await repository.SaveAsync(fresh);
        await repository.UpdateBacklinksAsync(fresh, before);
        Recipe.LinkedRecipeIds = fresh.LinkedRecipeIds.ToList();
        await RebuildLinksAsync();
    }

    partial void OnServingsChanged(int value)
    {
        RebuildIngredients();
        RebuildParts();
    }

    private void RebuildIngredients()
    {
        if (Recipe is null) return;

        var factor = (double)Servings / BaseServings;
        Ingredients.Clear();
        var inSection = false;
        for (var idx = 0; idx < Recipe.Ingredients.Count; idx++)
        {
            var original = Recipe.Ingredients[idx];
            if (RecipeSections.IsHeader(original))
            {
                inSection = true;
                Ingredients.Add(new IngredientItem(RecipeSections.HeaderName(original) + ":"));
                continue;
            }

            var text = IngredientScaler.Scale(original, factor);
            // Lo stato "spuntato" si conserva per posizione, così resta anche cambiando le porzioni.
            var key = $"#{idx}";
            var item = new IngredientItem(text, inSection) { IsChecked = _checked.GetValueOrDefault(key) };
            item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IngredientItem.IsChecked)) _checked[key] = item.IsChecked; };
            Ingredients.Add(item);
        }
    }

    /// <summary>La numerazione dei passaggi riparte da 1 in ogni preparazione.</summary>
    private void RebuildSteps()
    {
        if (Recipe is null) return;
        Steps.Clear();
        foreach (var item in NumberSteps(Recipe.Steps)) Steps.Add(item);
    }

    private List<StepItem> NumberSteps(IEnumerable<string> steps, int firstIndex = 0)
    {
        var list = new List<StepItem>();
        var n = 0;
        var inSection = false;
        var index = firstIndex;
        foreach (var s in steps)
        {
            if (RecipeSections.IsHeader(s))
            {
                inSection = true;
                n = 0;
                list.Add(new StepItem(0, s, Index: index));
            }
            else
            {
                list.Add(new StepItem(++n, s, inSection, index, Recipe?.StepPhotos.GetValueOrDefault(index)));
            }
            index++;
        }
        return list;
    }

    private void RebuildParts()
    {
        Parts.Clear();
        if (Recipe is null || !HasParts) return;

        // Riuso gli stessi IngredientItem della scheda Ingredienti, così le spunte sono condivise.
        var byHeader = new Dictionary<string, List<IngredientItem>>();
        List<IngredientItem> current = [];
        byHeader[""] = current;
        foreach (var i in Ingredients)
        {
            if (i.IsHeader) byHeader[RecipeSections.HeaderName(i.Text)] = current = [];
            else current.Add(i);
        }

        foreach (var part in RecipeSections.Split(Recipe))
        {
            var ingredients = byHeader.GetValueOrDefault(part.Name ?? "") ?? [];
            // Ritrovo la posizione dei passaggi della parte nell'elenco completo, per le foto.
            var start = FindStart(Recipe.Steps, part.Steps);
            var steps = NumberSteps(part.Steps, start).Select(s => s with { InSection = false, Index = start < 0 ? -1 : s.Index }).ToList();
            Parts.Add(new PartView(part.Name ?? "Ingredienti e preparazione", ingredients, steps));
        }
    }

    private static int FindStart(IReadOnlyList<string> all, IReadOnlyList<string> part)
    {
        if (part.Count == 0) return -1;
        for (var i = 0; i + part.Count <= all.Count; i++)
            if (all[i] == part[0] && all.Skip(i).Take(part.Count).SequenceEqual(part)) return i;
        return -1;
    }

    // ---------- Foto ----------

    public string? Photo => Recipe?.ImageUrl;
    public bool HasPhoto => !string.IsNullOrWhiteSpace(Recipe?.ImageUrl);

    [RelayCommand]
    private async Task ChangePhotoAsync()
    {
        if (Recipe is null) return;
        var photo = await photos.ChooseAsync("Foto della ricetta", HasPhoto);
        if (photo is null) return;
        Recipe.ImageUrl = photo.Length == 0 ? null : photo;
        await SaveFieldAsync(r => r.ImageUrl = Recipe.ImageUrl);
        OnPropertyChanged(nameof(Photo));
        OnPropertyChanged(nameof(HasPhoto));
    }

    [RelayCommand]
    private async Task ChangeStepPhotoAsync(StepItem? step)
    {
        if (Recipe is null || step is null || step.Index < 0) return;
        var photo = await photos.ChooseAsync($"Foto del passaggio {step.Number}", step.HasPhoto, maxSize: 1024);
        if (photo is null) return;
        if (photo.Length == 0) Recipe.StepPhotos.Remove(step.Index);
        else Recipe.StepPhotos[step.Index] = photo;
        var stepPhotos = new Dictionary<int, string>(Recipe.StepPhotos);
        await SaveFieldAsync(r => r.StepPhotos = stepPhotos);
        RebuildSteps();
        RebuildParts();
    }

    [RelayCommand]
    private void IncreaseServings() => Servings = Math.Min(Servings + 1, 99);

    [RelayCommand]
    private void DecreaseServings() => Servings = Math.Max(Servings - 1, 1);

    [RelayCommand]
    private void ShowTab(string index) => SelectedTab = int.Parse(index);

    [RelayCommand]
    private void ToggleVideo() => IsVideoVisible = !IsVideoVisible;

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (Recipe is null) return;
        Recipe.IsFavorite = !Recipe.IsFavorite;
        var fav = Recipe.IsFavorite;
        await SaveFieldAsync(r => r.IsFavorite = fav);
        OnPropertyChanged(nameof(IsFavorite));
    }

    [RelayCommand]
    private Task EditAsync() => Shell.Current.GoToAsync($"{nameof(EditRecipePage)}?id={_id}");

    [RelayCommand]
    private Task CookAsync() => Shell.Current.GoToAsync($"{nameof(CookingModePage)}?id={_id}&servings={Servings}");

    [RelayCommand]
    private async Task OpenSourceAsync()
    {
        if (Recipe?.SourceUrl is { } url) await ExternalLinks.OpenAsync(url);
    }

    /// <summary>Apre il profilo dell'autore (Instagram) nell'app di Instagram, se installata.</summary>
    [RelayCommand]
    private async Task OpenAuthorAsync()
    {
        if (Recipe is null || string.IsNullOrWhiteSpace(Recipe.Author)) return;
        if (Recipe.Source == RecipeSource.Instagram)
            await ExternalLinks.OpenAsync($"https://www.instagram.com/{Uri.EscapeDataString(Recipe.Author.Trim().TrimStart('@'))}/");
        else if (Recipe.SourceUrl is { } url)
            await ExternalLinks.OpenAsync(url);
    }

    [RelayCommand]
    private async Task ShareAsync()
    {
        if (Recipe is null) return;
        const string text = "Come testo (WhatsApp, email…)";
        const string pdf = "Come PDF";
        const string file = "File per MioRicettario";
        const string print = "Stampa o salva PDF";
        var choice = await Shell.Current.DisplayActionSheetAsync("Condividi la ricetta", "Annulla", null, text, pdf, print, file);
        var servings = Servings > 0 ? Servings : (int?)null;
        try
        {
            switch (choice)
            {
                case text: await shareService.ShareTextAsync(Recipe, servings); break;
                case pdf: await shareService.SharePdfAsync(Recipe, servings); break;
                case print: await shareService.PrintAsync(Recipe, servings); break;
                case file: await shareService.ShareRecipeFileAsync(Recipe); break;
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Condividi", ex.Message, "OK");
        }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (Recipe is null) return;
        try { await shareService.PrintAsync(Recipe, Servings > 0 ? Servings : null); }
        catch (Exception ex) { await Shell.Current.DisplayAlertAsync("Stampa", ex.Message, "OK"); }
    }

    /// <summary>Rilegge la ricetta dalla fonte (o dal testo originale) per aggiornarne la struttura.</summary>
    [RelayCommand]
    private async Task RefreshFromSourceAsync()
    {
        if (Recipe is null) return;
        if (!RecipeRefreshService.CanRefresh(Recipe))
        {
            await Shell.Current.DisplayAlertAsync("Rileggi", "Questa ricetta non ha una fonte da rileggere: modificala con ✎.", "OK");
            return;
        }
        var choice = await Shell.Current.DisplayActionSheetAsync("Rileggi la ricetta", "Annulla", null,
            "Rileggi dalla fonte", "Rielabora con l'AI");
        if (choice is null or "Annulla") return;

        IsRefreshing = true;
        try
        {
            var outcome = await refresher.RefreshAsync(Recipe, useAi: choice.Contains("AI"));
            await LoadAsync();
            await Shell.Current.DisplayAlertAsync("Rileggi", outcome.Message, "OK");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Rileggi", ex.Message, "OK");
        }
        finally { IsRefreshing = false; }
    }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Recipe is null) return;
        var ok = await Shell.Current.DisplayAlertAsync("Elimina ricetta", $"Vuoi eliminare \"{Recipe.Title}\"?", "Elimina", "Annulla");
        if (!ok) return;
        await repository.DeleteAsync(_id);
        await Shell.Current.GoToAsync("..");
    }
}
