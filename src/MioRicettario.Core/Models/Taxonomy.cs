using MioRicettario.Core.Text;

namespace MioRicettario.Core.Models;

/// <summary>
/// Portate, tipologie ed etichette. Le liste predefinite si possono modificare dalle Impostazioni;
/// il riconoscimento automatico usa le parole chiave qui sotto.
/// </summary>
public static class Taxonomy
{
    public static readonly IReadOnlyList<string> DefaultCourses =
    [
        "Antipasti", "Primi", "Secondi", "Contorni", "Piatti unici",
        "Pizze e lievitati", "Pane", "Dolci", "Salse e condimenti", "Bevande", "Colazione",
    ];

    public static readonly IReadOnlyList<string> DefaultDiets =
    [
        "Carne", "Pesce", "Terra e mare", "Vegetariano", "Vegano",
    ];

    public static readonly IReadOnlyList<string> DefaultTags =
    [
        "Fit", "Veloce", "Economica", "Per bambini", "Senza glutine", "Senza lattosio",
        "Natale", "Capodanno", "Carnevale", "San Valentino", "Pasqua", "Halloween",
        "Estate", "Inverno", "Friggitrice ad aria", "Bimby", "Pranzo al sacco",
    ];

    // ---------- Portata ----------

    private static readonly (string Course, string[] Keys)[] CourseKeywords =
    [
        ("Antipasti", ["antipast", "finger food", "aperitiv", "stuzzichin", "appetizer", "starter"]),
        ("Primi", ["primi", "primo", "pasta", "risott", "zupp", "minestr", "vellutat", "gnocchi", "lasagn", "ravioli"]),
        ("Secondi", ["secondi", "secondo", "main course", "main dish"]),
        ("Contorni", ["contorn", "side dish", "insalat"]),
        ("Piatti unici", ["piatto unico", "piatti unici", "one pot"]),
        ("Pizze e lievitati", ["pizz", "focacc", "lievitat", "calzon", "panzerott", "brioche salat"]),
        ("Pane", ["pane", "panin", "bread", "grissin", "piadin"]),
        ("Dolci", ["dolc", "dessert", "torta", "biscott", "crostat", "tiramis", "cheesecake", "muffin", "plumcake", "gelato", "semifredd", "pasticceri", "cake", "cookie"]),
        ("Salse e condimenti", ["salsa", "salse", "sugo", "condiment", "pesto", "maionese", "ragù", "ragu"]),
        ("Bevande", ["bevand", "cocktail", "drink", "frullat", "smoothie", "liquor", "tisana"]),
        ("Colazione", ["colazion", "breakfast", "pancake", "porridge", "overnight"]),
    ];

    /// <summary>Traduce una categoria trovata sul sito (es. "Primi piatti") nella portata dell'app.</summary>
    public static string? MapCourse(string? raw, IEnumerable<string>? courses = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var list = (courses ?? DefaultCourses).ToList();
        var norm = TextUtils.NormalizeForSearch(raw);

        // Corrispondenza esatta con una portata dell'utente.
        var exact = list.FirstOrDefault(c => TextUtils.NormalizeForSearch(c) == norm);
        if (exact is not null) return exact;

        foreach (var (course, keys) in CourseKeywords)
        {
            if (!list.Contains(course)) continue;
            if (keys.Any(k => norm.Contains(TextUtils.NormalizeForSearch(k)))) return course;
        }
        return null;
    }

    /// <summary>Ricava la portata dal titolo quando il sito non la indica.</summary>
    public static string? GuessCourse(Recipe r, IEnumerable<string>? courses = null) =>
        MapCourse(r.Category, courses) ?? MapCourse(r.Title, courses);

    // ---------- Tipologia ----------

    private static readonly string[] MeatWords =
    [
        "carne", "manzo", "vitello", "maiale", "pollo", "tacchino", "agnello", "coniglio", "anatra",
        "salsiccia", "salsicce", "guanciale", "pancetta", "prosciutto", "speck", "salame", "mortadella",
        "bresaola", "wurstel", "würstel", "macinato", "lardo", "nduja", "'nduja", "cotechino", "zampone",
        "bacon", "hamburger", "polpette di carne", "arrosto", "bistecca", "fesa", "lonza", "cinghiale",
        "chicken", "beef", "pork", "ham", "brodo di carne", "strutto",
    ];

