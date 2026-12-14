using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Ai;
using MioRicettario.Core.Import;
using MioRicettario.Core.Models;
using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario.ViewModels;

public sealed partial class ImportViewModel(RecipeImporter importer, RecipeRepository repository, SettingsService settings)
    : ObservableObject, IQueryAttributable
{
    private bool _autoStartPending;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    public partial string InputText { get; set; } = "";

    /// <summary>Didascalia o testo della ricetta, modificabile prima di rielaborarlo.</summary>
    [ObservableProperty]
    public partial string RawText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand), nameof(ParseTextCommand), nameof(UseAiCommand), nameof(SaveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Status { get; set; }

    [ObservableProperty]
    public partial string? Warnings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview), nameof(PreviewIngredients), nameof(PreviewSteps), nameof(PreviewInfo))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial Recipe? Preview { get; set; }

    [ObservableProperty]
    public partial bool ShowTextEditor { get; set; }

    [ObservableProperty]
    public partial bool IsInstagram { get; set; }

    [ObservableProperty]
    public partial bool AiAvailable { get; set; }

    public bool HasPreview => Preview is not null;
    public string PreviewIngredients => Preview is null || Preview.Ingredients.Count == 0
        ? "—"
        : string.Join("\n", Preview.Ingredients.Select(i => RecipeSections.IsHeader(i) ? "\n" + i.ToUpperInvariant() : "   • " + i)).Trim();
    public string PreviewSteps => Preview is null || Preview.Steps.Count == 0
        ? "—"
        : FormatSteps(Preview.Steps);

    private static string FormatSteps(IEnumerable<string> steps)
    {
        var n = 0;
        return string.Join("\n\n", steps.Select(s => RecipeSections.IsHeader(s) ? (n = 0) == 0 ? s.ToUpperInvariant() : "" : $"{++n}. {s}"));
    }
    public string PreviewInfo => Preview is null
        ? ""
        : $"{RecipeListItem.SourceName(Preview.Source)} · {Preview.Ingredients.Count} ingredienti · {Preview.Steps.Count} passaggi" +
          (Preview.HasVideo ? " · ▶ video" : "");

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("shared", out var shared) && shared is string text && !string.IsNullOrWhiteSpace(text))
        {
            InputText = text.Trim();
            _autoStartPending = SourceDetector.ExtractFirstUrl(text) is not null;
        }
        query.Clear();
    }

    /// <summary>Chiamato dalla pagina quando è visibile (serve il WebView per Instagram).</summary>
    public async Task OnAppearingAsync()
    {
        AiAvailable = (await settings.GetAiSettingsAsync()) is { Provider: not AiProvider.Nessuno } s && !string.IsNullOrWhiteSpace(s.ApiKey);
        if (_autoStartPending)
        {
            _autoStartPending = false;
            await ImportAsync();
        }
    }

    private bool CanImport() => !IsBusy && !string.IsNullOrWhiteSpace(InputText);

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportAsync()
    {
        var input = InputText.Trim();
        var link = SourceDetector.Detect(input);

        // Testo senza link: è una ricetta incollata a mano.
        if (link is null)
        {
            RawText = input;
            await RunTextImportAsync(forceAi: false, draft: null);
            return;
        }

        IsBusy = true;
        Warnings = null;
        _lastSource = link.Source;
        _lastUrl = link.Url.ToString();
        IsInstagram = link.Source is RecipeSource.Instagram or RecipeSource.Facebook;
        OnPropertyChanged(nameof(LoginButtonText));
        Status = link.Source switch
        {
            RecipeSource.Instagram => "Leggo il post di Instagram…",
            RecipeSource.Facebook => "Leggo il post di Facebook…",
            RecipeSource.GialloZafferano => "Leggo la ricetta da Giallo Zafferano…",
            RecipeSource.YouTube => "Leggo il video di YouTube…",
            _ => "Leggo la pagina…",
        };

        try
        {
            var result = await importer.ImportAsync(input, await settings.GetAiSettingsAsync());
            ShowResult(result);
            RawText = result.RawText ?? "";
            ShowTextEditor = !result.IsComplete && link.Source is RecipeSource.Instagram or RecipeSource.Facebook or RecipeSource.YouTube or RecipeSource.Web;
        }
        catch (Exception ex)
        {
            Status = null;
            Warnings = ex.Message;
            ShowTextEditor = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanUseText() => !IsBusy;

    /// <summary>Rielabora il testo (didascalia incollata o corretta) con le regole.</summary>
    [RelayCommand(CanExecute = nameof(CanUseText))]
    private Task ParseTextAsync() => RunTextImportAsync(forceAi: false, draft: Preview);

    /// <summary>Rielabora il testo con l'AI.</summary>
    [RelayCommand(CanExecute = nameof(CanUseText))]
    private Task UseAiAsync() => RunTextImportAsync(forceAi: true, draft: Preview);

    private async Task RunTextImportAsync(bool forceAi, Recipe? draft)
    {
        if (string.IsNullOrWhiteSpace(RawText))
        {
            Warnings = "Incolla prima il testo della ricetta (per Instagram e Facebook: apri il post, tieni premuto sul testo e copia).";
            ShowTextEditor = true;
            return;
        }

        IsBusy = true;
        Status = forceAi ? "Chiedo all'AI di leggere la ricetta…" : "Analizzo il testo…";
        Warnings = null;
        try
        {
            // Riparto dalla bozza ma svuoto ingredienti e passaggi: li ricavo dal testo.
            Recipe? baseDraft = null;
            if (draft is not null)
            {
                baseDraft = draft.Clone();
                baseDraft.Ingredients = [];
                baseDraft.Steps = [];
            }

            var result = await importer.ImportFromTextAsync(RawText, baseDraft, await settings.GetAiSettingsAsync(), forceAi);
            if (string.IsNullOrWhiteSpace(result.Recipe.Title)) result.Recipe.Title = "Nuova ricetta";
            ShowResult(result);
        }
        catch (Exception ex)
        {
            Warnings = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowResult(ImportResult result)
    {
        Preview = result.Recipe;
        Warnings = result.Warnings.Count == 0 ? null : string.Join("\n", result.Warnings);
        Status = result.Method switch
        {
            ImportMethod.DatiStrutturati => "Ricetta letta dai dati della pagina.",
            ImportMethod.IntelligenzaArtificiale => "Ricetta estratta con l'AI.",
            ImportMethod.Regole => "Ricetta estratta dal testo: controllala prima di salvare.",
            _ => "Ho salvato link e video; completa il testo della ricetta.",
        };
    }

    [RelayCommand]
    private void ToggleTextEditor() => ShowTextEditor = !ShowTextEditor;

    [RelayCommand]
    private async Task PasteAsync()
    {
        if (!Clipboard.Default.HasText) return;
        var text = await Clipboard.Default.GetTextAsync() ?? "";
        if (SourceDetector.ExtractFirstUrl(text) is not null && string.IsNullOrWhiteSpace(InputText)) InputText = text.Trim();
        else RawText = text.Trim();
    }

    [RelayCommand]
    private Task OpenInstagramLoginAsync() =>
        Shell.Current.GoToAsync($"{nameof(SocialLoginPage)}?site={(_lastSource == RecipeSource.Facebook ? "facebook" : "instagram")}");

    private RecipeSource _lastSource;
    private string? _lastUrl;

    /// <summary>
    /// Apre il post dentro l'app (con l'accesso fatto): l'utente vede la pagina, espande «Altro» se serve
    /// e tocca «Usa questo testo». Funziona anche quando la lettura automatica non trova il testo.
    /// </summary>
    [RelayCommand]
    private async Task OpenPostAsync()
    {
        if (_lastUrl is null) return;
        var text = await SocialLoginPage.PickTextAsync(_lastUrl, _lastSource == RecipeSource.Facebook);
        if (string.IsNullOrWhiteSpace(text)) return;
        RawText = text.Trim();
        ShowTextEditor = true;
        await RunTextImportAsync(forceAi: false, draft: Preview);
    }

    public string LoginButtonText => _lastSource == RecipeSource.Facebook ? "Accedi a Facebook" : "Accedi a Instagram";

    private bool CanSave() => !IsBusy && Preview is not null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var id = await SaveCheckingDuplicatesAsync();
        // Sostituisco la pagina di importazione con il dettaglio della ricetta.
        if (id is not null) await Shell.Current.GoToAsync($"../{nameof(RecipeDetailPage)}?id={id}");
    }

    [RelayCommand]
    private async Task SaveAndEditAsync()
    {
        var id = await SaveCheckingDuplicatesAsync();
        if (id is not null) await Shell.Current.GoToAsync($"../{nameof(EditRecipePage)}?id={id}");
    }

    /// <summary>
    /// Prima di salvare controlla se la ricetta c'è già (stesso link, o titolo e ingredienti simili)
    /// e chiede se aggiornare quella esistente. Restituisce l'id salvato, o null se annullato.
    /// </summary>
    private async Task<Guid?> SaveCheckingDuplicatesAsync()
    {
        if (Preview is null) return null;
        if (string.IsNullOrWhiteSpace(Preview.Title)) Preview.Title = "Nuova ricetta";

        var existing = await repository.FindPossibleDuplicateAsync(Preview);
        if (existing is not null)
        {
            const string update = "Aggiorna quella esistente";
            const string asNew = "Salva come nuova";
            const string open = "Apri quella esistente";
            var choice = await Shell.Current.DisplayActionSheetAsync(
                $"Hai già «{existing.Title}» nel ricettario", "Annulla", null, update, open, asNew);
            switch (choice)
            {
                case update:
                    var merged = Core.Models.RecipeMaintenance.UpdateFromSource(existing, Preview);
                    await repository.SaveAsync(merged);
                    return merged.Id;
                case open:
                    await Shell.Current.GoToAsync($"../{nameof(RecipeDetailPage)}?id={existing.Id}");
                    return null;
                case asNew:
                    break;
                default:
                    return null;
            }
        }

        Preview.CreatedAtUtc = DateTime.UtcNow;
        await repository.SaveAsync(Preview);
        return Preview.Id;
    }
}
