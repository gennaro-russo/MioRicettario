using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using MioRicettario.Core.Video;
using MioRicettario.Services;

namespace MioRicettario.ViewModels;

/// <summary>Modalità cucina: un passaggio alla volta, testo grande, schermo sempre acceso.</summary>
public sealed partial class CookingModeViewModel(RecipeRepository repository) : ObservableObject, IQueryAttributable
{
    private Guid _id;
    private int _servings;
    private List<(string? Section, string Text)> _steps = [];

    public event EventHandler<VideoContent?>? VideoReady;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string StepText { get; set; } = "";
    [ObservableProperty] public partial string? SectionText { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string IngredientsText { get; set; } = "";

    /// <summary>Ingredienti da spuntare mentre si cucina (titoli delle preparazioni compresi).</summary>
    public System.Collections.ObjectModel.ObservableCollection<IngredientItem> IngredientItems { get; } = [];

    /// <summary>Tablet in orizzontale: ingredienti sempre visibili in una colonna accanto al passaggio.</summary>
    [ObservableProperty] public partial bool IsWide { get; set; }
    [ObservableProperty] public partial bool ShowIngredients { get; set; }
    [ObservableProperty] public partial bool ShowVideo { get; set; }
    [ObservableProperty] public partial bool HasVideo { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    public partial int Index { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var v) && Guid.TryParse(v?.ToString(), out var id)) _id = id;
        if (query.TryGetValue("servings", out var s) && int.TryParse(s?.ToString(), out var n)) _servings = n;
    }

    public async Task LoadAsync()
    {
        var recipe = await repository.GetAsync(_id);
        if (recipe is null) return;

        Title = recipe.Title;
        // I titoli delle preparazioni non sono passaggi: diventano l'intestazione dei passaggi che seguono.
        string? section = null;
        _steps = [];
        foreach (var s in recipe.Steps)
        {
            if (RecipeSections.IsHeader(s)) section = RecipeSections.HeaderName(s);
            else _steps.Add((section, s));
        }
        if (_steps.Count == 0) _steps.Add((null, "Questa ricetta non ha passaggi scritti: segui il video."));

        var baseServings = recipe.Servings is > 0 ? recipe.Servings.Value : 1;
        var factor = _servings > 0 ? (double)_servings / baseServings : 1;
        IngredientsText = string.Join("\n", recipe.Ingredients.Select(i =>
            RecipeSections.IsHeader(i) ? "\n" + RecipeSections.HeaderName(i).ToUpperInvariant() : "• " + IngredientScaler.Scale(i, factor))).Trim();
        IngredientItems.Clear();
        var inSection = false;
        foreach (var i in recipe.Ingredients)
        {
            if (RecipeSections.IsHeader(i)) { inSection = true; IngredientItems.Add(new IngredientItem(i)); }
            else IngredientItems.Add(new IngredientItem(IngredientScaler.Scale(i, factor), inSection));
        }
        HasVideo = recipe.HasVideo;
        Index = 0;
        UpdateStep();
        VideoReady?.Invoke(this, VideoPresenter.For(recipe));
    }

    partial void OnIndexChanged(int value) => UpdateStep();

    private void UpdateStep()
    {
        if (_steps.Count == 0) return;
        (SectionText, StepText) = _steps[Index];
        ProgressText = $"Passaggio {Index + 1} di {_steps.Count}";
        Progress = (Index + 1.0) / _steps.Count;
    }

    private bool CanGoBack() => Index > 0;
    private bool CanGoForward() => Index < _steps.Count - 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Previous() => Index--;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Next() => Index++;

    [RelayCommand]
    private void ToggleIngredients() => ShowIngredients = !ShowIngredients;

    [RelayCommand]
    private void ToggleVideo() => ShowVideo = !ShowVideo;

    [RelayCommand]
    private Task CloseAsync() => Shell.Current.GoToAsync("..");
}
