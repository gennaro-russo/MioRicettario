using MioRicettario.Core.Models;

namespace MioRicettario.Services;

/// <summary>Condivisione di una singola ricetta: testo, PDF stampabile, stampa, file per MioRicettario.</summary>
public sealed class RecipeShareService(HttpClient http)
{
    public Task ShareTextAsync(Recipe recipe, int? servings) =>
        Share.Default.RequestAsync(new ShareTextRequest
        {
            Title = recipe.Title,
            Text = RecipeDocument.ToPlainText(recipe, servings),
        });

    /// <summary>Crea il PDF nella cache dell'app e restituisce il percorso.</summary>
    public async Task<string> CreatePdfAsync(Recipe recipe, int? servings)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, SafeFileName(recipe.Title) + ".pdf");
#if ANDROID
        Android.Graphics.Bitmap? photo = null;
        if (MioRicettario.Core.Models.RecipePhotos.FromDataUri(recipe.ImageUrl) is { } embedded)
        {
            photo = Android.Graphics.BitmapFactory.DecodeByteArray(embedded, 0, embedded.Length);
        }
        else if (!string.IsNullOrWhiteSpace(recipe.ImageUrl))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var bytes = await http.GetByteArrayAsync(recipe.ImageUrl, cts.Token);
                photo = Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
            }
            catch (Exception)
            {
                // Senza foto il PDF va bene lo stesso.
            }
        }
        await Task.Run(() => Platforms.Droid.RecipePdfRenderer.Render(recipe, servings, photo, path));
        photo?.Dispose();
#else
        await Task.CompletedTask;
        throw new PlatformNotSupportedException();
#endif
        return path;
    }

    public async Task SharePdfAsync(Recipe recipe, int? servings)
    {
        var path = await CreatePdfAsync(recipe, servings);
        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = recipe.Title,
            File = new ShareFile(path, "application/pdf"),
        });
    }

    /// <summary>Apre la finestra di stampa di Android (da lì si può anche salvare come PDF).</summary>
    public async Task PrintAsync(Recipe recipe, int? servings)
    {
        var path = await CreatePdfAsync(recipe, servings);
#if ANDROID
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("App non pronta.");
        var manager = (Android.Print.PrintManager?)activity.GetSystemService(Android.Content.Context.PrintService)
                      ?? throw new InvalidOperationException("Servizio di stampa non disponibile.");
        manager.Print(recipe.Title, new Platforms.Droid.PdfPrintAdapter(path, recipe.Title), null);
#endif
    }

    /// <summary>
    /// Condivide la ricetta come file .json: chi ha MioRicettario lo apre e la ricetta viene aggiunta
    /// al suo ricettario (anche via WhatsApp).
    /// </summary>
    public async Task ShareRecipeFileAsync(Recipe recipe)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, SafeFileName(recipe.Title) + ".json");
        await File.WriteAllTextAsync(path, RecipeJson.SerializeMany([recipe]));
        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = recipe.Title,
            File = new ShareFile(path, "application/json"),
        });
    }

    internal static string SafeFileName(string title)
    {
        var chars = title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : ' ').ToArray();
        var name = string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 60) name = name[..60].Trim();
        return name.Length == 0 ? "Ricetta" : name;
    }
}
