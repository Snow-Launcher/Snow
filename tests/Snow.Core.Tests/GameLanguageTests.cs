using System.Xml.Linq;
using Snow.App;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class GameLanguageTests
{
    [Theory]
    [InlineData("de-DE", "de_DE")]
    [InlineData("de_de", "de_DE")]
    [InlineData("EN_us", "en_US")]
    [InlineData("pt_BR", "pt_BR")]
    [InlineData("de", "de_DE")]
    [InlineData("nonsense", null)]
    [InlineData("", null)]
    public void Normalizes(string input, string? expected) => Assert.Equal(expected, GameLanguage.Normalize(input));

    private static readonly string[] Bf4 = { "en_US", "fr_FR", "de_DE", "pt_BR", "zh_TW" };

    [Theory]
    [InlineData("de_DE", "de_DE")]
    [InlineData("de_AT", "de_DE")]
    [InlineData("pt_PT", "pt_BR")]
    [InlineData("nl_NL", "en_US")]
    public void ChoosesWhatTheGameHas(string wanted, string expected) => Assert.Equal(expected, GameLanguage.Choose(wanted, Bf4));

    [Fact]
    public void WithoutAListTheWantedOne() => Assert.Equal("nl_NL", GameLanguage.Choose("nl_NL", Array.Empty<string>()));

    [Fact]
    public void FallsBackToTheFirstWithoutEnglish() => Assert.Equal("ja_JP", GameLanguage.Choose("nl_NL", new[] { "ja_JP", "ko_KR" }));

    [Fact]
    public void ReadsLocalesList() => Assert.Equal(new[] { "en_US", "fr_FR", "de_DE" }, GameLanguage.Available(XDocument.Parse(
        "<DiPManifest><runtime/><locales>en_US,fr_FR, de_DE</locales></DiPManifest>")));

    [Fact]
    public void ReadsBf3StyleLocaleInfo() => Assert.Equal(new[] { "en_US", "de_DE" }, GameLanguage.Available(XDocument.Parse(
        "<game><metadata><localeInfo locale=\"en_US\"/><localeInfo locale=\"de_DE\"/><localeInfo locale=\"en_US\"/></metadata></game>")));

    [Fact]
    public void SystemLocaleIsAnEaLocale() => Assert.Matches("^[a-z]{2,3}_[A-Z]{2}$", GameLanguage.SystemLocale());

    [Fact]
    public void PerGameBeatsDefaultBeatsSystem()
    {
        var settings = new SnowSettings { Language = "en_US", GameLanguages = new() { ["bf4"] = "de_DE" } };
        Assert.Equal(("de_DE", "set for this game"), settings.WantedLanguage("bf4"));
        Assert.Equal(("en_US", "your default"), settings.WantedLanguage("bf3"));
        Assert.Equal("the system's", new SnowSettings().WantedLanguage("bf3").Source);
    }
}
