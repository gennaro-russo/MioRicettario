using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Import;
using MioRicettario.Core.Models;
using MioRicettario.Services;

namespace MioRicettario.ViewModels;

public sealed partial class WhatsAppItemViewModel(WhatsAppItem item, bool alreadySaved) : ObservableObject
{
    public WhatsAppItem Item { get; } = item;
    public bool AlreadySaved { get; } = alreadySaved;

    public string Icon => Item.Kind == WhatsAppItemKind.Testo
        ? "📝"
        : Item.Link?.Source switch
        {
            RecipeSource.Instagram => "📷",
            RecipeSource.Facebook => "📘",
            RecipeSource.GialloZafferano => "🍝",
            RecipeSource.YouTube => "▶",
            _ => "🔗",
        };

    public string Title => Item.Preview;

    public string Subtitle => $"{Item.Sender}{(Item.Date is { } d ? " · " + d.ToString("dd/MM/yy") : "")}" +
                              (AlreadySaved ? " · già nel ricettario" : "");

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = !alreadySaved;

    [ObservableProperty]
    public partial string? Status { get; set; }
}

/// <summary>Importa in blocco le ricette trovate nell'esportazione di una chat WhatsApp.</summary>
public sealed partial class WhatsAppImportViewModel(RecipeImporter importer, RecipeRepository repository, SettingsService settings)
    : ObservableObject, IQueryAttributable
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<WhatsAppItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportSelectedCommand), nameof(PickFileCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial bool HasItems { get; set; }

    private string? _pendingFile;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("file", out var f) && f is string path) _pendingFile = path;
        query.Clear();
    }

    public async Task OnAppearingAsync()
    {
        if (_pendingFile is null) return;
        var path = _pendingFile;
        _pendingFile = null;
        await using var stream = File.OpenRead(path);
        await LoadAsync(stream, Path.GetFileName(path));
    }

    private bool CanPick() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task PickFileAsync()
    {
        var file = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "Scegli l'esportazione della chat (.txt o .zip)",
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.Android] = ["text/plain", "application/zip", "application/octet-stream"],
            }),
        });
        if (file is null) return;
        await using var stream = await file.OpenReadAsync();
        await LoadAsync(stream, file.FileName);
    }

    private async Task LoadAsync(Stream stream, string fileName)
    {
        try
        {
            var text = WhatsAppChatParser.ReadExport(stream, fileName);
            var found = WhatsAppChatParser.FindRecipes(text);
            var existing = await repository.GetSourceKeysAsync();

            Items.Clear();
            foreach (var item in found)
                Items.Add(new WhatsAppItemViewModel(item, item.Link is not null && existing.Contains(SourceDetector.Key(item.Link))));

            HasItems = Items.Count > 0;
            var links = found.Count(i => i.Kind == WhatsAppItemKind.Link);
            Status = Items.Count == 0
                ? "Non ho trovato link o ricette in questa chat."
                : $"Trovati {links} link e {found.Count - links} ricette scritte. Scegli quali importare.";
        }
        catch (Exception ex)
        {
            Status = "File non valido: " + ex.Message;
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        var select = Items.Any(i => !i.IsSelected);
        foreach (var i in Items) i.IsSelected = select;
    }

    private bool CanImport() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportSelectedAsync()
    {
        var selected = Items.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) { Status = "Seleziona almeno un elemento."; return; }

        IsBusy = true;
        _cts = new CancellationTokenSource();
        int ok = 0, partial = 0, failed = 0;
        var ai = await settings.GetAiSettingsAsync();

        try
        {
            for (var n = 0; n < selected.Count; n++)
            {
                var vm = selected[n];
                _cts.Token.ThrowIfCancellationRequested();
                Progress = (double)n / selected.Count;
                Status = $"Importo {n + 1} di {selected.Count}…";
                vm.Status = "In corso…";

                try
                {
                    ImportResult result;
                    if (vm.Item.Kind == WhatsAppItemKind.Testo)
                    {
                        var draft = vm.Item.Link is null ? null : new Recipe { Source = vm.Item.Link.Source, SourceUrl = vm.Item.Link.Url.ToString() };
                        result = await importer.ImportFromTextAsync(vm.Item.Text, draft, ai, ct: _cts.Token);
                    }
                    else
                    {
                        result = await importer.ImportAsync(vm.Item.Link!.Url.ToString(), ai, _cts.Token);
                    }

                    var recipe = result.Recipe;
                    if (string.IsNullOrWhiteSpace(recipe.Title)) recipe.Title = "Ricetta da WhatsApp";
                    if (vm.Item.Date is { } d) recipe.CreatedAtUtc = d.ToUniversalTime();

                    // Se c'è già (stesso link o stessa ricetta), aggiorno quella invece di creare un doppione.
                    var existing = await repository.FindPossibleDuplicateAsync(recipe);
                    if (existing is not null) recipe = Core.Models.RecipeMaintenance.UpdateFromSource(existing, recipe);
                    await repository.SaveAsync(recipe);

                    if (result.IsComplete) { ok++; vm.Status = "✓ Importata"; }
                    else { partial++; vm.Status = "✓ Salvata, da completare (" + (result.Warnings.FirstOrDefault() ?? "testo mancante") + ")"; }
                    vm.IsSelected = false;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    failed++;
                    vm.Status = "✗ " + ex.Message;
                }
            }
            Status = $"Fatto: {ok} complete, {partial} da completare, {failed} non riuscite.";
        }
        catch (OperationCanceledException)
        {
            Status = $"Interrotto: {ok + partial} ricette salvate.";
        }
        finally
        {
            Progress = 1;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private async Task InstagramLoginAsync()
    {
        var site = await Shell.Current.DisplayActionSheetAsync("Accedi a", "Annulla", null, "Instagram", "Facebook");
        if (site is "Instagram" or "Facebook")
            await Shell.Current.GoToAsync($"{nameof(Views.SocialLoginPage)}?site={site.ToLowerInvariant()}");
    }
}
