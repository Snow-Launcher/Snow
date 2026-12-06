using Snow.App;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class GameShortcutsTests
{
    private static readonly GameProfile Bf3 = new("bf3", "Battlefield 3™ Limited Edition", "", "", "", "", "", "", "");

    [Fact]
    public void ShortcutsUseTheLibrarysName() => Assert.Equal("Battlefield 3", GameShortcuts.Name(Bf3));

    [Fact]
    public void TheDesktopEntryStartsTheGameThroughSnowAndWaits()
    {
        var entry = GameShortcuts.DesktopEntry(Bf3, "/home/a/.local/bin/snow");
        Assert.StartsWith("[Desktop Entry]\n", entry);
        Assert.Contains("\nName=Battlefield 3\n", entry);
        Assert.Contains("\"/home/a/.local/bin/snow\" launch bf3 --follow\n", entry);
        Assert.Contains("\nTerminal=false\n", entry);
        Assert.Contains("\nCategories=Game;\n", entry);
    }

    [Theory]
    [InlineData("Battlefield: Bad Company 2", "Battlefield - Bad Company 2")]
    [InlineData("Mass Effect: Andromeda", "Mass Effect - Andromeda")]
    [InlineData("What? <A>|\"B\"*/\\ C.", "What AB C")]
    [InlineData("Battlefield 3", "Battlefield 3")]
    public void Shortcut_file_names_are_valid_on_Windows(string name, string expected) =>
        Assert.Equal(expected, GameShortcuts.FileName(name));
}
