using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Ai;
using MioRicettario.Core.Models;
using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly GoogleAuthService _auth;
    private readonly SyncService _sync;
    private readonly BackupService _backup;
    private readonly IAiRecipeExtractor _ai;
    private readonly RecipeRepository _repository;
    private bool _loading;

    // Portate, tipologie, etichette (una per riga)
    [ObservableProperty] public partial string CoursesText { get; set; } = "";
    [ObservableProperty] public partial string DietsText { get; set; } = "";
    [ObservableProperty] public partial string TagsText { get; set; } = "";
    [ObservableProperty] public partial string? ListsStatus { get; set; }

    public IReadOnlyList<string> Providers { get; } = ["Nessuna", "Google Gemini (ha un livello gratuito)", "Anthropic Claude", "OpenAI"];
    public IReadOnlyList<string> Modes { get; } = ["Mai (solo regole)", "Solo se le regole non bastano", "Sempre per Instagram e testo"];

    [ObservableProperty] public partial bool IsBusy { get; set; }

    // Google Drive
    [ObservableProperty] public partial bool IsGoogleConfigured { get; set; }
    [ObservableProperty] public partial bool IsSignedIn { get; set; }
    [ObservableProperty] public partial string AccountText { get; set; } = "";

    /// <summary>Versione installata, es. "MioRicettario 1.5.1 (build 7)".</summary>
    private readonly UpdateService _updates;

    [ObservableProperty] public partial string? UpdateStatus { get; set; }

    /// <summary>Controlla subito se c'è una versione nuova su GitHub.</summary>
    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        UpdateStatus = "Controllo…";
        try
        {
            var info = await _updates.CheckAsync();
            if (info is null) { UpdateStatus = "Hai già l'ultima versione."; return; }
            UpdateStatus = $"Disponibile la versione {info.Version}.";
            await _updates.AskAndInstallAsync(info);
        }
        catch (Exception ex) { UpdateStatus = "Controllo non riuscito: " + ex.Message; }
    }

    public string VersionText => $"MioRicettario {AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString})";
    [ObservableProperty] public partial string? SyncStatus { get; set; }
    [ObservableProperty] public partial bool AutoSync { get; set; }

    [ObservableProperty] public partial string GoogleClientIdText { get; set; } = "";

    // Ricettario condiviso
    [ObservableProperty] public partial bool SharedMode { get; set; }
    [ObservableProperty] public partial string? SharedFolderText { get; set; }
    [ObservableProperty] public partial string InviteEmail { get; set; } = "";
    [ObservableProperty] public partial string FolderLink { get; set; } = "";
    [ObservableProperty] public partial string? SharedStatus { get; set; }
    [ObservableProperty] public partial bool NeedsReconsent { get; set; }

    // AI
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAiEnabled), nameof(ApiKeyHelp))]
    public partial int ProviderIndex { get; set; }

    [ObservableProperty] public partial int ModeIndex { get; set; }
    [ObservableProperty] public partial string ApiKey { get; set; } = "";
    [ObservableProperty] public partial string Model { get; set; } = "";
    [ObservableProperty] public partial string ModelPlaceholder { get; set; } = "";
    [ObservableProperty] public partial string? AiTestResult { get; set; }

    // Aspetto
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoHeightText))]
    public partial double VideoHeightPercent { get; set; }

    public string VideoHeightText => $"Altezza massima del video: {VideoHeightPercent:0}% dello schermo";

    partial void OnVideoHeightPercentChanged(double value)
    {
        if (!_loading) _settings.VideoHeightRatio = value / 100.0;
    }

    public bool IsAiEnabled => ProviderIndex > 0;

    public string ApiKeyHelp => (AiProvider)ProviderIndex switch
    {
        AiProvider.Gemini => "Crea la chiave gratis su aistudio.google.com → Get API key. Il livello gratuito basta per uso personale.",
        AiProvider.Claude => "Crea la chiave su platform.claude.com → API keys (credito prepagato, a consumo: l'abbonamento Pro non lo include).",
        AiProvider.OpenAI => "Crea la chiave su platform.openai.com (credito prepagato, a consumo).",
        _ => "",
    };

    public SettingsViewModel(SettingsService settings, GoogleAuthService auth, SyncService sync, BackupService backup,
        IAiRecipeExtractor ai, RecipeRepository repository, UpdateService updates)
    {
        _updates = updates;
        _repository = repository;
        _settings = settings;
        _auth = auth;
        _sync = sync;
        _backup = backup;
        _ai = ai;
        _sync.StatusChanged += (_, s) => MainThread.BeginInvokeOnMainThread(() => SyncStatus = s);
    }

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            IsGoogleConfigured = _auth.IsConfigured;
            GoogleClientIdText = _settings.GoogleClientId ?? "";
            await RefreshAccountAsync();
            AutoSync = _settings.AutoSync;
            SharedMode = _settings.SharedMode;
            VideoHeightPercent = Math.Round(_settings.VideoHeightRatio * 100);
            LoadLists();

            ProviderIndex = (int)_settings.AiProvider;
            ModeIndex = (int)_settings.AiMode;
            await LoadProviderFieldsAsync();
        }
        finally { _loading = false; }
    }

    private void LoadLists()
    {
        CoursesText = string.Join("\n", _settings.Courses);
        DietsText = string.Join("\n", _settings.Diets);
        TagsText = string.Join("\n", _settings.TagList);
    }

    private static List<string> Lines(string text) =>
        text.Replace("\r", "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    [RelayCommand]
    private void SaveLists()
    {
        _settings.Courses = Lines(CoursesText);
        _settings.Diets = Lines(DietsText);
        _settings.TagList = Lines(TagsText);
        LoadLists();
        ListsStatus = "Elenchi salvati.";
    }

    [RelayCommand]
    private async Task ResetListsAsync()
    {
        var ok = await Shell.Current.DisplayAlertAsync("Elenchi", "Ripristino portate, tipologie ed etichette predefinite?", "Ripristina", "Annulla");
        if (!ok) return;
        _settings.ResetTaxonomy();
        LoadLists();
        ListsStatus = "Elenchi predefiniti ripristinati.";
    }

    /// <summary>Completa portata, tipologia ed etichette delle ricette già salvate, senza cambiare quelle già scelte.</summary>
    [RelayCommand]
    private async Task ReclassifyAsync()
    {
        IsBusy = true;
        try
        {
            var lists = _settings.GetTaxonomy();
            var changed = 0;
            foreach (var r in await _repository.GetAllAsync())
            {
                var before = (string.Join("|", r.Categories), r.Diet, string.Join("|", r.Tags));
                var copy = r.Clone();
                Taxonomy.Apply(copy, lists);
                if (r.Categories.Count == 0) r.SetCategories(copy.Categories);
                if (string.IsNullOrWhiteSpace(r.Diet)) r.Diet = copy.Diet;
                r.Tags = r.Tags.Concat(copy.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
                if (before != (string.Join("|", r.Categories), r.Diet, string.Join("|", r.Tags)))
                {
                    await _repository.SaveAsync(r);
                    changed++;
                }
            }
            ListsStatus = $"Aggiornate {changed} ricette.";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task WhatsAppImportAsync() => Shell.Current.GoToAsync(nameof(WhatsAppImportPage));

    private async Task RefreshAccountAsync()
    {
        IsSignedIn = await _auth.IsSignedInAsync();
        AccountText = !IsGoogleConfigured
            ? "Da configurare: crea il Client ID Google seguendo la Guida e incollalo qui sotto."
            : IsSignedIn
                ? $"Collegato come {_auth.Email ?? "account Google"}"
                : "Non collegato";
        if (_settings.LastSyncUtc is { } last && IsSignedIn)
            SyncStatus ??= $"Ultima sincronizzazione: {last.ToLocalTime():dd/MM/yyyy HH:mm}";
        NeedsReconsent = IsSignedIn && _auth.NeedsReconsent;
        if (NeedsReconsent) SharedStatus = "Tocca «Accedi di nuovo» per dare all'app i permessi del ricettario condiviso.";
        else if (IsSignedIn && SharedMode) _ = RefreshSharedInfoAsync();
    }

    private async Task LoadProviderFieldsAsync()
    {
        var provider = (AiProvider)ProviderIndex;
        ApiKey = provider == AiProvider.Nessuno ? "" : await _settings.GetAiKeyAsync(provider);
        Model = _settings.AiModel;
        ModelPlaceholder = $"Predefinito: {AiSettings.DefaultModel(provider)}";
        AiTestResult = null;
    }

    partial void OnProviderIndexChanged(int value)
    {
        if (_loading) return;
        _settings.AiProvider = (AiProvider)value;
        _ = LoadProviderFieldsAsync();
    }

    partial void OnModeIndexChanged(int value)
    {
        if (!_loading) _settings.AiMode = (AiMode)value;
    }

    partial void OnSharedModeChanged(bool value)
    {
        if (_loading) return;
        _settings.SharedMode = value;
        _settings.DriveFolderId = null;
        SharedFolderText = null;
        _ = RefreshAccountAsync();
    }

    private async Task RefreshSharedInfoAsync()
    {
        try
        {
            var info = await _sync.Drive.GetFolderInfoAsync();
            var owner = info.OwnerEmail is null || info.OwnerEmail == _auth.Email ? "tua" : $"di {info.OwnerName ?? info.OwnerEmail}";
            SharedFolderText = $"Cartella in uso: {info.Name} ({owner}){(info.CanEdit ? "" : " – sola lettura")}";
            FolderLink = info.Link;
        }
        catch (Exception ex)
        {
            SharedFolderText = "Cartella non disponibile: " + ex.Message;
        }
    }

    /// <summary>Spiega cosa manca prima di poter usare Google Drive (Client ID, accesso, permessi).</summary>
    private async Task<bool> EnsureGoogleReadyAsync()
    {
        if (!IsGoogleConfigured)
        {
            SharedStatus = "Manca il Client ID di Google: senza, Drive e condivisione non funzionano. Crealo seguendo la Guida e incollalo in «Client ID Google».";
            if (await Shell.Current.DisplayAlertAsync("Google Drive non configurato", SharedStatus, "Apri la guida", "Chiudi"))
                await OpenHelpAsync("google");
            return false;
        }
        if (!IsSignedIn)
        {
            SharedStatus = "Prima tocca «Accedi con Google» qui sopra.";
            return false;
        }
        if (NeedsReconsent)
        {
            SharedStatus = "Tocca «Accedi di nuovo a Google» per dare all'app i permessi del ricettario condiviso.";
            return false;
        }
        return true;
    }

    [RelayCommand]
    private async Task SaveClientIdAsync()
    {
        var id = GoogleClientIdText?.Trim() ?? "";
        if (id.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d+-[a-z0-9]+(\.apps\.googleusercontent\.com)?$"))
        {
            await Shell.Current.DisplayAlertAsync("Client ID", "Non sembra un Client ID di Google: deve essere simile a 123456789-abc123.apps.googleusercontent.com", "OK");
            return;
        }
        if (await _auth.IsSignedInAsync()) await _auth.SignOutAsync();
        _settings.GoogleClientId = id;
        IsGoogleConfigured = _auth.IsConfigured;
        await RefreshAccountAsync();
        SyncStatus = id.Length > 0 ? "Client ID salvato: ora tocca «Accedi con Google»." : "Client ID rimosso.";
    }

    [RelayCommand]
    private Task OpenHelpAsync(string? section) =>
        Shell.Current.GoToAsync($"{nameof(HelpPage)}?section={section ?? ""}");

    [RelayCommand]
    private Task OpenMaintenanceAsync() => Shell.Current.GoToAsync(nameof(MaintenancePage));

    [RelayCommand]
    private Task OpenTaxonomyAsync() => Shell.Current.GoToAsync(nameof(TaxonomyPage));

    [RelayCommand]
    private async Task ReconsentAsync()
    {
        await _auth.SignOutAsync();
        await SignInAsync();
    }

    /// <summary>Invita una persona (es. tua moglie) come Editor della cartella: Google le manda un'email.</summary>
    [RelayCommand]
    private async Task InviteAsync()
    {
        if (!await EnsureGoogleReadyAsync()) return;
        if (string.IsNullOrWhiteSpace(InviteEmail) || !InviteEmail.Contains('@'))
        {
            SharedStatus = "Scrivi l'indirizzo Gmail della persona da invitare.";
            return;
        }
        IsBusy = true;
        try
        {
            await _sync.Drive.ShareFolderAsync(InviteEmail);
            SharedStatus = $"Invito inviato a {InviteEmail.Trim()}. Sul suo telefono: installa l'app, attiva «Ricettario condiviso» e accedi con Google.";
            InviteEmail = "";
        }
        catch (Exception ex) { SharedStatus = "Invito non riuscito: " + ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>Usa la cartella condivisa da un'altra persona, incollandone il link.</summary>
    [RelayCommand]
    private async Task UseFolderLinkAsync()
    {
        if (!await EnsureGoogleReadyAsync()) return;
        IsBusy = true;
        try
        {
            var info = await _sync.Drive.UseFolderAsync(FolderLink);
            SharedStatus = $"Ora usi la cartella «{info.Name}» di {info.OwnerName ?? info.OwnerEmail}. Sincronizzo…";
            await _sync.SyncNowAsync();
            await RefreshSharedInfoAsync();
        }
        catch (Exception ex) { SharedStatus = "Errore: " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ShareFolderLinkAsync()
    {
        if (string.IsNullOrWhiteSpace(FolderLink)) await RefreshSharedInfoAsync();
        if (string.IsNullOrWhiteSpace(FolderLink)) return;
        await Share.Default.RequestAsync(new ShareTextRequest { Title = "Ricettario condiviso", Text = FolderLink });
    }

    partial void OnAutoSyncChanged(bool value)
    {
        if (!_loading) _settings.AutoSync = value;
    }

    [RelayCommand]
    private async Task SaveAiAsync()
    {
        var provider = (AiProvider)ProviderIndex;
        if (provider == AiProvider.Nessuno) return;
        await _settings.SetAiKeyAsync(provider, ApiKey);
        _settings.AiModel = Model?.Trim() ?? "";
        AiTestResult = "Impostazioni AI salvate.";
    }

    [RelayCommand]
    private async Task TestAiAsync()
    {
        await SaveAiAsync();
        IsBusy = true;
        AiTestResult = "Provo…";
        try
        {
            var settings = await _settings.GetAiSettingsAsync() with { Mode = AiMode.Sempre };
            var result = await _ai.ExtractAsync("Uova al tegamino. Ingredienti: 2 uova, 10 g burro, sale q.b. Procedimento: sciogli il burro in padella, rompi le uova e cuoci 3 minuti.", settings);
            AiTestResult = result.Ingredients.Count > 0
                ? $"Funziona! Trovati {result.Ingredients.Count} ingredienti e {result.Steps.Count} passaggi."
                : "Il servizio risponde ma non ha restituito una ricetta: prova un altro modello.";
        }
        catch (Exception ex)
        {
            AiTestResult = "Errore: " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (!IsGoogleConfigured)
        {
            if (await Shell.Current.DisplayAlertAsync("Google Drive non configurato",
                    "Manca il Client ID di Google. Crealo seguendo la Guida (5 minuti, dal PC) e incollalo nel campo «Client ID Google».",
                    "Apri la guida", "Chiudi"))
                await OpenHelpAsync("google");
            return;
        }
        IsBusy = true;
        try
        {
            await _auth.SignInAsync();
            await RefreshAccountAsync();
            await _sync.SyncNowAsync();
        }
        catch (TaskCanceledException)
        {
            // L'utente ha chiuso la finestra di accesso.
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Google Drive", ex.Message, "OK");
        }
        finally
        {
            IsBusy = false;
            await RefreshAccountAsync();
        }
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        var ok = await Shell.Current.DisplayAlertAsync("Google Drive",
            "Scollego l'account? Le ricette restano sul telefono e su Drive.", "Scollega", "Annulla");
        if (!ok) return;
        await _auth.SignOutAsync();
        SyncStatus = null;
        await RefreshAccountAsync();
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        IsBusy = true;
        try { await _sync.SyncNowAsync(); }
        catch (Exception ex) { SyncStatus = "Errore: " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task InstagramLoginAsync() => Shell.Current.GoToAsync($"{nameof(SocialLoginPage)}?site=instagram");

    [RelayCommand]
    private Task FacebookLoginAsync() => Shell.Current.GoToAsync($"{nameof(SocialLoginPage)}?site=facebook");

    [RelayCommand]
    private async Task InstagramLogoutAsync()
    {
        var ok = await Shell.Current.DisplayAlertAsync("Instagram", "Cancello le sessioni di Instagram e Facebook salvate nell'app?", "Sì", "No");
        if (!ok) return;
#if ANDROID
        Android.Webkit.CookieManager.Instance?.RemoveAllCookies(null);
        Android.Webkit.CookieManager.Instance?.Flush();
#endif
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        try { await _backup.ExportAsync(); }
        catch (Exception ex) { await Shell.Current.DisplayAlertAsync("Esporta", ex.Message, "OK"); }
    }

    [RelayCommand]
    private async Task ImportBackupAsync()
    {
        try
        {
            var count = await _backup.ImportAsync();
            if (count is not null)
                await Shell.Current.DisplayAlertAsync("Importa", $"Importate {count} ricette.", "OK");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Importa", "File non valido: " + ex.Message, "OK");
        }
    }
}
