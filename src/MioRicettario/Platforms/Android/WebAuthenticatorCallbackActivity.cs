using Android.App;
using Android.Content;
using Android.Content.PM;

namespace MioRicettario;

/// <summary>Riceve il ritorno dal login Google (redirect com.googleusercontent.apps.XXX:/oauth2redirect).</summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = GoogleOAuthConfig.RedirectScheme)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = GoogleOAuthConfig.PackageScheme,
    DataPath = "/oauth2redirect")]
public class WebAuthenticatorCallbackActivity : Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity
{
}
