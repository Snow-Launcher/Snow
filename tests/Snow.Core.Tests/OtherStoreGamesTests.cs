using Snow.Content.Library;
using Xunit;

namespace Snow.Core.Tests;

public class OtherStoreGamesTests
{
    [Theory]
    [InlineData("The Sims™ 4", "the-sims-4")]
    [InlineData("Battlefield™ 1", "battlefield-1")]
    [InlineData("Battlefield V Definitive Edition", "battlefield-v")]
    [InlineData("Plants vs. Zombies™ Game of the Year Edition", "plants-vs-zombies")]
    public void Slugify_DropsMarksAndEdition(string name, string slug) =>
        Assert.Equal(slug, OtherStoreGames.Slugify(name));

    [Fact]
    public void The_store_slug_from_EA_wins_over_the_name() =>
        Assert.Equal("battlefield-5", new OtherStoreGame("x", "Battlefield V Definitive Edition", "BF19PC", 0, "battlefield-5").Slug);

    [Fact]
    public void Without_a_store_slug_the_name_is_used_and_marked_as_a_guess()
    {
        var game = new OtherStoreGame("x", "Battlefield V Definitive Edition", "BF19PC", 0);

        Assert.Equal("battlefield-v", game.Slug);
        Assert.True(game.SlugGuessed);
    }

    [Theory]
    [InlineData("battlefield-5")]
    [InlineData("Battlefield V")]
    [InlineData("battlefield-v")]
    public void A_game_matches_its_slug_or_its_name(string query) =>
        Assert.True(new OtherStoreGame("x", "Battlefield V Definitive Edition", "BF19PC", 0, "battlefield-5").Matches(query));

    [Fact]
    public void Store_slugs_are_read_per_offer()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"gameProducts":{"items":[
              {"originOfferId":"Origin.OFR.50.0004346","gameSlug":"battlefield-5"},
              {"originOfferId":"OFB-EAST:109552299","gameSlug":"the-sims-4"},
              {"originOfferId":"OFB-EAST:1","gameSlug":null}]}}
            """);

        Assert.Equal(
            new[] { ("Origin.OFR.50.0004346", "battlefield-5"), ("OFB-EAST:109552299", "the-sims-4") },
            OtherStoreGames.ReadStoreSlugs(doc.RootElement).ToArray());
    }
}
