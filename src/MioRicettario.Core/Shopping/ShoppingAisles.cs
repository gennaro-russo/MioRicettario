using MioRicettario.Core.Text;

namespace MioRicettario.Core.Shopping;

/// <summary>Reparti del supermercato, indovinati dal nome dell'alimento.</summary>
public static class ShoppingAisles
{
    public const string Other = "Altro";

    public static readonly IReadOnlyList<string> All =
    [
        "Frutta e verdura", "Carne", "Pesce", "Salumi e formaggi", "Latte, burro e uova", "Pane e forno",
        "Pasta, riso e farine", "Dispensa", "Spezie e aromi", "Dolci e colazione", "Surgelati", "Bevande",
        "Casa e igiene", Other,
    ];

    // Parole chiave controllate in quest'ordine: le più specifiche prima (es. "latte di cocco" in dispensa).
    private static readonly (string Aisle, string[] Words)[] Rules =
    [
        ("Surgelati", ["surgelat", "gelato", "piselli surgelati", "spinaci surgelati", "bastoncini"]),
        ("Dispensa", ["latte di cocco", "passata", "pelati", "polpa di pomodoro", "concentrato", "olio ", "aceto", "tonno", "legumi in scatola",
            "brodo", "dado", "sale ", "zucchero", "lievito", "olive", "capperi", "sottaceti", "conserva", "miele", "marmellata", "confettura",
            "nutella", "cacao", "cioccolat", "frutta secca", "mandorle", "nocciole", "noci ", "pinoli", "pistacchi", "uvetta", "amido", "maizena",
            "fecola", "bicarbonato", "colla di pesce", "gelatina", "pangrattato", "aroma", "vanillina", "panna da cucina", "senape", "maionese", "ketchup",
            "salsa di soia", "ceci", "fagioli", "lenticchie"]),
        ("Spezie e aromi", ["pepe ", "peperoncino", "origano", "cannella", "noce moscata", "curry", "paprika", "zafferano", "curcuma", "chiodi di garofano",
            "cumino", "zenzero in polvere", "alloro", "timo secco", "vaniglia"]),
        ("Pane e forno", ["pane ", "pancarré", "panini", "piadina", "grissini", "crackers", "fette biscottate", "pasta sfoglia", "pasta frolla", "pasta brisé",
            "pizza", "focaccia"]),
        ("Pasta, riso e farine", ["farina", "semola", "pasta", "spaghetti", "penne", "fusilli", "rigatoni", "lasagne", "tagliatelle", "riso ", "orzo ",
            "farro", "couscous", "gnocchi", "polenta", "cereali", "fiocchi d'avena", "avena"]),
        ("Dolci e colazione", ["biscotti", "savoiardi", "merendine", "cornflakes", "fette ", "pan di spagna", "amaretti"]),
        ("Salumi e formaggi", ["prosciutto", "salame", "mortadella", "speck", "pancetta", "guanciale", "bresaola", "wurstel", "parmigiano", "grana",
            "pecorino", "mozzarella", "ricotta", "mascarpone", "stracchino", "scamorza", "provola", "gorgonzola", "fontina", "emmental",
            "formaggio", "burrata", "philadelphia", "robiola", "taleggio", "fior di latte", "sottilette"]),
        ("Latte, burro e uova", ["latte ", "burro ", "uova ", "uovo ", "tuorl", "album", "panna", "yogurt", "margarina"]),
        ("Pesce", ["pesce ", "salmone", "merluzzo", "baccalà", "tonno fresco", "gamber", "cozze", "vongole", "calamar", "seppi", "polpo", "alici",
            "acciughe", "orata", "branzino", "spigola", "sgombro", "pesce spada", "scampi", "totani"]),
        ("Carne", ["carne ", "manzo", "vitello", "maiale", "pollo", "tacchino", "agnello", "coniglio", "salsiccia", "macinato", "fesa", "petto di",
            "cosce", "bistecc", "fettine", "arrosto", "lonza", "costine", "hamburger", "polpette", "spezzatino"]),
        ("Frutta e verdura", ["pomodor", "patat", "cipoll", "aglio", "carot", "sedano", "zucchin", "melanzan", "peperon", "insalata", "lattuga",
            "rucola", "spinaci", "bietol", "cavol", "broccol", "verza", "finocchi", "carciof", "funghi", "porcini", "champignon", "zucca", "porro",
            "scalogno", "piselli", "fagiolini", "asparag", "cetriol", "ravanell", "radicchio", "basilico", "prezzemolo", "rosmarino", "salvia",
            "menta", "timo", "erba cipollina", "zenzero", "limon", "aranc", "mela ", "mele ", "pera ", "pere ", "banan", "fragol", "kiwi", "uva ",
            "pesca ", "pesche", "albicocc", "ciliegi", "anguria", "melone", "ananas", "avocado", "lime", "mirtill", "lamponi", "frutta", "verdura",
            "castagne", "fichi", "cocco"]),
        ("Bevande", ["acqua", "vino", "birra", "succo", "bibita", "coca", "aranciata", "tè ", "the ", "caffè", "liquore", "rum", "marsala",
            "spumante", "prosecco", "grappa", "brandy", "cognac", "vermouth"]),
        ("Casa e igiene", ["carta", "detersivo", "sapone", "shampoo", "dentifricio", "pellicola", "alluminio", "sacchetti", "spugn", "tovaglioli",
            "piatti di carta", "candeggina", "ammorbidente", "scottex", "assorbenti", "pannolini"]),
    ];

    /// <summary>
    /// Ogni parola chiave deve trovarsi all'inizio di una parola ("pomodor" trova "pomodori");
    /// se finisce con uno spazio deve essere la parola intera ("pepe " non trova "peperoni").
    /// </summary>
    public static string Guess(string name)
    {
        var n = " " + string.Join(' ', TextUtils.NormalizeForSearch(name).Split([' ', ',', '.', '(', ')', '/', '-'], StringSplitOptions.RemoveEmptyEntries)) + " ";
        foreach (var (aisle, words) in Rules)
            foreach (var w in words)
                if (n.Contains(" " + TextUtils.NormalizeForSearch(w))) return aisle;
        return Other;
    }

    /// <summary>Posizione del reparto nel percorso tipico del supermercato.</summary>
    public static int Order(string aisle)
    {
        var i = All.ToList().IndexOf(aisle);
        return i < 0 ? All.Count : i;
    }
}
