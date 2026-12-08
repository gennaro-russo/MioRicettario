using Android.App;
using Android.Content;
using Android.Runtime;
using FileProvider = AndroidX.Core.Content.FileProvider;

namespace MioRicettario.Platforms.Droid;

/// <summary>Espone l'APK scaricato all'installatore di Android.</summary>
[ContentProvider([UpdateInstaller.Authority], Exported = false, GrantUriPermissions = true,
    Name = "com.gennaro.mioricettario.UpdateFileProvider")]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/update_paths")]
public class UpdateFileProvider : FileProvider
{
    public UpdateFileProvider() { }
    protected UpdateFileProvider(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }
}

public static class UpdateInstaller
{
    public const string Authority = "com.gennaro.mioricettario.updates";

    /// <summary>Cartella dove scaricare l'APK (dentro la cache, come previsto da update_paths.xml).</summary>
    public static string UpdatesFolder => Path.Combine(Android.App.Application.Context.CacheDir!.AbsolutePath, "updates");

    /// <summary>True se Android permette a questa app di installare aggiornamenti.</summary>
    public static bool CanInstall =>
        !OperatingSystem.IsAndroidVersionAtLeast(26) || Android.App.Application.Context.PackageManager!.CanRequestPackageInstalls();

    /// <summary>Apre la schermata di Android "Installa app sconosciute" per MioRicettario.</summary>
    public static void OpenInstallPermissionSettings()
    {
        var ctx = Android.App.Application.Context;
        var intent = new Intent(Android.Provider.Settings.ActionManageUnknownAppSources,
            Android.Net.Uri.Parse("package:" + ctx.PackageName));
        intent.AddFlags(ActivityFlags.NewTask);
        ctx.StartActivity(intent);
    }

    /// <summary>Avvia l'installatore di Android sull'APK scaricato.</summary>
    public static void Install(string apkPath)
    {
        var ctx = Android.App.Application.Context;
        var uri = FileProvider.GetUriForFile(ctx, Authority, new Java.IO.File(apkPath));
        var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, "application/vnd.android.package-archive");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
        ctx.StartActivity(intent);
    }
}
