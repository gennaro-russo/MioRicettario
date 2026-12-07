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

    public async Task<ParsedRecipeText> ExtractAsync(string text, AiSettings settings, TaxonomyLists? lists = null, CancellationToken ct = default)
    {
        lists ??= TaxonomyLists.Default;
        if (!settings.IsUsable && settings.Provider == AiProvider.Nessuno)
            throw new InvalidOperationException("Nessun provider AI configurato.");

        var prompt = Prompt + "\n" +
                     "Portate: " + string.Join(", ", lists.Courses) + "\n" +
                     "Tipologie: " + string.Join(", ", lists.Diets) + "\n" +
                     "Etichette: " + string.Join(", ", lists.Tags) + "\n" +
                     "Testo:\n" + text.Trim();
        var json = settings.Provider switch
        {
            AiProvider.Gemini => await CallGeminiAsync(prompt, settings, ct),
            AiProvider.Claude => await CallClaudeAsync(prompt, settings, ct),
            AiProvider.OpenAI => await CallOpenAiAsync(prompt, settings, ct),
            _ => throw new InvalidOperationException("Provider AI non valido."),
        };
        return ParseResponse(json);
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
            var msg = (int)resp.StatusCode switch
            {
                400 => "Richiesta non valida: controlla il nome del modello.",
                401 or 403 => "Chiave API non valida o senza permessi.",
                404 => "Modello non trovato: controlla il nome del modello nelle Impostazioni.",
                429 => "Limite di richieste raggiunto o credito esaurito.",
                _ => $"Errore del servizio AI ({(int)resp.StatusCode}).",
            };
            throw new AiException(msg + " " + Truncate(body, 300));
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
            List(node?["tags"]));
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}

public sealed class AiException(string message, Exception? inner = null) : Exception(message, inner);
