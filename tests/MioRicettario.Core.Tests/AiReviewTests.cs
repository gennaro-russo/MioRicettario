using MioRicettario.Core.Ai;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using Xunit;

namespace MioRicettario.Core.Tests;

public class AiReviewTests
{
    private static Recipe Messy() => new()
    {
        Title = "Pizza 1000 bolle",
        Ingredients = ["500 g farina 0", "350 ml acqua", "Sciogliete il lievito nell'acqua e impastate per 10 minuti.", "10 g sale"],
        Steps = ["1. Lasciate lievitare 12 ore in frigo.", "2. Stendete e cuocete a 250° per 10 minuti."],
    };

    [Fact]
    public void GoodReview_IsApplied()
    {
        var r = Messy();
        var review = new ParsedRecipeText(null, null, 4,
            ["500 g farina 0", "350 ml acqua", "10 g sale"],
            ["Sciogliete il lievito nell'acqua e impastate per 10 minuti.", "Lasciate lievitare 12 ore in frigo.", "Stendete e cuocete a 250° per 10 minuti."],
            null, null, "Vegetariano", ["Fit", "Inventata"], ["Pizze e lievitati"]);
        var outcome = RecipeAiReview.Apply(r, review);
        Assert.True(outcome.Changed);
        Assert.Empty(outcome.Kept);
        Assert.Equal(3, r.Ingredients.Count);
        Assert.Equal(3, r.Steps.Count);
        Assert.Equal(["Pizze e lievitati"], r.Categories);
        Assert.Equal("Vegetariano", r.Diet);
        Assert.Equal(["Fit"], r.Tags);
        Assert.Equal(4, r.Servings);
        Assert.NotNull(r.AiReviewedAtUtc);
    }

    [Fact]
    public void InventedIngredients_AndSummarizedSteps_AreRejected()
    {
        var r = Messy();
        var review = new ParsedRecipeText(null, null, null,
            ["500 g farina 0", "350 ml acqua", "10 g sale", "50 g burro di arachidi", "200 g mozzarella di bufala campana"],
            ["Impastate e cuocete."], null);
        var outcome = RecipeAiReview.Apply(r, review);
        Assert.Equal(2, outcome.Kept.Count);
        Assert.Equal(4, r.Ingredients.Count);
        Assert.Equal(2, r.Steps.Count);
        Assert.NotNull(r.AiReviewedAtUtc);
    }

    [Fact]
    public void StepPhotos_BlockStepCountChange()
    {
        var r = Messy();
        r.StepPhotos[0] = "data:image/jpeg;base64,AAAA";
        var review = new ParsedRecipeText(null, null, null, ["500 g farina 0", "350 ml acqua", "10 g sale"],
            ["Sciogliete il lievito nell'acqua e impastate per 10 minuti.", "Lasciate lievitare 12 ore in frigo.", "Stendete e cuocete a 250° per 10 minuti."], null);
        var outcome = RecipeAiReview.Apply(r, review);
        Assert.Single(outcome.Kept);
        Assert.Equal(2, r.Steps.Count);
    }

    [Fact]
    public void ReviewedFlag_SurvivesJson()
    {
        var r = new Recipe { Title = "x", AiReviewedAtUtc = new DateTime(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc) };
        Assert.Equal(r.AiReviewedAtUtc, RecipeJson.Deserialize(RecipeJson.Serialize(r))!.AiReviewedAtUtc);
    }
}
