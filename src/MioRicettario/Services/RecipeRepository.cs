using MioRicettario.Core.Models;
using MioRicettario.Core.Sync;
using MioRicettario.Core.Text;
using SQLite;

namespace MioRicettario.Services;

[Table("recipes")]
public sealed class RecipeRow
{
    [PrimaryKey] public string Id { get; set; } = "";
    public string Json { get; set; } = "";
    [Indexed] public string Title { get; set; } = "";
    public string? Category { get; set; }
    public bool IsFavorite { get; set; }
    [Indexed] public bool IsDeleted { get; set; }
    public long UpdatedAtTicks { get; set; }
    public string? RemoteId { get; set; }
    public string SearchText { get; set; } = "";
}

/// <summary>Archivio locale SQLite. Ogni ricetta è salvata come JSON più qualche colonna per filtri e ordinamento.</summary>
public sealed class RecipeRepository : ISyncLocalStore
{
    private readonly SQLiteAsyncConnection _db;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    /// <summary>Scatta dopo ogni modifica (anche da sincronizzazione).</summary>
    public event EventHandler? Changed;

    /// <summary>True mentre si notifica una modifica arrivata dalla sincronizzazione (non deve farne partire un'altra).</summary>
    public bool LastChangeFromSync { get; private set; }

    private readonly SettingsService _settings;

    public RecipeRepository(SettingsService settings)
    {
        _settings = settings;
        var path = Path.Combine(FileSystem.AppDataDirectory, "ricettario.db3");
        _db = new SQLiteAsyncConnection(path, SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache);
    }

    private async Task InitAsync()
    {
        if (_initialized) return;
        await _initLock.WaitAsync();
        try
        {
            if (_initialized) return;
            await _db.CreateTableAsync<RecipeRow>();
            _initialized = true;
        }
        finally { _initLock.Release(); }
    }

