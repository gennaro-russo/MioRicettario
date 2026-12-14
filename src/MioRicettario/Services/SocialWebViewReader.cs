using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MioRicettario.Core.Import;

namespace MioRicettario.Services;

/// <summary>
/// Legge il testo di un post Instagram o Facebook caricandolo in un WebView, come farebbe il browser
/// del telefono. Per Instagram prova prima la pagina di embed (spesso visibile senza login), poi la
/// pagina del post con la sessione dell'utente (login dalle Impostazioni). Per Facebook apre il post.
/// </summary>
public sealed partial class SocialWebViewReader : ISocialPostReader
{
    private WebView? _host;

    /// <summary>Il WebView (anche minuscolo) messo nella pagina di importazione.</summary>
    public void Attach(WebView host) => _host = host;

    public void Detach(WebView host)
    {
        if (ReferenceEquals(_host, host)) _host = null;
    }

    // Script su una riga: restituisce un JSON codificato in base64, così non ci sono problemi di escape.
    private const string EmbedScript =
        "(function(){try{var q=function(s){var e=document.querySelector(s);return e?(e.innerText||e.textContent||''):'';};" +
        "var img=document.querySelector('img.EmbeddedMediaImage')||document.querySelector('.EmbeddedMedia img');" +
        "var o={caption:q('.Caption'),user:q('.UsernameText')||q('.CaptionUsername'),image:img?img.src:''};" +
        "return btoa(unescape(encodeURIComponent(JSON.stringify(o))));}catch(e){return '';}})()";

    private const string PostScript =
        "(function(){try{var m=function(p){var e=document.querySelector('meta[property=\"'+p+'\"]');return e?e.content:'';};" +
        "var h=document.querySelector('article h1')||document.querySelector('div[role=dialog] h1')||document.querySelector('h1');" +
        "var o={caption:h?(h.innerText||''):'',og:m('og:description'),title:m('og:title'),image:m('og:image')," +
        "login:!!document.querySelector('input[name=\"username\"]')};" +
        "return btoa(unescape(encodeURIComponent(JSON.stringify(o))));}catch(e){return '';}})()";

    // Facebook: espande "Altro/See more", poi prende il testo del post più lungo tra i contenitori noti.
    private const string FacebookScript =
        "(function(){try{" +
        "document.querySelectorAll('div[role=button],span[role=button]').forEach(function(b){var t=(b.innerText||'').trim().toLowerCase();if(t==='altro'||t==='see more'||t==='mostra altro'||t==='…altro'){try{b.click();}catch(e){}}});" +
        "var m=function(p){var e=document.querySelector('meta[property=\"'+p+'\"]');return e?e.content:'';};" +
        "var sel=['[data-ad-preview=\"message\"]','[data-ad-comet-preview=\"message\"]','.story_body_container','[data-gt] p','div[dir=auto]'];" +
        "var best='';sel.forEach(function(s){document.querySelectorAll(s).forEach(function(e){var t=(e.innerText||'').trim();if(t.length>best.length&&t.length<12000)best=t;});});" +
        "var o={caption:best,og:m('og:description'),title:m('og:title'),image:m('og:image'),url:location.href," +
        "login:!!document.querySelector('input[name=\"email\"]')&&!!document.querySelector('input[name=\"pass\"]')};" +
        "return btoa(unescape(encodeURIComponent(JSON.stringify(o))));}catch(e){return '';}})()";

    // Player/post incorporabile di Facebook: è pubblico (non serve l'accesso) e con show_text mostra il testo del post.
    private const string PluginScript =
        "(function(){try{" +
        "document.querySelectorAll('div[role=button],span[role=button]').forEach(function(b){var t=(b.innerText||'').trim().toLowerCase();if(t==='altro'||t==='see more'||t==='mostra altro'||t==='…altro'||t==='... altro'){try{b.click();}catch(e){}}});" +
        "var m=function(p){var e=document.querySelector('meta[property=\"'+p+'\"]');return e?e.content:'';};" +
        "var best='';document.querySelectorAll('[data-testid=post_message],.userContent,p,div[dir=auto]').forEach(function(e){var t=(e.innerText||'').trim();if(t.length>best.length&&t.length<12000)best=t;});" +
        "var all=(document.body&&document.body.innerText||'').trim();" +
        "var o={caption:best.length>80?best:all,og:m('og:description'),title:m('og:title'),image:m('og:image'),url:location.href};" +
        "return btoa(unescape(encodeURIComponent(JSON.stringify(o))));}catch(e){return '';}})()";

