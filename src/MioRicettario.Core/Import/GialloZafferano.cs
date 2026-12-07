using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace MioRicettario.Core.Import;

/// <summary>Particolarità delle pagine di ricette.giallozafferano.it.</summary>
public static partial class GialloZafferano
{
    /// <summary>
    /// Nei passaggi di Giallo Zafferano compaiono i numeri delle foto passo passo
    /// ("tagliatelo a fette 1 e poi a striscioline 2 3 ."). Li tolgo seguendo la numerazione
    /// progressiva, così "circa 10 minuti" resta intatto.
    /// </summary>
    public static List<string> RemovePhotoReferences(IReadOnlyList<string> steps)
    {
        var expected = 1;
        var result = new List<string>(steps.Count);

        foreach (var step in steps)
        {
            var text = NumberTokenRegex().Replace(step, m =>
            {
                if (int.TryParse(m.Groups[1].Value, out var n) && n == expected)
                {
                    expected++;
                    return "";
                }
                return m.Value;
            });

            text = SpaceBeforePunctuationRegex().Replace(text, "$1");
            text = MultiSpaceRegex().Replace(text, " ").Trim();
            result.Add(text);
        }
        return result;
    }

    // Numero "isolato": preceduto da spazio, seguito da spazio/punteggiatura/fine.
    [GeneratedRegex(@"(?<=\s)(\d{1,2})(?=\s*(?:[.,;:]|\s|$))")]
    private static partial Regex NumberTokenRegex();

    [GeneratedRegex(@"\s+([.,;:])")]
    private static partial Regex SpaceBeforePunctuationRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();

    /// <summary>
    /// Nelle ricette con più preparazioni la pagina divide gli ingredienti in gruppi
    /// ("Per la crema di grano", "Per guarnire"), mentre i dati strutturati li danno tutti insieme.
    /// Restituisce l'elenco con i titoli delle preparazioni, oppure null se c'è un solo gruppo.
    /// </summary>
    public static List<string>? ParseIngredientGroups(HtmlDocument doc)
    {
        var lists = doc.DocumentNode.SelectNodes("//dl[contains(concat(' ', normalize-space(@class), ' '), ' gz-list-ingredients ')]");
        if (lists is null || lists.Count < 2) return null;

        var result = new List<string>();
        foreach (var dl in lists)
        {
            var title = Clean(dl.SelectSingleNode("./dt")?.InnerText);
            var header = HeaderFromTitle(title);
            if (header is not null) result.Add(header);

            foreach (var dd in dl.SelectNodes("./dd") ?? Enumerable.Empty<HtmlNode>())
            {
                var text = Clean(dd.InnerText);
                if (!string.IsNullOrEmpty(text)) result.Add(text);
            }
        }
        return result.Count(Models.RecipeSections.IsHeader) >= 2 ? result : null;
    }

    /// <summary>"Ingredienti per la frolla (per uno stampo…)" → "Per la frolla (per uno stampo…):"; "Ingredienti" → null.</summary>
    internal static string? HeaderFromTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var t = IngredientiPrefixRegex().Replace(title.Trim(), "").Trim().TrimEnd(':');
        if (t.Length == 0) return null;
        return char.ToUpper(t[0]) + t[1..] + ":";
    }

    [GeneratedRegex(@"^ingredienti\b\s*", RegexOptions.IgnoreCase)]
    private static partial Regex IngredientiPrefixRegex();

    private static string? Clean(string? s) =>
        s is null ? null : Regex.Replace(System.Net.WebUtility.HtmlDecode(s), @"\s+", " ").Trim();

    /// <summary>
    /// Il video di Giallo Zafferano è caricato da uno script esterno (ptp.stbm.it).
    /// Restituisce l'URL dello script, se nella pagina c'è un video.
    /// </summary>
    public static Uri? FindVideoScriptUrl(HtmlDocument doc)
    {
        var preload = doc.DocumentNode.SelectNodes("//link[@rel='preload'][@as='script']")
            ?.Select(n => n.GetAttributeValue("href", ""))
            .FirstOrDefault(h => h.Contains("stbm.it/v/", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(preload) && Uri.TryCreate(preload, UriKind.Absolute, out var u)) return u;

        var videoId = doc.DocumentNode.SelectSingleNode("//*[@data-videoid]")?.GetAttributeValue("data-videoid", "");
        return string.IsNullOrEmpty(videoId) ? null : new Uri($"https://ptp.stbm.it/v/{videoId}gzfg");
    }

    /// <summary>Estrae dallo script del player l'URL HLS (preferito) o l'MP4.</summary>
    public static string? ExtractVideoUrlFromPlayerScript(string script)
    {
        string? hls = null, mp4 = null;
        foreach (Match m in JsonUrlRegex().Matches(script))
        {
            var key = m.Groups[1].Value;
            string value;
            try { value = JsonSerializer.Deserialize<string>("\"" + m.Groups[2].Value + "\"") ?? ""; }
            catch (JsonException) { continue; }

            if (!value.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            if (key == "url_m3u8") hls ??= value;
            else if (key.StartsWith("url_mp4")) mp4 ??= value;
        }
        return hls ?? mp4;
    }

    [GeneratedRegex(@"""(url_m3u8|url_mp4_alexa|url_mp4)""\s*:\s*""((?:[^""\\]|\\.)*)""")]
    private static partial Regex JsonUrlRegex();
}
