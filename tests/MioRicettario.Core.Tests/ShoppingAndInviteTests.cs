using MioRicettario.Core.Models;
using MioRicettario.Core.Sharing;
using MioRicettario.Core.Shopping;
using Xunit;

namespace MioRicettario.Core.Tests;

public class ShoppingTests
{
    [Theory]
    [InlineData("200 g di farina 00", "farina 00", "200 g")]
    [InlineData("Farina 00 200 g", "farina 00", "200 g")]
    [InlineData("3 uova", "uova", "3")]
    [InlineData("Sale fino q.b.", "sale fino", null)]
    [InlineData("1 spicchio d'aglio", "aglio", "1 spicchio")]
    [InlineData("Burro 100 gr", "burro", "100 g")]
    [InlineData("Pepe nero", "pepe nero", null)]
    public void ParseLine(string line, string name, string? qty)
    {
        var item = ShoppingListBuilder.ParseLine(line)!;
        Assert.Equal(name, item.Name);
        Assert.Equal(qty, item.Quantity);
    }

    [Fact]
    public void Water_IsSkipped() => Assert.Null(ShoppingListBuilder.ParseLine("Acqua tiepida 300 ml"));

    [Fact]
    public void FromRecipe_ScalesSkipsHeadersAndMerges()
    {
        var r = new Recipe
        {
            Title = "Crostata", Servings = 4,
            Ingredients = ["Per la frolla:", "Farina 00 300 g", "Burro 150 g", "Per la crema:", "Farina 00 50 g", "2 uova"],
        };
        var items = ShoppingListBuilder.FromRecipe(r, 8);
        Assert.Equal(3, items.Count);
        Assert.Equal("700 g", items.Single(i => i.Name == "farina 00").Quantity);
        Assert.Equal("4", items.Single(i => i.Name == "uova").Quantity);
        Assert.All(items, i => Assert.Equal(["Crostata (8 porz.)"], i.ForRecipes));
    }

    [Fact]
    public void AddOrMerge_SumsKgAndGrams_AndKeepsOtherUnits()
    {
        var list = new List<ShoppingItem> { new() { Name = "patate", Quantity = "1 kg" } };
        ShoppingListBuilder.AddOrMerge(list, new ShoppingItem { Name = "Patate", Quantity = "500 g" });
        ShoppingListBuilder.AddOrMerge(list, new ShoppingItem { Name = "patata", Quantity = "2" });
        Assert.Single(list);
        Assert.Equal("1,5 kg + 2", list[0].Quantity);
    }

    [Fact]
    public void Aisles()
    {
        Assert.Equal("Frutta e verdura", ShoppingAisles.Guess("peperoni rossi"));
        Assert.Equal("Spezie e aromi", ShoppingAisles.Guess("pepe nero"));
        Assert.Equal("Salumi e formaggi", ShoppingAisles.Guess("fior di latte"));
        Assert.Equal("Latte, burro e uova", ShoppingAisles.Guess("latte intero"));
        Assert.Equal("Pane e forno", ShoppingAisles.Guess("pasta sfoglia"));
        Assert.Equal("Pasta, riso e farine", ShoppingAisles.Guess("farina 00"));
        Assert.Equal("Frutta e verdura", ShoppingAisles.Guess("fragole"));
    }

    [Fact]
    public void Voice_SplitsAndConvertsQuantities()
    {
        var items = VoiceShoppingParser.Parse("Aggiungi due litri di latte, il pane e un chilo e mezzo di patate alla lista della spesa");
        Assert.Equal(["latte", "pane", "patate"], items.Select(i => i.Name));
        Assert.Equal("2 l", items[0].Quantity);
        Assert.Null(items[1].Quantity);
        Assert.Equal("1,5 kg", items[2].Quantity);

        var more = VoiceShoppingParser.Parse("mi servono mezzo chilo di macinato, due etti di prosciutto cotto e sale e pepe");
        Assert.Equal("500 g", more.Single(i => i.Name == "macinato").Quantity);
        Assert.Equal("200 g", more.Single(i => i.Name == "prosciutto cotto").Quantity);
        Assert.Contains(more, i => i.Name == "sale e pepe");
    }

    [Fact]
    public void Sync_NewestWins_AndKeepsTombstones()
    {
        var id = Guid.NewGuid();
        var old = new ShoppingItem { Id = id, Name = "latte", UpdatedAtUtc = DateTime.UtcNow.AddMinutes(-5) };
        var deleted = new ShoppingItem { Id = id, Name = "latte", IsDeleted = true, UpdatedAtUtc = DateTime.UtcNow };
        var extra = new ShoppingItem { Name = "pane" };
        var merged = ShoppingListSync.Merge([old, extra], [deleted]);
        Assert.True(merged.Single(i => i.Id == id).IsDeleted);
        Assert.Equal(2, merged.Count);
        var json = ShoppingListSync.Serialize(merged);
        Assert.Equal(2, ShoppingListSync.Deserialize(json).Count);
    }
}

public class InviteTests
{
    [Fact]
    public void Code_RoundTrip()
    {
        var code = InviteCode.Generate();
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", code);
        Assert.Equal(code, InviteCode.Normalize(code.ToLowerInvariant().Replace("-", " ")));
        Assert.Null(InviteCode.Normalize("ABC"));

        var payload = new InvitePayload { FolderId = "abc123", OwnerName = "Gennaro", ExpiresAtUtc = DateTime.UtcNow.AddDays(7) };
        var file = InviteCode.Encrypt(payload, code);
        Assert.DoesNotContain("abc123", file);
        Assert.Equal("abc123", InviteCode.Decrypt(file, code)!.FolderId);
        Assert.Null(InviteCode.Decrypt(file, InviteCode.Generate()));
        Assert.StartsWith("invito-", InviteCode.FileNameFor(code));
        Assert.Equal(InviteCode.FileNameFor(code), InviteCode.FileNameFor(code));
    }

    [Fact]
    public void SharedSettings_RoundTrip()
    {
        var s = SharedSettings.FromAi(new Core.Ai.AiSettings(Core.Ai.AiProvider.Gemini, "KEY", null, Core.Ai.AiMode.SeServe), "Gennaro", "g@x.it");
        var back = SharedSettings.FromJson(s.ToJson())!;
        Assert.True(back.HasAi);
        Assert.Equal("KEY", back.ToAi().ApiKey);
    }
}

public class ShoppingDoseTests
{
    [Fact]
    public void RecipeWithoutServings_UsesMultiplier()
    {
        var r = new MioRicettario.Core.Models.Recipe { Title = "Pancake", Ingredients = ["200 g farina", "2 uova"] };
        var items = MioRicettario.Core.Shopping.ShoppingListBuilder.FromRecipe(r, 2);
        Xunit.Assert.Equal("400 g", items.Single(i => i.Name == "farina").Quantity);
        Xunit.Assert.Equal("4", items.Single(i => i.Name == "uova").Quantity);
    }
}
