using MioRicettario.Core.Menus;

namespace MioRicettario.Services;

/// <summary>Menu salvati sul telefono (file JSON) e sincronizzati su Drive insieme alle ricette.</summary>
public sealed class MenuRepository(SettingsService settings)
{
    private readonly string _path = Path.Combine(FileSystem.AppDataDirectory, MenuSync.FileName);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<Menu>? _menus;

    public event EventHandler? Changed;

    /// <summary>True durante una modifica arrivata dalla sincronizzazione (non deve farne partire un'altra).</summary>
    public bool LastChangeFromSync { get; private set; }

    /// <summary>Menu visibili, dal più vicino nel tempo (quelli con data futura prima).</summary>
    public async Task<List<Menu>> GetMenusAsync()
    {
        var today = DateTime.Today;
        return (await LoadAsync()).Where(m => !m.IsDeleted).Select(m => m.Clone())
            .OrderBy(m => m.Date is { } d && d.Date >= today ? 0 : 1)
            .ThenBy(m => m.Date is { } d && d.Date >= today ? d : DateTime.MaxValue)
            .ThenByDescending(m => m.UpdatedAtUtc)
            .ToList();
    }

    public async Task<Menu?> GetAsync(Guid id) =>
        (await LoadAsync()).FirstOrDefault(m => m.Id == id && !m.IsDeleted)?.Clone();

    public async Task<List<Menu>> GetAllForSyncAsync() => (await LoadAsync()).Select(m => m.Clone()).ToList();

    public Task SaveAsync(Menu menu) => EditAsync(list =>
    {
        menu.Touch();
        menu.AddedBy ??= settings.GoogleEmail;
        var i = list.FindIndex(m => m.Id == menu.Id);
        if (i >= 0) list[i] = menu.Clone();
        else list.Add(menu.Clone());
    });

    public Task DeleteAsync(Guid id) => EditAsync(list =>
    {
        if (list.FirstOrDefault(m => m.Id == id) is { } m)
        {
            m.IsDeleted = true;
            m.Touch();
        }
    });

    /// <summary>Unisce i menu remoti con quelli del telefono tenendo il blocco. Restituisce il JSON unito.</summary>
    public async Task<string> MergeFromSyncAsync(List<Menu> remote)
    {
        string json;
        bool changed;
        await _lock.WaitAsync();
        try
        {
            var local = await LoadUnlockedAsync();
            var before = MenuSync.Serialize(local);
            var merged = MenuSync.Merge(local, remote);
            json = MenuSync.Serialize(merged);
            changed = json != before;
            if (changed)
            {
                _menus = merged;
                await WriteAsync();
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

    public async Task ReplaceFromSyncAsync(List<Menu> merged)
    {
        await _lock.WaitAsync();
        try
        {
            _menus = merged;
            await WriteAsync();
        }
        finally { _lock.Release(); }
        LastChangeFromSync = true;
        try { Changed?.Invoke(this, EventArgs.Empty); }
        finally { LastChangeFromSync = false; }
    }

    private async Task EditAsync(Action<List<Menu>> edit)
    {
        await _lock.WaitAsync();
        try
        {
            edit(await LoadUnlockedAsync());
            await WriteAsync();
        }
        finally { _lock.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task<List<Menu>> LoadAsync()
    {
        await _lock.WaitAsync();
        try { return await LoadUnlockedAsync(); }
        finally { _lock.Release(); }
    }

    private async Task<List<Menu>> LoadUnlockedAsync() =>
        _menus ??= File.Exists(_path) ? MenuSync.Deserialize(await File.ReadAllTextAsync(_path)) : [];

    private async Task WriteAsync()
    {
        var tmp = _path + ".tmp";
        await File.WriteAllTextAsync(tmp, MenuSync.Serialize(_menus ?? []));
        File.Move(tmp, _path, overwrite: true);
    }
}
