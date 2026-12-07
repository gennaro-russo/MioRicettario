using MioRicettario.Core.Models;

namespace MioRicettario.Services;

/// <summary>
/// Foto scattate o scelte dalla galleria: le ridimensiono e le comprimo (JPEG) e le salvo dentro la
/// ricetta, così viaggiano con la sincronizzazione, i backup e i PDF senza file separati.
/// </summary>
public sealed class PhotoService
{
    /// <summary>Chiede da dove prendere la foto e restituisce il data URI, "" per rimuoverla, null se annullato.</summary>
    public async Task<string?> ChooseAsync(string title, bool hasPhoto, int maxSize = 1280)
    {
        const string gallery = "Scegli dalla galleria";
        const string camera = "Scatta una foto";
        const string remove = "Rimuovi la foto";
        var options = new List<string> { gallery };
        if (MediaPicker.Default.IsCaptureSupported) options.Add(camera);

        var choice = await Shell.Current.DisplayActionSheetAsync(title, "Annulla", hasPhoto ? remove : null, [.. options]);
        try
        {
            switch (choice)
            {
                case remove: return "";
                case gallery:
                {
                    var files = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { Title = title, SelectionLimit = 1 });
                    var file = files?.FirstOrDefault();
                    return file is null ? null : await ToDataUriAsync(file, maxSize);
                }
                case camera:
                {
                    if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
                    {
                        await Shell.Current.DisplayAlertAsync("Fotocamera", "Serve il permesso di usare la fotocamera.", "OK");
                        return null;
                    }
                    var file = await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = title });
                    return file is null ? null : await ToDataUriAsync(file, maxSize);
                }
                default: return null;
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Foto", "Non riesco a caricare la foto: " + ex.Message, "OK");
            return null;
        }
    }

    private static async Task<string> ToDataUriAsync(FileResult file, int maxSize)
    {
        await using var stream = await file.OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        var bytes = ms.ToArray();
        return RecipePhotos.ToDataUri(await Task.Run(() => Shrink(bytes, maxSize)));
    }

    /// <summary>Ridimensiona al lato massimo indicato, raddrizza secondo l'EXIF e comprime in JPEG.</summary>
    private static byte[] Shrink(byte[] original, int maxSize)
    {
#if ANDROID
        var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
        Android.Graphics.BitmapFactory.DecodeByteArray(original, 0, original.Length, bounds);
        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= maxSize) sample *= 2;

        using var decoded = Android.Graphics.BitmapFactory.DecodeByteArray(original, 0, original.Length,
            new Android.Graphics.BitmapFactory.Options { InSampleSize = sample })
            ?? throw new InvalidOperationException("Formato immagine non supportato.");

        var scale = Math.Min(1f, maxSize / (float)Math.Max(decoded.Width, decoded.Height));
        var matrix = new Android.Graphics.Matrix();
        matrix.PostScale(scale, scale);
        matrix.PostRotate(ExifRotation(original));
        using var final = Android.Graphics.Bitmap.CreateBitmap(decoded, 0, 0, decoded.Width, decoded.Height, matrix, true);

        using var output = new MemoryStream();
        final.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, 78, output);
        return output.ToArray();
#else
        return original;
#endif
    }

#if ANDROID
    private static float ExifRotation(byte[] jpeg)
    {
        try
        {
            using var input = new MemoryStream(jpeg);
            var exif = new AndroidX.ExifInterface.Media.ExifInterface(input);
            return exif.GetAttributeInt(AndroidX.ExifInterface.Media.ExifInterface.TagOrientation, 1) switch
            {
                6 => 90,
                3 => 180,
                8 => 270,
                _ => 0,
            };
        }
        catch (Exception)
        {
            return 0;
        }
    }
#endif
}
