using Android.App;
using Android.Content;
using Android.Speech;

namespace MioRicettario.Platforms.Droid;

/// <summary>
/// Dettatura con il riconoscimento vocale di Android (lo stesso della tastiera Google):
/// apre la finestrella "Parla ora" e restituisce il testo riconosciuto in italiano.
/// </summary>
public static class SpeechInput
{
    public const int RequestCode = 4711;
    private static TaskCompletionSource<string?>? _pending;

    public static bool IsAvailable
    {
        get
        {
            var ctx = Android.App.Application.Context;
            return SpeechRecognizer.IsRecognitionAvailable(ctx)
                   || new Intent(RecognizerIntent.ActionRecognizeSpeech).ResolveActivity(ctx.PackageManager!) is not null;
        }
    }

    public static Task<string?> ListenAsync(string prompt)
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("App non pronta.");
        _pending?.TrySetResult(null);
        _pending = new TaskCompletionSource<string?>();

        var intent = new Intent(RecognizerIntent.ActionRecognizeSpeech);
        intent.PutExtra(RecognizerIntent.ExtraLanguageModel, RecognizerIntent.LanguageModelFreeForm);
        intent.PutExtra(RecognizerIntent.ExtraLanguage, "it-IT");
        intent.PutExtra(RecognizerIntent.ExtraLanguagePreference, "it-IT");
        intent.PutExtra(RecognizerIntent.ExtraPrompt, prompt);
        intent.PutExtra(RecognizerIntent.ExtraMaxResults, 1);
        try
        {
            activity.StartActivityForResult(intent, RequestCode);
        }
        catch (ActivityNotFoundException)
        {
            _pending = null;
            throw new InvalidOperationException("Su questo telefono non c'è il riconoscimento vocale di Google: installa o aggiorna l'app Google.");
        }
        return _pending.Task;
    }

    /// <summary>Chiamato da MainActivity.OnActivityResult.</summary>
    public static void OnResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode || _pending is null) return;
        var text = resultCode == Result.Ok
            ? data?.GetStringArrayListExtra(RecognizerIntent.ExtraResults)?.FirstOrDefault()
            : null;
        _pending.TrySetResult(text);
        _pending = null;
    }
}
