using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using HtmlAgilityPack;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Import;

/// <summary>
/// Legge i dati strutturati schema.org/Recipe (JSON-LD) presenti in quasi tutti i siti di ricette,
/// Giallo Zafferano compreso.
/// </summary>
public sealed record JsonLdResult(Recipe Recipe, List<string> SuitableForDiet);

public static partial class JsonLdRecipeParser
{
    public static Recipe? Parse(string html, Uri? pageUrl = null)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        return Parse(doc, pageUrl);
    }

    public static Recipe? Parse(HtmlDocument doc, Uri? pageUrl = null) => ParseDetailed(doc, pageUrl)?.Recipe;

    /// <summary>Come <see cref="Parse(HtmlDocument, Uri?)"/>, più le diete dichiarate dal sito (suitableForDiet).</summary>
    public static JsonLdResult? ParseDetailed(HtmlDocument doc, Uri? pageUrl = null)
    {
        var scripts = doc.DocumentNode.SelectNodes("//script[@type='application/ld+json']");
        if (scripts is null) return null;

        foreach (var script in scripts)
        {
            var json = script.InnerText;
            if (string.IsNullOrWhiteSpace(json)) continue;

            JsonDocument? parsed = TryParse(json) ?? TryParse(SanitizeJson(json));
            if (parsed is null) continue;

            using (parsed)
            {
                var recipeNode = FindRecipe(parsed.RootElement);
                if (recipeNode is { } node)
                {
                    var diets = node.TryGetProperty("suitableForDiet", out var d)
                        ? EnumerateStrings(d).Select(x => x.Split('/').Last()).ToList()
                        : [];
                    return new JsonLdResult(MapRecipe(node, pageUrl), diets);
                }
            }
        }
        return null;
    }

    private static JsonDocument? TryParse(string json)
    {
        try { return JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { return null; }
    }

    // Alcuni siti mettono a capo e tabulazioni non escapati dentro le stringhe JSON.
    private static string SanitizeJson(string json) =>
        ControlCharRegex().Replace(json.Trim(), " ");

    [GeneratedRegex(@"[\u0000-\u001F]")]
    private static partial Regex ControlCharRegex();

    private static JsonElement? FindRecipe(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray())
                    if (FindRecipe(item) is { } found) return found;
                break;

            case JsonValueKind.Object:
                if (IsType(el, "Recipe")) return el;
                if (el.TryGetProperty("@graph", out var graph) && FindRecipe(graph) is { } g) return g;
                if (el.TryGetProperty("mainEntity", out var main) && FindRecipe(main) is { } m) return m;
                break;
        }
        return null;
    }

    private static bool IsType(JsonElement el, string type)
    {
        if (!el.TryGetProperty("@type", out var t)) return false;
        return t.ValueKind switch
        {
            JsonValueKind.String => string.Equals(t.GetString(), type, StringComparison.OrdinalIgnoreCase),
            JsonValueKind.Array => t.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String &&
                                                              string.Equals(x.GetString(), type, StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
    }

    private static Recipe MapRecipe(JsonElement r, Uri? pageUrl)
    {
        var recipe = new Recipe
        {
            Title = Clean(GetString(r, "name")) ?? "",
            Description = Clean(GetString(r, "description")),
            SourceUrl = pageUrl?.ToString(),
            Source = RecipeSource.Web,
            Author = GetAuthor(r),
            ImageUrl = GetImage(r),
            Servings = ParseServings(r),
            PrepMinutes = ParseDuration(GetString(r, "prepTime")),
            CookMinutes = ParseDuration(GetString(r, "cookTime")),
            Category = Clean(GetFirstString(r, "recipeCategory"))?.Split(',')[0].Trim(),
        };

        if (recipe.PrepMinutes is null && recipe.CookMinutes is null)
            recipe.PrepMinutes = ParseDuration(GetString(r, "totalTime"));

        if (r.TryGetProperty("recipeIngredient", out var ing) || r.TryGetProperty("ingredients", out ing))
            recipe.Ingredients = EnumerateStrings(ing).Select(Clean).OfType<string>().Where(s => s.Length > 0).ToList();

        if (r.TryGetProperty("recipeInstructions", out var instr))
            recipe.Steps = ParseInstructions(instr).Select(Clean).OfType<string>().Where(s => s.Length > 0).ToList();

        if (r.TryGetProperty("keywords", out var kw))
        {
            var keywords = kw.ValueKind == JsonValueKind.Array
                ? EnumerateStrings(kw)
                : (kw.GetString() ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            recipe.Tags = keywords.Select(k => k.Trim())
                .Where(k => k.Length > 0 && !GenericKeywords.Contains(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();
        }

        if (r.TryGetProperty("video", out var video))
            ApplyVideo(recipe, video);

        return recipe;
    }

    private static readonly HashSet<string> GenericKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ricette", "ricetta", "cucina", "cucinare", "recipe", "recipes",
    };

    private static void ApplyVideo(Recipe recipe, JsonElement video)
    {
        if (video.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in video.EnumerateArray()) { ApplyVideo(recipe, v); if (recipe.HasVideo) return; }
            return;
        }
        if (video.ValueKind != JsonValueKind.Object) return;

        var content = GetString(video, "contentUrl");
        var embed = GetString(video, "embedUrl");

        if (!string.IsNullOrWhiteSpace(content) && VideoUrlLooksDirect(content))
            recipe.VideoUrl = content;
        else if (SourceDetector.TryGetYouTubeId(embed ?? content) is { } yt)
            recipe.VideoEmbedUrl = SourceDetector.YouTubeEmbedUrl(yt);
        else if (!string.IsNullOrWhiteSpace(embed))
            recipe.VideoEmbedUrl = embed;
        else if (!string.IsNullOrWhiteSpace(content))
            recipe.VideoUrl = content;
    }

    internal static bool VideoUrlLooksDirect(string url) =>
        url.Contains(".mp4", StringComparison.OrdinalIgnoreCase) ||
        url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
        url.Contains(".webm", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> ParseInstructions(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                // Un unico blocco di testo: lo spezzo in paragrafi.
                foreach (var part in SplitBlock(el.GetString() ?? "")) yield return part;
                break;

            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray())
                {
                    // In un elenco ogni stringa è già un passaggio: non la spezzo.
                    if (item.ValueKind == JsonValueKind.String) { yield return HtmlToText(item.GetString() ?? ""); continue; }
                    foreach (var s in ParseInstructions(item)) yield return s;
                }
                break;

            case JsonValueKind.Object:
                if (IsType(el, "HowToSection"))
                {
                    var name = Clean(GetString(el, "name"));
                    if (!string.IsNullOrEmpty(name)) yield return name.TrimEnd(':') + ":";
                    if (el.TryGetProperty("itemListElement", out var items))
                        foreach (var s in ParseInstructions(items)) yield return s;
                }
                else
                {
                    var text = GetString(el, "text") ?? GetString(el, "name");
                    if (!string.IsNullOrWhiteSpace(text)) yield return text;
                }
                break;
        }
    }

    private static IEnumerable<string> SplitBlock(string text)
    {
        var plain = HtmlToText(text);
        var parts = plain.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts : TextUtils.SplitIntoSentenceGroups(plain);
    }

    private static int? ParseServings(JsonElement r)
    {
        if (!r.TryGetProperty("recipeYield", out var y)) return null;
        var candidates = y.ValueKind == JsonValueKind.Array ? y.EnumerateArray().ToList() : [y];
        foreach (var c in candidates)
        {
            if (c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) && n > 0) return n;
            if (c.ValueKind == JsonValueKind.String)
            {
                var m = FirstIntRegex().Match(c.GetString() ?? "");
                if (m.Success && int.TryParse(m.Value, out var v) && v > 0) return v;
            }
        }
        return null;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex FirstIntRegex();

    internal static int? ParseDuration(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return null;
        try
        {
            var ts = XmlConvert.ToTimeSpan(iso.Trim());
            var minutes = (int)Math.Round(ts.TotalMinutes);
            return minutes > 0 ? minutes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? GetAuthor(JsonElement r)
    {
        if (!r.TryGetProperty("author", out var a)) return null;
        if (a.ValueKind == JsonValueKind.Array) a = a.EnumerateArray().FirstOrDefault();
        return a.ValueKind switch
        {
            JsonValueKind.String => Clean(a.GetString()),
            JsonValueKind.Object => Clean(GetString(a, "name")),
            _ => null,
        };
    }

    private static string? GetImage(JsonElement r)
    {
        if (!r.TryGetProperty("image", out var img)) return null;
        return ImageFrom(img);

        static string? ImageFrom(JsonElement i) => i.ValueKind switch
        {
            JsonValueKind.String => i.GetString(),
            JsonValueKind.Object => GetString(i, "url") ?? GetString(i, "contentUrl"),
            JsonValueKind.Array => i.EnumerateArray().Select(ImageFrom).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)),
            _ => null,
        };
    }

    private static string? GetString(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        };
    }

    private static string? GetFirstString(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return null;
        return v.ValueKind == JsonValueKind.Array ? EnumerateStrings(v).FirstOrDefault() : v.GetString();
    }

    private static IEnumerable<string> EnumerateStrings(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String) { yield return el.GetString() ?? ""; yield break; }
        if (el.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in el.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String) yield return item.GetString() ?? "";
    }

    internal static string? Clean(string? s)
    {
        if (s is null) return null;
        var text = HtmlToText(s);
        return MultiSpaceRegex().Replace(text, " ").Trim();
    }

    internal static string HtmlToText(string s)
    {
        if (s.Contains('<'))
        {
            s = BreakTagRegex().Replace(s, "\n");
            s = TagRegex().Replace(s, "");
        }
        // Alcuni siti codificano due volte le entità (&amp;rsquo;).
        return WebUtility.HtmlDecode(WebUtility.HtmlDecode(s)).Replace(' ', ' ');
    }

    [GeneratedRegex(@"<\s*(br|/p|/li|/div)\s*/?\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex MultiSpaceRegex();
}
