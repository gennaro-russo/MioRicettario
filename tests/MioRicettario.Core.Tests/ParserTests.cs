using MioRicettario.Core.Ai;
using MioRicettario.Core.Import;
using MioRicettario.Core.Models;
using MioRicettario.Core.Text;
using MioRicettario.Core.Video;
using Xunit;

namespace MioRicettario.Core.Tests;

public class ParserTests
{
    private static string Data(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", name));

    [Fact]
    public void GialloZafferano_JsonLd_IsParsed()
    {
        var recipe = JsonLdRecipeParser.Parse(Data("gz-carbonara.html"), new Uri("https://ricette.giallozafferano.it/Spaghetti-alla-Carbonara.html"));

        Assert.NotNull(recipe);
        Assert.Equal("Spaghetti alla Carbonara", recipe!.Title);
        Assert.Equal(4, recipe.Servings);
        Assert.Equal(15, recipe.PrepMinutes);
        Assert.Equal(10, recipe.CookMinutes);
        Assert.Contains("Spaghetti 320 g", recipe.Ingredients);
        Assert.Equal(6, recipe.Steps.Count);
        Assert.Equal("Primi piatti", recipe.Category);
        Assert.DoesNotContain("ricette", recipe.Tags);
    }

    [Fact]
    public void GialloZafferano_PhotoReferences_AreRemoved()
    {
        var recipe = JsonLdRecipeParser.Parse(Data("gz-carbonara.html"))!;
        var steps = GialloZafferano.RemovePhotoReferences(recipe.Steps);

        Assert.Contains("tagliatelo prima a fette e poi a striscioline spesse circa 1cm.", steps[0]);
        Assert.Contains("rosolate per circa 10 minuti", steps[1]);
        Assert.Contains("padella antiaderente e rosolate", steps[1]);
        Assert.DoesNotContain(" 18", steps[^1]);
    }

    [Fact]
    public void GialloZafferano_Video_IsFound()
    {
        var doc = new HtmlAgilityPack.HtmlDocument();
        doc.LoadHtml(Data("gz-carbonara.html"));
        Assert.Equal("https://ptp.stbm.it/v/n8qn8vgzfg", GialloZafferano.FindVideoScriptUrl(doc)!.ToString());

        var url = GialloZafferano.ExtractVideoUrlFromPlayerScript(Data("gz-player.js"));
        Assert.Equal("https://video.giallozafferano.it/amets/giallozafferano/2024/02/n8qn8v/n8qn8v.m3u8", url);
    }

    [Fact]
    public void GialloZafferanoBlog_JsonLdInGraph_IsParsed()
    {
        var recipe = JsonLdRecipeParser.Parse(Data("gz-blog.html"));
        Assert.NotNull(recipe);
        Assert.Equal("Pasta al limone cremosa con burrata", recipe!.Title);
        Assert.Equal(4, recipe.Servings);
        Assert.Equal("Pasta", recipe.Category);
        Assert.NotEmpty(recipe.Ingredients);
        Assert.NotEmpty(recipe.Steps);
        Assert.StartsWith("https://", recipe.ImageUrl);
    }

    [Theory]
    [InlineData("Guarda questa ricetta https://www.instagram.com/reel/DAbc123_-x/?igsh=xyz", RecipeSource.Instagram, "DAbc123_-x")]
    [InlineData("https://instagram.com/p/C1x2y3z4/", RecipeSource.Instagram, "C1x2y3z4")]
    [InlineData("https://www.instagram.com/chef.mario/reel/DQwe/", RecipeSource.Instagram, "DQwe")]
    [InlineData("https://ricette.giallozafferano.it/Spaghetti-alla-Carbonara.html", RecipeSource.GialloZafferano, null)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=1", RecipeSource.YouTube, null)]
    [InlineData("https://www.cucchiaio.it/ricetta/pasta/", RecipeSource.Web, null)]
    [InlineData("https://www.facebook.com/share/r/1AbCdEf/", RecipeSource.Facebook, null)]
    [InlineData("https://fb.watch/abc123/", RecipeSource.Facebook, null)]
    [InlineData("https://m.facebook.com/story.php?story_fbid=1&id=2", RecipeSource.Facebook, null)]
    public void SourceDetector_RecognisesLinks(string text, RecipeSource source, string? shortcode)
    {
        var link = SourceDetector.Detect(text);
        Assert.NotNull(link);
        Assert.Equal(source, link!.Source);
        Assert.Equal(shortcode, link.InstagramShortcode);
    }

    [Fact]
    public void Facebook_VideoEmbed()
    {
        Assert.True(SourceDetector.IsFacebookVideo("https://www.facebook.com/ricette/videos/123/"));
        Assert.True(SourceDetector.IsFacebookVideo("https://www.facebook.com/reel/456"));
        Assert.False(SourceDetector.IsFacebookVideo("https://www.facebook.com/ricette/posts/789"));
        Assert.StartsWith("https://www.facebook.com/plugins/video.php?href=https%3A%2F%2F",
            SourceDetector.FacebookVideoEmbedUrl("https://www.facebook.com/reel/456"));
    }

    [Fact]
    public void InstagramCaption_WithHeaders_IsParsed()
    {
        const string caption = """
            🍋 Pasta al limone cremosa! La faccio sempre quando ho poco tempo 😍

            📝 Ingredienti per 2 persone:
            • 200 g di spaghetti
            • 1 limone non trattato
            • 30 g di burro
            • Parmigiano q.b.
            • Sale e pepe q.b.

            👩‍🍳 Procedimento:
            1. Cuoci la pasta in abbondante acqua salata.
            2. Nel frattempo sciogli il burro in padella con la scorza del limone.
            3. Scola la pasta e mantecala con il succo di limone e il parmigiano.

            Salva il reel per non perderlo! 📌
            #pasta #ricettefacili #limone
            """;

        var parsed = RecipeTextParser.Parse(caption);

        Assert.Equal("Pasta al limone cremosa", parsed.Title);
        Assert.Equal(2, parsed.Servings);
        Assert.Equal(5, parsed.Ingredients.Count);
        Assert.Equal("200 g di spaghetti", parsed.Ingredients[0]);
        Assert.Equal(3, parsed.Steps.Count);
        Assert.StartsWith("Cuoci la pasta", parsed.Steps[0]);
        Assert.DoesNotContain(parsed.Steps, s => s.Contains("Salva"));
    }

    [Fact]
    public void InstagramCaption_WithoutHeaders_UsesHeuristics()
    {
        const string caption = """
            Pancake proteici in 5 minuti
            2 uova
            150 ml latte
            100 g farina d'avena
            1 cucchiaino di lievito
            Frulla tutti gli ingredienti fino a ottenere una pastella liscia.
            Cuoci in padella antiaderente un mestolo alla volta, 1 minuto per lato.
            """;

        var parsed = RecipeTextParser.Parse(caption);

        Assert.Equal("Pancake proteici in 5 minuti", parsed.Title);
        Assert.Equal(4, parsed.Ingredients.Count);
        Assert.Equal(2, parsed.Steps.Count);
    }

    [Fact]
    public void InstagramCaption_InlineIngredients_AreSplit()
    {
        var parsed = RecipeTextParser.Parse("Ingredienti: 250 g mascarpone, 3 uova, 80 g zucchero, savoiardi, caffè\nPreparazione: monta i tuorli con lo zucchero, aggiungi il mascarpone e componi a strati.");
        Assert.Equal(5, parsed.Ingredients.Count);
        Assert.Single(parsed.Steps);
    }

    [Theory]
    [InlineData("Spaghetti 320 g", 0.5, "Spaghetti 160 g")]
    [InlineData("Farina 00 200 g", 2, "Farina 00 400 g")]
    [InlineData("Tuorli (di uova medie) 6", 0.5, "Tuorli (di uova medie) 3")]
    [InlineData("2 uova", 1.5, "3 uova")]
    [InlineData("1/2 cucchiaino di sale", 2, "1 cucchiaino di sale")]
    [InlineData("1,5 l di latte", 2, "3 l di latte")]
    [InlineData("Pepe nero q.b.", 2, "Pepe nero q.b.")]
    [InlineData("1 uovo", 0.5, "½ uovo")]
    [InlineData("Forno a 180 °C, 3 mele", 2, "Forno a 180 °C, 6 mele")]
    public void IngredientScaler_ScalesQuantities(string line, double factor, string expected)
    {
        Assert.Equal(expected, IngredientScaler.Scale(line, factor));
    }

    [Fact]
    public void AiResponse_InCodeFence_IsParsed()
    {
        var parsed = AiRecipeExtractor.ParseResponse("""
            ```json
            {"title":"Tiramisù","servings":"6 persone","ingredients":["250 g mascarpone"],"steps":["Monta le uova."],"notes":null}
            ```
            """);
        Assert.Equal("Tiramisù", parsed.Title);
        Assert.Equal(6, parsed.Servings);
        Assert.Single(parsed.Ingredients);
        Assert.Single(parsed.Steps);
    }

    [Fact]
    public void VideoPresenter_BuildsHlsPlayer()
    {
        var content = VideoPresenter.For(new Recipe { VideoUrl = "https://x/y.m3u8" });
        Assert.NotNull(content!.Html);
        Assert.Contains("hls.min.js", content.Html);

        var ig = VideoPresenter.For(new Recipe { VideoEmbedUrl = "https://www.instagram.com/reel/abc/embed/" });
        Assert.Equal("https://www.instagram.com/reel/abc/embed/", ig!.Url);
    }

    [Fact]
    public void RecipeJson_RoundTrip_KeepsData()
    {
        var r = new Recipe { Title = "Prova", Ingredients = ["1 uovo"], Steps = ["Sbatti"], RemoteId = "drive-id" };
        var clone = r.Clone();
        Assert.Equal(r.Id, clone.Id);
        Assert.Equal("drive-id", clone.RemoteId);
        Assert.DoesNotContain("drive-id", RecipeJson.Serialize(r));
        var many = RecipeJson.DeserializeMany(RecipeJson.SerializeMany([r]));
        Assert.Single(many);
    }
}
