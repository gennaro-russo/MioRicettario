using MioRicettario.Core.Sync;

namespace MioRicettario.Services;

/// <summary>Sincronizzazione con Google Drive, manuale o automatica dopo ogni modifica.</summary>
public sealed class SyncService
{
    private readonly RecipeRepository _repository;
    private readonly GoogleAuthService _auth;
    private readonly SettingsService _settings;
    private readonly SyncEngine _engine;

    /// <summary>Accesso diretto a Drive per la gestione della cartella condivisa.</summary>
    public GoogleDriveRemote Drive { get; }
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CancellationTokenSource? _debounce;
    private bool _suppressAuto;

    public event EventHandler<string>? StatusChanged;

    public bool IsSyncing { get; private set; }

    public SyncService(RecipeRepository repository, GoogleAuthService auth, SettingsService settings, HttpClient http)
    {
        _repository = repository;
        _auth = auth;
        _settings = settings;

        Drive = new GoogleDriveRemote(http, auth.GetAccessTokenAsync,
            () => settings.DriveFolderId, id => settings.DriveFolderId = string.IsNullOrEmpty(id) ? null : id,
            () => settings.SharedMode);
        _engine = new SyncEngine(repository, Drive);

        _repository.Changed += (_, _) => ScheduleAutoSync();
    }

    public async Task<SyncReport> SyncNowAsync(CancellationToken ct = default)
    {
        if (!await _auth.IsSignedInAsync())
            throw new GoogleAuthException("Accedi a Google Drive dalle Impostazioni per sincronizzare.");
        if (_auth.NeedsReconsent)
            throw new GoogleAuthException("Per il ricettario condiviso devi accedere di nuovo a Google dalle Impostazioni.");

        await _lock.WaitAsync(ct);
        IsSyncing = true;
        _suppressAuto = true; // i salvataggi fatti dalla sync non devono far ripartire la sync
        StatusChanged?.Invoke(this, "Sincronizzazione in corso…");
        try
        {
            // Ricettario condiviso: se nel frattempo è arrivato l'invito, passo alla cartella condivisa.
            if (_settings.SharedMode && await Drive.SwitchToSharedFolderIfAvailableAsync(ct))
                StatusChanged?.Invoke(this, "Trovato il ricettario condiviso: sincronizzo con quello…");
            var report = await _engine.SyncAsync(ct);
            _settings.LastSyncUtc = DateTime.UtcNow;
            StatusChanged?.Invoke(this, report.ToString());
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

    private void ScheduleAutoSync()
    {
        if (_suppressAuto || !_settings.AutoSync) return;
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
