using System.Net;
using MioRicettario.Core.Import;
using MioRicettario.Core.Models;

namespace MioRicettario.Core.Video;

/// <summary>Cosa caricare nel WebView del video: un indirizzo oppure una pagina HTML costruita al volo.</summary>
public sealed record VideoContent(string? Url, string? Html, string? BaseUrl);

public static class VideoPresenter
{
    /// <summary>Base URL usata per le pagine HTML locali (serve a YouTube per accettare l'embed).</summary>
    public const string LocalBaseUrl = "https://mioricettario.app/";

    public static VideoContent? For(Recipe recipe)
    {
        if (!string.IsNullOrWhiteSpace(recipe.VideoUrl))
            return new VideoContent(null, BuildPlayerHtml(recipe.VideoUrl!, recipe.ImageUrl), LocalBaseUrl);

        if (string.IsNullOrWhiteSpace(recipe.VideoEmbedUrl)) return null;

        if (SourceDetector.TryGetYouTubeId(recipe.VideoEmbedUrl) is { } yt)
            return new VideoContent(null, BuildIframeHtml(SourceDetector.YouTubeEmbedUrl(yt)), LocalBaseUrl);

        // Instagram e altri embed: carico direttamente la pagina.
        return new VideoContent(recipe.VideoEmbedUrl, null, null);
    }

    internal static string BuildPlayerHtml(string videoUrl, string? posterUrl)
    {
        var src = WebUtility.HtmlEncode(videoUrl);
        var poster = string.IsNullOrWhiteSpace(posterUrl) ? "" : $" poster=\"{WebUtility.HtmlEncode(posterUrl)}\"";
        var isHls = videoUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

        // Android WebView riproduce HLS nativamente su molti dispositivi; altrimenti uso hls.js.
        var hlsScript = isHls
            ? $$"""
              <script src="https://cdn.jsdelivr.net/npm/hls.js@1/dist/hls.min.js"></script>
              <script>
                var v = document.getElementById('v');
                if (v.canPlayType('application/vnd.apple.mpegurl')) { v.src = '{{src}}'; }
                else if (window.Hls && Hls.isSupported()) { var h = new Hls(); h.loadSource('{{src}}'); h.attachMedia(v); }
                else { v.src = '{{src}}'; }
              </script>
              """
            : "";

        var srcAttr = isHls ? "" : $" src=\"{src}\"";

        return $$"""
            <!DOCTYPE html>
            <html><head>
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <style>
              html,body{margin:0;padding:0;background:#000;height:100%;overflow:hidden}
              video{width:100%;height:100%;object-fit:contain;background:#000}
            </style></head>
            <body>
              <video id="v" controls playsinline preload="metadata"{{poster}}{{srcAttr}}></video>
              {{hlsScript}}
            </body></html>
            """;
    }

    internal static string BuildIframeHtml(string embedUrl) => $$"""
        <!DOCTYPE html>
        <html><head>
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="referrer" content="strict-origin-when-cross-origin">
        <style>html,body{margin:0;padding:0;background:#000;height:100%;overflow:hidden} iframe{border:0;width:100%;height:100%}</style>
        </head><body>
        <iframe src="{{WebUtility.HtmlEncode(embedUrl)}}" allow="autoplay; encrypted-media; picture-in-picture; fullscreen" allowfullscreen
                referrerpolicy="strict-origin-when-cross-origin"></iframe>
        </body></html>
        """;
}
