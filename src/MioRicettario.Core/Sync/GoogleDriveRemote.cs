using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MioRicettario.Core.Models;

namespace MioRicettario.Core.Sync;

/// <summary>
/// Salva le ricette su Google Drive, un file JSON per ricetta, nella cartella "MioRicettario".
/// Usa lo scope drive.file: l'app vede solo i file che ha creato lei.
/// </summary>
public sealed record DriveFolderInfo(string Id, string Name, string? OwnerEmail, string? OwnerName, bool CanEdit, string Link);

public sealed class GoogleDriveRemote(HttpClient http, Func<CancellationToken, Task<string>> accessTokenProvider,
    Func<string?> getFolderId, Action<string> setFolderId, Func<bool>? preferSharedFolder = null) : ISyncRemote
{
    public const string FolderName = "MioRicettario";
    private const string Api = "https://www.googleapis.com/drive/v3";
    private const string UploadApi = "https://www.googleapis.com/upload/drive/v3";

    public async Task<IReadOnlyList<RemoteRecipeInfo>> ListAsync(CancellationToken ct)
    {
        var folderId = await EnsureFolderAsync(ct);
        var result = new List<RemoteRecipeInfo>();
        string? pageToken = null;

        do
        {
            var q = Uri.EscapeDataString($"'{folderId}' in parents and trashed = false");
            var url = $"{Api}/files?q={q}&pageSize=1000&spaces=drive&fields=nextPageToken,files(id,name,modifiedTime,appProperties)"
                      + (pageToken is null ? "" : "&pageToken=" + Uri.EscapeDataString(pageToken));
            JsonNode? node;
            try { node = await SendJsonAsync(HttpMethod.Get, url, null, ct); }
            catch (DriveException ex) when (ex.Status == HttpStatusCode.NotFound)
            {
                // La cartella in uso non esiste più (eliminata da Drive): la ricerco alla prossima sincronizzazione.
                // Solo qui: un 404 su un singolo file NON deve far cambiare cartella.
                setFolderId("");
                throw;
            }

            foreach (var f in node?["files"]?.AsArray() ?? [])
            {
                if (f is null) continue;
                var id = f["id"]!.GetValue<string>();
                var props = f["appProperties"];
                var recipeIdText = props?["recipeId"]?.GetValue<string>()
                                   ?? Path.GetFileNameWithoutExtension(f["name"]?.GetValue<string>() ?? "");
                if (!Guid.TryParse(recipeIdText, out var recipeId)) continue;

                var updatedText = props?["updatedAt"]?.GetValue<string>() ?? f["modifiedTime"]?.GetValue<string>();
                var updated = DateTime.TryParse(updatedText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;

                result.Add(new RemoteRecipeInfo(id, recipeId, updated));
            }

            pageToken = node?["nextPageToken"]?.GetValue<string>();
        } while (pageToken is not null);

        return result;
    }

    public async Task<Recipe> DownloadAsync(string remoteId, CancellationToken ct)
    {
        using var req = await CreateRequestAsync(HttpMethod.Get, $"{Api}/files/{remoteId}?alt=media", ct);
        using var resp = await http.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        return RecipeJson.Deserialize(json) ?? throw new InvalidOperationException("File ricetta non valido.");
    }

    public async Task<string> UploadAsync(Recipe recipe, string? remoteId, CancellationToken ct)
    {
        var folderId = await EnsureFolderAsync(ct);
        var appProperties = new JsonObject
        {
            ["recipeId"] = recipe.Id.ToString(),
            ["updatedAt"] = recipe.UpdatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        };

        var metadata = new JsonObject
        {
            ["name"] = $"{recipe.Id}.json",
            ["mimeType"] = "application/json",
            ["appProperties"] = appProperties,
        };
        if (remoteId is null) metadata["parents"] = new JsonArray(folderId);

        var url = remoteId is null
            ? $"{UploadApi}/files?uploadType=multipart&fields=id"
            : $"{UploadApi}/files/{remoteId}?uploadType=multipart&fields=id";

        var content = new MultipartContent("related");
        content.Add(new StringContent(metadata.ToJsonString(), Encoding.UTF8, "application/json"));
        content.Add(new StringContent(RecipeJson.Serialize(recipe), Encoding.UTF8, "application/json"));

        try
        {
            var node = await SendJsonAsync(remoteId is null ? HttpMethod.Post : HttpMethod.Patch, url, content, ct);
            return node?["id"]?.GetValue<string>() ?? throw new InvalidOperationException("Drive non ha restituito l'id del file.");
        }
        catch (DriveException ex) when (remoteId is not null && ex.Status == HttpStatusCode.NotFound)
        {
            // Il file è stato cancellato a mano da Drive: lo ricreo.
            return await UploadAsync(recipe, null, ct);
        }
    }

    // ---------- File "di servizio" nella cartella (lista della spesa, impostazioni condivise, inviti) ----------

    /// <summary>Id della cartella in uso (la crea se serve).</summary>
    public Task<string> GetCurrentFolderIdAsync(CancellationToken ct = default) => EnsureFolderAsync(ct);

    /// <summary>Legge un file JSON per nome dalla cartella indicata (o da quella in uso). Null se non esiste.</summary>
    public async Task<string?> ReadNamedFileAsync(string name, string? folderId = null, CancellationToken ct = default,
        string? ownerEmail = null)
    {
        var id = await FindNamedFileIdAsync(name, folderId ?? await EnsureFolderAsync(ct), ct, ownerEmail);
        if (id is null) return null;
        using var req = await CreateRequestAsync(HttpMethod.Get, $"{Api}/files/{id}?alt=media", ct);
        using var resp = await http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadAsStringAsync(ct);
    }

    /// <summary>Crea o sovrascrive un file JSON con questo nome nella cartella indicata (o in quella in uso).</summary>
    public async Task WriteNamedFileAsync(string name, string json, string? folderId = null, CancellationToken ct = default)
    {
        var folder = folderId ?? await EnsureFolderAsync(ct);
        var existing = await FindNamedFileIdAsync(name, folder, ct);
        var metadata = new JsonObject { ["name"] = name, ["mimeType"] = "application/json" };
        if (existing is null) metadata["parents"] = new JsonArray(folder);

        var url = existing is null
            ? $"{UploadApi}/files?uploadType=multipart&fields=id"
            : $"{UploadApi}/files/{existing}?uploadType=multipart&fields=id";
        var content = new MultipartContent("related");
        content.Add(new StringContent(metadata.ToJsonString(), Encoding.UTF8, "application/json"));
        content.Add(new StringContent(json, Encoding.UTF8, "application/json"));
        await SendJsonAsync(existing is null ? HttpMethod.Post : HttpMethod.Patch, url, content, ct);
    }

    /// <summary>Elimina (sposta nel cestino) un file per nome, se c'è.</summary>
    public async Task DeleteNamedFileAsync(string name, string? folderId = null, CancellationToken ct = default)
    {
        var id = await FindNamedFileIdAsync(name, folderId ?? await EnsureFolderAsync(ct), ct);
        if (id is null) return;
        try
        {
            var body = new StringContent("""{"trashed":true}""", Encoding.UTF8, "application/json");
            await SendJsonAsync(HttpMethod.Patch, $"{Api}/files/{id}?fields=id", body, ct);
        }
        catch (DriveException) { /* senza permessi sul file: pazienza, scade da solo */ }
    }

    /// <param name="ownerEmail">Se indicato, considera solo i file creati da questa persona (es. il proprietario della cartella).</param>
    private async Task<string?> FindNamedFileIdAsync(string name, string folderId, CancellationToken ct, string? ownerEmail = null)
    {
        var q = Uri.EscapeDataString($"name = '{name.Replace("'", "\\'")}' and '{folderId}' in parents and trashed = false");
        var node = await SendJsonAsync(HttpMethod.Get, $"{Api}/files?q={q}&spaces=drive&fields=files(id,owners(emailAddress))&orderBy=modifiedTime desc", null, ct);
        return (node?["files"]?.AsArray() ?? [])
            .FirstOrDefault(f => ownerEmail is null || (f?["owners"]?.AsArray() ?? []).Any(o =>
                string.Equals(o?["emailAddress"]?.GetValue<string>(), ownerEmail, StringComparison.OrdinalIgnoreCase)))
            ?["id"]?.GetValue<string>();
    }

    /// <summary>Tutte le cartelle "MioRicettario" condivise con me in cui posso scrivere.</summary>
    public async Task<IReadOnlyList<string>> FindSharedFolderIdsAsync(CancellationToken ct = default)
    {
        var qs = Uri.EscapeDataString($"name = '{FolderName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false and sharedWithMe = true");
        var shared = await SendJsonAsync(HttpMethod.Get, $"{Api}/files?q={qs}&spaces=drive&fields=files(id,capabilities/canAddChildren)", null, ct);
        return (shared?["files"]?.AsArray() ?? [])
            .Where(f => f?["capabilities"]?["canAddChildren"]?.GetValue<bool>() == true)
            .Select(f => f!["id"]!.GetValue<string>()).ToList();
    }

    private async Task<string> EnsureFolderAsync(CancellationToken ct)
    {
        var cached = getFolderId();
        if (!string.IsNullOrEmpty(cached)) return cached;

        string? id = null;

        // Ricettario condiviso: prima cerco una cartella "MioRicettario" che qualcuno ha condiviso con me.
        if (preferSharedFolder?.Invoke() == true)
            id = await FindSharedFolderIdAsync(ct);

        if (id is null)
        {
            var q = Uri.EscapeDataString($"name = '{FolderName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false and 'me' in owners");
            var found = await SendJsonAsync(HttpMethod.Get, $"{Api}/files?q={q}&spaces=drive&fields=files(id)", null, ct);
            id = found?["files"]?.AsArray().FirstOrDefault()?["id"]?.GetValue<string>();
        }

        if (id is null)
        {
            var body = new JsonObject { ["name"] = FolderName, ["mimeType"] = "application/vnd.google-apps.folder" };
            var created = await SendJsonAsync(HttpMethod.Post, $"{Api}/files?fields=id",
                new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            id = created?["id"]?.GetValue<string>() ?? throw new InvalidOperationException("Impossibile creare la cartella su Drive.");
        }

        setFolderId(id);
        return id;
    }

    // ---------- Condivisione ----------

    /// <summary>
    /// Ricettario condiviso: se qualcuno mi ha condiviso una cartella "MioRicettario" in cui posso scrivere
    /// e sto usando una cartella diversa (es. la mia, creata prima dell'invito), passo a quella condivisa.
    /// Restituisce true se ha cambiato cartella.
    /// </summary>
    public async Task<bool> SwitchToSharedFolderIfAvailableAsync(CancellationToken ct = default)
    {
        if (preferSharedFolder?.Invoke() != true) return false;
        var shared = await FindSharedFolderIdAsync(ct);
        if (shared is null || shared == getFolderId()) return false;

        // Se la cartella in uso è già una cartella condivisa con me (scelta col link), la lascio stare.
        var current = getFolderId();
        if (!string.IsNullOrEmpty(current))
        {
            try
            {
                var info = await GetFolderInfoAsync(current, ct);
                if (info.OwnerEmail is not null && !await IsMeAsync(info.OwnerEmail, ct)) return false;
            }
            catch (DriveException) { /* cartella sparita: passo a quella condivisa */ }
        }

        setFolderId(shared);
        return true;
    }

    private async Task<string?> FindSharedFolderIdAsync(CancellationToken ct)
    {
        var qs = Uri.EscapeDataString($"name = '{FolderName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false and sharedWithMe = true");
        var shared = await SendJsonAsync(HttpMethod.Get, $"{Api}/files?q={qs}&spaces=drive&fields=files(id,capabilities/canAddChildren)", null, ct);
        return shared?["files"]?.AsArray()
            .FirstOrDefault(f => f?["capabilities"]?["canAddChildren"]?.GetValue<bool>() == true)?["id"]?.GetValue<string>();
    }

    private string? _myEmail;

    private async Task<bool> IsMeAsync(string email, CancellationToken ct)
    {
        if (_myEmail is null)
        {
            var about = await SendJsonAsync(HttpMethod.Get, $"{Api}/about?fields=user(emailAddress)", null, ct);
            _myEmail = about?["user"]?["emailAddress"]?.GetValue<string>() ?? "";
        }
        return string.Equals(_myEmail, email, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Informazioni sulla cartella in uso (crea quella personale se non esiste).</summary>
    public async Task<DriveFolderInfo> GetFolderInfoAsync(CancellationToken ct = default)
    {
        var id = await EnsureFolderAsync(ct);
        return await GetFolderInfoAsync(id, ct);
    }

    public async Task<DriveFolderInfo> GetFolderInfoAsync(string folderId, CancellationToken ct = default)
    {
        var node = await SendJsonAsync(HttpMethod.Get,
            $"{Api}/files/{folderId}?fields=id,name,mimeType,owners(emailAddress,displayName),capabilities/canAddChildren,webViewLink", null, ct);
        if (node?["mimeType"]?.GetValue<string>() != "application/vnd.google-apps.folder")
            throw new InvalidOperationException("Il link non è di una cartella di Google Drive.");
        var owner = node["owners"]?.AsArray().FirstOrDefault();
        return new DriveFolderInfo(
            node["id"]!.GetValue<string>(),
            node["name"]?.GetValue<string>() ?? FolderName,
            owner?["emailAddress"]?.GetValue<string>(),
            owner?["displayName"]?.GetValue<string>(),
            node["capabilities"]?["canAddChildren"]?.GetValue<bool>() == true,
            node["webViewLink"]?.GetValue<string>() ?? $"https://drive.google.com/drive/folders/{folderId}");
    }

    /// <summary>Invita una persona come "Editor" della cartella: potrà leggere e aggiungere ricette.</summary>
    public async Task ShareFolderAsync(string email, CancellationToken ct = default)
    {
        var id = await EnsureFolderAsync(ct);
        var body = new JsonObject { ["type"] = "user", ["role"] = "writer", ["emailAddress"] = email.Trim() };
        var message = Uri.EscapeDataString("Ti ho condiviso il mio ricettario: installa MioRicettario e attiva \"Ricettario condiviso\" nelle Impostazioni.");
        await SendJsonAsync(HttpMethod.Post, $"{Api}/files/{id}/permissions?sendNotificationEmail=true&emailMessage={message}",
            new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
    }

    /// <summary>Usa una cartella indicata con il suo link (condivisa da un'altra persona).</summary>
    public async Task<DriveFolderInfo> UseFolderAsync(string linkOrId, CancellationToken ct = default)
    {
        var id = ExtractFolderId(linkOrId) ?? throw new InvalidOperationException("Link della cartella non valido.");
        var info = await GetFolderInfoAsync(id, ct);
        if (!info.CanEdit) throw new InvalidOperationException("Puoi solo leggere questa cartella: chiedi di essere invitato come Editor.");
        setFolderId(info.Id);
        return info;
    }

    public static string? ExtractFolderId(string? linkOrId)
    {
        if (string.IsNullOrWhiteSpace(linkOrId)) return null;
        var t = linkOrId.Trim();
        var m = System.Text.RegularExpressions.Regex.Match(t, @"(?:folders/|[?&]id=)([A-Za-z0-9_-]{10,})");
        if (m.Success) return m.Groups[1].Value;
        return System.Text.RegularExpressions.Regex.IsMatch(t, @"^[A-Za-z0-9_-]{10,}$") ? t : null;
    }

    private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string url, CancellationToken ct)
    {
        var token = await accessTokenProvider(ct);
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private async Task<JsonNode?> SendJsonAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct)
    {
        using var req = await CreateRequestAsync(method, url, ct);
        req.Content = content;
        using var resp = await http.SendAsync(req, ct);
        await EnsureSuccessAsync(resp, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        var body = await resp.Content.ReadAsStringAsync(ct);
        string? message = null;
        try { message = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>(); }
        catch (JsonException) { }

        throw new DriveException(resp.StatusCode, message ?? $"Errore Google Drive {(int)resp.StatusCode}");
    }
}

public sealed class DriveException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}
