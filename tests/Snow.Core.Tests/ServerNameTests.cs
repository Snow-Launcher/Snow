using Snow.App;

namespace Snow.Core.Tests;

[Collection("bookmarks")]
public sealed class ServerNameTests : IDisposable
{
    private readonly string _before = ServerBookmarks.Directory;

    public ServerNameTests() => ServerBookmarks.Directory = Directory.CreateTempSubdirectory("snow-server-names-").FullName;

    public void Dispose()
    {
        Directory.Delete(ServerBookmarks.Directory, recursive: true);
        ServerBookmarks.Directory = _before;
    }

    [Fact]
    public void A_recent_server_without_a_name_takes_the_favorites_one()
    {
        ServerBookmarks.AddFavorite("vu", "5ad5", "VU BFLAG (EU)");
        ServerBookmarks.AddRecent("vu", "5AD5", null);

        Assert.Equal("VU BFLAG (EU)", Assert.Single(ServerBookmarks.Recent).Name);
        Assert.Equal("VU BFLAG (EU)", ServerBookmarks.NameOf("vu", "5ad5"));
        Assert.Null(ServerBookmarks.NameOf("bf3", "5ad5"));
    }

    [Fact]
    public void A_name_learned_later_is_added_to_the_recent_server_only()
    {
        ServerBookmarks.AddRecent("vu", "a", null);
        ServerBookmarks.AddRecent("vu", "b", null);
        Assert.Null(ServerBookmarks.NameOf("vu", "a"));

        ServerBookmarks.NameRecent("vu", "a", "Rime test");
        ServerBookmarks.NameRecent("vu", "c", "Never joined");

        Assert.Equal([("b", null), ("a", "Rime test")], ServerBookmarks.Recent.Select(r => (r.Guid, r.Name)));
    }
}
