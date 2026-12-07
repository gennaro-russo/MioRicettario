using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Import;

public enum WhatsAppItemKind
{
    /// <summary>Messaggio con un link (Instagram, Giallo Zafferano, YouTube, siti di ricette).</summary>
    Link,
    /// <summary>Messaggio che contiene il testo di una ricetta.</summary>
    Testo,
}

public sealed record WhatsAppMessage(DateTime? Date, string Sender, string Text);

public sealed record WhatsAppItem(WhatsAppItemKind Kind, DateTime? Date, string Sender, string Text, SharedLink? Link)
{
    public string Preview
    {
        get
        {
            if (Kind == WhatsAppItemKind.Link && Link is not null)
                return Link.Url.Host.Replace("www.", "") + Link.Url.AbsolutePath;
            var first = Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            first = TextUtils.RemoveEmoji(first);
            return first.Length > 70 ? first[..70] + "…" : first;
        }
    }
}

/// <summary>
/// Legge l'esportazione di una chat WhatsApp ("Esporta chat → Senza media"): file .txt oppure .zip
/// con dentro "_chat.txt". Funziona con il formato Android ("07/12/26, 18:19 - Nome: testo")
/// e con quello iPhone ("[07/12/26, 18:19:05] Nome: testo").
/// </summary>
public static partial class WhatsAppChatParser
{
    // Android: 07/12/26, 18:19 - Nome: testo     (anche "7/12/2026, 18:19" e "07/12/26 18:19")
    [GeneratedRegex(@"^‎?(?<d>\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}),?\s+(?<t>\d{1,2}[:.]\d{2}(?:[:.]\d{2})?)(?:\s?[APap]\.?[Mm]\.?)?\s+-\s+(?<rest>.*)$")]
    private static partial Regex AndroidLine();

    // iPhone: [07/12/26, 18:19:05] Nome: testo
    [GeneratedRegex(@"^‎?\[(?<d>\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}),?\s+(?<t>\d{1,2}[:.]\d{2}(?:[:.]\d{2})?)(?:\s?[APap]\.?[Mm]\.?)?\]\s+(?<rest>.*)$")]
    private static partial Regex IosLine();

    private static readonly string[] SystemMarkers =
    [
        "<Media omessi>", "<Media omitted>", "<Allegato omesso>", "immagine omessa", "video omesso", "image omitted",
        "video omitted", "Questo messaggio è stato eliminato", "This message was deleted", "Hai eliminato questo messaggio",
        "I messaggi e le chiamate sono crittografati", "Messages and calls are end-to-end encrypted",
        "<Questo messaggio è stato modificato>", "<This message was edited>", "sticker omesso", "sticker omitted",
        "GIF omessa", "GIF omitted", "audio omesso", "audio omitted", "documento omesso", "document omitted",
    ];

    /// <summary>Legge il contenuto del file esportato (.txt o .zip).</summary>
    public static string ReadExport(Stream stream, string? fileName)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();

