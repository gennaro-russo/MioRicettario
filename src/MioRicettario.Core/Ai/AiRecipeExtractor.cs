using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;

namespace MioRicettario.Core.Ai;

public enum AiProvider
{
    Nessuno = 0,
    Gemini = 1,
    Claude = 2,
    OpenAI = 3,
}

public enum AiMode
{
    /// <summary>Solo regole, mai AI.</summary>
    Disattivata = 0,
    /// <summary>AI solo se le regole non trovano ingredienti e procedimento.</summary>
    SeServe = 1,
    /// <summary>AI per ogni ricetta da testo libero.</summary>
    Sempre = 2,
}

public sealed record AiSettings(AiProvider Provider, string ApiKey, string? Model, AiMode Mode)
{
    public bool IsUsable => Provider != AiProvider.Nessuno && Mode != AiMode.Disattivata && !string.IsNullOrWhiteSpace(ApiKey);

    public string EffectiveModel => string.IsNullOrWhiteSpace(Model) ? DefaultModel(Provider) : Model!.Trim();

    // Modelli economici e veloci. Si possono cambiare dalle Impostazioni se il provider li ritira.
    public static string DefaultModel(AiProvider p) => p switch
    {
        AiProvider.Gemini => "gemini-3.5-flash-lite",
        AiProvider.Claude => "claude-haiku-5-5",
        AiProvider.OpenAI => "gpt-5-mini",
        _ => "",
    };
}

public interface IAiRecipeExtractor
{
    Task<ParsedRecipeText> ExtractAsync(string text, AiSettings settings, TaxonomyLists? lists = null, CancellationToken ct = default);

    /// <summary>Revisione di una ricetta già salvata: stessa ricetta, ma ordinata e corretta.</summary>
    Task<ParsedRecipeText> ReviewAsync(Models.Recipe recipe, AiSettings settings, TaxonomyLists? lists = null, CancellationToken ct = default);
}

/// <summary>
/// Chiama l'API del provider scelto (con la chiave dell'utente, pagamento a consumo, nessun abbonamento)
/// e trasforma il testo libero in una ricetta strutturata.
/// </summary>
public sealed class AiRecipeExtractor(HttpClient http) : IAiRecipeExtractor
{
    internal const string Prompt = """
        Sei un assistente che estrae ricette dal testo di un post social o di una pagina web.
        Rispondi SOLO con un oggetto JSON valido, senza testo prima o dopo, con questa forma:
        {"title": string|null, "description": string|null, "servings": number|null,
         "ingredients": [string], "steps": [string], "notes": string|null,
         "course": string|null, "diet": string|null, "tags": [string]}
        Regole:
        - Scrivi in italiano, mantenendo quantità e unità come nel testo (es. "200 g farina 00").
        - Un ingrediente per elemento. Se la ricetta ha più preparazioni (es. frolla e crema), inserisci prima di ogni
          gruppo un elemento titolo che termina con ":" (es. "Per la frolla:"), sia negli ingredienti sia nei passaggi,
          usando lo stesso nome nei due elenchi.
        - Ogni passaggio è una frase o un breve paragrafo, senza numerazione iniziale.
        - Ignora hashtag, inviti a salvare/condividere/commentare, emoji decorative.
        - Se il testo non contiene una ricetta, restituisci liste vuote.
        - "course" è la portata, "diet" la tipologia, "tags" le etichette: usa SOLO i valori degli elenchi qui sotto (null o lista vuota se nessuno è adatto).
        """;

