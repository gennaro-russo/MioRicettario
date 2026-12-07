using System.Text.RegularExpressions;
using MioRicettario.Core.Models;

namespace MioRicettario.Core.Import;

public sealed record SharedLink(Uri Url, RecipeSource Source, string? InstagramShortcode, string? InstagramKind, string? YouTubeId);

/// <summary>Riconosce il link dentro il testo condiviso da un'altra app.</summary>
public static partial class SourceDetector
{
    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"instagram\.com/(?:[A-Za-z0-9_.]+/)?(p|reel|reels|tv)/([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex InstagramRegex();

    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?(?:.*&)?v=|shorts/|embed/|live/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeRegex();

    public static string? ExtractFirstUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = UrlRegex().Match(text);
        return m.Success ? m.Value.TrimEnd('.', ',', ';', ')', ']') : null;
    }

    public static SharedLink? Detect(string? sharedText)
    {
        var raw = ExtractFirstUrl(sharedText);
        if (raw is null || !Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return null;

        var host = uri.Host.ToLowerInvariant();

        var ig = InstagramRegex().Match(raw);
        if (host.EndsWith("instagram.com") && ig.Success)
        {
            var kind = ig.Groups[1].Value.ToLowerInvariant() switch
            {
                "reels" => "reel",
                var k => k,
            };
            var code = ig.Groups[2].Value;
            var clean = new Uri($"https://www.instagram.com/{kind}/{code}/");
            return new SharedLink(clean, RecipeSource.Instagram, code, kind, null);
        }

        if (host.EndsWith("facebook.com") || host.EndsWith("fb.watch") || host.EndsWith("fb.com") || host == "fb.me")
            return new SharedLink(uri, RecipeSource.Facebook, null, null, null);

        var yt = YouTubeRegex().Match(raw);
        if (yt.Success)
            return new SharedLink(uri, RecipeSource.YouTube, null, null, yt.Groups[1].Value);

        if (host.EndsWith("giallozafferano.it") || host.EndsWith("giallozafferano.com"))
            return new SharedLink(uri, RecipeSource.GialloZafferano, null, null, null);

        return new SharedLink(uri, RecipeSource.Web, null, null, null);
    }

    /// <summary>Chiave che identifica la ricetta di origine (per riconoscere i doppioni).</summary>
    public static string Key(SharedLink link) =>
        link.InstagramShortcode ?? link.YouTubeId ?? link.Url.GetLeftPart(UriPartial.Path).TrimEnd('/');

    public static string InstagramEmbedUrl(string kind, string shortcode, bool captioned = false) =>
        $"https://www.instagram.com/{(kind == "reel" ? "reel" : "p")}/{shortcode}/embed/{(captioned ? "captioned/" : "")}";

    /// <summary>Player ufficiale di Facebook per video e reel pubblici.</summary>
    public static string FacebookVideoEmbedUrl(string postUrl) =>
        "https://www.facebook.com/plugins/video.php?href=" + Uri.EscapeDataString(postUrl) + "&show_text=false&autoplay=false";

    /// <summary>True se il link di Facebook è un video o un reel (gli altri post non hanno un player).</summary>
    public static bool IsFacebookVideo(string url) =>
        url.Contains("/videos/", StringComparison.OrdinalIgnoreCase) || url.Contains("/reel/", StringComparison.OrdinalIgnoreCase) ||
        url.Contains("/watch", StringComparison.OrdinalIgnoreCase) || url.Contains("fb.watch", StringComparison.OrdinalIgnoreCase) ||
        url.Contains("/share/v/", StringComparison.OrdinalIgnoreCase) || url.Contains("/share/r/", StringComparison.OrdinalIgnoreCase);

    public static string YouTubeEmbedUrl(string videoId) => $"https://www.youtube.com/embed/{videoId}?playsinline=1&rel=0";

    public static string? TryGetYouTubeId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = YouTubeRegex().Match(url);
        return m.Success ? m.Groups[1].Value : null;
    }
}
