using System.Text.Json.Serialization;

namespace MioRicettario.Core.Models;

public enum RecipeSource
{
    Manuale = 0,
    GialloZafferano = 1,
    Instagram = 2,
    Web = 3,
    YouTube = 4,
    Facebook = 5,
}

/// <summary>
/// Una ricetta. È anche il formato dei file JSON salvati su Google Drive.
/// </summary>
public sealed class Recipe
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = "";
    public string? Description { get; set; }

    public RecipeSource Source { get; set; } = RecipeSource.Manuale;
    public string? SourceUrl { get; set; }
    public string? Author { get; set; }

    /// <summary>Chi ha aggiunto la ricetta al ricettario condiviso (email Google).</summary>
    public string? AddedBy { get; set; }

    /// <summary>Foto principale: indirizzo web oppure foto caricata dall'utente ("data:image/jpeg;base64,…").</summary>
    public string? ImageUrl { get; set; }

    /// <summary>Foto dei passaggi: chiave = posizione del passaggio in <see cref="Steps"/>, valore come ImageUrl.</summary>
    public Dictionary<int, string> StepPhotos { get; set; } = [];

    /// <summary>Video diretto (mp4 o HLS .m3u8), riprodotto con il player HTML5.</summary>
    public string? VideoUrl { get; set; }

    /// <summary>Pagina di embed (Instagram, YouTube), caricata nel WebView.</summary>
    public string? VideoEmbedUrl { get; set; }

    public int? Servings { get; set; }
    public int? PrepMinutes { get; set; }
    public int? CookMinutes { get; set; }

    /// <summary>Portate: Antipasti, Primi, Secondi, Dolci… Una ricetta può stare in più portate (vedi <see cref="Taxonomy"/>).</summary>
    public List<string> Categories { get; set; } = [];

    /// <summary>
    /// Prima portata. Resta nel JSON per compatibilità con le versioni precedenti dell'app:
    /// in lettura aggiunge la portata se manca, null non cancella niente. Per modificare usa <see cref="Categories"/>.
    /// </summary>
    public string? Category
    {
        get => Categories.FirstOrDefault();
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var v = value.Trim();
            if (!Categories.Any(c => string.Equals(c, v, StringComparison.CurrentCultureIgnoreCase))) Categories.Insert(0, v);
        }
    }

    /// <summary>True se la ricetta appartiene alla portata indicata.</summary>
    public bool HasCategory(string? name) =>
        !string.IsNullOrWhiteSpace(name) && Categories.Any(c => string.Equals(c.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Imposta le portate eliminando vuoti e doppioni.</summary>
    public void SetCategories(IEnumerable<string?> names) =>
        Categories = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Tipologia: Carne, Pesce, Vegetariano, Vegano…</summary>
    public string? Diet { get; set; }

    /// <summary>Etichette: Fit, Natale, Pasqua, Estate…</summary>
    public List<string> Tags { get; set; } = [];

    public List<string> Ingredients { get; set; } = [];
    public List<string> Steps { get; set; } = [];
    public string? Notes { get; set; }

    /// <summary>Ricette collegate (es. la frolla usata in una crostata). Il collegamento vale nei due sensi.</summary>
    public List<Guid> LinkedRecipeIds { get; set; } = [];

    /// <summary>Testo originale da cui è stata ricavata la ricetta (didascalia, messaggio): serve per rielaborarla.</summary>
    public string? SourceText { get; set; }

    public bool IsFavorite { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Quando la ricetta è stata revisionata con l'AI (null = mai). Sincronizzato: ogni ricetta si revisiona una volta sola.</summary>
    public DateTime? AiReviewedAtUtc { get; set; }

    /// <summary>Le ricette eliminate restano come "lapide" per propagare l'eliminazione agli altri dispositivi.</summary>
    public bool IsDeleted { get; set; }

    /// <summary>Id del file su Google Drive. Solo locale, non viene serializzato.</summary>
    [JsonIgnore]
    public string? RemoteId { get; set; }

    [JsonIgnore]
    public bool HasVideo => !string.IsNullOrWhiteSpace(VideoUrl) || !string.IsNullOrWhiteSpace(VideoEmbedUrl);

    [JsonIgnore]
    public int? TotalMinutes => PrepMinutes is null && CookMinutes is null ? null : (PrepMinutes ?? 0) + (CookMinutes ?? 0);

    public void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    public Recipe Clone() => RecipeJson.Deserialize(RecipeJson.Serialize(this))! .WithRemoteId(RemoteId);

    private Recipe WithRemoteId(string? remoteId)
    {
        RemoteId = remoteId;
        return this;
    }
}
