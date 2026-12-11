using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MioRicettario.Services;

/// <summary>Descrizione dell'ultima versione pubblicata (file latest.json su GitHub Pages).</summary>
public sealed class UpdateInfo
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("build")] public int Build { get; set; }
    [JsonPropertyName("apk")] public string Apk { get; set; } = "";
    [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
}

/// <summary>
/// Aggiornamento automatico: controlla su GitHub Pages se c'è una versione più nuova,
/// scarica l'APK e apre l'installatore di Android.
/// </summary>
public sealed class UpdateService(HttpClient http)
{
    public const string ManifestUrl = "https://gennaro-russo.github.io/MioRicettario/update/latest.json";
    public const string ReleasesPage = "https://gennaro-russo.github.io/MioRicettario/";
    public const string LatestApkUrl = "https://gennaro-russo.github.io/MioRicettario/update/MioRicettario.apk";

    private bool _askedThisSession;
    private DateTime _lastCheckUtc;

    public static int CurrentBuild => int.TryParse(AppInfo.Current.BuildString, out var b) ? b : 0;

    /// <summary>La versione più nuova disponibile, o null se sei già aggiornato.</summary>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        // Il parametro evita che una cache restituisca un latest.json vecchio.
        var url = $"{ManifestUrl}?t={DateTime.UtcNow.Ticks}";
        var json = await http.GetStringAsync(url, ct);
        var info = JsonSerializer.Deserialize<UpdateInfo>(json);
        return info is not null && info.Build > CurrentBuild && !string.IsNullOrWhiteSpace(info.Apk) ? info : null;
    }

    /// <summary>Scarica l'APK e avvia l'installazione. Restituisce un messaggio per l'utente se qualcosa non va.</summary>
    public async Task<string?> DownloadAndInstallAsync(UpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
#if ANDROID
        if (!Platforms.Droid.UpdateInstaller.CanInstall)
        {
            Platforms.Droid.UpdateInstaller.OpenInstallPermissionSettings();
            return "Attiva «Consenti da questa origine» per MioRicettario, poi torna indietro e tocca di nuovo «Aggiorna».";
        }

        var folder = Platforms.Droid.UpdateInstaller.UpdatesFolder;
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder, "*.apk")) File.Delete(old);
        var path = Path.Combine(folder, $"MioRicettario-{info.Build}.apk");

        using (var resp = await http.GetAsync($"{info.Apk}?b={info.Build}", HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(path);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        if (!string.IsNullOrWhiteSpace(info.Sha256))
        {
            await using var check = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(check, ct));
            if (!hash.Equals(info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                return "Il file scaricato è danneggiato: riprova più tardi.";
            }
        }

        Platforms.Droid.UpdateInstaller.Install(path);
        return null;
#else
        await Launcher.OpenAsync(ReleasesPage);
        return null;
#endif
    }

    /// <summary>All'avvio: se c'è una versione nuova chiede se installarla (una volta per sessione). Non lancia eccezioni.</summary>
    public async Task CheckOnStartupAsync()
    {
        // All'apertura e quando l'app torna in primo piano, al massimo ogni 3 ore.
        if (_askedThisSession || DateTime.UtcNow - _lastCheckUtc < TimeSpan.FromHours(3)) return;
        _lastCheckUtc = DateTime.UtcNow;
        try
        {
            if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet) return;
            var info = await CheckAsync();
            if (info is null) return;
            _askedThisSession = true;
            await MainThread.InvokeOnMainThreadAsync(() => AskAndInstallAsync(info));
        }
        catch (Exception)
        {
            // Offline o GitHub non raggiungibile: riproverò al prossimo avvio.
        }
    }

    public async Task AskAndInstallAsync(UpdateInfo info)
    {
        var notes = string.IsNullOrWhiteSpace(info.Notes) ? "" : "\n\nNovità:\n" + info.Notes;
        var ok = await Shell.Current.DisplayAlertAsync("Aggiornamento disponibile",
            $"È disponibile MioRicettario {info.Version} (hai la {AppInfo.Current.VersionString}).{notes}", "Aggiorna", "Più tardi");
        if (!ok) return;

        try
        {
#if ANDROID
            if (Platforms.Droid.UpdateInstaller.CanInstall)
                await ViewModels.CommunityToolkitToast.ShowAsync("Scarico l'aggiornamento (circa 36 MB): tra poco si apre l'installazione…");
            var lastStep = 0;
            var progress = new Progress<double>(p =>
            {
                var step = (int)(p * 4); // un avviso al 25, 50, 75%
                if (step > lastStep && step < 4)
                {
                    lastStep = step;
                    _ = ViewModels.CommunityToolkitToast.ShowAsync($"Aggiornamento: {step * 25}%");
                }
            });
            var message = await DownloadAndInstallAsync(info, progress);
#else
            var message = await DownloadAndInstallAsync(info);
#endif
            if (message is not null) await Shell.Current.DisplayAlertAsync("Aggiornamento", message, "OK");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Aggiornamento non riuscito", ex.Message, "OK");
        }
    }
}
