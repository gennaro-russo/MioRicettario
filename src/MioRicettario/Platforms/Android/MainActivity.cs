using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using MioRicettario.Services;

namespace MioRicettario;

/// <summary>
/// Gli IntentFilter su ACTION_SEND fanno comparire MioRicettario nel menu Condividi:
/// - "text/plain" con un link: Instagram, Chrome, Giallo Zafferano, YouTube…
/// - un file .txt o .zip: l'esportazione di una chat WhatsApp ("Esporta chat → Senza media").
/// </summary>
[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(
    [Intent.ActionSend],
    Categories = [Intent.CategoryDefault],
    DataMimeType = "text/plain",
    Label = "Salva nel ricettario")]
[IntentFilter(
    [Intent.ActionSend],
    Categories = [Intent.CategoryDefault],
    DataMimeTypes = ["application/zip", "application/x-zip-compressed", "application/json"],
    Label = "Importa nel ricettario")]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataMimeType = "application/json",
    Label = "Apri con MioRicettario")]
public class MainActivity : MauiAppCompatActivity
{
    public const string ActionShopping = "com.gennaro.mioricettario.SPESA";
    public const string ActionShoppingVoice = "com.gennaro.mioricettario.SPESA_VOCE";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        RegisterShortcuts();
        if (savedInstanceState is null) HandleIntent(Intent);
    }

    /// <summary>Scorciatoie tenendo premuta l'icona dell'app: "Spesa a voce" e "Lista della spesa".</summary>
    private void RegisterShortcuts()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(25)) return;
        try
        {
            var manager = (ShortcutManager?)GetSystemService(ShortcutService);
            if (manager is null) return;
            ShortcutInfo Make(string id, string shortLabel, string longLabel, string action) =>
                new ShortcutInfo.Builder(this, id)
                    .SetShortLabel(shortLabel)
                    .SetLongLabel(longLabel)
                    .SetIcon(Android.Graphics.Drawables.Icon.CreateWithResource(this, Resource.Mipmap.appicon))
                    .SetIntent(new Intent(action, null, this, typeof(MainActivity)))
                    .Build();
            manager.SetDynamicShortcuts(
            [
                Make("spesa_voce", "🎤 Spesa a voce", "Aggiungi alla spesa a voce", ActionShoppingVoice),
                Make("spesa", "🛒 Lista della spesa", "Apri la lista della spesa", ActionShopping),
            ]);
        }
        catch (Exception)
        {
            // Le scorciatoie sono un extra: se il launcher non le supporta, pazienza.
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        MioRicettario.Platforms.Droid.SpeechInput.OnResult(requestCode, resultCode, data);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleIntent(intent);
    }

    private void HandleIntent(Intent? intent)
    {
        if (intent?.Action is ActionShopping or ActionShoppingVoice)
        {
            SharedLinkService.PublishShopping(intent.Action == ActionShoppingVoice);
            intent.SetAction(Intent.ActionMain);
            return;
        }

        // Apertura di un file .json (es. ricetta ricevuta su WhatsApp e toccata).
        if (intent?.Action == Intent.ActionView && intent.Data is { } data && data.Scheme is "content" or "file")
        {
            if (CopyToCache(data) is { } opened) SharedLinkService.PublishFile(opened);
            intent.SetAction(Intent.ActionMain);
            return;
        }

        if (intent?.Action != Intent.ActionSend) return;

#pragma warning disable CA1422, CS0618 // GetParcelableExtra(string) è deprecato da API 33 ma è l'unico disponibile da API 24
        var stream = intent.GetParcelableExtra(Intent.ExtraStream) as Android.Net.Uri;
#pragma warning restore CA1422, CS0618

        var text = intent.GetStringExtra(Intent.ExtraText);
        var subject = intent.GetStringExtra(Intent.ExtraSubject);
        var hasLink = MioRicettario.Core.Import.SourceDetector.ExtractFirstUrl(text) is not null;

        // Un link ha la precedenza: alcune app allegano anche un'anteprima come file.
        if (!hasLink && stream is not null && CopyToCache(stream) is { } path)
        {
            SharedLinkService.PublishFile(path);
        }
        else
        {
            // Alcune app mettono il titolo in EXTRA_SUBJECT e il link in EXTRA_TEXT.
            var shared = string.IsNullOrWhiteSpace(subject) ? text : $"{subject}\n{text}";
            SharedLinkService.Publish(shared);
        }

        // Evito di rielaborare lo stesso intent.
        intent.SetAction(Intent.ActionMain);
    }

    private string? CopyToCache(Android.Net.Uri uri)
    {
        try
        {
            using var input = ContentResolver?.OpenInputStream(uri);
            if (input is null) return null;
            var path = Path.Combine(FileSystem.CacheDirectory, $"condiviso-{DateTime.Now:yyyyMMddHHmmss}.dat");
            using var output = File.Create(path);
            input.CopyTo(output);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