    public Task<SocialPostData?> ReadAsync(SharedLink link, CancellationToken ct)
    {
        if (_host is null) return Task.FromResult<SocialPostData?>(null);
        if (link.Source == Core.Models.RecipeSource.Facebook)
            return MainThread.InvokeOnMainThreadAsync(() => ReadFacebookAsync(link, ct));
        if (link.InstagramShortcode is null) return Task.FromResult<SocialPostData?>(null);
        return MainThread.InvokeOnMainThreadAsync(() => ReadOnMainThreadAsync(link, ct));
    }

    private async Task<SocialPostData?> ReadFacebookAsync(SharedLink link, CancellationToken ct)
    {
        var host = _host!;
        var node = await LoadAndEvaluateAsync(host, link.Url.ToString(), FacebookScript,
            n => (n?["caption"]?.ToString()?.Length ?? 0) > 80, ct);

        var caption = NullIfEmpty(node?["caption"]?.ToString());
        var og = NullIfEmpty(node?["og"]?.ToString());
        // Il testo dalla pagina è più completo; la descrizione og: è spesso tagliata ma è un buon ripiego.
        if (caption is null || (og is not null && og.Length > caption.Length)) caption = og;
        var title = NullIfEmpty(node?["title"]?.ToString());
        var image = NullIfEmpty(node?["image"]?.ToString());
        var finalUrl = NullIfEmpty(node?["url"]?.ToString());
        if (finalUrl is not null && (finalUrl.Contains("/login") || finalUrl.Contains("checkpoint"))) finalUrl = null;

        // Link "condividi" (facebook.com/share/v/…), reel o pagina che chiede l'accesso: provo il player
        // incorporabile di Facebook, che è pubblico e mostra il testo del post.
        if ((caption?.Length ?? 0) < 120)
        {
            var target = finalUrl ?? link.Url.ToString();
            var plugin = SourceDetector.IsFacebookVideo(target) || SourceDetector.IsFacebookVideo(link.Url.ToString())
                ? $"https://www.facebook.com/plugins/video.php?href={Uri.EscapeDataString(target)}&show_text=true&width=500"
                : $"https://www.facebook.com/plugins/post.php?href={Uri.EscapeDataString(target)}&show_text=true&width=500";
            var embedded = await LoadAndEvaluateAsync(host, plugin, PluginScript,
                n => (n?["caption"]?.ToString()?.Length ?? 0) > 120, ct);
            var text = CleanPluginText(embedded?["caption"]?.ToString());
            if (text is not null && text.Length > (caption?.Length ?? 0)) caption = text;
            image ??= NullIfEmpty(embedded?["image"]?.ToString());
        }

        if (caption is null && image is null && title is null) return null;
        return new SocialPostData(caption, title, image, finalUrl);
    }

    private async Task<SocialPostData?> ReadOnMainThreadAsync(SharedLink link, CancellationToken ct)
    {
        var host = _host!;
        string? author = null, image = null;

        // 1) Pagina di embed con didascalia.
        var embedUrl = SourceDetector.InstagramEmbedUrl(link.InstagramKind ?? "p", link.InstagramShortcode!, captioned: true);
        var embed = await LoadAndEvaluateAsync(host, embedUrl, EmbedScript, n => !string.IsNullOrWhiteSpace(n?["caption"]?.ToString()), ct);
        if (embed is not null)
        {
            author = NullIfEmpty(embed["user"]?.ToString());
            image = NullIfEmpty(embed["image"]?.ToString());
            var caption = CleanEmbedCaption(embed["caption"]?.ToString(), author);
            if (!string.IsNullOrWhiteSpace(caption)) return new SocialPostData(caption, author, image);
        }

        // 2) Pagina del post (serve aver fatto l'accesso a Instagram nel WebView).
        var post = await LoadAndEvaluateAsync(host, link.Url.ToString(), PostScript,
            n => !string.IsNullOrWhiteSpace(n?["caption"]?.ToString()) || !string.IsNullOrWhiteSpace(n?["og"]?.ToString()), ct);
        if (post is not null)
        {
            image ??= NullIfEmpty(post["image"]?.ToString());
            author ??= AuthorFromOgTitle(post["title"]?.ToString());
            var caption = NullIfEmpty(post["caption"]?.ToString()) ?? CaptionFromOgDescription(post["og"]?.ToString());
            if (!string.IsNullOrWhiteSpace(caption)) return new SocialPostData(caption, author, image);
        }

        return author is null && image is null ? null : new SocialPostData(null, author, image);
    }

