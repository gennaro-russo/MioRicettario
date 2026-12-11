using MioRicettario.Core.Models;
using MioRicettario.Core.Shopping;
using Xunit;

namespace MioRicettario.Core.Tests;

public class InstructionFilterTests
{
    [Theory]
    [InlineData("In una ciotola mescolate la farina con il lievito")]
    [InlineData("Impastate per 10 minuti fino a ottenere un impasto liscio")]
    [InlineData("1. Sciogliete il lievito nell'acqua tiepida")]
    [InlineData("Lasciate lievitare 2 ore")]
    [InlineData("Cuocete in forno statico a 220° per 15 minuti")]
    [InlineData("Quando avrà raddoppiato il volume stendetelo nella teglia")]
    [InlineData("Stendere l'impasto nella teglia oliata. Lasciare riposare ancora 30 minuti")]
    public void Instructions_AreDetected(string line) => Assert.True(ShoppingListBuilder.LooksLikeInstruction(line), line);

    [Theory]
    [InlineData("500 g di farina 0")]
    [InlineData("Farina manitoba 250 g")]
    [InlineData("7 g di lievito di birra secco")]
    [InlineData("Olio extravergine d'oliva q.b.")]
    [InlineData("Sale fino 12 g")]
    [InlineData("1 cucchiaino di zucchero")]
    [InlineData("Pomodorini ciliegino")]
    [InlineData("Mozzarella per pizza 250 g")]
    [InlineData("Porri")]
    [InlineData("Acqua a temperatura ambiente 350 ml")]
    public void Ingredients_AreKept(string line) => Assert.False(ShoppingListBuilder.LooksLikeInstruction(line), line);

    [Fact]
    public void FromRecipe_SkipsStepsMixedIntoIngredients()
    {
        var r = new Recipe
        {
            Title = "Focaccia 1000 bolle",
            Ingredients = ["500 g di farina", "400 ml di acqua", "In una ciotola mescolate farina e acqua", "Lasciate riposare 1 ora", "10 g di sale"],
        };
        Assert.Equal(["farina", "sale"], ShoppingListBuilder.FromRecipe(r).Select(i => i.Name));
        Assert.Contains("passaggi tra gli ingredienti", RecipeMaintenance.ReviewReasons(r));

        Assert.True(RecipeMaintenance.NormalizeStructure(r));
        Assert.Equal(3, r.Ingredients.Count);
        Assert.Equal("In una ciotola mescolate farina e acqua", r.Steps[0]);
        Assert.DoesNotContain("passaggi tra gli ingredienti", RecipeMaintenance.ReviewReasons(r));
    }
}
