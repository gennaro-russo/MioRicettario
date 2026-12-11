using System.Text.RegularExpressions;

namespace MioRicettario.Core.Text;

public sealed record ParsedRecipeText(
    string? Title,
    string? Description,
    int? Servings,
    List<string> Ingredients,
    List<string> Steps,
    string? Notes,
    string? Course = null,
    string? Diet = null,
    List<string>? Tags = null,
    List<string>? Courses = null);

/// <summary>
/// Estrae ingredienti e procedimento da testo libero (didascalie Instagram, testo incollato)
/// con regole semplici, senza AI.
/// </summary>
public static partial class RecipeTextParser
{
    private enum Section { Intro, Ingredients, Steps, Notes }

    public static ParsedRecipeText Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ParsedRecipeText(null, null, null, [], [], null);

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n')
            .Select(PrepareLine)
            .Where(l => l is not null)
            .Select(l => l!)
            .ToList();

        var servings = FindServings(text);
        var hasHeaders = lines.Any(l => ClassifyHeader(l, out _) is Section.Ingredients or Section.Steps);

        return hasHeaders ? ParseWithHeaders(lines, servings) : ParseWithoutHeaders(lines, servings);
    }

    private static ParsedRecipeText ParseWithHeaders(List<string> lines, int? servings)
    {
        var intro = new List<string>();
        var ingredients = new List<string>();
        var steps = new List<string>();
        var notes = new List<string>();
        var section = Section.Intro;

        foreach (var line in lines)
        {
            var header = ClassifyHeader(line, out var remainder);
            if (header is not null)
            {
                section = header.Value;
                if (!string.IsNullOrWhiteSpace(remainder))
                    AddToSection(section, remainder, intro, ingredients, steps, notes);
                continue;
            }

            if (IsNoise(line)) continue;

            // Un sotto-titolo "Per la frolla:" dentro la sezione intro indica che gli ingredienti sono iniziati.
            if (section == Section.Intro && IngredientGroupRegex().IsMatch(TextUtils.RemoveEmoji(line)))
                section = Section.Ingredients;

            AddToSection(section, line, intro, ingredients, steps, notes);
        }

        // Testo dopo l'elenco ingredienti ma senza intestazione "Procedimento": le righe lunghe sono passaggi.
        if (steps.Count == 0 && ingredients.Count > 0)
        {
            var moved = ingredients.Where(l => !LooksLikeIngredient(l) && l.Length > 60).ToList();
            foreach (var m in moved) { ingredients.Remove(m); steps.Add(m); }
        }

        return Build(intro, ingredients, steps, notes, servings);
    }

    private static ParsedRecipeText ParseWithoutHeaders(List<string> lines, int? servings)
    {
        var intro = new List<string>();
        var ingredients = new List<string>();
        var steps = new List<string>();

        foreach (var line in lines)
        {
            if (IsNoise(line)) continue;

            if (Models.RecipeSections.TryNormalizeHeader(line) is { } header && !LooksLikeIngredient(line) && line.Length <= 50
                && (header.StartsWith("Per ", StringComparison.OrdinalIgnoreCase) || ingredients.Count > 0))
            {
                // Titolo di preparazione: apre un gruppo di ingredienti finché non iniziano i passaggi.
                (steps.Count > 0 ? steps : ingredients).Add(header);
                continue;
            }

            if (LooksLikeIngredient(line))
                ingredients.Add(CleanIngredient(line));
            else if (ingredients.Count > 0 && line.Length >= 25)
                steps.Add(CleanStep(line));
            else if (ingredients.Count == 0)
                intro.Add(line);
            else
                steps.Add(CleanStep(line));
        }

        return Build(intro, ingredients, steps, [], servings);
    }

    private static void AddToSection(Section section, string line, List<string> intro, List<string> ingredients,
        List<string> steps, List<string> notes)
    {
        // Titolo di una preparazione ("Per la frolla", "Per la crema:"): resta un titolo, senza dividerlo.
        if (section is Section.Ingredients or Section.Steps && Models.RecipeSections.TryNormalizeHeader(line) is { } header)
        {
            (section == Section.Ingredients ? ingredients : steps).Add(header);
            return;
        }

        switch (section)
        {
            case Section.Intro: intro.Add(line); break;
            case Section.Ingredients: ingredients.AddRange(SplitIngredientLine(line).Select(CleanIngredient)); break;
            case Section.Steps: steps.Add(CleanStep(line)); break;
            case Section.Notes: notes.Add(TextUtils.StripLeadingDecorations(line)); break;
        }
    }

    private static ParsedRecipeText Build(List<string> intro, List<string> ingredients, List<string> steps,
        List<string> notes, int? servings)
    {
        string? title = null;
        string? description = null;
        if (intro.Count > 0)
        {
            title = MakeTitle(intro[0]);
            var rest = intro.Skip(1).Select(TextUtils.RemoveEmoji).Where(s => s.Length > 0).ToList();
            if (rest.Count > 0) description = string.Join("\n", rest);
        }

        steps = steps.Where(s => s.Length > 0).ToList();
        if (steps.Count == 1 && steps[0].Length > 300)
            steps = TextUtils.SplitIntoSentenceGroups(steps[0]);

        return new ParsedRecipeText(
            title,
            description,
            servings,
            ingredients.Where(i => i.Length > 0).ToList(),
            steps,
            notes.Count > 0 ? string.Join("\n", notes) : null);
    }

    private static string? PrepareLine(string raw)
    {
        var line = raw.Trim();
        if (line.Length == 0) return null;

        // Righe fatte solo di hashtag e menzioni.
        var withoutTags = HashtagRegex().Replace(line, "").Trim();
        if (withoutTags.Length == 0) return null;
        line = TrailingHashtagsRegex().Replace(line, "").Trim();

        // Righe decorative ("————", "• • •").
        if (!line.Any(char.IsLetterOrDigit)) return null;
        return line;
    }

    private static Section? ClassifyHeader(string line, out string? remainder)
    {
        remainder = null;
        var clean = TextUtils.StripLeadingDecorations(TextUtils.RemoveEmoji(line));
        if (clean.Length == 0) return null;

        Section? section = null;
        Match m;
        if ((m = IngredientsHeaderRegex().Match(clean)).Success) section = Section.Ingredients;
        else if ((m = StepsHeaderRegex().Match(clean)).Success) section = Section.Steps;
        else if ((m = NotesHeaderRegex().Match(clean)).Success) section = Section.Notes;
        else return null;

        var after = clean[m.Length..];
        var colon = after.IndexOf(':');
        if (colon >= 0)
        {
            // "Ingredienti per 4 persone: 200 g farina, 2 uova"
            remainder = after[(colon + 1)..].Trim();
            return section;
        }

        // Senza due punti: è un'intestazione solo se la riga è corta.
        return clean.Length <= 45 ? section : null;
    }

    private static bool IsNoise(string line) =>
        line.Length < 160 && NoiseRegex().IsMatch(TextUtils.RemoveEmoji(line));

    internal static bool LooksLikeIngredient(string line)
    {
        var clean = TextUtils.StripLeadingDecorations(TextUtils.RemoveEmoji(line));
        if (clean.Length == 0 || clean.Length > 90) return false;
        if (QbRegex().IsMatch(clean)) return true;
        if (QuantityUnitRegex().IsMatch(clean)) return true;
        // "2 uova", "½ limone"
        if (LeadingNumberRegex().IsMatch(clean) && clean.Length <= 50 && !clean.Contains(". ")) return true;
        return false;
    }

    private static IEnumerable<string> SplitIngredientLine(string line)
    {
        var clean = TextUtils.StripLeadingDecorations(line);
        var parts = clean.Split([", ", "; ", " - "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // Divido solo se sembra un elenco di ingredienti brevi, non una frase.
        if (parts.Length >= 3 && parts.All(p => p.Length <= 45))
            return parts;
        return [clean];
    }

    private static string CleanIngredient(string line)
    {
        var s = TextUtils.StripLeadingDecorations(line);
        s = TextUtils.RemoveEmoji(s);
        return s.TrimEnd(',', ';', '.').Trim();
    }

    private static string CleanStep(string line)
    {
        var s = TextUtils.StripLeadingDecorations(line);
        s = StepNumberRegex().Replace(s, "");
        return TextUtils.RemoveEmoji(s);
    }

    private static string? MakeTitle(string firstLine)
    {
        var t = TextUtils.StripLeadingDecorations(TextUtils.RemoveEmoji(firstLine));
        if (t.Length == 0) return null;
        if (t.Length > 60)
        {
            var cut = t.IndexOfAny(['.', '!', '?', ':', '|']);
            if (cut is > 5 and < 70) t = t[..cut];
            else t = t[..60].TrimEnd() + "…";
        }
        return t.Trim().TrimEnd('!', '.', ':');
    }

    internal static int? FindServings(string text)
    {
        var m = ServingsRegex().Match(text);
        if (!m.Success) return null;
        var g = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        return int.TryParse(g, out var n) && n is > 0 and <= 50 ? n : null;
    }

    [GeneratedRegex(@"^(ingredienti|ingredients|occorrente|cosa (ti )?serve|lista della spesa|dosi)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IngredientsHeaderRegex();

    [GeneratedRegex(@"^(procedimento|preparazione|metodo|istruzioni|esecuzione|come (si )?(fa|prepara|preparare|procedere)|passaggi|steps|method|directions|instructions|procedure)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StepsHeaderRegex();

    [GeneratedRegex(@"^(consigli?|note|nota|trucchi?|il trucco|tips?|conservazione)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotesHeaderRegex();

    [GeneratedRegex(@"^per (il|la|lo|l'|i|gli|le|un|una)\b.{1,40}:\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex IngredientGroupRegex();

    [GeneratedRegex(@"\b(salva(lo|la|te)? (il|questo|la) (reel|post|ricetta|video)|salva per|condividi|seguimi|segui(mi)? (per|su)|follow( me| for)?|tagga|commenta|scrivi nei commenti|link in bio|iscriviti|save this|share this|nei commenti)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseRegex();

    [GeneratedRegex(@"(^|\s)[#@][\p{L}\p{N}_.]+")]
    private static partial Regex HashtagRegex();

    [GeneratedRegex(@"(\s*[#][\p{L}\p{N}_]+)+\s*$")]
    private static partial Regex TrailingHashtagsRegex();

    [GeneratedRegex(@"\b(q\.?\s?b\.?|quanto basta|un pizzico|una presa|a piacere|qb)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QbRegex();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?|½|¼|¾|\d+/\d+)\s*(g|gr|grammi|kg|mg|ml|cl|dl|l|lt|litri?|cucchia\w*|cucchiain\w*|tazz\w*|bicchier\w*|pz|pezzi|spicch\w*|fett\w*|foglie|foglia|bustin\w*|vasett\w*|confezion\w*|panett\w*|rametti?|cup|cups|tbsp|tsp|oz)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QuantityUnitRegex();

    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?|½|¼|¾|\d+/\d+|un|una|uno|mezzo|mezza|due|tre|quattro)\s+\p{L}", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingNumberRegex();

    [GeneratedRegex(@"^(\d{1,2}|step\s*\d{1,2}|passo\s*\d{1,2})\s*[.)\-:°]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex StepNumberRegex();

    [GeneratedRegex(@"(?:\b(?:per|x)\s*(\d{1,2})\s*(?:persone|porzioni|pers\b|people|servings))|(?:\b(?:dosi|porzioni|serves)\s*(?:per)?\s*:?\s*(\d{1,2})\b)", RegexOptions.IgnoreCase)]
    private static partial Regex ServingsRegex();
}
