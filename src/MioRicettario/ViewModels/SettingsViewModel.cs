using MioRicettario.Core.Sharing;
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

    /// <summary>Manda l'app a qualcuno (WhatsApp, SMS…).</summary>
    [RelayCommand]
    private Task ShareAppAsync() => AppShareService.ShareAsync();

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
        IAiRecipeExtractor ai, RecipeRepository repository, UpdateService updates, AiReviewService aiReview)
    {
        _aiReview = aiReview;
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
            UseSharedAi = _settings.UseSharedAi;
            SharedAiText = SharedAiDescription();
            AiAutoReview = _settings.AiAutoReview;
        }
        finally { _loading = false; }
        await RefreshReviewStatusAsync();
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
            var mine = info.OwnerEmail is null || string.Equals(info.OwnerEmail, _auth.Email, StringComparison.OrdinalIgnoreCase);
            SharedFolderText = (mine ? "📗 Ricettario in uso: il tuo" : $"📗 Ricettario in uso: quello di {info.OwnerName ?? info.OwnerEmail}")
                               + (info.CanEdit ? "" : " (sola lettura)");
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

    /// <summary>
    /// Invita una persona: condivide la cartella con la sua email (Google le manda un'email),
    /// pubblica la tua AI per il ricettario e crea un codice di attivazione da mandarle su un altro canale.
    /// </summary>
    [RelayCommand]
    private async Task InviteAsync()
    {
        var email = InviteEmail?.Trim() ?? "";
        if (email.Length == 0 || !email.Contains('@') || email.Contains(' '))
        {
            SharedStatus = "Scrivi l'indirizzo Gmail della persona da invitare.";
            return;
        }
        if (!await EnsureSharedAccessAsync()) return;

        IsBusy = true;
        try
        {
            SharedStatus = "Preparo l'invito…";
            await _sync.Drive.ShareFolderAsync(email);
            await _sync.PublishSharedSettingsAsync();

            var code = InviteCode.Generate();
            var payload = new InvitePayload
            {
                FolderId = await _sync.Drive.GetCurrentFolderIdAsync(),
                OwnerName = _settings.GoogleEmail?.Split('@')[0],
                InvitedEmail = email,
                ExpiresAtUtc = DateTime.UtcNow.AddDays(14),
            };
            await _sync.Drive.WriteNamedFileAsync(InviteCode.FileNameFor(code), InviteCode.Encrypt(payload, code));
            InviteEmail = "";
            SharedStatus = $"Invito pronto per {email}. Codice: {code} (valido 14 giorni).";

            var send = await Shell.Current.DisplayAlertAsync($"Codice di attivazione: {code}",
                $"Google ha mandato un'email a {email}: non serve aprirla.\n\n" +
                "Ora manda il codice su un altro canale (WhatsApp, SMS…). Sul suo telefono: installa MioRicettario, " +
                "apri Impostazioni → «Ho un codice di invito» e incolla il messaggio. " +
                "Dovrà accedere con l'account Google " + email + ".\n\n" +
                "Nota: chi inviti userà anche la tua chiave AI, che sarà leggibile da chi ha accesso al ricettario.",
                "Invia il codice", "Chiudi");
            if (send) await Share.Default.RequestAsync(new ShareTextRequest { Title = "Invito a MioRicettario", Text = InviteMessage(code) });
        }
        catch (Exception ex) { SharedStatus = "Invito non riuscito: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private string InviteMessage(string code)
    {
        var lines = new List<string>
        {
            "Ti invito nel mio ricettario MioRicettario 🍝",
            "",
            "1. Installa l'app: " + UpdateService.LatestApkUrl,
            "2. Aprila e vai in Impostazioni → «Ho un codice di invito»",
            "3. Incolla tutto questo messaggio e accedi con il tuo account Google.",
            "",
            "Codice: " + code,
        };
        if (_settings.EffectiveGoogleClientId is { } clientId) lines.Add("Configurazione: " + clientId);
        return string.Join("\n", lines);
    }

    /// <summary>Si assicura che l'accesso a Google abbia i permessi del ricettario condiviso (lo rifà se serve).</summary>
    private async Task<bool> EnsureSharedAccessAsync()
    {
        if (!IsGoogleConfigured)
        {
            await EnsureGoogleReadyAsync();
            return false;
        }
        if (!_settings.SharedMode)
        {
            _settings.SharedMode = true;
            _settings.DriveFolderId = null;
            SharedMode = true;
        }
        if (!IsSignedIn || _auth.NeedsReconsent)
        {
            if (IsSignedIn) await _auth.SignOutAsync();
            await SignInAsync();
            await RefreshAccountAsync();
        }
        return IsSignedIn && !_auth.NeedsReconsent;
    }

    /// <summary>
    /// Attivazione con il codice ricevuto: configura Google (se il messaggio contiene la configurazione),
    /// fa accedere, trova la cartella condivisa, usa l'AI di chi invita e sincronizza.
    /// </summary>
    [RelayCommand]
    private async Task JoinWithCodeAsync()
    {
        var clip = Clipboard.Default.HasText ? await Clipboard.Default.GetTextAsync() : null;
        var initial = FindCode(clip) is not null ? clip!.Replace("\n", " ") : "";
        var text = await Shell.Current.DisplayPromptAsync("Codice di invito",
            "Incolla il messaggio ricevuto o scrivi il codice (es. K7PQ-4M9X).", "Attiva", "Annulla",
            "XXXX-XXXX", maxLength: 2000, initialValue: initial);
        if (text is null) return;

        var code = FindCode(text);
        if (code is null)
        {
            await Shell.Current.DisplayAlertAsync("Codice di invito", "Non trovo un codice valido: è fatto di 8 lettere e numeri, es. K7PQ-4M9X.", "OK");
            return;
        }

        var clientId = System.Text.RegularExpressions.Regex.Match(text, @"\d+-[a-z0-9]+\.apps\.googleusercontent\.com").Value;
        if (clientId.Length > 0 && !string.Equals(_settings.EffectiveGoogleClientId, clientId, StringComparison.OrdinalIgnoreCase)
            && !GoogleOAuthConfig.IsConfigured)
        {
            if (IsSignedIn) await _auth.SignOutAsync();
            _settings.GoogleClientId = clientId;
            GoogleClientIdText = clientId;
            IsGoogleConfigured = true;
        }

        if (!await EnsureSharedAccessAsync())
        {
            SharedStatus = "Per attivare il codice devi accedere a Google.";
            return;
        }

        IsBusy = true;
        try
        {
            SharedStatus = "Cerco l'invito…";
            var fileName = InviteCode.FileNameFor(code);
            InvitePayload? invite = null;
            string? folderId = null;
            foreach (var id in await _sync.Drive.FindSharedFolderIdsAsync())
            {
                var json = await _sync.Drive.ReadNamedFileAsync(fileName, id);
                if (json is null) continue;
                invite = InviteCode.Decrypt(json, code);
                folderId = id;
                if (invite is not null) break;
            }

            if (invite is null || folderId is null)
            {
                SharedStatus = "Invito non trovato.";
                await Shell.Current.DisplayAlertAsync("Invito non trovato",
                    $"Hai fatto l'accesso come {_settings.GoogleEmail}. L'invito deve essere stato fatto proprio per questo indirizzo " +
                    "e non deve essere scaduto (vale 14 giorni). Controlla l'indirizzo con chi ti ha invitato, oppure chiedigli un nuovo codice.", "OK");
                return;
            }
            if (invite.ExpiresAtUtc < DateTime.UtcNow)
            {
                await Shell.Current.DisplayAlertAsync("Invito scaduto", "Questo codice è scaduto: chiedi un nuovo invito.", "OK");
                return;
            }

            var info = await _sync.UseFolderAsync(folderId);
            var shared = await _sync.ApplySharedSettingsAsync(folderId: folderId);
            await _sync.Drive.DeleteNamedFileAsync(fileName, folderId);
            await LoadProviderFieldsFromSettingsAsync();

            var owner = invite.OwnerName ?? info.OwnerName ?? info.OwnerEmail;
            SharedStatus = $"Sei nel ricettario di {owner}. Sincronizzo…";
            await _sync.SyncNowAsync();
            await RefreshSharedInfoAsync();
            await Shell.Current.DisplayAlertAsync("Fatto!",
                $"Ora condividi il ricettario di {owner}: ricette e lista della spesa." +
                (shared?.HasAi == true && _settings.UseSharedAi ? $"\nUsi anche la sua AI ({shared.AiProvider})." : ""), "OK");
        }
        catch (Exception ex) { SharedStatus = "Attivazione non riuscita: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private static string? FindCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(text, @"\b[A-Za-z2-9]{4}[-\s]?[A-Za-z2-9]{4}\b");
        return m.Success ? InviteCode.Normalize(m.Value) : InviteCode.Normalize(text);
    }

    /// <summary>Usare l'AI di chi ha invitato (chiave e modello arrivano dal ricettario condiviso).</summary>
    [ObservableProperty] public partial bool UseSharedAi { get; set; }
    [ObservableProperty] public partial bool ShowSharedAdvanced { get; set; }

    // ---------- Revisione AI delle ricette ----------

    private readonly AiReviewService _aiReview;
    [ObservableProperty] public partial bool AiAutoReview { get; set; }
    [ObservableProperty] public partial string? AiReviewStatus { get; set; }

    partial void OnAiAutoReviewChanged(bool value)
    {
        if (!_loading) _settings.AiAutoReview = value;
    }

    private async Task RefreshReviewStatusAsync()
    {
        var pending = await _aiReview.CountPendingAsync();
        AiReviewStatus = pending == 0 ? "Tutte le ricette sono revisionate."
            : $"Ricette da revisionare: {pending}." + (_settings.IsFolderOwner ? "" : " Nel ricettario di famiglia le revisiona il telefono di chi lo possiede.");
    }

    /// <summary>Revisiona subito un gruppo di ricette non ancora revisionate.</summary>
    [RelayCommand]
    private async Task ReviewNowAsync()
    {
        AiReviewStatus = "Revisione in corso… (puoi continuare a usare l'app)";
        var msg = await _aiReview.RunBatchAsync(automatic: false);
        await RefreshReviewStatusAsync();
        if (msg is not null) AiReviewStatus = msg + " " + AiReviewStatus;
    }
    [ObservableProperty] public partial string? SharedAiText { get; set; }

    partial void OnUseSharedAiChanged(bool value)
    {
        if (_loading) return;
        _settings.UseSharedAi = value;
        if (!value) _settings.SharedAiOwner = null;
        _settings.LastSharedSettingsJson = null; // alla prossima sync riapplica se riattivato
        SharedAiText = SharedAiDescription();
    }

    private string? SharedAiDescription() => _settings.SharedAiOwner is { } o && _settings.UseSharedAi
        ? $"Stai usando l'AI di {o}: chiave e modello arrivano dal ricettario condiviso." : null;

    private async Task LoadProviderFieldsFromSettingsAsync()
    {
        _loading = true;
        try
        {
            ProviderIndex = (int)_settings.AiProvider;
            ModeIndex = (int)_settings.AiMode;
            await LoadProviderFieldsAsync();
            SharedAiText = SharedAiDescription();
        }
        finally { _loading = false; }
    }

    /// <summary>Usa la cartella condivisa da un'altra persona, incollandone il link.</summary>
    [RelayCommand]
    private async Task UseFolderLinkAsync()
    {
        if (!await EnsureGoogleReadyAsync()) return;
        IsBusy = true;
        try
        {
            var info = await _sync.UseFolderAsync(FolderLink);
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
        // Se possiedi un ricettario condiviso, la sincronizzazione aggiorna l'AI anche per chi hai invitato.
        if (_settings.SharedMode) _ = _sync.TrySyncInBackgroundAsync();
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
