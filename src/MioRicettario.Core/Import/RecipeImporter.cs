using System.Net;
using System.Text.Json.Nodes;
using HtmlAgilityPack;
using MioRicettario.Core.Ai;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Import;

/// <summary>Testo e dati di un post social. FinalUrl è l'indirizzo vero dopo i redirect dei link brevi.</summary>
public sealed record SocialPostData(string? Caption, string? Author, string? ImageUrl, string? FinalUrl = null);

/// <summary>
/// Legge il testo di un post Instagram o Facebook. Su Android è implementato con un WebView, che usa
/// la sessione dell'utente (Instagram e Facebook non offrono un'API pubblica per questo).
/// </summary>
public interface ISocialPostReader
{
    Task<SocialPostData?> ReadAsync(SharedLink link, CancellationToken ct);
}

/// <summary>Coordina l'importazione: riconosce la fonte, scarica, estrae, usa l'AI se configurata.</summary>
public sealed class RecipeImporter(HttpClient http, IAiRecipeExtractor ai, ISocialPostReader? socialReader = null,
    Func<TaxonomyLists>? taxonomy = null)
{
    private TaxonomyLists Lists => taxonomy?.Invoke() ?? TaxonomyLists.Default;

    public const string BrowserUserAgent =
        "Mozilla/5.0 (Linux; Android 14; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36";

    public async Task<ImportResult> ImportAsync(string sharedText, AiSettings aiSettings, CancellationToken ct = default)
    {
        var link = SourceDetector.Detect(sharedText)
                   ?? throw new RecipeImportException("Nel testo condiviso non c'è un link.");

        return link.Source switch
        {
            RecipeSource.Instagram => await ImportInstagramAsync(link, aiSettings, ct),
            RecipeSource.Facebook => await ImportFacebookAsync(link, aiSettings, ct),
            RecipeSource.YouTube => await ImportYouTubeAsync(link, ct),
            _ => await ImportWebAsync(link, aiSettings, ct),
        };
    }

    /// <summary>
    /// Ricava la ricetta da un testo (didascalia incollata a mano o letta dal post) e la unisce
    /// a una bozza esistente (titolo, video, foto).
    /// </summary>
    public async Task<ImportResult> ImportFromTextAsync(string text, Recipe? draft, AiSettings aiSettings,
        bool forceAi = false, CancellationToken ct = default)
    {
        var recipe = draft?.Clone() ?? new Recipe { Source = RecipeSource.Manuale };
        recipe.SourceText = text;
        var result = new ImportResult { Recipe = recipe, RawText = text, Method = ImportMethod.Regole };

        var parsed = RecipeTextParser.Parse(text);
        var rulesComplete = parsed.Ingredients.Count > 0 && parsed.Steps.Count > 0;

        var useAi = aiSettings.IsUsable &&
                    (forceAi || aiSettings.Mode == AiMode.Sempre || (aiSettings.Mode == AiMode.SeServe && !rulesComplete));
        if (forceAi && !aiSettings.IsUsable)
            result.Warnings.Add("AI non configurata: imposta provider e chiave nelle Impostazioni.");

        if (useAi)
        {
            try
            {
                var aiParsed = await ai.ExtractAsync(text, aiSettings, Lists, ct);
                if (aiParsed.Ingredients.Count > 0 || aiParsed.Steps.Count > 0)
                {
                    parsed = aiParsed;
                    result.Method = ImportMethod.IntelligenzaArtificiale;
                    recipe.AiReviewedAtUtc = DateTime.UtcNow; // già letta dall'AI: non serve rivederla

                }
                else
                {
                    result.Warnings.Add("L'AI non ha trovato una ricetta nel testo.");
                }
            }
            catch (Exception ex) when (ex is AiException or HttpRequestException or TaskCanceledException)
            {
                result.Warnings.Add("AI non disponibile, uso le regole semplici. " + ex.Message);
            }
        }

        Apply(recipe, parsed);
        ApplyTaxonomy(recipe, parsed);

        if (recipe.Ingredients.Count == 0)
            result.Warnings.Add("Non ho trovato gli ingredienti: controllali e aggiungili a mano.");
        if (recipe.Steps.Count == 0)
            result.Warnings.Add("Non ho trovato il procedimento: forse è solo nel video.");

        return result;
    }

    /// <summary>Portata, tipologia ed etichette: quelle dell'AI se valide, altrimenti riconosciute dalle regole.</summary>
    private void ApplyTaxonomy(Recipe recipe, ParsedRecipeText parsed)
    {
        var lists = Lists;
        if (parsed.Course is { } c && lists.Courses.Contains(c)) recipe.Category = c;
        if (parsed.Diet is { } d && lists.Diets.Contains(d)) recipe.Diet = d;
        if (parsed.Tags is { Count: > 0 } tags)
            recipe.Tags = recipe.Tags.Concat(tags.Where(t => lists.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Taxonomy.Apply(recipe, lists);
    }

    private static void Apply(Recipe recipe, ParsedRecipeText parsed)
    {
        if (string.IsNullOrWhiteSpace(recipe.Title) && !string.IsNullOrWhiteSpace(parsed.Title))
            recipe.Title = parsed.Title!;
        if (string.IsNullOrWhiteSpace(recipe.Description) && !string.IsNullOrWhiteSpace(parsed.Description))
            recipe.Description = parsed.Description;
        recipe.Servings ??= parsed.Servings;
        recipe.Ingredients = parsed.Ingredients;
        recipe.Steps = parsed.Steps;
        if (!string.IsNullOrWhiteSpace(parsed.Notes))
            recipe.Notes = string.IsNullOrWhiteSpace(recipe.Notes) ? parsed.Notes : recipe.Notes + "\n" + parsed.Notes;
    }

    // ---------- Siti web (Giallo Zafferano e altri) ----------

    private async Task<ImportResult> ImportWebAsync(SharedLink link, AiSettings aiSettings, CancellationToken ct)
    {
        var html = await GetStringAsync(link.Url, ct);
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var detailed = JsonLdRecipeParser.ParseDetailed(doc, link.Url);
        if (detailed is not null)
        {
            var recipe = detailed.Recipe;
            recipe.Source = link.Source;
            recipe.SourceUrl = link.Url.ToString();
            var result = new ImportResult { Recipe = recipe, Method = ImportMethod.DatiStrutturati };

            if (link.Source == RecipeSource.GialloZafferano)
                await ApplyGialloZafferanoAsync(recipe, doc, result, ct);
            else if (!recipe.HasVideo)
                ApplyEmbeddedVideo(recipe, doc);

            recipe.ImageUrl ??= Meta(doc, "og:image");
            if (string.IsNullOrWhiteSpace(recipe.Title)) recipe.Title = Meta(doc, "og:title") ?? "Ricetta";
            if (recipe.Ingredients.Count == 0) result.Warnings.Add("La pagina non riporta gli ingredienti in modo strutturato.");
            Taxonomy.Apply(recipe, Lists, detailed.SuitableForDiet);
            return result;
        }

        // Nessun dato strutturato: uso il testo visibile della pagina.
        var draft = new Recipe
        {
            Title = Meta(doc, "og:title") ?? doc.DocumentNode.SelectSingleNode("//title")?.InnerText.Trim() ?? "Ricetta",
            Description = Meta(doc, "og:description"),
            ImageUrl = Meta(doc, "og:image"),
            Source = link.Source,
            SourceUrl = link.Url.ToString(),
        };
        ApplyEmbeddedVideo(draft, doc);

        var text = ExtractMainText(doc);
        var fromText = await ImportFromTextAsync(text, draft, aiSettings, ct: ct);
        fromText.Warnings.Insert(0, "La pagina non ha dati strutturati: ricetta ricavata dal testo, controllala.");
        return fromText;
    }

    private async Task ApplyGialloZafferanoAsync(Recipe recipe, HtmlDocument doc, ImportResult result, CancellationToken ct)
    {
        recipe.Steps = GialloZafferano.RemovePhotoReferences(recipe.Steps);
        if (GialloZafferano.ParseIngredientGroups(doc) is { } grouped) recipe.Ingredients = grouped;
        recipe.Author ??= "GialloZafferano";

        if (recipe.HasVideo) return;
        var scriptUrl = GialloZafferano.FindVideoScriptUrl(doc);
        if (scriptUrl is null) return;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, scriptUrl);
            req.Headers.Referrer = new Uri(recipe.SourceUrl ?? "https://www.giallozafferano.it/");
            req.Headers.UserAgent.ParseAdd(BrowserUserAgent);
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return;
            var script = await resp.Content.ReadAsStringAsync(ct);
            recipe.VideoUrl = GialloZafferano.ExtractVideoUrlFromPlayerScript(script);
        }
        catch (HttpRequestException)
        {
            result.Warnings.Add("Non sono riuscito a recuperare il video della ricetta.");
        }
    }

    private static void ApplyEmbeddedVideo(Recipe recipe, HtmlDocument doc)
    {
        var iframes = doc.DocumentNode.SelectNodes("//iframe[@src]") ?? Enumerable.Empty<HtmlNode>();
        foreach (var src in iframes.Select(i => i.GetAttributeValue("src", "")))
        {
            if (SourceDetector.TryGetYouTubeId(src) is { } yt)
            {
                recipe.VideoEmbedUrl = SourceDetector.YouTubeEmbedUrl(yt);
                return;
            }
        }

        var ogVideo = Meta(doc, "og:video:secure_url") ?? Meta(doc, "og:video");
        if (ogVideo is null) return;
        if (JsonLdRecipeParser.VideoUrlLooksDirect(ogVideo)) recipe.VideoUrl = ogVideo;
        else if (SourceDetector.TryGetYouTubeId(ogVideo) is { } id) recipe.VideoEmbedUrl = SourceDetector.YouTubeEmbedUrl(id);
    }

    private static string ExtractMainText(HtmlDocument doc)
    {
        foreach (var n in doc.DocumentNode.SelectNodes("//script|//style|//nav|//header|//footer|//aside|//form") ?? Enumerable.Empty<HtmlNode>())
            n.Remove();

        var root = doc.DocumentNode.SelectSingleNode("//article") ?? doc.DocumentNode.SelectSingleNode("//main") ?? doc.DocumentNode;
        var lines = root.Descendants()
            .Where(n => n.Name is "p" or "li" or "h1" or "h2" or "h3" or "h4")
            .Select(n => WebUtility.HtmlDecode(n.InnerText).Trim())
            .Where(t => t.Length > 0);
        return string.Join("\n", lines);
    }

    // ---------- Instagram ----------

    private async Task<ImportResult> ImportInstagramAsync(SharedLink link, AiSettings aiSettings, CancellationToken ct)
    {
        var draft = new Recipe
        {
            Source = RecipeSource.Instagram,
            SourceUrl = link.Url.ToString(),
            VideoEmbedUrl = SourceDetector.InstagramEmbedUrl(link.InstagramKind ?? "p", link.InstagramShortcode!),
        };

        SocialPostData? post = null;
        if (socialReader is not null)
            post = await socialReader.ReadAsync(link, ct);

        if (post is not null)
        {
            draft.Author = post.Author;
            draft.ImageUrl = post.ImageUrl;
        }

        if (string.IsNullOrWhiteSpace(post?.Caption))
        {
            var empty = new ImportResult { Recipe = draft, Method = ImportMethod.Manuale };
            empty.Warnings.Add("Non riesco a leggere la didascalia del post. Accedi a Instagram dalle Impostazioni oppure copia la didascalia e incollala qui.");
            return empty;
        }

        var result = await ImportFromTextAsync(post.Caption!, draft, aiSettings, ct: ct);
        if (string.IsNullOrWhiteSpace(result.Recipe.Title))
            result.Recipe.Title = post.Author is null ? "Ricetta da Instagram" : $"Ricetta di @{post.Author}";
        return result;
    }

    // ---------- Facebook ----------

    private async Task<ImportResult> ImportFacebookAsync(SharedLink link, AiSettings aiSettings, CancellationToken ct)
    {
        var draft = new Recipe { Source = RecipeSource.Facebook, SourceUrl = link.Url.ToString() };

        SocialPostData? post = null;
        if (socialReader is not null)
            post = await socialReader.ReadAsync(link, ct);

        var finalUrl = post?.FinalUrl ?? link.Url.ToString();
        if (Uri.TryCreate(finalUrl, UriKind.Absolute, out var final) && final.Host.Contains("facebook.com")
            && !final.AbsolutePath.Contains("/login") && !final.AbsolutePath.Contains("/checkpoint"))
        {
            // Per /watch?v=… e permalink.php?story_fbid=… l'identificativo è nella query: va tenuto.
            var keepQuery = final.Query.Contains("v=") || final.Query.Contains("story_fbid=");
            draft.SourceUrl = keepQuery ? final.GetLeftPart(UriPartial.Path) + KeepIds(final.Query) : final.GetLeftPart(UriPartial.Path);
        }
        if (SourceDetector.IsFacebookVideo(finalUrl) || SourceDetector.IsFacebookVideo(link.Url.ToString()))
            draft.VideoEmbedUrl = SourceDetector.FacebookVideoEmbedUrl(draft.SourceUrl!);

        draft.Author = post?.Author;
        draft.ImageUrl = post?.ImageUrl;

        if (string.IsNullOrWhiteSpace(post?.Caption))
        {
            var empty = new ImportResult { Recipe = draft, Method = ImportMethod.Manuale };
            empty.Warnings.Add("Non riesco a leggere il testo del post. Accedi a Facebook dalle Impostazioni oppure copia il testo del post e incollalo qui.");
            return empty;
        }

        var result = await ImportFromTextAsync(post.Caption!, draft, aiSettings, ct: ct);
        if (string.IsNullOrWhiteSpace(result.Recipe.Title))
            result.Recipe.Title = post.Author is null ? "Ricetta da Facebook" : $"Ricetta di {post.Author}";
        return result;
    }

    private static string KeepIds(string query)
    {
        var keep = query.TrimStart('?').Split('&')
            .Where(p => p.StartsWith("v=") || p.StartsWith("story_fbid=") || p.StartsWith("id="));
        var q = string.Join("&", keep);
        return q.Length == 0 ? "" : "?" + q;
    }

    // ---------- YouTube ----------

    private async Task<ImportResult> ImportYouTubeAsync(SharedLink link, CancellationToken ct)
    {
        var recipe = new Recipe
        {
            Source = RecipeSource.YouTube,
            SourceUrl = link.Url.ToString(),
            VideoEmbedUrl = SourceDetector.YouTubeEmbedUrl(link.YouTubeId!),
            ImageUrl = $"https://i.ytimg.com/vi/{link.YouTubeId}/hqdefault.jpg",
            Title = "Ricetta da YouTube",
        };

        try
        {
            var oembed = await GetStringAsync(new Uri($"https://www.youtube.com/oembed?format=json&url={Uri.EscapeDataString(link.Url.ToString())}"), ct);
            var node = JsonNode.Parse(oembed);
            recipe.Title = node?["title"]?.GetValue<string>() ?? recipe.Title;
            recipe.Author = node?["author_name"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException) { }

        Taxonomy.Apply(recipe, Lists);
        var result = new ImportResult { Recipe = recipe, Method = ImportMethod.Manuale };
        result.Warnings.Add("Da YouTube prendo solo titolo e video: incolla la descrizione del video per ricavare ingredienti e procedimento.");
        return result;
    }

    // ---------- Utilità ----------

    private async Task<string> GetStringAsync(Uri url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(BrowserUserAgent);
        req.Headers.AcceptLanguage.ParseAdd("it-IT,it;q=0.9");
        try
        {
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                throw new RecipeImportException($"La pagina ha risposto con errore {(int)resp.StatusCode}.");
            return await resp.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            throw new RecipeImportException("Impossibile scaricare la pagina: controlla la connessione.", ex);
        }
    }

    private static string? Meta(HtmlDocument doc, string property)
    {
        var node = doc.DocumentNode.SelectSingleNode($"//meta[@property='{property}']")
                   ?? doc.DocumentNode.SelectSingleNode($"//meta[@name='{property}']");
        var content = node?.GetAttributeValue("content", null!);
        return string.IsNullOrWhiteSpace(content) ? null : WebUtility.HtmlDecode(content).Trim();
    }
}
