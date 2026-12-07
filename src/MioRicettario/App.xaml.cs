using MioRicettario.Services;

namespace MioRicettario;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly SyncService _sync;

    public App(AppShell shell, SyncService sync)
    {
        InitializeComponent();
        _shell = shell;
        _sync = sync;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell) { Title = "MioRicettario" };
        window.Created += (_, _) => _ = _sync.TrySyncInBackgroundAsync();
        window.Resumed += (_, _) => _ = _sync.TrySyncInBackgroundAsync();
        return window;
    }
}
