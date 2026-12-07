namespace MioRicettario;

/// <summary>
/// Configurazione dell'accesso a Google Drive.
/// Segui il README (sezione "Google Drive") per creare il Client ID gratuito su Google Cloud Console,
/// poi incolla qui la parte iniziale, quella prima di ".apps.googleusercontent.com".
/// Esempio: per "123456789-abcdef.apps.googleusercontent.com" scrivi "123456789-abcdef".
/// </summary>
public static class GoogleOAuthConfig
{
    public const string ClientIdPrefix = "inserisci-qui-il-tuo-client-id";

    public const string ClientId = ClientIdPrefix + ".apps.googleusercontent.com";

    /// <summary>Schema del redirect: deve essere una costante perché finisce nel manifest Android.</summary>
    public const string RedirectScheme = "com.googleusercontent.apps." + ClientIdPrefix;

    public static bool IsConfigured => !ClientIdPrefix.StartsWith("inserisci", StringComparison.Ordinal);

    /// <summary>
    /// Schema fisso basato sull'ID del pacchetto: permette di inserire il Client ID dalle Impostazioni
    /// dell'app, senza ricompilare.
    /// </summary>
    public const string PackageScheme = "com.gennaro.mioricettario";

    public const string PackageRedirectUri = PackageScheme + ":/oauth2redirect";
}
