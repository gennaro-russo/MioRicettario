using MioRicettario.Core.Models;

namespace MioRicettario.Core.Sync;

public sealed record RemoteRecipeInfo(string RemoteId, Guid RecipeId, DateTime UpdatedAtUtc);

/// <summary>Archivio remoto (Google Drive): un file JSON per ricetta.</summary>
public interface ISyncRemote
{
    Task<IReadOnlyList<RemoteRecipeInfo>> ListAsync(CancellationToken ct);
    Task<Recipe> DownloadAsync(string remoteId, CancellationToken ct);

    /// <summary>Crea o aggiorna il file della ricetta. Restituisce l'id del file remoto.</summary>
    Task<string> UploadAsync(Recipe recipe, string? remoteId, CancellationToken ct);
}

/// <summary>Archivio locale (SQLite) visto dal motore di sincronizzazione.</summary>
public interface ISyncLocalStore
{
    Task<IReadOnlyList<Recipe>> GetAllIncludingDeletedAsync();

    /// <summary>Salva una ricetta arrivata dal cloud mantenendo la sua data di modifica.</summary>
    Task SaveFromRemoteAsync(Recipe recipe);

    Task SetRemoteIdAsync(Guid recipeId, string remoteId);
}

public sealed record SyncReport(int Uploaded, int Downloaded, int Unchanged, IReadOnlyList<string> Errors)
{
    public override string ToString() =>
        Errors.Count == 0
            ? $"Sincronizzazione completata: {Downloaded} scaricate, {Uploaded} caricate."
            : $"Sincronizzazione con {Errors.Count} errori: {Downloaded} scaricate, {Uploaded} caricate.";
}

/// <summary>
/// Sincronizzazione "vince la modifica più recente", ricetta per ricetta.
/// Le eliminazioni viaggiano come ricette con IsDeleted = true.
/// </summary>
public sealed class SyncEngine(ISyncLocalStore local, ISyncRemote remote)
{
    // Tolleranza per gli arrotondamenti delle date tra SQLite, JSON e Drive.
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

    public async Task<SyncReport> SyncAsync(CancellationToken ct = default)
    {
        var errors = new List<string>();
        int uploaded = 0, downloaded = 0, unchanged = 0;

        var remoteList = await remote.ListAsync(ct);
        // Se per errore esistono due file per la stessa ricetta, tengo il più recente.
        var remoteById = remoteList
            .GroupBy(r => r.RecipeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.UpdatedAtUtc).First());

        var locals = await local.GetAllIncludingDeletedAsync();
        var localIds = new HashSet<Guid>();

        foreach (var recipe in locals)
        {
            ct.ThrowIfCancellationRequested();
            localIds.Add(recipe.Id);
            try
            {
                if (!remoteById.TryGetValue(recipe.Id, out var info))
                {
                    var id = await remote.UploadAsync(recipe, null, ct);
                    await local.SetRemoteIdAsync(recipe.Id, id);
                    uploaded++;
                }
                else if (recipe.UpdatedAtUtc - info.UpdatedAtUtc > Tolerance)
                {
                    var id = await remote.UploadAsync(recipe, info.RemoteId, ct);
                    await local.SetRemoteIdAsync(recipe.Id, id);
                    uploaded++;
                }
                else if (info.UpdatedAtUtc - recipe.UpdatedAtUtc > Tolerance)
                {
                    var fromRemote = await remote.DownloadAsync(info.RemoteId, ct);
                    fromRemote.RemoteId = info.RemoteId;
                    await local.SaveFromRemoteAsync(fromRemote);
                    downloaded++;
                }
                else
                {
                    if (recipe.RemoteId != info.RemoteId) await local.SetRemoteIdAsync(recipe.Id, info.RemoteId);
                    unchanged++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"{recipe.Title}: {ex.Message}");
            }
        }

        foreach (var info in remoteById.Values.Where(r => !localIds.Contains(r.RecipeId)))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var fromRemote = await remote.DownloadAsync(info.RemoteId, ct);
                fromRemote.RemoteId = info.RemoteId;
                await local.SaveFromRemoteAsync(fromRemote);
                downloaded++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"File {info.RemoteId}: {ex.Message}");
            }
        }

        return new SyncReport(uploaded, downloaded, unchanged, errors);
    }
}
