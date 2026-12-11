using Android.Webkit;
using Microsoft.Maui.Handlers;

namespace MioRicettario.Platforms.Droid;

/// <summary>
/// Configura tutti i WebView dell'app perché Instagram e Facebook funzionino come nel browser:
/// - user agent senza il marcatore "wv": i siti Meta bloccano o degradano il login nei WebView riconosciuti;
/// - DOM storage e database attivi (servono al login e ai player video);
/// - cookie di terze parti accettati (embed di Instagram/Facebook e YouTube);
/// - video avviabili senza un gesto in più.
/// </summary>
public static class WebViewSetup
{
    public static void Configure()
    {
        WebViewHandler.Mapper.AppendToMapping("MioRicettarioSettings", (handler, _) =>
        {
            var webView = handler.PlatformView;
            var settings = webView.Settings;
            settings.JavaScriptEnabled = true;
            settings.DomStorageEnabled = true;
            settings.DatabaseEnabled = true;
            settings.MediaPlaybackRequiresUserGesture = false;
            settings.JavaScriptCanOpenWindowsAutomatically = true;
            settings.SetSupportMultipleWindows(false);
            settings.UserAgentString = CleanUserAgent(settings.UserAgentString);

            // Video a tutto schermo (pulsante ⛶ del player).
            if (handler is IWebViewHandler h) webView.SetWebChromeClient(new FullscreenChromeClient(h));

            var cookies = CookieManager.Instance;
            cookies?.SetAcceptCookie(true);
            cookies?.SetAcceptThirdPartyCookies(webView, true);
        });
    }

    /// <summary>"…(Linux; Android 14; Pixel 8 Build/…; wv) … Version/4.0 Chrome/131…" → user agent di Chrome mobile.</summary>
    internal static string CleanUserAgent(string? ua)
    {
        if (string.IsNullOrEmpty(ua))
            return "Mozilla/5.0 (Linux; Android 14; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36";
        return ua.Replace("; wv)", ")").Replace(" Version/4.0", "");
    }
}
