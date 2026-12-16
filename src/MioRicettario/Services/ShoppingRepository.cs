using MioRicettario.Core.Shopping;

namespace MioRicettario.Services;

/// <summary>
/// Lista della spesa salvata sul telefono (file JSON) e sincronizzata su Drive insieme alle ricette.
/// Le voci cancellate restano come "lapidi" per qualche giorno, così la cancellazione arriva anche all'altro telefono.
/// </summary>
public sealed class ShoppingRepository(SettingsService settings)
{
    private readonly string _path = Path.Combine(FileSystem.AppDataDirectory, ShoppingListSync.FileName);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<ShoppingItem>? _items;

    /// <summary>La lista è cambiata (sul telefono o dalla sincronizzazione).</summary>
    public event EventHandler? Changed;

    /// <summary>True se il cambiamento viene dalla sincronizzazione (non deve far ripartire la sync).</summary>
    public bool LastChangeFromSync { get; private set; }

    /// <summary>Voci visibili (non cancellate).</summary>
    public async Task<List<ShoppingItem>> GetItemsAsync() =>
        (await LoadAsync()).Where(i => !i.IsDeleted).Select(i => i.Clone()).ToList();

    /// <summary>Tutte le voci, lapidi comprese (per la sincronizzazione).</summary>
    public async Task<List<ShoppingItem>> GetAllForSyncAsync() => (await LoadAsync()).Select(i => i.Clone()).ToList();

    /// <summary>Aggiunge voci sommando le quantità a quelle già presenti. Restituisce quante voci sono cambiate.</summary>
    public Task<int> AddAsync(IEnumerable<ShoppingItem> items) => EditAsync(list =>
    {
        var count = 0;
        foreach (var item in items)
        {
            item.AddedBy ??= settings.GoogleEmail;
            ShoppingListBuilder.AddOrMerge(list, item);
            count++;
        }
        return count;
    });

    public Task SetCheckedAsync(Guid id, bool isChecked) => EditAsync(list =>
    {
        if (list.FirstOrDefault(i => i.Id == id) is { } item && item.IsChecked != isChecked)
        {
            item.IsChecked = isChecked;
            item.Touch();
        }
        return 0;
    });

    public Task UpdateAsync(Guid id, string name, string? quantity) => EditAsync(list =>
    {
        if (list.FirstOrDefault(i => i.Id == id) is { } item)
        {
            item.Name = name.Trim();
            item.Quantity = string.IsNullOrWhiteSpace(quantity) ? null : quantity.Trim();
            item.Aisle = ShoppingAisles.Guess(item.Name);
            item.Touch();
        }
        return 0;
    });

    public Task DeleteAsync(Guid id) => EditAsync(list =>
    {
        if (list.FirstOrDefault(i => i.Id == id) is { } item) Bury(item);
        return 0;
    });

    /// <summary>Toglie le voci spuntate (già comprate) o, con <paramref name="all"/>, tutta la lista.</summary>
    public Task<int> ClearAsync(bool all) => EditAsync(list =>
    {
        var removed = 0;
        foreach (var item in list.Where(i => !i.IsDeleted && (all || i.IsChecked)))
        {
            Bury(item);
            removed++;
        }
        return removed;
    });

    /// <summary>
    /// Unisce la lista remota con quella del telefono tenendo il blocco: una voce spuntata proprio
    /// durante la sincronizzazione non viene persa. Restituisce il JSON unito (da caricare su Drive).
    /// </summary>
    public async Task<string> MergeFromSyncAsync(List<ShoppingItem> remote)
    {
        string json;
        bool changed;
        await _lock.WaitAsync();
        try
        {
            var local = await LoadUnlockedAsync();
            var before = ShoppingListSync.Serialize(local);
            var merged = ShoppingListSync.Merge(local, remote);
            json = ShoppingListSync.Serialize(merged);
            changed = json != before;
            if (changed)
            {
                _items = merged;
                await SaveAsync();
            }
        }
        finally { _lock.Release(); }
        if (changed)
        {
            LastChangeFromSync = true;
            try { Changed?.Invoke(this, EventArgs.Empty); }
            finally { LastChangeFromSync = false; }
        }
        return json;
    }

    /// <summary>Sostituisce la lista con quella unita dalla sincronizzazione.</summary>
    public async Task ReplaceFromSyncAsync(List<ShoppingItem> merged)
    {
        await _lock.WaitAsync();
        try
        {
            _items = merged;
            await SaveAsync();
        }
        finally { _lock.Release(); }
        LastChangeFromSync = true;
        Changed?.Invoke(this, EventArgs.Empty);
        LastChangeFromSync = false;
    }

    private static void Bury(ShoppingItem item)
    {
        item.IsDeleted = true;
        item.Touch();
    }

    private async Task<int> EditAsync(Func<List<ShoppingItem>, int> edit)
    {
        int result;
        await _lock.WaitAsync();
        try
        {
            var list = await LoadUnlockedAsync();
            result = edit(list);
            await SaveAsync();
        }
        finally { _lock.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    private async Task<List<ShoppingItem>> LoadAsync()
    {
        await _lock.WaitAsync();
        try { return await LoadUnlockedAsync(); }
        finally { _lock.Release(); }
    }

    private async Task<List<ShoppingItem>> LoadUnlockedAsync()
    {
        if (_items is not null) return _items;
        _items = File.Exists(_path) ? ShoppingListSync.Deserialize(await File.ReadAllTextAsync(_path)) : [];
        return _items;
    }

    private async Task SaveAsync()
    {
        var tmp = _path + ".tmp";
        await File.WriteAllTextAsync(tmp, ShoppingListSync.Serialize(_items ?? []));
        File.Move(tmp, _path, overwrite: true);
    }
}