    internal const string ReviewPrompt = """
        Sei un assistente che riordina ricette salvate in un ricettario. La ricetta qui sotto è stata importata
        automaticamente da un post social o da un sito e può avere errori: frasi del procedimento tra gli ingredienti,
        ingredienti tra i passaggi, numerazioni o riferimenti alle foto rimasti nel testo, preparazioni (es. frolla, crema)
        mescolate, passaggi spezzati a metà o tutti in un blocco.
        Restituisci la STESSA ricetta, corretta. Rispondi SOLO con un oggetto JSON valido, senza testo prima o dopo:
        {"description": string|null, "servings": number|null, "ingredients": [string], "steps": [string],
         "notes": string|null, "courses": [string], "diet": string|null, "tags": [string]}
        Regole importanti:
        - NON inventare ingredienti, quantità o passaggi e NON cambiare le quantità. Non riassumere: ogni informazione
          del procedimento deve restare (puoi solo spostarla, unire frasi spezzate e correggere refusi evidenti).
        - Un ingrediente per elemento, nella forma "quantità unità nome" quando c'è una quantità (es. "200 g farina 00").
        - Se ci sono più preparazioni, inserisci prima di ogni gruppo un elemento titolo che termina con ":"
          (es. "Per la frolla:") sia negli ingredienti sia nei passaggi, con lo stesso nome nei due elenchi.
        - Passaggi senza numerazione iniziale; elimina riferimenti a foto ("foto 1", "(2)"), hashtag e inviti a seguire la pagina.
        - Consigli, varianti e conservazione vanno in "notes".
        - "courses" (una o più portate), "diet" e "tags": usa SOLO i valori degli elenchi qui sotto.
        """;

    public Task<ParsedRecipeText> ExtractAsync(string text, AiSettings settings, TaxonomyLists? lists = null, CancellationToken ct = default) =>
        RunAsync(Prompt, "Testo:\n" + text.Trim(), settings, lists, ct);

