using MioRicettario.Core.Shopping;
using MioRicettario.Core.Text;
using Xunit;

namespace MioRicettario.Core.Tests;

public class ReviewFixTests
{
    [Theory]
    [InlineData("1 1/2 cucchiai di zucchero", 2, "3 cucchiai di zucchero")]
    [InlineData("1.000 g di farina", 2, "2000 g di farina")]
    [InlineData("3-4 patate", 2, "6-8 patate")]
    [InlineData("100-150 g di zucchero", 2, "200-300 g di zucchero")]
    [InlineData("1½ cucchiaio di olio", 2, "3 cucchiaio di olio")]
    public void Scaler(string line, double factor, string expected) =>
        Assert.Equal(expected, IngredientScaler.Scale(line, factor));

    [Theory]
    [InlineData("1/2 bicchiere di latte", "latte", "0,5 bicchiere")]
    [InlineData("1¼ cucchiaio di zucchero", "zucchero", "1,25 cucchiaio")]
    [InlineData("2½ uova", "uova", "2,5")]
    [InlineData("1.000 g di farina", "farina", "1 kg")]
    public void ShoppingParsesFractions(string line, string name, string qty)
    {
        var item = ShoppingListBuilder.ParseLine(line)!;
        Assert.Equal(name, item.Name);
        Assert.Equal(qty, item.Quantity);
    }
}
