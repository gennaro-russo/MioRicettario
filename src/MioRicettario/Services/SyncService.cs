using MioRicettario.Core.Ai;
using MioRicettario.Core.Menus;
using MioRicettario.Core.Sharing;
using MioRicettario.Core.Shopping;
using MioRicettario.Core.Sync;

namespace MioRicettario.Services;

/// <summary>Sincronizzazione con Google Drive, manuale o automatica dopo ogni modifica.</summary>
public sealed class SyncService
{
    private readonly RecipeRepository _repository;
    private readonly GoogleAuthService _auth;
    private readonly SettingsService _settings;
    private readonly SyncEngine _engine;
    private readonly ShoppingRepository _shopping;
    private readonly MenuRepository _menus;

    /// <summary>Accesso diretto a Drive per la gestione della cartella condivisa.</summary>
    public GoogleDriveRemote Drive { get; }
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CancellationTokenSource? _debounce;
    private bool _suppressAuto;
    private volatile bool _dirty;

    public event EventHandler<string>? StatusChanged;

    /// <summary>Sincronizzazione completata con successo (es. per avviare la revisione AI).</summary>
    public event EventHandler? SyncCompleted;

    /// <summary>Cambia cartella aspettando che finisca un'eventuale sincronizzazione in corso.</summary>
    public async Task<DriveFolderInfo> UseFolderAsync(string linkOrId)
    {
        await _lock.WaitAsync();
        try { return await Drive.UseFolderAsync(linkOrId); }
        finally { _lock.Release(); }
    }

    /// <summary>Messaggio di stato da altri servizi (es. revisione AI), mostrato sotto l'elenco ricette.</summary>
    public void ReportStatus(string message) => StatusChanged?.Invoke(this, message);

    public bool IsSyncing { get; private set; }

    public SyncService(RecipeRepository repository, GoogleAuthService auth, SettingsService settings, HttpClient http,
        ShoppingRepository shopping, MenuRepository menus)
    {
        _shopping = shopping;
        _menus = menus;
        _repository = repository;
        _auth = auth;
        _settings = settings;

        Drive = new GoogleDriveRemote(http, auth.GetAccessTokenAsync,
            () => settings.DriveFolderId, id => settings.DriveFolderId = string.IsNullOrEmpty(id) ? null : id,
            () => settings.SharedMode);
        _engine = new SyncEngine(repository, Drive);

        _repository.Changed += (_, _) => { if (!_repository.LastChangeFromSync) ScheduleAutoSync(); };
        _shopping.Changed += (_, _) => { if (!_shopping.LastChangeFromSync) ScheduleAutoSync(); };
        _menus.Changed += (_, _) => { if (!_menus.LastChangeFromSync) ScheduleAutoSync(); };
    }

    public async Task<SyncReport> SyncNowAsync(CancellationToken ct = default)
    {
        if (!await _auth.IsSignedInAsync())
            throw new GoogleAuthException("Accedi a Google Drive dalle Impostazioni per sincronizzare.");
        if (_auth.NeedsReconsent)
            throw new GoogleAuthException("Per il ricettario condiviso devi accedere di nuovo a Google dalle Impostazioni.");

        await _lock.WaitAsync(ct);
        IsSyncing = true;
        _suppressAuto = true; // le modifiche fatte durante la sync vengono ricordate (_dirty) e inviate subito dopo
        StatusChanged?.Invoke(this, "Sincronizzazione in corso…");
        try
        {
            // Ricettario condiviso: se nel frattempo è arrivato l'invito, passo alla cartella condivisa.
            if (_settings.SharedMode && await Drive.SwitchToSharedFolderIfAvailableAsync(ct))
                StatusChanged?.Invoke(this, "Trovato il ricettario condiviso: sincronizzo con quello…");
            var report = await _engine.SyncAsync(ct);
            await SyncShoppingListAsync(ct);
            await SyncMenusAsync(ct);
            await SyncSharedSettingsAsync(ct);
            _settings.LastSyncUtc = DateTime.UtcNow;
            StatusChanged?.Invoke(this, report.ToString());
            SyncCompleted?.Invoke(this, EventArgs.Empty);
            return report;
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke(this, "Sincronizzazione non riuscita: " + ex.Message);
            throw;
        }
        finally
        {
            _suppressAuto = false;
            IsSyncing = false;
            _lock.Release();
            // Modifiche fatte sul telefono mentre la sync girava (es. una voce della spesa spuntata): le invio.
            if (_dirty)
            {
                _dirty = false;
                ScheduleAutoSync();
            }
        }
    }