        var isZip = bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K';
        if (!isZip) return DecodeText(bytes);

        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entry = zip.Entries
            .Where(e => e.FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Name.Contains("chat", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(e => e.Length)
            .FirstOrDefault() ?? throw new InvalidDataException("Nello zip non c'è il file di testo della chat.");
        using var es = entry.Open();
        using var outMs = new MemoryStream();
        es.CopyTo(outMs);
        return DecodeText(outMs.ToArray());
    }

    private static string DecodeText(byte[] bytes) => new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');

    public static List<WhatsAppMessage> ParseMessages(string text)
    {
        var messages = new List<WhatsAppMessage>();
        DateTime? date = null;
        string sender = "";
        var body = new StringBuilder();
        var hasCurrent = false;

        void Flush()
        {
            if (!hasCurrent) return;
            var t = body.ToString().Trim();
            if (t.Length > 0) messages.Add(new WhatsAppMessage(date, sender, t));
            body.Clear();
            hasCurrent = false;
        }

        foreach (var rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.TrimEnd();
            var m = AndroidLine().Match(line);
            if (!m.Success) m = IosLine().Match(line);

            if (m.Success)
            {
                Flush();
                date = ParseDate(m.Groups["d"].Value, m.Groups["t"].Value);
                var rest = m.Groups["rest"].Value;
                var colon = rest.IndexOf(": ", StringComparison.Ordinal);
                if (colon < 0)
                {
                    // Messaggio di sistema ("Mario ha aggiunto Luca"): lo salto.
                    continue;
                }
                sender = rest[..colon].Trim('‎', ' ');
                body.Append(rest[(colon + 2)..]);
                hasCurrent = true;
            }
            else if (hasCurrent)
            {
                body.Append('\n').Append(line);
            }
        }
        Flush();
        return messages;
    }

    /// <summary>Trova nella chat i messaggi utili: link a ricette e testi di ricette. Toglie i doppioni.</summary>
    public static List<WhatsAppItem> FindRecipes(string text)
    {
        var items = new List<WhatsAppItem>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var msg in ParseMessages(text))
        {
            var clean = string.Join("\n", msg.Text.Split('\n').Where(l => !SystemMarkers.Any(s => l.Contains(s, StringComparison.OrdinalIgnoreCase))));
            clean = clean.Replace("‎", "").Trim();
            if (clean.Length == 0) continue;

            var urls = UrlRegex().Matches(clean).Select(m => m.Value.TrimEnd('.', ',', ';', ')', ']')).ToList();
            var textWithoutUrls = UrlRegex().Replace(clean, "").Trim();

            // Un messaggio lungo che è una ricetta vale come testo anche se contiene un link.
            if (LooksLikeRecipeText(textWithoutUrls))
            {
                var link = urls.Select(u => SourceDetector.Detect(u)).FirstOrDefault(l => l is not null);
                items.Add(new WhatsAppItem(WhatsAppItemKind.Testo, msg.Date, msg.Sender, clean, link));
                if (link is not null) seenUrls.Add(Key(link));
                continue;
            }

            foreach (var url in urls)
            {
                var link = SourceDetector.Detect(url);
                if (link is null || !IsRecipeCandidate(link)) continue;
                if (!seenUrls.Add(Key(link))) continue;
                items.Add(new WhatsAppItem(WhatsAppItemKind.Link, msg.Date, msg.Sender, clean, link));
            }
        }
        return items;
    }

    private static string Key(SharedLink link) => SourceDetector.Key(link);

    private static readonly string[] NonRecipeHosts =
    [
        "maps.google", "goo.gl/maps", "maps.app.goo.gl", "wa.me", "chat.whatsapp.com", "amazon.", "amzn.",
        "zoom.us", "meet.google", "teams.microsoft", "docs.google", "drive.google", "spotify.", "booking.",
        "facebook.com/events", "paypal.", "bit.ly/m", "t.me",
    ];

    private static bool IsRecipeCandidate(SharedLink link)
    {
        if (link.Source is RecipeSource.Instagram or RecipeSource.Facebook or RecipeSource.GialloZafferano or RecipeSource.YouTube) return true;
        var url = link.Url.ToString();
        return !NonRecipeHosts.Any(h => url.Contains(h, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool LooksLikeRecipeText(string text)
    {
        if (text.Length < 80) return false;
        var lower = text.ToLowerInvariant();
        var hasHeader = lower.Contains("ingredienti") || lower.Contains("procedimento") || lower.Contains("preparazione");
        var ingredientLines = text.Split('\n').Count(RecipeTextParser.LooksLikeIngredient);
        return (hasHeader && ingredientLines >= 2) || ingredientLines >= 4;
    }

    private static DateTime? ParseDate(string d, string t)
    {
        var parts = d.Split('/', '.', '-');
        if (parts.Length != 3) return null;
        if (!int.TryParse(parts[0], out var a) || !int.TryParse(parts[1], out var b) || !int.TryParse(parts[2], out var y)) return null;
        if (y < 100) y += 2000;
        // In Italia è giorno/mese; se il "mese" è > 12 il formato è mese/giorno.
        var (day, month) = b > 12 ? (b, a) : (a, b);
        var tp = t.Replace('.', ':').Split(':');
        if (!int.TryParse(tp[0], out var h) || !int.TryParse(tp[1], out var min)) return null;
        try { return new DateTime(y, month, day, h % 24, min, 0, DateTimeKind.Local); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();
}
