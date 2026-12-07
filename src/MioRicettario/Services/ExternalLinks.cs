namespace MioRicettario.Services;

/// <summary>
/// Apre fuori dall'app i link toccati dentro i video (profilo Instagram, post Facebook, video YouTube…):
/// Android li passa all'app di Instagram/Facebook/YouTube se installata, altrimenti al browser.
/// Gestisce anche i link "intent://" e "instagram://" che i WebView da soli non sanno aprire.
/// </summary>
public static class ExternalLinks
{
    /// <summary>
    /// Da collegare all'evento Navigating di un WebView che mostra un video: lascia caricare il player,
    /// ma apre all'esterno ogni link toccato dall'utente.
    /// </summary>
    public static void HandleNavigating(object? sender, WebNavigatingEventArgs e, Func<string?> allowedUrl)
    {
        var url = e.Url ?? "";
        if (url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith(MioRicettario.Core.Video.VideoPresenter.LocalBaseUrl, StringComparison.OrdinalIgnoreCase))
            return;

        var allowed = allowedUrl();
        if (allowed is not null && SameDocument(url, allowed)) return;

        // Il player di embed (Instagram/Facebook/YouTube) può caricare le sue pagine interne.
        if (url.Contains("/embed", StringComparison.OrdinalIgnoreCase) || url.Contains("/plugins/video", StringComparison.OrdinalIgnoreCase))
            return;

        e.Cancel = true;
        _ = OpenAsync(url);
    }

    public static async Task OpenAsync(string url)
    {
        try
        {
#if ANDROID
            if (url.StartsWith("intent:", StringComparison.OrdinalIgnoreCase))
            {
                var activity = Platform.CurrentActivity;
                var intent = Android.Content.Intent.ParseUri(url, Android.Content.IntentUriType.Scheme);
                if (activity is not null && intent is not null)
                {
                    try
                    {
                        intent.AddCategory(Android.Content.Intent.CategoryBrowsable);
                        intent.SetComponent(null);
                        activity.StartActivity(intent);
                        return;
                    }
                    catch (Android.Content.ActivityNotFoundException)
                    {
                        var fallback = intent.GetStringExtra("browser_fallback_url");
                        if (!string.IsNullOrEmpty(fallback)) { await Launcher.Default.OpenAsync(new Uri(fallback)); return; }
                    }
                }
                return;
            }
#endif
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                // Con Launcher Android sceglie l'app giusta (Instagram, Facebook, YouTube) tramite gli App Link.
                if (!await Launcher.Default.TryOpenAsync(uri) && uri.Scheme.StartsWith("http"))
                    await Browser.Default.OpenAsync(uri, BrowserLaunchMode.External);
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Link", "Non riesco ad aprire il link: " + ex.Message, "OK");
        }
    }

    private static bool SameDocument(string a, string b) =>
        Uri.TryCreate(a, UriKind.Absolute, out var ua) && Uri.TryCreate(b, UriKind.Absolute, out var ub) &&
        string.Equals(ua.GetLeftPart(UriPartial.Path).TrimEnd('/'), ub.GetLeftPart(UriPartial.Path).TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
