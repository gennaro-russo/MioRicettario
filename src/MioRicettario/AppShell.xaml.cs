using MioRicettario.Services;
using MioRicettario.Views;

namespace MioRicettario;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        Routing.RegisterRoute(nameof(RecipeDetailPage), typeof(RecipeDetailPage));
        Routing.RegisterRoute(nameof(MenuDetailPage), typeof(MenuDetailPage));
        Routing.RegisterRoute(nameof(MenuRecipePickerPage), typeof(MenuRecipePickerPage));
        Routing.RegisterRoute(nameof(MenuShoppingPage), typeof(MenuShoppingPage));
        Routing.RegisterRoute(nameof(ImportPage), typeof(ImportPage));
        Routing.RegisterRoute(nameof(EditRecipePage), typeof(EditRecipePage));
        Routing.RegisterRoute(nameof(CookingModePage), typeof(CookingModePage));
        Routing.RegisterRoute(nameof(SocialLoginPage), typeof(SocialLoginPage));
        Routing.RegisterRoute(nameof(WhatsAppImportPage), typeof(WhatsAppImportPage));
        Routing.RegisterRoute(nameof(MaintenancePage), typeof(MaintenancePage));
        Routing.RegisterRoute(nameof(TaxonomyPage), typeof(TaxonomyPage));
        Routing.RegisterRoute(nameof(HelpPage), typeof(HelpPage));

        Loaded += (_, _) => SharedLinkService.SetHandler(OnShared);
    }

    /// <summary>File .json di MioRicettario (ricetta condivisa da un altro utente o backup): aggiunge le ricette.</summary>
    private async Task<bool> TryImportRecipeFileAsync(string path)
    {
        string text;
        try { text = await File.ReadAllTextAsync(path); }
        catch (Exception) { return false; }

        var trimmed = text.TrimStart('\uFEFF', ' ', '\r', '\n');
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[')) return false;

        List<MioRicettario.Core.Models.Recipe> recipes;
        try { recipes = MioRicettario.Core.Models.RecipeJson.DeserializeMany(trimmed); }
        catch (Exception) { return false; }
        recipes = recipes.Where(r => !r.IsDeleted && !string.IsNullOrWhiteSpace(r.Title)).ToList();
        if (recipes.Count == 0) return false;

        var repository = IPlatformApplication.Current!.Services.GetRequiredService<RecipeRepository>();
        var count = await repository.ImportManyAsync(recipes);

        if (recipes.Count == 1)
        {
            await GoToAsync($"//recipes/{nameof(RecipeDetailPage)}?id={recipes[0].Id}");
            if (count == 0) await DisplayAlertAsync("Ricetta", "Questa ricetta è già nel ricettario.", "OK");
        }
        else
        {
            await GoToAsync("//recipes");
            await DisplayAlertAsync("Ricette importate", $"Aggiunte o aggiornate {count} ricette su {recipes.Count}.", "OK");
        }
        return true;
    }

    /// <summary>
    /// Un link condiviso da Instagram, Giallo Zafferano o altre app apre l'importazione;
    /// un file (export di una chat WhatsApp) apre l'importazione multipla.
    /// </summary>
    private async void OnShared(SharedPayload payload)
    {
        try
        {
            if (payload.OpenShopping)
            {
                await GoToAsync("//shopping");
                if (payload.ShoppingVoice)
                {
                    var vm = IPlatformApplication.Current!.Services.GetRequiredService<ViewModels.ShoppingListViewModel>();
                    await Task.Delay(400); // lascio comparire la pagina prima della finestra "Parla ora"
                    if (vm.VoiceCommand.CanExecute(null)) await vm.VoiceCommand.ExecuteAsync(null);
                }
                return;
            }
            if (payload.FilePath is not null && await TryImportRecipeFileAsync(payload.FilePath))
                return;
            if (payload.FilePath is not null)
                await GoToAsync($"//recipes/{nameof(WhatsAppImportPage)}", new Dictionary<string, object> { ["file"] = payload.FilePath });
            else
                await GoToAsync($"//recipes/{nameof(ImportPage)}", new Dictionary<string, object> { ["shared"] = payload.Text ?? "" });
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Errore", "Non riesco ad aprire l'importazione: " + ex.Message, "OK");
        }
    }
}
