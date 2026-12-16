using MioRicettario.Services;

namespace MioRicettario;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly SyncService _sync;
    private readonly UpdateService _updates;

    // La revisione AI si aggancia alla fine di ogni sincronizzazione: va creata all'avvio.
    public App(AppShell shell, SyncService sync, UpdateService updates, AiReviewService aiReview)
    {
        _ = aiReview;
        InitializeComponent();
        _shell = shell;
        _sync = sync;
        _updates = updates;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell) { Title = "MioRicettario" };
        window.Created += (_, _) =>
        {
            _ = _sync.TrySyncInBackgroundAsync();
            // Lascio caricare l'elenco prima di proporre l'aggiornamento.
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                await _updates.CheckOnStartupAsync();
            });
        };
        window.Resumed += (_, _) => _ = _updates.CheckOnStartupAsync();
        window.Resumed += (_, _) => _ = _sync.TrySyncInBackgroundAsync();
        return window;
    }
}