    private static readonly string[] FishWords =
    [
        "pesce", "tonno", "salmone", "merluzzo", "baccala", "baccalà", "stoccafisso", "acciughe", "alici",
        "sgombro", "orata", "branzino", "spigola", "pesce spada", "gamberi", "gamberetti", "mazzancolle",
        "scampi", "cozze", "vongole", "calamari", "seppie", "polpo", "totani", "aragosta", "astice",
        "granchio", "surimi", "bottarga", "sarde", "sardine", "colatura", "frutti di mare", "fish",
        "salmon", "tuna", "shrimp", "prawn",
    ];

    private static readonly string[] AnimalProductWords =
    [
        "uova", "uovo", "tuorl", "album", "latte", "burro", "panna", "formaggio", "parmigiano", "grana",
        "pecorino", "mozzarella", "ricotta", "mascarpone", "stracchino", "gorgonzola", "scamorza",
        "provola", "fontina", "burrata", "stracciatella", "yogurt", "miele", "besciamella", "caciocavallo",
        "taleggio", "emmental", "philadelphia", "robiola", "savoiardi", "gelatina", "colla di pesce",
        "egg", "butter", "cheese", "milk", "cream", "honey",
    ];

    // Versioni vegetali che contengono parole "animali" ("latte di soia", "burro di arachidi").
    private static readonly string[] PlantQualifiers =
    [
        "vegetal", "di soia", "di riso", "di mandorl", "di avena", "di cocco", "di arachidi", "di cacao",
        "vegan", "plant", "di anacardi", "di nocciol",
    ];

    /// <summary>
    /// Ricava la tipologia da ingredienti e dati del sito. Restituisce null se non è sicura
    /// (es. nessun ingrediente).
    /// </summary>
    public static string? DetectDiet(Recipe r, IEnumerable<string>? diets = null, IEnumerable<string>? siteDiets = null)
    {
        var list = (diets ?? DefaultDiets).ToList();
        string? Pick(string d) => list.Contains(d) ? d : null;

        foreach (var sd in siteDiets ?? [])
        {
            if (sd.Contains("Vegan", StringComparison.OrdinalIgnoreCase)) return Pick("Vegano");
            if (sd.Contains("Vegetarian", StringComparison.OrdinalIgnoreCase)) return Pick("Vegetariano");
        }

        if (r.Ingredients.Count == 0) return null;

        var lines = r.Ingredients.Select(i => " " + TextUtils.NormalizeForSearch(i) + " ").ToList();
        bool Has(string[] words) => lines.Any(l => words.Any(w => ContainsWord(l, TextUtils.NormalizeForSearch(w))));

        var meat = Has(MeatWords);
        var fish = Has(FishWords);
        if (meat && fish) return Pick("Terra e mare") ?? Pick("Carne");
        if (meat) return Pick("Carne");
        if (fish) return Pick("Pesce");

        var animal = lines.Any(l => AnimalProductWords.Any(w => ContainsWord(l, TextUtils.NormalizeForSearch(w)))
                                    && !PlantQualifiers.Any(q => l.Contains(q)));
        return animal ? Pick("Vegetariano") : Pick("Vegano");
    }

    private static bool ContainsWord(string haystack, string word)
    {
        var idx = haystack.IndexOf(word, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var before = idx == 0 ? ' ' : haystack[idx - 1];
            if (!char.IsLetter(before)) return true; // inizio parola; il plurale/suffisso è ammesso
            idx = haystack.IndexOf(word, idx + 1, StringComparison.Ordinal);
        }
        return false;
    }

    // ---------- Etichette ----------

