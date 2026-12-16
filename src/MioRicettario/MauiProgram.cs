using System.Net;
using Microsoft.Extensions.Logging;
using MioRicettario.Core.Ai;
using MioRicettario.Core.Import;
using MioRicettario.Services;
using MioRicettario.ViewModels;
using MioRicettario.Views;

namespace MioRicettario;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("MaterialSymbols.ttf", "Icons");
                fonts.AddFont("MaterialSymbolsFilled.ttf", "IconsFilled");
                fonts.AddFont("LoraSemiBold.ttf", "Serif");
            });
#if ANDROID
        Platforms.Droid.WebViewSetup.Configure();
#endif

        var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };

        // Servizi
        builder.Services.AddSingleton(http);
        builder.Services.AddSingleton<SettingsService>();
        builder.Services.AddSingleton<RecipeRepository>();
        builder.Services.AddSingleton<GoogleAuthService>();
        builder.Services.AddSingleton<SyncService>();
        builder.Services.AddSingleton<UpdateService>();
        builder.Services.AddSingleton<ShoppingRepository>();
        builder.Services.AddSingleton<MenuRepository>();
        builder.Services.AddSingleton<MenusViewModel>();
        builder.Services.AddSingleton<MenusPage>();
        builder.Services.AddTransient<MenuDetailViewModel>();
        builder.Services.AddTransient<MenuDetailPage>();
        builder.Services.AddTransient<MenuRecipePickerViewModel>();
        builder.Services.AddTransient<MenuRecipePickerPage>();
        builder.Services.AddTransient<MenuShoppingViewModel>();
        builder.Services.AddTransient<MenuShoppingPage>();
        builder.Services.AddSingleton<AiReviewService>();
        builder.Services.AddSingleton<ShoppingListViewModel>();
        builder.Services.AddSingleton<ShoppingListPage>();
        builder.Services.AddSingleton<BackupService>();
        builder.Services.AddSingleton<RecipeShareService>();
        builder.Services.AddSingleton<PhotoService>();
        builder.Services.AddSingleton<SocialWebViewReader>();
        builder.Services.AddSingleton<IAiRecipeExtractor, AiRecipeExtractor>();
        builder.Services.AddSingleton(sp => new RecipeImporter(
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<IAiRecipeExtractor>(),
            sp.GetRequiredService<SocialWebViewReader>(),
            () => sp.GetRequiredService<SettingsService>().GetTaxonomy()));

        // Pagine e ViewModel
        builder.Services.AddSingleton<AppShell>();
        builder.Services.AddSingleton<RecipesViewModel>();
        builder.Services.AddSingleton<RecipesPage>();
        builder.Services.AddSingleton<SettingsViewModel>();
        builder.Services.AddSingleton<SettingsPage>();

        builder.Services.AddTransient<RecipeDetailViewModel>();
        builder.Services.AddTransient<RecipeDetailPage>();
        builder.Services.AddTransient<ImportViewModel>();
        builder.Services.AddTransient<ImportPage>();
        builder.Services.AddTransient<EditRecipeViewModel>();
        builder.Services.AddTransient<EditRecipePage>();
        builder.Services.AddTransient<CookingModeViewModel>();
        builder.Services.AddTransient<CookingModePage>();
        builder.Services.AddTransient<SocialLoginPage>();
        builder.Services.AddSingleton<RecipeRefreshService>();
        builder.Services.AddTransient<MaintenanceViewModel>();
        builder.Services.AddTransient<MaintenancePage>();
        builder.Services.AddTransient<TaxonomyViewModel>();
        builder.Services.AddTransient<TaxonomyPage>();
        builder.Services.AddTransient<HelpPage>();
        builder.Services.AddTransient<WhatsAppImportViewModel>();
        builder.Services.AddTransient<WhatsAppImportPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}
