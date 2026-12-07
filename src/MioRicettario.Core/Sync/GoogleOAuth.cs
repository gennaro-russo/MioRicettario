using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MioRicettario.Core.Sync;

public sealed record GoogleTokens(string AccessToken, DateTime ExpiresAtUtc, string? RefreshToken, string? Email);

/// <summary>
/// OAuth 2.0 con PKCE per app installate (client OAuth di tipo "iOS", che accetta il redirect
/// con lo schema com.googleusercontent.apps.XXX e non richiede un client secret).
/// </summary>
public sealed class GoogleOAuth(HttpClient http, string clientId, bool fullDriveAccess = false, string? redirectUri = null)
{
    /// <summary>Solo i file creati dall'app: niente avvisi di Google, ma niente condivisione tra account.</summary>
    public const string AppFilesScopes = "openid email https://www.googleapis.com/auth/drive.file";

    /// <summary>Accesso a Drive completo: serve per usare una cartella condivisa da un altro account.</summary>
    public const string SharedScopes = "openid email https://www.googleapis.com/auth/drive";

    public string Scopes => fullDriveAccess ? SharedScopes : AppFilesScopes;
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    public string ClientId { get; } = clientId;

    /// <summary>"123-abc.apps.googleusercontent.com" → "com.googleusercontent.apps.123-abc"</summary>
    public string RedirectScheme
    {
        get
        {
            const string suffix = ".apps.googleusercontent.com";
            var prefix = ClientId.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? ClientId[..^suffix.Length] : ClientId;
            return "com.googleusercontent.apps." + prefix;
        }
    }

    /// <summary>
    /// Redirect dopo il login: di default lo schema con l'ID client invertito; in alternativa lo schema
    /// con l'ID del pacchetto (es. "com.gennaro.mioricettario:/oauth2redirect"), che i client di tipo iOS accettano.
    /// </summary>
    public string RedirectUri => redirectUri ?? RedirectScheme + ":/oauth2redirect";

    public static (string Verifier, string Challenge) CreatePkce()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var verifier = Base64Url(bytes);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    public Uri BuildAuthorizeUrl(string codeChallenge, string state) => new(
        AuthEndpoint +
        "?client_id=" + Uri.EscapeDataString(ClientId) +
        "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
        "&response_type=code" +
        "&scope=" + Uri.EscapeDataString(Scopes) +
        "&code_challenge=" + codeChallenge +
        "&code_challenge_method=S256" +
        "&access_type=offline" +
        "&prompt=consent" +
        "&state=" + Uri.EscapeDataString(state));

    public async Task<GoogleTokens> ExchangeCodeAsync(string code, string verifier, CancellationToken ct = default)
    {
        var node = await PostTokenAsync(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = RedirectUri,
        }, ct);
        return ToTokens(node, null);
    }

    public async Task<GoogleTokens> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var node = await PostTokenAsync(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token",
        }, ct);
        return ToTokens(node, refreshToken);
    }

    public async Task RevokeAsync(string token, CancellationToken ct = default)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token });
        using var _ = await http.PostAsync("https://oauth2.googleapis.com/revoke", content, ct);
    }

    private async Task<JsonNode> PostTokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(form);
        using var resp = await http.PostAsync(TokenEndpoint, content, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        var node = JsonNode.Parse(body) ?? throw new GoogleAuthException("Risposta di Google vuota.");
        if (!resp.IsSuccessStatusCode)
        {
            var error = node["error"]?.GetValue<string>();
            var description = node["error_description"]?.GetValue<string>();
            throw new GoogleAuthException(error == "invalid_grant"
                ? "Accesso a Google scaduto o revocato: accedi di nuovo dalle Impostazioni."
                : $"Errore di accesso a Google: {description ?? error ?? resp.StatusCode.ToString()}", error);
        }
        return node;
    }

    private static GoogleTokens ToTokens(JsonNode node, string? previousRefresh)
    {
        var access = node["access_token"]?.GetValue<string>() ?? throw new GoogleAuthException("Token mancante.");
        var expires = node["expires_in"]?.GetValue<int>() ?? 3600;
        var refresh = node["refresh_token"]?.GetValue<string>() ?? previousRefresh;
        var email = TryGetEmail(node["id_token"]?.GetValue<string>());
        return new GoogleTokens(access, DateTime.UtcNow.AddSeconds(expires - 60), refresh, email);
    }

    private static string? TryGetEmail(string? idToken)
    {
        if (string.IsNullOrEmpty(idToken)) return null;
        var parts = idToken.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return json?["email"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class GoogleAuthException(string message, string? errorCode = null) : Exception(message)
{
    public string? ErrorCode { get; } = errorCode;
}
