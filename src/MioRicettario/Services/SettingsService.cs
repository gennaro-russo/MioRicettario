using MioRicettario.Core.Ai;
using MioRicettario.Core.Models;

namespace MioRicettario.Services;

/// <summary>Impostazioni: le preferenze in Preferences, le chiavi segrete in SecureStorage.</summary>
public sealed class SettingsService
{
    private const string AiKeySecret = "ai_api_key_";

    public AiProvider AiProvider
    {
        get => (AiProvider)Preferences.Default.Get(nameof(AiProvider), (int)AiProvider.Nessuno);
        set => Preferences.Default.Set(nameof(AiProvider), (int)value);
    }

    public AiMode AiMode
    {
        get => (AiMode)Preferences.Default.Get(nameof(AiMode), (int)AiMode.SeServe);
        set => Preferences.Default.Set(nameof(AiMode), (int)value);
    }

    public string AiModel
    {
        get => Preferences.Default.Get(nameof(AiModel) + AiProvider, "");
        set => Preferences.Default.Set(nameof(AiModel) + AiProvider, value ?? "");
    }

    public bool AutoSync
    {
        get => Preferences.Default.Get(nameof(AutoSync), true);
        set => Preferences.Default.Set(nameof(AutoSync), value);
    }

    public DateTime? LastSyncUtc
    {
        get
        {
            var ticks = Preferences.Default.Get(nameof(LastSyncUtc), 0L);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
        set => Preferences.Default.Set(nameof(LastSyncUtc), value?.Ticks ?? 0L);
    }

    public string? DriveFolderId
    {
        get => Preferences.Default.Get<string?>(nameof(DriveFolderId), null);
        set => Preferences.Default.Set(nameof(DriveFolderId), value);
    }

    /// <summary>Client ID di Google inserito dalle Impostazioni (alternativa a GoogleOAuthConfig.cs).</summary>
    public string? GoogleClientId
    {
        get => Preferences.Default.Get<string?>(nameof(GoogleClientId), null);
        set => Preferences.Default.Set(nameof(GoogleClientId), string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    /// <summary>Ricettario condiviso con altri account Google (richiede l'accesso completo a Drive).</summary>
    public bool SharedMode
    {
        get => Preferences.Default.Get(nameof(SharedMode), false);
        set => Preferences.Default.Set(nameof(SharedMode), value);
    }

    /// <summary>L'accesso attuale a Google è stato fatto con i permessi per il ricettario condiviso.</summary>
    public bool GoogleFullScope
    {
        get => Preferences.Default.Get(nameof(GoogleFullScope), false);
        set => Preferences.Default.Set(nameof(GoogleFullScope), value);
    }

    public string? GoogleEmail
    {
        get => Preferences.Default.Get<string?>(nameof(GoogleEmail), null);
        set => Preferences.Default.Set(nameof(GoogleEmail), value);
    }

    /// <summary>Dopo ogni sincronizzazione revisiona con l'AI le ricette non ancora revisionate.</summary>
    public bool AiAutoReview
    {
        get => Preferences.Default.Get(nameof(AiAutoReview), true);
        set => Preferences.Default.Set(nameof(AiAutoReview), value);
    }

    /// <summary>True se la cartella in uso è mia (nel ricettario di famiglia la revisione AI la fa solo chi lo possiede).</summary>
    public bool IsFolderOwner
    {
        get => Preferences.Default.Get(nameof(IsFolderOwner), true);
        set => Preferences.Default.Set(nameof(IsFolderOwner), value);
    }

    /// <summary>Revisioni AI fatte oggi (per restare nei limiti gratuiti).</summary>
    public int AiReviewsToday
    {
        get => Preferences.Default.Get(nameof(AiReviewsDay), "") == DateTime.Now.ToString("yyyy-MM-dd")
            ? Preferences.Default.Get(nameof(AiReviewsToday), 0) : 0;
        set
        {
            Preferences.Default.Set(nameof(AiReviewsDay), DateTime.Now.ToString("yyyy-MM-dd"));
            Preferences.Default.Set(nameof(AiReviewsToday), value);
        }
    }
    private const string AiReviewsDay = nameof(AiReviewsDay);

    /// <summary>Ricettario condiviso: usa in automatico l'AI (chiave e modello) di chi ha invitato.</summary>
    public bool UseSharedAi
    {
        get => Preferences.Default.Get(nameof(UseSharedAi), true);
        set => Preferences.Default.Set(nameof(UseSharedAi), value);
    }

    /// <summary>Chi fornisce l'AI condivisa in uso (es. "Gennaro"), null se l'AI è la propria.</summary>
    public string? SharedAiOwner
    {
        get => Preferences.Default.Get<string?>(nameof(SharedAiOwner), null);
        set => Preferences.Default.Set(nameof(SharedAiOwner), value);
    }

    /// <summary>Ultime impostazioni condivise scritte o applicate (per non riscriverle a ogni sincronizzazione).</summary>
    public string? LastSharedSettingsJson
    {
        get => Preferences.Default.Get<string?>(nameof(LastSharedSettingsJson), null);
        set => Preferences.Default.Set(nameof(LastSharedSettingsJson), value);
    }

    /// <summary>Client ID di Google in uso: quello inserito nell'app o, se manca, quello compilato nell'APK.</summary>
    public string? EffectiveGoogleClientId =>
        !string.IsNullOrWhiteSpace(GoogleClientId) ? GoogleAuthService.NormalizeClientId(GoogleClientId!)
        : GoogleOAuthConfig.IsConfigured ? GoogleOAuthConfig.ClientId : null;

    /// <summary>Altezza del video nel dettaglio ricetta (frazione dello schermo in verticale).</summary>
    public double VideoHeightRatio
    {
        get => Preferences.Default.Get(nameof(VideoHeightRatio), 0.42);
        set => Preferences.Default.Set(nameof(VideoHeightRatio), Math.Clamp(value, 0.2, 0.7));
    }

    // ---------- Portate, tipologie, etichette (modificabili dalle Impostazioni) ----------

    public IReadOnlyList<string> Courses
    {
        get => GetList(nameof(Courses), Taxonomy.DefaultCourses);
        set => SetList(nameof(Courses), value);
    }

    public IReadOnlyList<string> Diets
    {
        get => GetList(nameof(Diets), Taxonomy.DefaultDiets);
        set => SetList(nameof(Diets), value);
    }

    public IReadOnlyList<string> TagList
    {
        get => GetList(nameof(TagList), Taxonomy.DefaultTags);
        set => SetList(nameof(TagList), value);
    }

    /// <summary>Gruppi di ricette che l'utente ha indicato come "non sono doppioni".</summary>
    public HashSet<string> IgnoredDuplicates
    {
        get => (Preferences.Default.Get<string?>(nameof(IgnoredDuplicates), null) ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        set => Preferences.Default.Set(nameof(IgnoredDuplicates), string.Join("\n", value));
    }

    public TaxonomyLists GetTaxonomy() => new(Courses, Diets, TagList);

    public void ResetTaxonomy()
    {
        Preferences.Default.Remove(nameof(Courses));
        Preferences.Default.Remove(nameof(Diets));
        Preferences.Default.Remove(nameof(TagList));
    }

    private static IReadOnlyList<string> GetList(string key, IReadOnlyList<string> defaults)
    {
        var raw = Preferences.Default.Get<string?>(key, null);
        if (string.IsNullOrWhiteSpace(raw)) return defaults;
        return raw.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void SetList(string key, IEnumerable<string> values) =>
        Preferences.Default.Set(key, string.Join("\n", values.Select(v => v.Trim()).Where(v => v.Length > 0)));

    public async Task<string> GetAiKeyAsync(AiProvider provider)
    {
        try { return await SecureStorage.Default.GetAsync(AiKeySecret + provider) ?? ""; }
        catch (Exception) { return ""; }
    }

    public async Task SetAiKeyAsync(AiProvider provider, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) SecureStorage.Default.Remove(AiKeySecret + provider);
        else await SecureStorage.Default.SetAsync(AiKeySecret + provider, key.Trim());
    }

    public async Task<AiSettings> GetAiSettingsAsync()
    {
        var provider = AiProvider;
        var key = provider == AiProvider.Nessuno ? "" : await GetAiKeyAsync(provider);
        return new AiSettings(provider, key, AiModel, AiMode);
    }
}
