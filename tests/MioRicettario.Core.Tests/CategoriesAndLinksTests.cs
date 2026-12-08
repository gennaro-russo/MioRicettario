using MioRicettario.Core.Models;
using Xunit;

namespace MioRicettario.Core.Tests;

public class CategoriesAndLinksTests
{
    [Fact]
    public void OldJson_WithSingleCategory_BecomesList()
    {
        var r = RecipeJson.Deserialize("""{ "title": "Crostata", "category": "Dolci" }""")!;
        Assert.Equal(["Dolci"], r.Categories);
    }

    [Fact]
    public void NewJson_KeepsAllCategories_AndWritesFirstForOldApps()
    {
        var r = new Recipe { Title = "Torta salata" };
        r.SetCategories(["Antipasti", "Piatti unici", "antipasti", " "]);
        var json = RecipeJson.Serialize(r);
        Assert.Contains("\"category\": \"Antipasti\"", json);

        var back = RecipeJson.Deserialize(json)!;
        Assert.Equal(["Antipasti", "Piatti unici"], back.Categories);
        Assert.True(back.HasCategory("piatti unici"));
    }

    [Fact]
    public void Taxonomy_MapsEveryCategory()
    {
        var r = new Recipe { Title = "Qualcosa" };
        r.SetCategories(["Primi piatti", "Inesistente", "Dolci"]);
        Taxonomy.Apply(r);
        Assert.Equal(["Primi", "Dolci"], r.Categories);
    }

    [Fact]
    public void Merge_UnitesCategoriesAndLinks()
    {
        var other = Guid.NewGuid();
        var a = new Recipe { Title = "A", Categories = ["Dolci"] };
        var b = new Recipe { Title = "A", Categories = ["Colazione"], LinkedRecipeIds = [other, Guid.Empty] };
        b.LinkedRecipeIds.Add(a.Id);
        var merged = RecipeMaintenance.Merge(a, [b]);
        Assert.Equal(["Dolci", "Colazione"], merged.Categories);
        Assert.Contains(other, merged.LinkedRecipeIds);
        Assert.DoesNotContain(a.Id, merged.LinkedRecipeIds);
    }
}
