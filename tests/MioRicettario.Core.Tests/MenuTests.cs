using MioRicettario.Core.Menus;
using MioRicettario.Core.Models;
using Xunit;

namespace MioRicettario.Core.Tests;

public class MenuTests
{
    private static (Menu, Dictionary<Guid, Recipe>) Christmas()
    {
        var lasagna = new Recipe { Title = "Lasagna", Servings = 4, Categories = ["Primi"], Ingredients = ["500 g farina", "4 uova"] };
        var tiramisu = new Recipe { Title = "Tiramisù", Categories = ["Dolci"], Ingredients = ["3 uova", "250 g mascarpone"] };
        var antipasto = new Recipe { Title = "Tartine", Categories = ["Antipasti"], Ingredients = ["1 pancarré"] };
        var menu = new Menu
        {
            Name = "Natale", Occasion = "Pranzo", Guests = 8,
            Entries = [new() { RecipeId = tiramisu.Id, Servings = 2 }, new() { RecipeId = lasagna.Id }, new() { RecipeId = antipasto.Id }],
            ExtraItems = ["2 bottiglie spumante"],
        };
        return (menu, new[] { lasagna, tiramisu, antipasto }.ToDictionary(r => r.Id));
    }

    [Fact]
    public void Shopping_ScalesByGuestsAndDose_AndAddsExtras()
    {
        var (menu, recipes) = Christmas();
        var items = MenuShopping.Build(menu, recipes);
        Assert.Equal("1 kg", items.Single(i => i.Name == "farina").Quantity);   // lasagna ×2 (8 ospiti / 4)
        Assert.Equal("14", items.Single(i => i.Name == "uova").Quantity);       // 8 + 3×2
        Assert.Equal("500 g", items.Single(i => i.Name == "mascarpone").Quantity);
        Assert.Contains(items, i => i.Name == "spumante" && i.Quantity == "2 bottiglie");
    }

    [Fact]
    public void Checked_ItemsAreMarked()
    {
        var (menu, recipes) = Christmas();
        menu.CheckedItems.Add(MioRicettario.Core.Shopping.ShoppingListBuilder.Key("uova"));
        Assert.True(MenuShopping.Build(menu, recipes).Single(i => i.Name == "uova").IsChecked);
    }

    [Fact]
    public void Courses_AreInClassicOrder_AndTextIsShareable()
    {
        var (menu, recipes) = Christmas();
        Assert.Equal(["Antipasti", "Primi", "Dolci"], MenuShopping.Courses(menu, recipes).Select(c => c.Course));
        var text = MenuShopping.ToText(menu, recipes, withShopping: true);
        Assert.Contains("Natale", text);
        Assert.Contains("• Lasagna", text);
        Assert.Contains("SPESA", text);
    }

    [Fact]
    public void Sync_RoundTripAndNewestWins()
    {
        var (menu, _) = Christmas();
        var newer = menu.Clone();
        newer.Name = "Natale 2026";
        newer.UpdatedAtUtc = menu.UpdatedAtUtc.AddMinutes(1);
        var merged = MenuSync.Merge([menu], MenuSync.Deserialize(MenuSync.Serialize([newer])));
        Assert.Equal("Natale 2026", merged.Single().Name);
        Assert.Equal(3, merged.Single().Entries.Count);
    }
}
