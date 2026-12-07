using MioRicettario.Core.Models;

namespace MioRicettario.Services;

/// <summary>Esporta e importa tutte le ricette in un file JSON.</summary>
public sealed class BackupService(RecipeRepository repository)
{
    public async Task ExportAsync()
    {
        var recipes = await repository.GetAllAsync();
        var fileName = $"MioRicettario-backup-{DateTime.Now:yyyy-MM-dd}.json";
        var path = Path.Combine(FileSystem.CacheDirectory, fileName);
        await File.WriteAllTextAsync(path, RecipeJson.SerializeMany(recipes));

        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = "Backup ricettario",
            File = new ShareFile(path, "application/json"),
        });
    }

    public async Task<int?> ImportAsync()
    {
        var file = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "Scegli il file di backup",
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.Android] = ["application/json", "text/plain", "application/octet-stream"],
            }),
        });
        if (file is null) return null;

        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream);
        var recipes = RecipeJson.DeserializeMany(await reader.ReadToEndAsync());
        return await repository.ImportManyAsync(recipes);
    }
}