    private static readonly (string Tag, string[] Keys)[] TagKeywords =
    [
        ("Natale", ["natale", "natalizi", "panettone", "pandoro", "struffoli", "roccocò", "mostaccioli", "christmas", "vigilia"]),
        ("Capodanno", ["capodanno", "cenone", "lenticchie e cotechino"]),
        ("Carnevale", ["carnevale", "chiacchiere", "frappe", "castagnole", "zeppole di carnevale", "galani", "sanguinaccio"]),
        ("San Valentino", ["san valentino", "valentine"]),
        ("Pasqua", ["pasqua", "pasquale", "colomba", "pastiera", "casatiello", "tortano", "pizza di pasqua", "easter"]),
        ("Halloween", ["halloween"]),
        ("Fit", ["fit ", "fit,", "proteic", "light", "senza zucchero", "high protein", "low carb", "dietetic", "healthy"]),
        ("Veloce", ["veloce", "in 5 minuti", "in 10 minuti", "in 15 minuti", "pronto in", "quick", "facile e veloce"]),
        ("Friggitrice ad aria", ["friggitrice ad aria", "air fryer", "airfryer"]),
        ("Bimby", ["bimby", "thermomix"]),
        ("Senza glutine", ["senza glutine", "gluten free", "gluten-free"]),
        ("Senza lattosio", ["senza lattosio", "lactose free"]),
        ("Estate", ["estate", "estiv"]),
    ];

    /// <summary>Etichette suggerite da titolo, descrizione e parole chiave.</summary>
    public static List<string> SuggestTags(Recipe r, IEnumerable<string>? tags = null, IEnumerable<string>? siteDiets = null)
    {
        var allowed = (tags ?? DefaultTags).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var text = " " + TextUtils.NormalizeForSearch(string.Join(" ", [r.Title, r.Description ?? "", string.Join(" ", r.Tags)])) + " ";
        var found = new List<string>();

        foreach (var (tag, keys) in TagKeywords)
            if (allowed.Contains(tag) && keys.Any(k => text.Contains(TextUtils.NormalizeForSearch(k))))
                found.Add(tag);

        foreach (var sd in siteDiets ?? [])
        {
            if (sd.Contains("GlutenFree", StringComparison.OrdinalIgnoreCase) && allowed.Contains("Senza glutine")) found.Add("Senza glutine");
            if (sd.Contains("LowLactose", StringComparison.OrdinalIgnoreCase) && allowed.Contains("Senza lattosio")) found.Add("Senza lattosio");
            if ((sd.Contains("LowCalorie", StringComparison.OrdinalIgnoreCase) || sd.Contains("LowFat", StringComparison.OrdinalIgnoreCase)) && allowed.Contains("Fit")) found.Add("Fit");
        }

        if (r.TotalMinutes is > 0 and <= 20 && allowed.Contains("Veloce")) found.Add("Veloce");
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Completa portata, tipologia ed etichette di una ricetta appena importata, senza toccare
    /// quello che è già compilato. Le etichette del sito (keywords) vengono sostituite da quelle dell'app.
    /// </summary>
    public static void Apply(Recipe r, TaxonomyLists? lists = null, IEnumerable<string>? siteDiets = null)
    {
        lists ??= TaxonomyLists.Default;
        var diets = siteDiets?.ToList() ?? [];

        var courses = r.Categories.Select(c => MapCourse(c, lists.Courses)).ToList();
        if (courses.All(c => c is null) && MapCourse(r.Title, lists.Courses) is { } fromTitle) courses.Add(fromTitle);
        r.SetCategories(courses);

        if (string.IsNullOrWhiteSpace(r.Diet) || !lists.Diets.Contains(r.Diet))
            r.Diet = DetectDiet(r, lists.Diets, diets);

        var keep = r.Tags.Where(t => lists.Tags.Contains(t, StringComparer.OrdinalIgnoreCase));
        r.Tags = keep.Concat(SuggestTags(r, lists.Tags, diets)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>Le liste in uso (predefinite o personalizzate dall'utente).</summary>
public sealed record TaxonomyLists(IReadOnlyList<string> Courses, IReadOnlyList<string> Diets, IReadOnlyList<string> Tags)
{
    public static TaxonomyLists Default { get; } = new(Taxonomy.DefaultCourses, Taxonomy.DefaultDiets, Taxonomy.DefaultTags);
}
