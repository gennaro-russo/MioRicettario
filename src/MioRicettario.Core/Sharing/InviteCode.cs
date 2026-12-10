using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MioRicettario.Core.Sharing;

/// <summary>Contenuto di un invito: quale cartella usare e chi invita.</summary>
public sealed class InvitePayload
{
    [JsonPropertyName("folderId")] public string FolderId { get; set; } = "";
    [JsonPropertyName("ownerName")] public string? OwnerName { get; set; }
    [JsonPropertyName("invitedEmail")] public string? InvitedEmail { get; set; }
    [JsonPropertyName("expiresAtUtc")] public DateTime ExpiresAtUtc { get; set; }
}

/// <summary>
/// Codice di attivazione del ricettario condiviso, es. "K7PQ-4M9X".
/// Chi invita condivide la cartella Drive con l'email dell'invitato (Google gli manda un'email)
/// e salva nella cartella un file d'invito cifrato con il codice. Il codice si manda su un altro canale
/// (WhatsApp, SMS, a voce): serve sia l'accesso alla cartella sia il codice.
/// </summary>
public static class InviteCode
{
    // Niente 0/O, 1/I/L: si dettano senza equivoci.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int Iterations = 100_000;
    public const string FilePrefix = "invito-";

    public static string Generate()
    {
        Span<char> chars = stackalloc char[8];
        for (var i = 0; i < chars.Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return $"{new string(chars[..4])}-{new string(chars[4..])}";
    }

    /// <summary>Accetta il codice scritto in minuscolo, con spazi o senza trattino. Null se non è un codice valido.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var clean = new string(input.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (clean.Length != 8 || clean.Any(c => !Alphabet.Contains(c))) return null;
        return $"{clean[..4]}-{clean[4..]}";
    }

    /// <summary>Nome del file d'invito: dipende dal codice ma non lo rivela.</summary>
    public static string FileNameFor(string code)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("MioRicettario-invito|" + code));
        return FilePrefix + Convert.ToHexString(hash)[..16].ToLowerInvariant() + ".json";
    }

    public static string Encrypt(InvitePayload payload, string code)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = Rfc2898DeriveBytes.Pbkdf2(code, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var plain = JsonSerializer.SerializeToUtf8Bytes(payload);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag);

        return JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["v"] = "1",
            ["salt"] = Convert.ToBase64String(salt),
            ["nonce"] = Convert.ToBase64String(nonce),
            ["tag"] = Convert.ToBase64String(tag),
            ["data"] = Convert.ToBase64String(cipher),
        });
    }

    /// <summary>Decifra il file d'invito. Null se il codice è sbagliato o il file non è valido.</summary>
    public static InvitePayload? Decrypt(string json, string code)
    {
        try
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
            var salt = Convert.FromBase64String(d["salt"]);
            var nonce = Convert.FromBase64String(d["nonce"]);
            var tag = Convert.FromBase64String(d["tag"]);
            var cipher = Convert.FromBase64String(d["data"]);
            var key = Rfc2898DeriveBytes.Pbkdf2(code, salt, Iterations, HashAlgorithmName.SHA256, 32);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(key, 16)) aes.Decrypt(nonce, cipher, tag, plain);
            return JsonSerializer.Deserialize<InvitePayload>(plain);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException or KeyNotFoundException or ArgumentException)
        {
            return null;
        }
    }
}
