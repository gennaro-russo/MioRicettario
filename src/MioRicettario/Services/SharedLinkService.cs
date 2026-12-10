namespace MioRicettario.Services;

/// <summary>Contenuto ricevuto dal menu Condividi: un testo/link oppure un file (es. export di una chat WhatsApp).</summary>
public sealed record SharedPayload(string? Text, string? FilePath, bool OpenShopping = false, bool ShoppingVoice = false);

/// <summary>
/// Riceve ciò che viene condiviso dal menu "Condividi" di Android (MainActivity) e lo passa all'interfaccia.
/// Se l'interfaccia non è ancora pronta, il contenuto resta in attesa.
/// </summary>
public static class SharedLinkService
{
    private static readonly object Gate = new();
    private static SharedPayload? _pending;
    private static Action<SharedPayload>? _handler;

    public static void Publish(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text)) Deliver(new SharedPayload(text, null));
    }

    public static void PublishFile(string path) => Deliver(new SharedPayload(null, path));

    /// <summary>Scorciatoia dall'icona: apre la lista della spesa (ed eventualmente la dettatura).</summary>
    public static void PublishShopping(bool voice) => Deliver(new SharedPayload(null, null, OpenShopping: true, ShoppingVoice: voice));

    private static void Deliver(SharedPayload payload)
    {
        Action<SharedPayload>? handler;
        lock (Gate)
        {
            handler = _handler;
            if (handler is null) { _pending = payload; return; }
        }
        MainThread.BeginInvokeOnMainThread(() => handler(payload));
    }

    /// <summary>Registra chi gestisce i contenuti condivisi; consegna subito un eventuale contenuto in attesa.</summary>
    public static void SetHandler(Action<SharedPayload> handler)
    {
        SharedPayload? pending;
        lock (Gate)
        {
            _handler = handler;
            pending = _pending;
            _pending = null;
        }
        if (pending is not null) MainThread.BeginInvokeOnMainThread(() => handler(pending));
    }
}
