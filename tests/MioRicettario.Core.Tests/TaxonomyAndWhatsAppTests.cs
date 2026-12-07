using System.IO.Compression;
using System.Text;
using MioRicettario.Core.Import;
using MioRicettario.Core.Models;
using Xunit;

namespace MioRicettario.Core.Tests;

public class TaxonomyTests
{
    [Theory]
    [InlineData("Primi piatti", "Primi")]
    [InlineData("Dolci e dessert", "Dolci")]
    [InlineData("Antipasti", "Antipasti")]
    [InlineData("Lievitati", "Pizze e lievitati")]
    [InlineData("Secondi piatti", "Secondi")]
    [InlineData("Qualcosa di strano", null)]
    public void MapCourse_TranslatesSiteCategories(string raw, string? expected) =>
        Assert.Equal(expected, Taxonomy.MapCourse(raw));

    [Fact]
    public void DetectDiet_RecognisesMeatFishVegetarianVegan()
    {
        Assert.Equal("Carne", Taxonomy.DetectDiet(new Recipe { Ingredients = ["Spaghetti 320 g", "Guanciale 150 g", "Tuorli 6"] }));
        Assert.Equal("Pesce", Taxonomy.DetectDiet(new Recipe { Ingredients = ["Linguine 320 g", "Vongole 1 kg", "Prezzemolo"] }));
        Assert.Equal("Terra e mare", Taxonomy.DetectDiet(new Recipe { Ingredients = ["Salsiccia 200 g", "Gamberi 300 g"] }));
        Assert.Equal("Vegetariano", Taxonomy.DetectDiet(new Recipe { Ingredients = ["Farina 500 g", "Uova 3", "Burro 100 g"] }));
        Assert.Equal("Vegano", Taxonomy.DetectDiet(new Recipe { Ingredients = ["Ceci 400 g", "Latte di soia 100 ml", "Burro di arachidi 2 cucchiai"] }));
        Assert.Equal("Vegano", Taxonomy.DetectDiet(new Recipe { Ingredients = ["Farina 1 kg", "Acqua 650 ml", "Sale 25 g", "Lievito 6 g"] }));
        Assert.Null(Taxonomy.DetectDiet(new Recipe()));
        Assert.Equal("Vegetariano", Taxonomy.DetectDiet(new Recipe { Ingredients = ["x"] }, siteDiets: ["VegetarianDiet"]));
    }

    [Fact]
    public void Apply_SetsCourseDietAndTags()
    {
        var r = new Recipe
        {
            Title = "Struffoli napoletani",
            Category = "Dolci",
            Ingredients = ["Farina 00 400 g", "Uova 4", "Miele 300 g"],
            Tags = ["ricette", "Struffoli"],
        };
        Taxonomy.Apply(r);
        Assert.Equal("Dolci", r.Category);
        Assert.Equal("Vegetariano", r.Diet);
        Assert.Contains("Natale", r.Tags);
        Assert.DoesNotContain("Struffoli", r.Tags);
    }

    [Fact]
    public void Apply_GuessesCourseFromTitle()
    {
        var r = new Recipe { Title = "Focaccia pugliese con pomodorini" };
        Taxonomy.Apply(r);
        Assert.Equal("Pizze e lievitati", r.Category);
    }
}

public class WhatsAppTests
{
    private const string AndroidChat = """
        07/12/26, 10:15 - Gennaro: Guarda questa! https://www.instagram.com/reel/DAbc123/?igsh=xyz
        07/12/26, 10:16 - Maria: <Media omessi>
        07/12/26, 10:17 - Maria: Bellissima 😍
        07/12/26, 10:20 - Maria: https://ricette.giallozafferano.it/Tiramisu.html
        07/12/26, 10:21 - Gennaro: https://www.instagram.com/reel/DAbc123/
        07/12/26, 11:00 - Maria: Torta di mele della nonna
        Ingredienti:
        3 mele
        200 g farina
        150 g zucchero
        3 uova
        Procedimento: sbatti uova e zucchero, aggiungi la farina e le mele a fettine, inforna a 180° per 40 minuti.
        08/12/26, 09:00 - Gennaro: ci vediamo da Mario https://maps.app.goo.gl/abc
        Mario ha aggiunto Luca
        """;

    [Fact]
    public void Android_ExportIsParsed()
    {
        var messages = WhatsAppChatParser.ParseMessages(AndroidChat);
        Assert.Equal(7, messages.Count);
        Assert.Equal("Maria", messages[5].Sender);
        Assert.Contains("200 g farina", messages[5].Text);
        Assert.Equal(new DateTime(2026, 12, 7, 11, 0, 0), messages[5].Date);
    }

    [Fact]
    public void FindRecipes_ReturnsLinksAndTextsWithoutDuplicates()
    {
        var items = WhatsAppChatParser.FindRecipes(AndroidChat);
        Assert.Equal(3, items.Count);
        Assert.Equal(WhatsAppItemKind.Link, items[0].Kind);
        Assert.Equal("DAbc123", items[0].Link!.InstagramShortcode);
        Assert.Equal(RecipeSource.GialloZafferano, items[1].Link!.Source);
        Assert.Equal(WhatsAppItemKind.Testo, items[2].Kind);
        Assert.StartsWith("Torta di mele", items[2].Preview);
    }

    [Fact]
    public void Ios_ExportInZip_IsParsed()
    {
        const string ios = "[07/12/26, 10:15:02] Gennaro: https://youtu.be/dQw4w9WgXcQ\n[07/12/26, 10:16:30] Maria: ok\n";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var e = zip.CreateEntry("_chat.txt");
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(ios);
        }
        ms.Position = 0;
        var text = WhatsAppChatParser.ReadExport(ms, "chat.zip");
        var items = WhatsAppChatParser.FindRecipes(text);
        Assert.Single(items);
        Assert.Equal(RecipeSource.YouTube, items[0].Link!.Source);
    }
}
