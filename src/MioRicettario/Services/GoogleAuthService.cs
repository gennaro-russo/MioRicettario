using MioRicettario.Core.Sync;

namespace MioRicettario.Services;

/// <summary>Accesso a Google con WebAuthenticator (Custom Tabs) e conservazione del refresh token.</summary>
public sealed class GoogleAuthService(HttpClient http, SettingsService settings)
{
    private const string RefreshTokenKey = "google_refresh_token";

    private GoogleOAuth OAuth => !string.IsNullOrWhiteSpace(settings.GoogleClientId)
        ? new(http, NormalizeClientId(settings.GoogleClientId!), settings.SharedMode, GoogleOAuthConfig.PackageRedirectUri)
        : new(http, GoogleOAuthConfig.ClientId, settings.SharedMode);

    /// <summary>Accetta sia "123-abc" sia "123-abc.apps.googleusercontent.com".</summary>
    public static string NormalizeClientId(string id)
    {
        var t = id.Trim();
        return t.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase) ? t : t + ".apps.googleusercontent.com";
    }
    private GoogleOAuth _oauth => OAuth;

    /// <summary>
    /// True se è attivo il ricettario condiviso ma l'accesso è stato fatto con i permessi ridotti:
    /// bisogna accedere di nuovo.
    /// </summary>
    public bool NeedsReconsent => settings.SharedMode && !settings.GoogleFullScope;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTime _expiresAtUtc;

    public bool IsConfigured => GoogleOAuthConfig.IsConfigured || !string.IsNullOrWhiteSpace(settings.GoogleClientId);

    public async Task<bool> IsSignedInAsync() => !string.IsNullOrEmpty(await GetRefreshTokenAsync());

    public string? Email => settings.GoogleEmail;

    public async Task SignInAsync()
    {
        if (!IsConfigured)
            throw new GoogleAuthException("Client ID di Google non configurato: inseriscilo in Impostazioni (vedi la Guida).");

        var (verifier, challenge) = GoogleOAuth.CreatePkce();
        var state = Guid.NewGuid().ToString("N");

        var fullScope = settings.SharedMode;
        var result = await WebAuthenticator.Default.AuthenticateAsync(new WebAuthenticatorOptions
        {
            Url = _oauth.BuildAuthorizeUrl(challenge, state),
            CallbackUrl = new Uri(_oauth.RedirectUri),
        });

        if (result.Properties.TryGetValue("error", out var error))
            throw new GoogleAuthException($"Accesso annullato o negato ({error}).");
        if (!result.Properties.TryGetValue("state", out var returnedState) || returnedState != state)
            throw new GoogleAuthException("Risposta di Google non valida (state).");
        if (!result.Properties.TryGetValue("code", out var code))
            throw new GoogleAuthException("Google non ha restituito il codice di accesso.");

        var oauth = _oauth;
        var tokens = await oauth.ExchangeCodeAsync(Uri.UnescapeDataString(code), verifier);
        if (string.IsNullOrEmpty(tokens.RefreshToken))
            throw new GoogleAuthException("Google non ha concesso l'accesso permanente: riprova.");

        await SecureStorage.Default.SetAsync(RefreshTokenKey, tokens.RefreshToken);
        _accessToken = tokens.AccessToken;
        _expiresAtUtc = tokens.ExpiresAtUtc;
        settings.GoogleEmail = tokens.Email;
        settings.GoogleFullScope = fullScope;
        settings.DriveFolderId = null;
    }

    public async Task SignOutAsync()
    {
        var refresh = await GetRefreshTokenAsync();
        if (!string.IsNullOrEmpty(refresh))
        {
            try { await _oauth.RevokeAsync(refresh); } catch (Exception) { /* offline: pazienza */ }
        }
        SecureStorage.Default.Remove(RefreshTokenKey);
        _accessToken = null;
        settings.GoogleEmail = null;
        settings.GoogleFullScope = false;
        settings.DriveFolderId = null;
        settings.LastSyncUtc = null;
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_accessToken is not null && DateTime.UtcNow < _expiresAtUtc) return _accessToken;

            var refresh = await GetRefreshTokenAsync()
                          ?? throw new GoogleAuthException("Non hai effettuato l'accesso a Google.");
            try
            {
                var tokens = await _oauth.RefreshAsync(refresh, ct);
                _accessToken = tokens.AccessToken;
                _expiresAtUtc = tokens.ExpiresAtUtc;
                if (tokens.RefreshToken is { } r && r != refresh) await SecureStorage.Default.SetAsync(RefreshTokenKey, r);
                return _accessToken;
            }
            catch (GoogleAuthException ex) when (ex.ErrorCode == "invalid_grant")
            {
                SecureStorage.Default.Remove(RefreshTokenKey);
                settings.GoogleEmail = null;
                throw;
            }
        }
        finally { _tokenLock.Release(); }
    }

    private static async Task<string?> GetRefreshTokenAsync()
    {
        try { return await SecureStorage.Default.GetAsync(RefreshTokenKey); }
        catch (Exception) { return null; }
    }
}
