using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using Xunit;

namespace MioRicettario.Core.Tests;

public class SectionsTests
{
    [Fact]
    public void Caption_WithPreparations_KeepsHeaders()
    {
        const string caption = """
            Crostata alla crema 🥧
            Ingredienti
            PER LA FROLLA
            • 250 g farina
            • 100 g zucchero
            • 125 g burro
            • 1 uovo
            Per la crema:
            • 500 ml latte
            • 4 tuorli
            • 40 g amido di mais
            Procedimento
            Per la frolla:
            Impasta farina, zucchero, burro e uovo e fai riposare in frigo 30 minuti.
            Per la crema:
            Scalda il latte, sbatti i tuorli con l'amido e cuoci finché si addensa.
            Stendi la frolla, versa la crema e inforna a 180° per 35 minuti.
            """;

        var parsed = RecipeTextParser.Parse(caption);
        Assert.Equal("Per la frolla:", parsed.Ingredients[0]);
        Assert.Contains("Per la crema:", parsed.Ingredients);
        Assert.Equal(9, parsed.Ingredients.Count);
        Assert.Equal("Per la frolla:", parsed.Steps[0]);

        var recipe = new Recipe { Ingredients = parsed.Ingredients, Steps = parsed.Steps };
        Assert.True(RecipeSections.HasParts(recipe));
        var parts = RecipeSections.Split(recipe);
        Assert.Equal(2, parts.Count);
        Assert.Equal("Per la frolla", parts[0].Name);
        Assert.Equal(4, parts[0].Ingredients.Count);
        Assert.Single(parts[0].Steps);
        Assert.Equal(2, parts[1].Steps.Count);
    }

    [Fact]
    public void Split_MatchesDifferentlyNamedSections()
    {
        var r = new Recipe
        {
            Ingredients = ["Per la base:", "200 g biscotti", "Per la crema:", "500 g ricotta"],
            Steps = ["Base:", "Trita i biscotti.", "Preparazione della crema:", "Lavora la ricotta.", "Assembla:", "Componi la torta."],
        };
        var parts = RecipeSections.Split(r);
        Assert.Equal(3, parts.Count);
        Assert.Equal(["Trita i biscotti."], parts[0].Steps);
        Assert.Equal(["Lavora la ricotta."], parts[1].Steps);
        Assert.Equal("Assembla", parts[2].Name);
    }

    [Fact]
    public void SimpleRecipe_HasNoParts()
    {
        var r = new Recipe { Ingredients = ["2 uova", "Sale q.b."], Steps = ["Sbatti le uova.", "Cuoci."] };
        Assert.False(RecipeSections.HasParts(r));
        Assert.Single(RecipeSections.Split(r));
    }

    [Theory]
    [InlineData("PER LA FROLLA", "Per la frolla:")]
    [InlineData("🍋 Per la crema al limone", "Per la crema al limone:")]
    [InlineData("Decorazione:", "Decorazione:")]
    [InlineData("200 g farina", null)]
    [InlineData("Sale", null)]
    public void Header_IsNormalized(string line, string? expected) =>
        Assert.Equal(expected, RecipeSections.TryNormalizeHeader(line));
}

public class GialloZafferanoGroupsTests
{
    [Fact]
    public void Pastiera_IngredientGroups_AreRead()
    {
        var doc = new HtmlAgilityPack.HtmlDocument();
        doc.LoadHtml(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "gz-pastiera-ingredienti.html")));
        var list = MioRicettario.Core.Import.GialloZafferano.ParseIngredientGroups(doc);

        Assert.NotNull(list);
        Assert.StartsWith("Per la frolla", list![0]);
        Assert.True(RecipeSections.IsHeader(list[0]));
        Assert.Contains("Per la crema di grano:", list);
        Assert.Contains("Per guarnire:", list);
        Assert.Contains("Farina 00 250 g", list);
        var r = new Recipe { Ingredients = list, Steps = ["Impasta.", "Inforna."] };
        Assert.True(RecipeSections.HasParts(r));
    }
}