    public Task<ParsedRecipeText> ReviewAsync(Models.Recipe recipe, AiSettings settings, TaxonomyLists? lists = null, CancellationToken ct = default)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Titolo: " + recipe.Title);
        if (!string.IsNullOrWhiteSpace(recipe.Description)) sb.AppendLine("Descrizione: " + recipe.Description);
        if (recipe.Servings is > 0) sb.AppendLine("Porzioni: " + recipe.Servings);
        sb.AppendLine("Ingredienti:");
        foreach (var i in recipe.Ingredients) sb.AppendLine("- " + i);
        sb.AppendLine("Passaggi:");
        for (var i = 0; i < recipe.Steps.Count; i++) sb.AppendLine($"[{i + 1}] {recipe.Steps[i]}");
        if (!string.IsNullOrWhiteSpace(recipe.Notes)) sb.AppendLine("Note: " + recipe.Notes);
        return RunAsync(ReviewPrompt, "Ricetta:\n" + sb, settings, lists, ct);
    }

    private async Task<ParsedRecipeText> RunAsync(string instructions, string content, AiSettings settings, TaxonomyLists? lists, CancellationToken ct)
    {
        lists ??= TaxonomyLists.Default;
        if (!settings.IsUsable && settings.Provider == AiProvider.Nessuno)
            throw new InvalidOperationException("Nessun provider AI configurato.");

        var prompt = instructions + "\n" +
                     "Portate: " + string.Join(", ", lists.Courses) + "\n" +
                     "Tipologie: " + string.Join(", ", lists.Diets) + "\n" +
                     "Etichette: " + string.Join(", ", lists.Tags) + "\n" +
                     content;
        // Se il servizio è sovraccarico (503) riprovo un paio di volte con una pausa crescente.
        string json;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                json = settings.Provider switch
                {
                    AiProvider.Gemini => await CallGeminiAsync(prompt, settings, ct),
                    AiProvider.Claude => await CallClaudeAsync(prompt, settings, ct),
                    AiProvider.OpenAI => await CallOpenAiAsync(prompt, settings, ct),
                    _ => throw new InvalidOperationException("Provider AI non valido."),
                };
                break;
            }
            catch (AiException ex) when (ex.IsTransient && attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 3), ct);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException && settings.Provider != AiProvider.Nessuno)
            {
                // Risposta 200 ma non nel formato atteso (es. pagina HTML di un proxy, JSON strano).
                throw new AiException("Risposta dell'AI non valida: riprova più tardi.", ex);
            }
        }
        try { return ParseResponse(json); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            throw new AiException("L'AI non ha restituito una ricetta nel formato atteso.", ex);
        }
    }

    private async Task<string> CallGeminiAsync(string prompt, AiSettings s, CancellationToken ct)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(s.EffectiveModel)}:generateContent";
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("x-goog-api-key", s.ApiKey.Trim());
        req.Content = JsonContent.Create(new
        {
            contents = new[] { new { parts = new[] { new { text = prompt } } } },
            generationConfig = new { responseMimeType = "application/json", temperature = 0.1 },
        });
        var body = await SendAsync(req, ct);
        var node = JsonNode.Parse(body);
        return node?["candidates"]?[0]?["content"]?["parts"]?[0]?["text"]?.GetValue<string>()
               ?? throw new AiException("Risposta di Gemini vuota.");
    }

    private async Task<string> CallClaudeAsync(string prompt, AiSettings s, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        req.Headers.Add("x-api-key", s.ApiKey.Trim());
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = JsonContent.Create(new
        {
            model = s.EffectiveModel,
            max_tokens = 4000,
            messages = new[] { new { role = "user", content = prompt } },
        });
        var body = await SendAsync(req, ct);
        var node = JsonNode.Parse(body);
        var content = node?["content"]?.AsArray();
        var textPart = content?.FirstOrDefault(c => c?["type"]?.GetValue<string>() == "text");
        return textPart?["text"]?.GetValue<string>() ?? throw new AiException("Risposta di Claude vuota.");
    }

    private async Task<string> CallOpenAiAsync(string prompt, AiSettings s, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey.Trim());
        req.Content = JsonContent.Create(new
        {
            model = s.EffectiveModel,
            response_format = new { type = "json_object" },
            messages = new[] { new { role = "user", content = prompt } },
        });
        var body = await SendAsync(req, ct);
        var node = JsonNode.Parse(body);
        return node?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
               ?? throw new AiException("Risposta di OpenAI vuota.");
    }

    private async Task<string> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var code = (int)resp.StatusCode;
            var transient = code is 500 or 502 or 503 or 504 or 529;
            var msg = code switch
            {
                400 => "Richiesta non valida: controlla il nome del modello.",
                401 or 403 => "Chiave API non valida o senza permessi.",
                404 => "Modello non trovato: controlla il nome del modello nelle Impostazioni.",
                429 => "Limite di richieste raggiunto o credito esaurito.",
                _ when transient => "Il servizio AI è sovraccarico in questo momento (capita ogni tanto): riprova tra qualche minuto.",
                _ => $"Errore del servizio AI ({code}).",
            };
            // Il testo tecnico serve solo quando aiuta a capire (es. nome del modello sbagliato).
            throw new AiException(transient || code is 429 ? msg : msg + " " + Truncate(body, 300)) { IsTransient = transient };
        }
        return body;
    }

    internal static ParsedRecipeText ParseResponse(string json)
    {
        var cleaned = json.Trim();
        // Alcuni modelli racchiudono il JSON in ```json ... ```
        if (cleaned.StartsWith("```"))
        {
            var start = cleaned.IndexOf('{');
            var end = cleaned.LastIndexOf('}');
            if (start >= 0 && end > start) cleaned = cleaned[start..(end + 1)];
        }

        JsonNode? node;
        try { node = JsonNode.Parse(cleaned); }
        catch (JsonException ex) { throw new AiException("L'AI non ha restituito un JSON valido.", ex); }

        static List<string> List(JsonNode? n) =>
            n is JsonArray arr
                ? arr.Select(x => x?.ToString().Trim() ?? "").Where(x => x.Length > 0).ToList()
                : [];

        static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

        int? servings = null;
        if (node?["servings"] is JsonValue sv)
        {
            if (sv.TryGetValue<int>(out var i)) servings = i;
            else if (sv.TryGetValue<double>(out var d)) servings = (int)Math.Round(d);
            else if (sv.TryGetValue<string>(out var str) && int.TryParse(new string(str.Where(char.IsDigit).ToArray()), out var p)) servings = p;
        }

        return new ParsedRecipeText(
            Str(node?["title"]),
            Str(node?["description"]),
            servings is > 0 ? servings : null,
            List(node?["ingredients"]),
            List(node?["steps"]),
            Str(node?["notes"]),
            Str(node?["course"]),
            Str(node?["diet"]),
            List(node?["tags"]),
            List(node?["courses"]));
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}

public sealed class AiException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Errore temporaneo del servizio (sovraccarico): ha senso riprovare.</summary>
    public bool IsTransient { get; init; }
}
