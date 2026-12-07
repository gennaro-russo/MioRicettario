using MioRicettario.Core.Models;
using Xunit;

namespace MioRicettario.Core.Tests;

public class MaintenanceTests
{
    [Fact]
    public void Duplicates_SameSource_AreGrouped()
    {
        var a = new Recipe { Title = "Pasta al limone", SourceUrl = "https://www.instagram.com/reel/ABC123/?igsh=1", Ingredients = ["200 g spaghetti"] };
        var b = new Recipe { Title = "Ricetta di @chef", SourceUrl = "https://www.instagram.com/reel/ABC123/" };
        var c = new Recipe { Title = "Tiramisù", Ingredients = ["250 g mascarpone"] };

        var groups = RecipeMaintenance.FindDuplicates([a, b, c]);
        var g = Assert.Single(groups);
        Assert.Equal(DuplicateReason.StessaFonte, g.Reason);
        Assert.Equal(a.Id, g.Suggested.Id); // più completa
    }

    [Fact]
    public void Duplicates_SimilarTitleAndIngredients_AreGrouped()
    {
        var a = new Recipe { Title = "Spaghetti alla carbonara 😍", Ingredients = ["Spaghetti 320 g", "Guanciale 150 g", "Tuorli 6", "Pecorino 50 g", "Pepe q.b."] };
        var b = new Recipe { Title = "Carbonara spaghetti", Ingredients = ["320 g di spaghetti", "150 g guanciale", "6 tuorli", "pecorino romano 50 g"] };
        var c = new Recipe { Title = "Spaghetti aglio e olio", Ingredients = ["Spaghetti 320 g", "Aglio 2 spicchi", "Olio 50 ml", "Peperoncino"] };

        var groups = RecipeMaintenance.FindDuplicates([a, b, c]);
        var g = Assert.Single(groups);
        Assert.Equal(2, g.Recipes.Count);
        Assert.DoesNotContain(g.Recipes, r => r.Id == c.Id);
    }

    [Fact]
    public void Duplicates_IgnoredGroup_IsHidden()
    {
        var a = new Recipe { Title = "Torta di mele" };
        var b = new Recipe { Title = "Torta di mele" };
        var groups = RecipeMaintenance.FindDuplicates([a, b]);
        Assert.Single(groups);
        Assert.Empty(RecipeMaintenance.FindDuplicates([a, b], new HashSet<string> { groups[0].Key }));
    }

    [Fact]
    public void Merge_FillsGapsAndUnionsTags()
    {
        var keep = new Recipe { Title = "A", Ingredients = ["1 uovo"], Steps = ["Cuoci"], Tags = ["Veloce"] };
        var other = new Recipe { Title = "A", VideoEmbedUrl = "https://x/embed", IsFavorite = true, Tags = ["Fit"], Notes = "Ottima" };
        var merged = RecipeMaintenance.Merge(keep, [other]);
        Assert.Equal(keep.Id, merged.Id);
        Assert.True(merged.IsFavorite);
        Assert.Equal("https://x/embed", merged.VideoEmbedUrl);
        Assert.Equal(["Veloce", "Fit"], merged.Tags);
        Assert.Equal("Ottima", merged.Notes);
    }

    [Fact]
    public void UpdateFromSource_KeepsPersonalData()
    {
        var old = new Recipe { Title = "Vecchio", IsFavorite = true, Notes = "mia nota", Category = "Dolci", Ingredients = ["tutto insieme"] };
        var fresh = new Recipe { Title = "Nuovo", Category = "Pane", Ingredients = ["Per la frolla:", "200 g farina"], Steps = ["Impasta."] };
        var updated = RecipeMaintenance.UpdateFromSource(old, fresh);
        Assert.Equal(old.Id, updated.Id);
        Assert.True(updated.IsFavorite);
        Assert.Equal("mia nota", updated.Notes);
        Assert.Equal("Dolci", updated.Category);
        Assert.Equal(2, updated.Ingredients.Count);
    }

    [Fact]
    public void NormalizeStructure_FixesOldImports()
    {
        var r = new Recipe
        {
            Title = "Crostata",
            Ingredients = ["PER LA FROLLA", "250 g farina", "Per la crema", "500 ml latte"],
            Steps = ["1. Impasta la frolla.", "2) Cuoci la crema."],
        };
        Assert.Contains("preparazioni da separare", RecipeMaintenance.ReviewReasons(r));
        Assert.True(RecipeMaintenance.NormalizeStructure(r));
        Assert.Equal("Per la frolla:", r.Ingredients[0]);
        Assert.Equal("Per la crema:", r.Ingredients[2]);
        Assert.Equal("Impasta la frolla.", r.Steps[0]);
        Assert.Equal("Dolci", r.Category);
        Assert.Empty(RecipeMaintenance.ReviewReasons(r));
    }
}

public class PhotoTests
{
    [Fact]
    public void StepPhotos_FollowMovedSteps_AndSurviveJson()
    {
        var old = new List<string> { "Impasta.", "Riposa.", "Cuoci." };
        var photos = new Dictionary<int, string> { [0] = "data:image/jpeg;base64,AAAA", [2] = "data:image/jpeg;base64,BBBB" };
        var updated = new List<string> { "Prepara il forno.", "Impasta.", "Riposa.", "Cuoci." };
        var remapped = RecipePhotos.Remap(old, updated, photos);
        Assert.Equal("data:image/jpeg;base64,AAAA", remapped[1]);
        Assert.Equal("data:image/jpeg;base64,BBBB", remapped[3]);

        var r = new Recipe { Title = "x", Steps = updated, StepPhotos = remapped };
        var back = RecipeJson.Deserialize(RecipeJson.Serialize(r))!;
        Assert.Equal(2, back.StepPhotos.Count);
        Assert.NotNull(RecipePhotos.FromDataUri(back.StepPhotos[1]));
    }
}
