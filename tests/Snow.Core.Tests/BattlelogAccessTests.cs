using Snow.App;
using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public sealed class BattlelogAccessTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-test-" + Guid.NewGuid());
    private readonly List<string> _notes = [];

    private BattlelogAccessLog Log() => new(Path.Combine(_dir, "games.json"), _notes.Add);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void ReadsTheOwnedGamesInAFixedOrder()
    {
        const string page = """{"session":{"userGameExpansions":{"1024":[1],"512":[1,4]},"userGames":{"2048":[1],"2":[1,2]}}}""";

        Assert.Equal(["game 2 on 1+2", "game 2048 on 1", "expansion 512 on 1+4", "expansion 1024 on 1"], BattlelogAccess.Owned(page));
        Assert.Empty(BattlelogAccess.Owned("""{"userGames":[],"userGameExpansions":{}}"""));
    }

    [Fact]
    public void NotesOnlyWhatChangedSinceTheLastSignIn()
    {
        Log().SignedIn("1", "Me", ["game 2 on 1", "expansion 512 on 1"]);
        Assert.Single(_notes);
        _notes.Clear();

        Log().SignedIn("1", "Me", []);
        Log().SignedIn("1", "Me", []);
        Log().SignedIn("1", "Me", ["game 2 on 1"]);

        Assert.Equal(["Battlelog: Me no longer has 2: game 2 on 1, expansion 512 on 1.", "Battlelog: Me now also has 1: game 2 on 1."],
            _notes.Where(n => !n.Contains("signed in", StringComparison.Ordinal)));
    }

    [Fact]
    public void NotesEachStartedPlayingPostOnce()
    {
        const string feed = """
            {"data":{"sessionUserId":"5","feedEvents":[
              {"event":"gameaccess","creationDate":1797120010,"GAMEACCESS":{"game":2048,"expansion":0}},
              {"event":"gameaccess","creationDate":1797120000,"GAMEACCESS":{"game":2}},
              {"event":"statusmessage","creationDate":1797120020,"STATUSMESSAGE":{}}]}}
            """;

        Log().SawFeed("1", "Me", feed);
        Log().SawFeed("1", "Me", feed);
        Log().SignedIn("1", "Me", ["game 2 on 1"]);
        Log().SawFeed("1", "Me", feed);

        Assert.Single(_notes, n => n.StartsWith("Battlelog: 2 \"started playing\" posts on the profile of Me", StringComparison.Ordinal));
        Assert.Equal(2, _notes.Count);
    }
}
