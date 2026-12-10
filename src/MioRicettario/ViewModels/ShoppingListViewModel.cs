using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioRicettario.Core.Shopping;
using MioRicettario.Services;

namespace MioRicettario.ViewModels;

/// <summary>Una voce mostrata nella lista.</summary>
public sealed class ShoppingRow(ShoppingItem item)
{
    public Guid Id { get; } = item.Id;
    public string Name { get; } = item.Name;
    public string? Quantity { get; } = item.Quantity;
    public bool HasQuantity => !string.IsNullOrWhiteSpace(Quantity);
    public bool IsChecked { get; } = item.IsChecked;
    public string? Detail { get; } = item.ForRecipes.Count == 0 ? null : "per " + string.Join(", ", item.ForRecipes);
    public bool HasDetail => Detail is not null;
    public ShoppingItem Item { get; } = item;
}

/// <summary>Le voci di un reparto.</summary>
public sealed class ShoppingGroup(string name, IEnumerable<ShoppingRow> rows) : ObservableCollection<ShoppingRow>(rows)
{
    public string Name { get; } = name;
}

public sealed partial class ShoppingListViewModel : ObservableObject
{
    private readonly ShoppingRepository _repository;
    private readonly SyncService _sync;

    public ObservableCollection<ShoppingGroup> Groups { get; } = [];

    [ObservableProperty] public partial string NewItemText { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; } = true;
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial bool IsListening { get; set; }

    public ShoppingListViewModel(ShoppingRepository repository, SyncService sync)
    {
        _repository = repository;
        _sync = sync;
        _repository.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(() => _ = LoadAsync());
    }

    public async Task LoadAsync()
    {
        var items = await _repository.GetItemsAsync();
        Groups.Clear();

        // Prima le cose da comprare, raggruppate per reparto nell'ordine del supermercato; in fondo quelle già prese.
        foreach (var g in items.Where(i => !i.IsChecked)
                     .GroupBy(i => i.Aisle)
                     .OrderBy(g => ShoppingAisles.Order(g.Key)))
            Groups.Add(new ShoppingGroup(g.Key, g.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(i => new ShoppingRow(i))));

        var done = items.Where(i => i.IsChecked).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (done.Count > 0) Groups.Add(new ShoppingGroup($"Già nel carrello ({done.Count})", done.Select(i => new ShoppingRow(i))));

        var toBuy = items.Count(i => !i.IsChecked);
        IsEmpty = items.Count == 0;
        Summary = items.Count == 0 ? "" : toBuy == 0 ? "Tutto preso! 🎉" : $"{toBuy} da comprare";
    }

    /// <summary>Aggiunge quello che è scritto nella casella: si possono scrivere più cose separate da virgole.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        var text = NewItemText?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var items = VoiceShoppingParser.Parse(text);
        if (items.Count == 0) return;
        await _repository.AddAsync(items);
        NewItemText = "";
    }

    /// <summary>Dettatura: "aggiungi latte, due chili di patate e il pane".</summary>
    [RelayCommand]
    private async Task VoiceAsync()
    {
#if ANDROID
        if (IsListening) return;
        IsListening = true;
        try
        {
            var spoken = await Platforms.Droid.SpeechInput.ListenAsync("Cosa aggiungo alla lista?");
            if (string.IsNullOrWhiteSpace(spoken)) return;
            var items = VoiceShoppingParser.Parse(spoken);
            if (items.Count == 0)
            {
                await Shell.Current.DisplayAlertAsync("Lista della spesa", $"Ho capito «{spoken}» ma non trovo niente da aggiungere.", "OK");
                return;
            }
            await _repository.AddAsync(items);
            await Toast($"Aggiunto: {string.Join(", ", items.Select(i => i.Display))}");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Dettatura", ex.Message, "OK");
        }
        finally { IsListening = false; }
#else
        await Task.CompletedTask;
#endif
    }

    [RelayCommand]
    private Task ToggleAsync(ShoppingRow? row) =>
        row is null ? Task.CompletedTask : _repository.SetCheckedAsync(row.Id, !row.IsChecked);

    [RelayCommand]
    private Task DeleteAsync(ShoppingRow? row) => row is null ? Task.CompletedTask : _repository.DeleteAsync(row.Id);

    [RelayCommand]
    private async Task EditAsync(ShoppingRow? row)
    {
        if (row is null) return;
        var text = await Shell.Current.DisplayPromptAsync("Modifica", "Cosa e quanto (es. 500 g farina)", "Salva", "Annulla",
            initialValue: row.HasQuantity ? $"{row.Quantity} {row.Name}" : row.Name);
        if (string.IsNullOrWhiteSpace(text)) return;
        var parsed = ShoppingListBuilder.ParseLine(text);
        if (parsed is null) return;
        await _repository.UpdateAsync(row.Id, parsed.Name, parsed.Quantity);
    }

    [RelayCommand]
    private async Task ClearCheckedAsync()
    {
        var n = await _repository.ClearAsync(all: false);
        if (n == 0) await Toast("Non ci sono voci spuntate.");
    }

    [RelayCommand]
    private async Task ClearAllAsync()
    {
        if (IsEmpty) return;
        if (!await Shell.Current.DisplayAlertAsync("Svuota lista", "Cancello tutta la lista della spesa (anche sull'altro telefono)?", "Svuota", "Annulla")) return;
        await _repository.ClearAsync(all: true);
    }

    /// <summary>Condivide la lista come testo (WhatsApp, Note…), raggruppata per reparto.</summary>
    [RelayCommand]
    private async Task ShareAsync()
    {
        var items = (await _repository.GetItemsAsync()).Where(i => !i.IsChecked).ToList();
        if (items.Count == 0) return;
        var lines = new List<string> { "🛒 Lista della spesa" };
        foreach (var g in items.GroupBy(i => i.Aisle).OrderBy(g => ShoppingAisles.Order(g.Key)))
        {
            lines.Add("");
            lines.Add(g.Key.ToUpperInvariant());
            lines.AddRange(g.OrderBy(i => i.Name).Select(i => "☐ " + i.Display));
        }
        await Share.Default.RequestAsync(new ShareTextRequest { Title = "Lista della spesa", Text = string.Join("\n", lines) });
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await _sync.TrySyncInBackgroundAsync();
        await LoadAsync();
    }

    private static Task Toast(string message) =>
        CommunityToolkitToast.ShowAsync(message);
}

/// <summary>Messaggio breve in basso (Toast di Android), senza dipendenze aggiuntive.</summary>
internal static class CommunityToolkitToast
{
    public static Task ShowAsync(string message)
    {
#if ANDROID
        MainThread.BeginInvokeOnMainThread(() =>
            Android.Widget.Toast.MakeText(Android.App.Application.Context, message, Android.Widget.ToastLength.Long)?.Show());
#endif
        return Task.CompletedTask;
    }
}