    public async Task<List<Recipe>> GetAllAsync()
    {
        await InitAsync();
        var rows = await _db.Table<RecipeRow>().Where(r => !r.IsDeleted).ToListAsync();
        return rows.Select(ToRecipe).OfType<Recipe>().OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<Recipe?> GetAsync(Guid id)
    {
        await InitAsync();
        var row = await _db.FindAsync<RecipeRow>(id.ToString());
        return row is null || row.IsDeleted ? null : ToRecipe(row);
    }

    /// <summary>Chiavi delle fonti già salvate (shortcode Instagram, id YouTube, URL), per evitare doppioni.</summary>
    public async Task<HashSet<string>> GetSourceKeysAsync()
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await GetAllAsync())
        {
            var link = MioRicettario.Core.Import.SourceDetector.Detect(r.SourceUrl);
            if (link is not null) keys.Add(MioRicettario.Core.Import.SourceDetector.Key(link));
        }
        return keys;
    }

    /// <summary>Ricetta già salvata con la stessa fonte (stesso post o pagina), se c'è.</summary>
    public async Task<Recipe?> FindBySourceAsync(string? url)
    {
        var link = MioRicettario.Core.Import.SourceDetector.Detect(url);
        if (link is null) return null;
        var key = MioRicettario.Core.Import.SourceDetector.Key(link);
        foreach (var r in await GetAllAsync())
        {
            var other = MioRicettario.Core.Import.SourceDetector.Detect(r.SourceUrl);
            if (other is not null && string.Equals(MioRicettario.Core.Import.SourceDetector.Key(other), key, StringComparison.OrdinalIgnoreCase))
                return r;
        }
        return null;
    }

    /// <summary>Possibile doppione di una ricetta nuova: stessa fonte oppure stesso titolo e ingredienti simili.</summary>
    public async Task<Recipe?> FindPossibleDuplicateAsync(Recipe candidate)
    {
        if (await FindBySourceAsync(candidate.SourceUrl) is { } bySource && bySource.Id != candidate.Id) return bySource;
        var all = await GetAllAsync();
        var groups = Core.Models.RecipeMaintenance.FindDuplicates(all.Where(r => r.Id != candidate.Id).Append(candidate));
        var group = groups.FirstOrDefault(g => g.Recipes.Any(r => r.Id == candidate.Id));
        return group?.Recipes.FirstOrDefault(r => r.Id != candidate.Id);
    }

    public async Task<List<string>> GetCategoriesAsync()
    {
        var all = await GetAllAsync();
        return all.SelectMany(r => r.Categories).Select(c => c?.Trim())
            .Where(c => !string.IsNullOrEmpty(c))
            .Select(c => c!)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Salva una modifica fatta dall'utente: aggiorna la data di modifica.</summary>
    public async Task SaveAsync(Recipe recipe)
    {
        await InitAsync();
        var existing = await _db.FindAsync<RecipeRow>(recipe.Id.ToString());
        recipe.RemoteId ??= existing?.RemoteId;
        // Nel ricettario condiviso si vede chi ha aggiunto ogni ricetta.
        if (existing is null && string.IsNullOrWhiteSpace(recipe.AddedBy)) recipe.AddedBy = _settings.GoogleEmail;
        recipe.Touch();
        await _db.InsertOrReplaceAsync(ToRow(recipe));
        OnChanged();
    }

    /// <summary>
    /// Rende i collegamenti reciproci: se A è collegata a B, anche B mostra A.
    /// Aggiunge il collegamento inverso alle ricette nuove e lo toglie da quelle scollegate.
    /// </summary>
    public async Task UpdateBacklinksAsync(Recipe recipe, IEnumerable<Guid> previousLinks)
    {
        var now = recipe.LinkedRecipeIds.ToHashSet();
        var before = previousLinks.ToHashSet();
        foreach (var id in now.Union(before))
        {
            var other = await GetAsync(id);
            if (other is null || other.IsDeleted) continue;
            var linked = other.LinkedRecipeIds.Contains(recipe.Id);
            if (now.Contains(id) && !linked) other.LinkedRecipeIds.Add(recipe.Id);
            else if (!now.Contains(id) && before.Contains(id) && linked) other.LinkedRecipeIds.Remove(recipe.Id);
            else continue;
            await SaveAsync(other);
        }
    }

    /// <summary>Eliminazione "morbida": resta una lapide per propagare l'eliminazione al cloud.</summary>
    public async Task DeleteAsync(Guid id)
    {
        await InitAsync();
        var row = await _db.FindAsync<RecipeRow>(id.ToString());
        if (row is null) return;
        var recipe = ToRecipe(row) ?? new Recipe { Id = id };
        recipe.IsDeleted = true;
        recipe.RemoteId = row.RemoteId;
        recipe.Touch();
        await _db.InsertOrReplaceAsync(ToRow(recipe));
        OnChanged();
    }

    /// <summary>Importa ricette da un backup: tiene la versione più recente.</summary>
    public async Task<int> ImportManyAsync(IEnumerable<Recipe> recipes)
    {
        await InitAsync();
        var count = 0;
        foreach (var r in recipes)
        {
            var existing = await _db.FindAsync<RecipeRow>(r.Id.ToString());
            if (existing is not null && existing.UpdatedAtTicks >= r.UpdatedAtUtc.Ticks) continue;
            r.RemoteId = existing?.RemoteId;
            await _db.InsertOrReplaceAsync(ToRow(r));
            count++;
        }
        if (count > 0) OnChanged();
        return count;
    }

    // ---------- ISyncLocalStore ----------

    public async Task<IReadOnlyList<Recipe>> GetAllIncludingDeletedAsync()
    {
        await InitAsync();
        var rows = await _db.Table<RecipeRow>().ToListAsync();
        return rows.Select(ToRecipe).OfType<Recipe>().ToList();
    }

    public async Task SaveFromRemoteAsync(Recipe recipe)
    {
        await InitAsync();
        var row = ToRow(recipe);
        var written = false;
        // Nella stessa transazione: se nel frattempo la ricetta è stata modificata sul telefono
        // (dall'utente o dalla revisione AI) la copia scaricata, più vecchia, non deve sovrascriverla.
        await _db.RunInTransactionAsync(c =>
        {
            var existing = c.Find<RecipeRow>(row.Id);
            if (existing is not null && existing.UpdatedAtTicks > row.UpdatedAtTicks) return;
            c.InsertOrReplace(row);
            written = true;
        });
        if (written)
        {
            LastChangeFromSync = true;
            try { OnChanged(); }
            finally { LastChangeFromSync = false; }
        }
    }

    public async Task SetRemoteIdAsync(Guid recipeId, string remoteId)
    {
        await InitAsync();
        await _db.ExecuteAsync("UPDATE recipes SET RemoteId = ? WHERE Id = ?", remoteId, recipeId.ToString());
    }

    public async Task ClearRemoteIdsAsync()
    {
        await InitAsync();
        await _db.ExecuteAsync("UPDATE recipes SET RemoteId = NULL");
    }

    // ---------- Mappatura ----------

    private static RecipeRow ToRow(Recipe r) => new()
    {
        Id = r.Id.ToString(),
        Json = RecipeJson.Serialize(r),
        Title = r.Title,
        Category = string.Join(", ", r.Categories),
        IsFavorite = r.IsFavorite,
        IsDeleted = r.IsDeleted,
        UpdatedAtTicks = r.UpdatedAtUtc.Ticks,
        RemoteId = r.RemoteId,
        SearchText = TextUtils.NormalizeForSearch(string.Join(' ',
            [r.Title, string.Join(' ', r.Categories), r.Author ?? "", string.Join(' ', r.Tags), string.Join(' ', r.Ingredients)])),
    };

    private static Recipe? ToRecipe(RecipeRow row)
    {
        try
        {
            var r = RecipeJson.Deserialize(row.Json);
            if (r is not null) r.RemoteId = row.RemoteId;
            return r;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
