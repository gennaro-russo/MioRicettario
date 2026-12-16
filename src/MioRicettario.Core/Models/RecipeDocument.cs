using MioRicettario.Core.Text;

namespace MioRicettario.Core.Models;

public enum DocBlockKind
{
    Title,
    Info,
    Classification,
    Paragraph,
    SectionTitle,
    PartTitle,
    Bullet,
    Numbered,
    Footer,
}

/// <summary>Un blocco del documento stampabile. Indent = 1 per gli elementi dentro una preparazione.</summary>
public sealed record DocBlock(DocBlockKind Kind, string Text, int Indent = 0, int Number = 0, string? Photo = null);

/// <summary>
/// Trasforma una ricetta in una sequenza di blocchi (titolo, ingredienti, passaggi…) da impaginare
/// nel PDF. Le preparazioni diventano sotto-titoli con il loro contenuto rientrato.
/// </summary>
public static class RecipeDocument
{
    public static List<DocBlock> Build(Recipe r, int? servings = null)
    {
        var blocks = new List<DocBlock> { new(DocBlockKind.Title, r.Title) };

        var baseServings = r.Servings is > 0 ? r.Servings.Value : 1;
        var target = servings is > 0 ? servings.Value : baseServings;
        var factor = (double)target / baseServings;

        var info = new List<string>();
        if (r.Servings is > 0) info.Add($"{target} {(target == 1 ? "porzione" : "porzioni")}");
        else if (target > 1) info.Add($"dose ×{target}");
        if (r.PrepMinutes is int p) info.Add($"preparazione {p} min");
        if (r.CookMinutes is int c) info.Add($"cottura {c} min");
        if (!string.IsNullOrWhiteSpace(r.Author)) info.Add((r.Source == RecipeSource.Instagram ? "@" : "") + r.Author);
        if (info.Count > 0) blocks.Add(new(DocBlockKind.Info, string.Join("  ·  ", info)));

        var cls = r.Categories.Append(r.Diet).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList();
        cls.AddRange(r.Tags.Select(t => "#" + t));
        if (cls.Count > 0) blocks.Add(new(DocBlockKind.Classification, string.Join("  ·  ", cls)));

        if (!string.IsNullOrWhiteSpace(r.Description)) blocks.Add(new(DocBlockKind.Paragraph, r.Description!));

        if (r.Ingredients.Count > 0)
        {
            blocks.Add(new(DocBlockKind.SectionTitle, "Ingredienti"));
            var inPart = false;
            foreach (var line in r.Ingredients)
            {
                if (RecipeSections.IsHeader(line))
                {
                    inPart = true;
                    blocks.Add(new(DocBlockKind.PartTitle, RecipeSections.HeaderName(line)));
                }
                else
                {
                    blocks.Add(new(DocBlockKind.Bullet, IngredientScaler.Scale(line, factor), inPart ? 1 : 0));
                }
            }
        }

        if (r.Steps.Count > 0)
        {
            blocks.Add(new(DocBlockKind.SectionTitle, "Procedimento"));
            var n = 0;
            var inPart = false;
            for (var idx = 0; idx < r.Steps.Count; idx++)
            {
                var line = r.Steps[idx];
                if (RecipeSections.IsHeader(line))
                {
                    inPart = true;
                    n = 0;
                    blocks.Add(new(DocBlockKind.PartTitle, RecipeSections.HeaderName(line)));
                }
                else
                {
                    blocks.Add(new(DocBlockKind.Numbered, line, inPart ? 1 : 0, ++n, r.StepPhotos.GetValueOrDefault(idx)));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(r.Notes))
        {
            blocks.Add(new(DocBlockKind.SectionTitle, "Note"));
            foreach (var note in r.Notes!.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                blocks.Add(new(DocBlockKind.Paragraph, note));
        }

        var footer = "MioRicettario";
        if (!string.IsNullOrWhiteSpace(r.SourceUrl)) footer += "  ·  " + r.SourceUrl;
        blocks.Add(new(DocBlockKind.Footer, footer));
        return blocks;
    }

    /// <summary>La ricetta come testo semplice, per condividerla in chat.</summary>
    public static string ToPlainText(Recipe r, int? servings = null)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var b in Build(r, servings))
        {
            var pad = new string(' ', b.Indent * 3);
            switch (b.Kind)
            {
                case DocBlockKind.Title: sb.AppendLine(b.Text.ToUpperInvariant()); break;
                case DocBlockKind.Info:
                case DocBlockKind.Classification:
                case DocBlockKind.Paragraph: sb.AppendLine(b.Text); break;
                case DocBlockKind.SectionTitle: sb.AppendLine().AppendLine($"*{b.Text}*"); break;
                case DocBlockKind.PartTitle: sb.AppendLine().AppendLine($"_{b.Text}_"); break;
                case DocBlockKind.Bullet: sb.AppendLine($"{pad}• {b.Text}"); break;
                case DocBlockKind.Numbered: sb.AppendLine($"{pad}{b.Number}. {b.Text}"); break;
                case DocBlockKind.Footer: sb.AppendLine().AppendLine(b.Text); break;
            }
        }
        return sb.ToString().Trim();
    }
}