    /// <summary>Sincronizza in background, se l'utente ha fatto l'accesso e l'opzione è attiva. Non lancia eccezioni.</summary>
    public async Task TrySyncInBackgroundAsync()
    {
        try
        {
            if (!_settings.AutoSync || !_auth.IsConfigured || !await _auth.IsSignedInAsync() || _auth.NeedsReconsent) return;
            if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet) return;
            await SyncNowAsync();
        }
        catch (Exception)
        {
            // L'errore è già comunicato tramite StatusChanged.
        }
    }

    /// <summary>Lista della spesa: un solo file nella cartella, unito voce per voce (vince la modifica più recente).</summary>
    private async Task SyncShoppingListAsync(CancellationToken ct)
    {
        try
        {
            var remoteJson = await Drive.ReadNamedFileAsync(ShoppingListSync.FileName, ct: ct);
            var mergedJson = await _shopping.MergeFromSyncAsync(ShoppingListSync.Deserialize(remoteJson));
            if (mergedJson != remoteJson) await Drive.WriteNamedFileAsync(ShoppingListSync.FileName, mergedJson, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusChanged?.Invoke(this, "Lista della spesa non sincronizzata: " + ex.Message);
        }
    }

    /// <summary>Menu: un solo file nella cartella, unito menu per menu (vince la modifica più recente).</summary>
    private async Task SyncMenusAsync(CancellationToken ct)
    {
        try
        {
            var remoteJson = await Drive.ReadNamedFileAsync(MenuSync.FileName, ct: ct);
            var mergedJson = await _menus.MergeFromSyncAsync(MenuSync.Deserialize(remoteJson));
            if (mergedJson != remoteJson) await Drive.WriteNamedFileAsync(MenuSync.FileName, mergedJson, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusChanged?.Invoke(this, "Menu non sincronizzati: " + ex.Message);
        }
    }

    /// <summary>
    /// Ricettario condiviso: chi possiede la cartella pubblica la propria AI nel file delle impostazioni condivise;
    /// chi è stato invitato la legge e la usa (se non l'ha disattivato).
    /// </summary>
    private async Task SyncSharedSettingsAsync(CancellationToken ct)
    {
        if (!_settings.SharedMode) { _settings.IsFolderOwner = true; return; }
        try
        {
            var folder = await Drive.GetFolderInfoAsync(ct);
            var mine = string.IsNullOrEmpty(folder.OwnerEmail) ||
                       string.Equals(folder.OwnerEmail, _settings.GoogleEmail, StringComparison.OrdinalIgnoreCase);
            _settings.IsFolderOwner = mine;
            if (mine) await PublishSharedSettingsAsync(ct);
            else await ApplySharedSettingsAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Non blocca la sincronizzazione delle ricette.
            StatusChanged?.Invoke(this, "Impostazioni condivise non aggiornate: " + ex.Message);
        }
    }

    /// <summary>Scrive (solo se cambiate) le impostazioni AI di chi possiede il ricettario condiviso.</summary>
    public async Task PublishSharedSettingsAsync(CancellationToken ct = default)
    {
        var ai = await _settings.GetAiSettingsAsync();
        var name = _settings.GoogleEmail?.Split('@')[0];
        var shared = SharedSettings.FromAi(ai, name, _settings.GoogleEmail);
        shared.UpdatedAtUtc = default; // non conta per il confronto
        var json = shared.ToJson();
        if (json == _settings.LastSharedSettingsJson) return;
        await Drive.WriteNamedFileAsync(SharedSettings.FileName, json, ct: ct);
        _settings.LastSharedSettingsJson = json;
    }

    /// <summary>Legge le impostazioni di chi ha invitato e, se diverse, le applica. Restituisce le impostazioni lette.</summary>
    public async Task<SharedSettings?> ApplySharedSettingsAsync(CancellationToken ct = default, string? folderId = null)
    {
        // Valgono solo le impostazioni scritte dal proprietario della cartella (non da un altro invitato).
        var owner = (folderId is null ? await Drive.GetFolderInfoAsync(ct) : await Drive.GetFolderInfoAsync(folderId, ct)).OwnerEmail;
        var json = await Drive.ReadNamedFileAsync(SharedSettings.FileName, folderId, ct, owner);
        var shared = SharedSettings.FromJson(json);
        if (shared is null || !_settings.UseSharedAi || !shared.HasAi) return shared;
        if (json == _settings.LastSharedSettingsJson && _settings.SharedAiOwner is not null) return shared;

        _settings.AiProvider = shared.AiProvider;
        _settings.AiMode = shared.AiMode;
        _settings.AiModel = shared.AiModel ?? "";
        await _settings.SetAiKeyAsync(shared.AiProvider, shared.AiKey ?? "");
        _settings.SharedAiOwner = shared.OwnerName ?? shared.OwnerEmail ?? "chi ti ha invitato";
        _settings.LastSharedSettingsJson = json;
        return shared;
    }

    private void ScheduleAutoSync()
    {
        if (!_settings.AutoSync) return;
        if (_suppressAuto) { _dirty = true; return; }
        _debounce?.Cancel();
        var cts = _debounce = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(TimeSpan.FromSeconds(5), cts.Token); }
            catch (TaskCanceledException) { return; }
            await TrySyncInBackgroundAsync();
        });
    }
}
