using Snow.Cli;

namespace Snow.Core.Tests;

public class CliCommandTableTests
{
    [Theory]
    [InlineData("account list", "accounts")]
    [InlineData("account use 2", "accounts")]
    [InlineData("accounts", "accounts")]
    [InlineData("friend online", "friends")]
    [InlineData("report bf4 --stats", "reports")]
    [InlineData("profile SomePlayer", "player")]
    [InlineData("profile Some Player --json", "player")]
    [InlineData("profile bf3", "profiles")]
    [InlineData("profile bf4 add Low --args -x", "profiles")]
    [InlineData("profile vu", "profiles")]
    [InlineData("profiles bf3 list", "profiles")]
    [InlineData("updates --check", "update")]
    [InlineData("verify bf4", "repair")]
    [InlineData("language", "languages")]
    [InlineData("language bf4 de_DE", "languages")]
    [InlineData("uninstall bf4 --yes", "remove")]
    [InlineData("uninstall", "uninstall")]
    [InlineData("uninstall --purge", "uninstall")]
    [InlineData("pb bf4", "punkbuster")]
    [InlineData("queue pause bf4", "downloads")]
    [InlineData("notify off", "notifications")]
    [InlineData("join-register", "links register")]
    [InlineData("links register", "links register")]
    [InlineData("debug-personas", "debug personas")]
    [InlineData("bl-get /bf3/", "debug battlelog")]
    [InlineData("sal query", "debug sal")]
    [InlineData("entitlements", "debug entitlements")]
    [InlineData("catalog Origin.OFR.1", "debug catalog")]
    [InlineData("download-info", "debug download-info")]
    [InlineData("download-list --all", "debug download-list")]
    [InlineData("download vu", "download vu")]
    [InlineData("download VU", "download vu")]
    [InlineData("download bf4 --with-dlc", "download")]
    [InlineData("launch vu --bf3 /games/bf3", "launch vu")]
    [InlineData("launch bf3 --coop 2", "launch")]
    [InlineData("--version", "version")]
    [InlineData("-v", "version")]
    [InlineData("servers bf4 --password x", "servers")]
    public void Old_and_new_names_reach_the_same_command(string line, string canonical)
    {
        var match = CommandTable.Find(line.Split(' '));

        Assert.NotNull(match);
        Assert.Equal(canonical, match.Command.AliasOf ?? match.Command.Name);
    }

    [Fact]
    public void A_grouped_command_gets_its_own_word_as_the_first_argument()
    {
        var args = "debug sal { me { id } } --vars {}".Split(' ');
        var match = CommandTable.Find(args)!;

        Assert.Equal(["sal", "{", "me", "{", "id", "}", "}", "--vars", "{}"], match.ArgsFor(args));
        Assert.Equal(["vu", "--bf3", "dir"], CommandTable.Find(["launch", "vu", "--bf3", "dir"])!.ArgsFor(["launch", "vu", "--bf3", "dir"]));
        Assert.Equal(["sal", "q"], CommandTable.Find(["sal", "q"])!.ArgsFor(["sal", "q"]));
    }

    [Theory]
    [InlineData("uninstall --help", true)]
    [InlineData("install -h", true)]
    [InlineData("download bf4 --help", true)]
    [InlineData("self-update --help", true)]
    [InlineData("stub-ea /?", true)]
    [InlineData("wine --help", true)]
    [InlineData("wine run setup.exe --help", false)]
    [InlineData("launch vu --help", true)]
    [InlineData("launch vu -server 1.2.3.4 --help", false)]
    [InlineData("games", false)]
    public void Help_flags_show_help_instead_of_running(string line, bool help)
    {
        var args = line.Split(' ');
        var match = CommandTable.Find(args);

        Assert.NotNull(match);
        Assert.Equal(help, match.AsksForHelp(args));
    }

    [Fact]
    public void Unknown_words_match_nothing()
    {
        Assert.Null(CommandTable.Find(["bogus"]));
        Assert.Null(CommandTable.Find(["debug"]));
        Assert.Null(CommandTable.Find([]));
    }

    [Fact]
    public void Every_listed_command_has_help_that_starts_with_its_name()
    {
        foreach (var command in CommandTable.All.Where(c => c.Listed))
        {
            Assert.Contains(command.Section, CommandTable.Sections);
            Assert.NotEmpty(command.Usage);
            Assert.All(command.Usage, line => Assert.StartsWith(command.Name, line.Usage, StringComparison.Ordinal));
            Assert.NotNull(HelpText.For(command.Group));
        }
    }

    [Fact]
    public void Hidden_entries_are_aliases_of_a_listed_command()
    {
        var listed = CommandTable.All.Where(c => c.Listed).Select(c => c.Name).ToHashSet();

        foreach (var hidden in CommandTable.All.Where(c => !c.Listed))
        {
            Assert.NotNull(hidden.AliasOf);
            Assert.Contains(hidden.AliasOf, listed);
            Assert.NotNull(hidden.When);
        }
    }

    [Fact]
    public void No_name_is_taken_twice_without_a_condition()
    {
        var names = CommandTable.All.Where(c => c.When is null).SelectMany(c => c.Names).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void The_overview_lists_every_section_and_command_but_debug()
    {
        var overview = HelpText.Overview;

        foreach (var command in CommandTable.All.Where(c => c.Listed && c.Section != "Debug" && (c.Section != "Linux" || !OperatingSystem.IsWindows())))
            Assert.All(command.Usage, line => Assert.Contains("  " + line.Usage, overview, StringComparison.Ordinal));
        Assert.DoesNotContain("pb ", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("bl-get", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("debug sal", overview, StringComparison.Ordinal);
        Assert.Contains("snow debug", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void Group_help_covers_every_command_sharing_the_first_word()
    {
        var launch = HelpText.For("launch")!;
        var debug = HelpText.For("debug")!;

        Assert.Contains("snow launch vu", launch, StringComparison.Ordinal);
        Assert.Contains("--coop", launch, StringComparison.Ordinal);
        Assert.Contains("snow debug sal", debug, StringComparison.Ordinal);
        Assert.Null(HelpText.For("bogus"));
    }
}
