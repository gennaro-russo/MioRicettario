using MioRicettario.Core.Models;

namespace MioRicettario.Core.Import;

public enum ImportMethod
{
    DatiStrutturati,   // JSON-LD schema.org/Recipe
    Regole,            // parser a regole sul testo libero
    IntelligenzaArtificiale,
    Manuale,
}

public sealed class ImportResult
{
    public required Recipe Recipe { get; init; }
    public ImportMethod Method { get; set; }

    /// <summary>Testo grezzo da cui è stata ricavata la ricetta (es. didascalia Instagram).</summary>
    public string? RawText { get; set; }

    public List<string> Warnings { get; } = [];

    /// <summary>True se ingredienti e passaggi sono stati trovati entrambi.</summary>
    public bool IsComplete => Recipe.Ingredients.Count > 0 && Recipe.Steps.Count > 0;
}

public sealed class RecipeImportException(string message, Exception? inner = null) : Exception(message, inner);
