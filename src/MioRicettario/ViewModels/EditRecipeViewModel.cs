using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Import;
using MioRicettario.Core.Models;
using MioRicettario.Services;

namespace MioRicettario.ViewModels;

public sealed partial class TagChip(string name, bool selected) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = selected;
}

public sealed partial class EditRecipeViewModel(RecipeRepository repository, SettingsService settings, PhotoService photos)
    : ObservableObject, IQueryAttributable
{
    private const string None = "—";

    private Recipe _recipe = new();
    private bool _isNew = true;

    [ObservableProperty] public partial string PageTitle { get; set; } = "Nuova ricetta";
    [ObservableProperty] public partial string RecipeTitle { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    /// <summary>Portate selezionabili: una ricetta può averne più di una.</summary>
    public ObservableCollection<TagChip> CourseChips { get; } = [];

    /// <summary>Ricette collegate a questa.</summary>
    public ObservableCollection<LinkedRecipeItem> LinkedRecipes { get; } = [];
    [ObservableProperty] public partial bool HasLinkedRecipes { get; set; }
    [ObservableProperty] public partial List<string> Diets { get; set; } = [];
    [ObservableProperty] public partial int DietIndex { get; set; }
    [ObservableProperty] public partial string CustomTags { get; set; } = "";
    public ObservableCollection<TagChip> TagChips { get; } = [];
    [ObservableProperty] public partial string Servings { get; set; } = "";
    [ObservableProperty] public partial string PrepMinutes { get; set; } = "";
    [ObservableProperty] public partial string CookMinutes { get; set; } = "";
    [ObservableProperty] public partial string IngredientsText { get; set; } = "";
    [ObservableProperty] public partial string StepsText { get; set; } = "";
    [ObservableProperty] public partial string Notes { get; set; } = "";
    [ObservableProperty] public partial string ImageUrl { get; set; } = "";
    [ObservableProperty] public partial string VideoUrl { get; set; } = "";
    [ObservableProperty] public partial string SourceUrl { get; set; } = "";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var id))
            _ = LoadAsync(id);
        else
            LoadLists();
    }

    /// <summary>Prepara le liste di portate, tipologie ed etichette (più eventuali valori personalizzati della ricetta).</summary>
    private void LoadLists()
    {
        CourseChips.Clear();
        var courses = settings.Courses.Concat(_recipe.Categories.Where(c => !settings.Courses.Contains(c, StringComparer.CurrentCultureIgnoreCase)));
        foreach (var c in courses) CourseChips.Add(new TagChip(c, _recipe.HasCategory(c)));

        var diets = new List<string> { None };
        diets.AddRange(settings.Diets);
        if (!string.IsNullOrWhiteSpace(_recipe.Diet) && !diets.Contains(_recipe.Diet)) diets.Add(_recipe.Diet!);
        Diets = diets;
        DietIndex = Math.Max(0, diets.IndexOf(_recipe.Diet ?? None));

        var known = settings.TagList;
        TagChips.Clear();
        foreach (var t in known)
            TagChips.Add(new TagChip(t, _recipe.Tags.Contains(t, StringComparer.CurrentCultureIgnoreCase)));
        CustomTags = string.Join(", ", _recipe.Tags.Where(t => !known.Contains(t, StringComparer.CurrentCultureIgnoreCase)));
    }

    [RelayCommand]
    private void ToggleTag(TagChip chip) => chip.IsSelected = !chip.IsSelected;

    // ---------- Foto principale ----------

    private string? _photo;

    public string? PhotoPreview => Core.Models.RecipePhotos.IsEmbedded(_photo) ? _photo : NullIfEmpty(ImageUrl);
    public bool HasPhotoPreview => !string.IsNullOrWhiteSpace(PhotoPreview);

    partial void OnImageUrlChanged(string value)
    {
        OnPropertyChanged(nameof(PhotoPreview));
        OnPropertyChanged(nameof(HasPhotoPreview));
    }

    [RelayCommand]
    private async Task ChoosePhotoAsync()
    {
        var photo = await photos.ChooseAsync("Foto della ricetta", HasPhotoPreview);
        if (photo is null) return;
        _photo = photo.Length == 0 ? null : photo;
        if (photo.Length == 0) ImageUrl = "";
        OnPropertyChanged(nameof(PhotoPreview));
        OnPropertyChanged(nameof(HasPhotoPreview));
    }

    /// <summary>Crea una nuova portata, la aggiunge all'elenco delle Impostazioni e la seleziona.</summary>
    [RelayCommand]
    private async Task NewCourseAsync()
    {
        var name = await AskNameAsync("Nuova portata");
        if (name is null) return;
        if (!settings.Courses.Contains(name, StringComparer.CurrentCultureIgnoreCase)) settings.Courses = [.. settings.Courses, name];
        CaptureSelections();
        _recipe.SetCategories(_recipe.Categories.Append(name));
        LoadLists();
    }

    [RelayCommand]
    private async Task NewDietAsync()
    {
        var name = await AskNameAsync("Nuova tipologia");
        if (name is null) return;
        if (!settings.Diets.Contains(name, StringComparer.CurrentCultureIgnoreCase)) settings.Diets = [.. settings.Diets, name];
        CaptureSelections();
        _recipe.Diet = name;
        LoadLists();
    }

    [RelayCommand]
    private async Task NewTagAsync()
    {
        var name = await AskNameAsync("Nuova etichetta");
        if (name is null) return;
        if (!settings.TagList.Contains(name, StringComparer.CurrentCultureIgnoreCase)) settings.TagList = [.. settings.TagList, name];
        CaptureSelections();
        _recipe.Tags = _recipe.Tags.Append(name).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        LoadLists();
    }

    private static async Task<string?> AskNameAsync(string title)
    {
        var name = await Shell.Current.DisplayPromptAsync(title, "Nome", "Crea", "Annulla");
        name = name?.Trim().TrimStart('#');
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    /// <summary>Salva nella ricetta le scelte fatte nella pagina (portate, tipologia, etichette).</summary>
    private void CaptureSelections()
    {
        _recipe.SetCategories(CourseChips.Where(c => c.IsSelected).Select(c => c.Name));
        _recipe.Diet = DietIndex > 0 && DietIndex < Diets.Count ? Diets[DietIndex] : null;
        _recipe.Tags = TagChips.Where(c => c.IsSelected).Select(c => c.Name)
            .Concat(CustomTags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private async Task LoadAsync(Guid id)
    {
        var recipe = await repository.GetAsync(id);
        if (recipe is null) return;

        _recipe = recipe;
        _isNew = false;
        PageTitle = "Modifica ricetta";
        RecipeTitle = recipe.Title;
        Description = recipe.Description ?? "";
        Servings = recipe.Servings?.ToString() ?? "";
        PrepMinutes = recipe.PrepMinutes?.ToString() ?? "";
        CookMinutes = recipe.CookMinutes?.ToString() ?? "";
        IngredientsText = string.Join("\n", recipe.Ingredients);
        // I passaggi sono separati da una riga vuota, così un passaggio può andare a capo.
        StepsText = string.Join("\n\n", recipe.Steps);
        Notes = recipe.Notes ?? "";
        _photo = recipe.ImageUrl;
        ImageUrl = Core.Models.RecipePhotos.IsEmbedded(recipe.ImageUrl) ? "" : recipe.ImageUrl ?? "";
        OnPropertyChanged(nameof(PhotoPreview));
        OnPropertyChanged(nameof(HasPhotoPreview));
        VideoUrl = recipe.VideoUrl ?? recipe.VideoEmbedUrl ?? "";
        SourceUrl = recipe.SourceUrl ?? "";
        _originalLinks = recipe.LinkedRecipeIds.ToList();
        LoadLists();
        await LoadLinksAsync();
    }

    // ---------- Ricette collegate ----------

    private List<Guid> _originalLinks = [];

    private async Task LoadLinksAsync()
    {
        LinkedRecipes.Clear();
        foreach (var id in _recipe.LinkedRecipeIds.ToList())
        {
            if (await repository.GetAsync(id) is { IsDeleted: false } r) LinkedRecipes.Add(new LinkedRecipeItem(r.Id, r.Title));
            else _recipe.LinkedRecipeIds.Remove(id);
        }
        HasLinkedRecipes = LinkedRecipes.Count > 0;
    }

    /// <summary>Cerca una ricetta per nome e la collega a questa.</summary>
    [RelayCommand]
    private async Task AddLinkAsync()
    {
        var picked = await RecipePicker.PickAsync(repository, _recipe.Id, LinkedRecipes.Select(l => l.Id));
        if (picked is null) return;
        LinkedRecipes.Add(new LinkedRecipeItem(picked.Id, picked.Title));
        HasLinkedRecipes = true;
    }

    [RelayCommand]
    private void RemoveLink(LinkedRecipeItem? item)
    {
        if (item is null) return;
        LinkedRecipes.Remove(item);
        HasLinkedRecipes = LinkedRecipes.Count > 0;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(RecipeTitle))
        {
            await Shell.Current.DisplayAlertAsync("Manca il titolo", "Dai un nome alla ricetta.", "OK");
            return;
        }

        _recipe.Title = RecipeTitle.Trim();
        _recipe.Description = NullIfEmpty(Description);
        _recipe.SetCategories(CourseChips.Where(c => c.IsSelected).Select(c => c.Name));
        _recipe.Diet = DietIndex > 0 && DietIndex < Diets.Count ? Diets[DietIndex] : null;
        _recipe.Tags = TagChips.Where(c => c.IsSelected).Select(c => c.Name)
            .Concat(CustomTags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => t.TrimStart('#')))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        _recipe.Servings = ParseInt(Servings);
        _recipe.PrepMinutes = ParseInt(PrepMinutes);
        _recipe.CookMinutes = ParseInt(CookMinutes);
        _recipe.Ingredients = IngredientsText.Replace("\r", "")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var oldSteps = _recipe.Steps;
        _recipe.Steps = SplitSteps(StepsText);
        _recipe.StepPhotos = Core.Models.RecipePhotos.Remap(oldSteps, _recipe.Steps, _recipe.StepPhotos);
        _recipe.Notes = NullIfEmpty(Notes);
        _recipe.ImageUrl = Core.Models.RecipePhotos.IsEmbedded(_photo) ? _photo : NullIfEmpty(ImageUrl);
        // Ricetta nuova senza tipologia: provo a riconoscerla dagli ingredienti.
        _recipe.Diet ??= Taxonomy.DetectDiet(_recipe, settings.Diets);
        _recipe.SourceUrl = NullIfEmpty(SourceUrl);
        ApplyVideo(_recipe, NullIfEmpty(VideoUrl));

        _recipe.LinkedRecipeIds = LinkedRecipes.Select(l => l.Id).Distinct().ToList();

        await repository.SaveAsync(_recipe);
        await repository.UpdateBacklinksAsync(_recipe, _originalLinks);

        if (_isNew) await Shell.Current.GoToAsync($"../{nameof(Views.RecipeDetailPage)}?id={_recipe.Id}");
        else await Shell.Current.GoToAsync("..");
    }

    [RelayCommand]
    private Task CancelAsync() => Shell.Current.GoToAsync("..");

    /// <summary>
    /// Aggiunge una preparazione (es. "Per la crema"): un titolo che finisce con ":" sia negli ingredienti
    /// sia nel procedimento, sotto cui scrivere ingredienti e passaggi di quella parte.
    /// </summary>
    [RelayCommand]
    private async Task AddPartAsync()
    {
        var name = await Shell.Current.DisplayPromptAsync("Nuova preparazione",
            "Nome della preparazione (es. Per la frolla, Per la crema, Decorazione)", "Aggiungi", "Annulla", "Per la crema");
        if (string.IsNullOrWhiteSpace(name)) return;
        var header = name.Trim().TrimEnd(':') + ":";

        // Se la ricetta aveva già ingredienti senza titolo, do un titolo anche a quelli.
        if (!string.IsNullOrWhiteSpace(IngredientsText) && !IngredientsText.Contains(':'))
            IngredientsText = "Per l'impasto:\n" + IngredientsText.Trim();
        if (!string.IsNullOrWhiteSpace(StepsText) && !SplitSteps(StepsText).Any(RecipeSections.IsHeader))
            StepsText = "Per l'impasto:\n\n" + StepsText.Trim();

        IngredientsText = (IngredientsText.TrimEnd() + "\n" + header + "\n").TrimStart('\n');
        StepsText = (StepsText.TrimEnd() + "\n\n" + header + "\n\n").TrimStart('\n');
    }

    /// <summary>Passaggi separati da righe vuote; se non ce ne sono, una riga = un passaggio.</summary>
    internal static List<string> SplitSteps(string text)
    {
        var normalized = text.Replace("\r", "").Trim();
        if (normalized.Length == 0) return [];
        var blocks = normalized.Split("\n\n", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var source = blocks.Length > 1 ? blocks : normalized.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return source.Select(s => s.Replace('\n', ' ').Trim()).Where(s => s.Length > 0).ToList();
    }

    private static void ApplyVideo(Recipe recipe, string? url)
    {
        recipe.VideoUrl = null;
        recipe.VideoEmbedUrl = null;
        if (url is null) return;

        var link = SourceDetector.Detect(url);
        if (link?.Source == RecipeSource.Instagram)
            recipe.VideoEmbedUrl = SourceDetector.InstagramEmbedUrl(link.InstagramKind ?? "p", link.InstagramShortcode!);
        else if (link?.YouTubeId is { } yt)
            recipe.VideoEmbedUrl = SourceDetector.YouTubeEmbedUrl(yt);
        else if (url.Contains(".mp4", StringComparison.OrdinalIgnoreCase) || url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
            recipe.VideoUrl = url;
        else
            recipe.VideoEmbedUrl = url;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static int? ParseInt(string? s) => int.TryParse(s?.Trim(), out var n) && n > 0 ? n : null;
}
