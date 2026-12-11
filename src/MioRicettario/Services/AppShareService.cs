namespace MioRicettario.Services;

/// <summary>Condivide l'app con altre persone (WhatsApp, SMS, email…): con il link alla pagina di download o con il file APK.</summary>
public static class AppShareService
{
    public const string DownloadPage = "https://gennaro-russo.github.io/MioRicettario/";

    public static async Task ShareAsync()
    {
        const string link = "Invia il link per scaricarla";
        const string file = "Invia il file dell'app (circa 36 MB)";
        var choice = await Shell.Current.DisplayActionSheetAsync("Condividi MioRicettario", "Annulla", null, link, file);

        if (choice == link)
        {
            await Share.Default.RequestAsync(new ShareTextRequest
            {
                Title = "MioRicettario",
                Text = "Ti consiglio MioRicettario 🍝: raccoglie le ricette da Instagram, Facebook, Giallo Zafferano e dai siti " +
                       "con il video accanto, e fa la lista della spesa (anche a voce).\n\n" +
                       "Scaricala da qui (solo Android): " + DownloadPage + "\n" +
                       "Quando la installi, il telefono chiede di consentire l'installazione: tocca «Impostazioni» e attiva «Consenti da questa origine».",
            });
        }
        else if (choice == file)
        {
#if ANDROID
            var source = Android.App.Application.Context.ApplicationInfo!.SourceDir!;
            var target = Path.Combine(FileSystem.CacheDirectory, "MioRicettario.apk");
            File.Copy(source, target, overwrite: true);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "MioRicettario",
                File = new ShareFile(target, "application/vnd.android.package-archive"),
            });
#endif
        }
    }
}
