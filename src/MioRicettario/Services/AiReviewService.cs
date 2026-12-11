using MioRicettario.Core.Ai;
using MioRicettario.Core.Models;

namespace MioRicettario.Services;

/// <summary>
/// Revisione delle ricette con l'AI: dopo ogni sincronizzazione riordina le ricette mai revisionate
/// (ingredienti, passaggi, preparazioni, portata). Lavora poche ricette alla volta per restare nei limiti
/// gratuiti; nel ricettario di famiglia la fa solo il telefono di chi lo possiede, così non si lavora doppio.
/// Prima di cambiare una ricetta ne salva una copia sul telefono per poter annullare.
/// </summary>
public sealed class AiReviewService
{
    private const int BatchSize = 10;
    private const int DailyLimit = 150;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);

    private readonly RecipeRepository _repository;
    private readonly IAiRecipeExtractor _ai;
    private readonly SettingsService _settings;
    private readonly SyncService _sync;
    private readonly SemaphoreSlim _running = new(1, 1);
    private readonly string _backupFolder = Path.Combine(FileSystem.AppDataDirectory, "revisioni-ai");

    public AiReviewService(RecipeRepository repository, IAiRecipeExtractor ai, SettingsService settings, SyncService sync)
    {
        _repository = repository;
        _ai = ai;
        _settings = settings;
        _sync = sync;
        _sync.SyncCompleted += (_, _) => _ = RunBatchAsync(automatic: true);
    }

    public bool IsRunning => _running.CurrentCount == 0;

    /// <summary>Quante ricette non sono ancora state revisionate.</summary>
    public async Task<int> CountPendingAsync() =>
        (await _repository.GetAllAsync()).Count(r => !r.IsDeleted && r.AiReviewedAtUtc is null);

    /// <summary>
    /// Revisiona un gruppo di ricette non ancora revisionate. Restituisce un messaggio di riepilogo (null se non ha fatto niente).
    /// </summary>
    public async Task<string?> RunBatchAsync(bool automatic, CancellationToken ct = default)
    {
        if (automatic && (!_settings.AiAutoReview || !_settings.IsFolderOwner)) return null;
        var ai = await _settings.GetAiSettingsAsync();
        if (!ai.IsUsable || ai.Mode == AiMode.Disattivata) return automatic ? null : "Configura prima l'AI nelle Impostazioni.";
        if (!await _running.WaitAsync(0, ct)) return "Revisione già in corso.";

        int done = 0, changed = 0, errors = 0;
        string? stop = null;
        try
        {
            var pending = (await _repository.GetAllAsync())
                .Where(r => !r.IsDeleted && r.AiReviewedAtUtc is null)
                .OrderByDescending(r => r.CreatedAtUtc)
                .ToList();
            if (pending.Count == 0) return automatic ? null : "Tutte le ricette sono già revisionate.";

            var lists = _settings.GetTaxonomy();
            foreach (var recipe in pending.Take(BatchSize))
            {
                if (_settings.AiReviewsToday >= DailyLimit) { stop = "limite giornaliero raggiunto, riprendo domani"; break; }
                _sync.ReportStatus($"Revisione AI: {done + 1} di {Math.Min(BatchSize, pending.Count)} – {recipe.Title}");
                try
                {
                    if (await ReviewOneAsync(recipe, ai, lists, ct)) changed++;
                    done++;
                    errors = 0;
                }
                catch (AiException ex) when (ex.Message.StartsWith("Limite"))
                {
                    stop = "limite di richieste dell'AI raggiunto, riprendo più tardi";
                    break;
                }
                catch (Exception ex) when (ex is AiException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    if (++errors >= 3) { stop = "l'AI non risponde: " + ex.Message; break; }
                }
                await Task.Delay(Pause, ct);
            }

            var left = pending.Count - done;
            var msg = $"Revisione AI: {done} ricette controllate, {changed} sistemate" +
                      (left > 0 ? $", ne restano {left}" : "") + (stop is null ? "." : $" ({stop}).");
            _sync.ReportStatus(msg);
            return msg;
        }
        finally { _running.Release(); }
    }

    /// <summary>Revisiona una ricetta (anche se già revisionata). True se è cambiata.</summary>
    public async Task<AiReviewOutcome> ReviewNowAsync(Recipe recipe, CancellationToken ct = default)
    {
        var ai = await _settings.GetAiSettingsAsync();
        if (!ai.IsUsable) throw new InvalidOperationException("Configura prima l'AI nelle Impostazioni.");
        var copy = recipe.Clone();
        var review = await _ai.ReviewAsync(copy, ai, _settings.GetTaxonomy(), ct);
        _settings.AiReviewsToday++;
        var outcome = RecipeAiReview.Apply(copy, review, _settings.GetTaxonomy());
        if (outcome.Changed) await SaveBackupAsync(recipe);
        await _repository.SaveAsync(copy);
        return outcome;
    }

    private async Task<bool> ReviewOneAsync(Recipe recipe, AiSettings ai, TaxonomyLists lists, CancellationToken ct)
    {
        // Rileggo la ricetta: potrebbe essere cambiata mentre lavoravo sulle altre.
        var current = await _repository.GetAsync(recipe.Id);
        if (current is null || current.IsDeleted || current.AiReviewedAtUtc is not null) return false;

        var review = await _ai.ReviewAsync(current, ai, lists, ct);
        _settings.AiReviewsToday++;
        var copy = current.Clone();
        var outcome = RecipeAiReview.Apply(copy, review, lists);
        if (outcome.Changed) await SaveBackupAsync(current);
        await _repository.SaveAsync(copy);
        return outcome.Changed;
    }

    // ---------- Copia di sicurezza per annullare ----------

    private string BackupPath(Guid id) => Path.Combine(_backupFolder, id + ".json");

    public bool HasBackup(Guid id) => File.Exists(BackupPath(id));

    private async Task SaveBackupAsync(Recipe original)
    {
        Directory.CreateDirectory(_backupFolder);
        await File.WriteAllTextAsync(BackupPath(original.Id), RecipeJson.Serialize(original));
    }

    /// <summary>Riporta la ricetta com'era prima della revisione AI (mantenendo preferito e foto attuali).</summary>
    public async Task<bool> UndoAsync(Guid id)
    {
        var path = BackupPath(id);
        if (!File.Exists(path)) return false;
        var old = RecipeJson.Deserialize(await File.ReadAllTextAsync(path));
        var current = await _repository.GetAsync(id);
        if (old is null || current is null) return false;

        current.Ingredients = old.Ingredients;
        current.Steps = old.Steps;
        current.StepPhotos = old.StepPhotos;
        current.Description = old.Description;
        current.Servings = old.Servings;
        current.Notes = old.Notes;
        await _repository.SaveAsync(current); // resta segnata come revisionata: non viene rifatta in automatico
        File.Delete(path);
        return true;
    }
}