    /// <summary>Toglie dal testo del player di Facebook le scritte dell'interfaccia (Mi piace, Guarda su Facebook…).</summary>
    private static string? CleanPluginText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Pagina d'errore del player (video privato, non incorporabile o rimosso): non è il testo della ricetta.
        string[] errors = ["video non disponibile", "video unavailable", "contenuto non è disponibile", "content isn't available",
            "non abbia il permesso", "don't have permission", "questo video non esista", "this video may no longer exist"];
        if (text.Length < 400 && errors.Any(e => text.Contains(e, StringComparison.OrdinalIgnoreCase))) return null;
        string[] junk = ["facebook", "guarda su facebook", "watch on facebook", "mi piace", "like", "commenta", "comment", "condividi", "share",
            "segui", "follow", "altro", "see more", "accedi", "log in", "crea nuovo account", "visualizzazioni", "views"];
        var lines = text.Split('\n').Select(l => l.Trim())
            .Where(l => l.Length > 0 && !junk.Contains(l.ToLowerInvariant()))
            .Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l, @"^[\d.,]+\s*(k|mila|mln)?\s*(mi piace|commenti|condivisioni|visualizzazioni|views|likes|comments|shares)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .ToList();
        var clean = string.Join("\n", lines).Trim();
        return clean.Length == 0 ? null : clean;
    }

    private static async Task<JsonNode?> LoadAndEvaluateAsync(WebView host, string url, string script,
        Func<JsonNode?, bool> isComplete, CancellationToken ct)
    {
        var loaded = new TaskCompletionSource<bool>();
        void OnNavigated(object? s, WebNavigatedEventArgs e) => loaded.TrySetResult(e.Result == WebNavigationResult.Success);

        host.Navigated += OnNavigated;
        try
        {
            host.Source = new UrlWebViewSource { Url = url };
            await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(20), ct));
        }
        finally
        {
            host.Navigated -= OnNavigated;
        }

        // La pagina costruisce il contenuto via JavaScript: riprovo per qualche secondo.
        JsonNode? last = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(attempt == 0 ? 800 : 1000), ct);
            try
            {
                var raw = await host.EvaluateJavaScriptAsync(script);
                last = Decode(raw) ?? last;
                if (isComplete(last)) return last;
            }
            catch (Exception)
            {
                // Pagina non ancora pronta.
            }
        }
        return last;
    }

    private static JsonNode? Decode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var b64 = raw.Trim().Trim('"').Replace("\\n", "").Replace("\\/", "/");
        if (b64.Length == 0 || b64 == "null") return null;
        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            return JsonNode.Parse(json);
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static string? CleanEmbedCaption(string? caption, string? author)
    {
        if (string.IsNullOrWhiteSpace(caption)) return null;
        var lines = caption.Replace("\r", "").Split('\n').ToList();

        // La didascalia dell'embed inizia con il nome utente.
        if (lines.Count > 0 && author is not null && lines[0].Trim().StartsWith(author, StringComparison.OrdinalIgnoreCase))
        {
            var rest = lines[0].Trim()[author.Length..].Trim();
            if (rest.Length == 0) lines.RemoveAt(0); else lines[0] = rest;
        }

        // E finisce con "Visualizza tutti i 123 commenti" / "View all 123 comments".
        lines = lines.Where(l => !CommentsLinkRegex().IsMatch(l.Trim())).ToList();
        var text = string.Join("\n", lines).Trim();
        return text.Length == 0 ? null : text;
    }

    internal static string? CaptionFromOgDescription(string? og)
    {
        // Formato: '1.234 likes, 56 comments - utente on 3 dicembre 2026: "testo della didascalia"'
        if (string.IsNullOrWhiteSpace(og)) return null;
        var start = og.IndexOf(": \"", StringComparison.Ordinal);
        if (start < 0) start = og.IndexOf(": “", StringComparison.Ordinal);
        if (start < 0) return null;
        var text = og[(start + 3)..].TrimEnd();
        if (text.EndsWith('"') || text.EndsWith('”')) text = text[..^1];
        return text.Trim();
    }

    private static string? AuthorFromOgTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var m = OgTitleAuthorRegex().Match(title);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex(@"^(view all|visualizza (tutti|tutte|i)|vedi tutti|altri) .*comment", RegexOptions.IgnoreCase)]
    private static partial Regex CommentsLinkRegex();

    [GeneratedRegex(@"\(@([A-Za-z0-9_.]+)\)")]
    private static partial Regex OgTitleAuthorRegex();
}
