using Snow.Cli;

namespace Snow.Core.Tests;

public class UserPathTests
{
    private const string Dir = @"C:\Users\me\AppData\Local\Programs\Snow";

    private static string Expand(string entry) => entry.Replace("%LOCALAPPDATA%", @"C:\Users\me\AppData\Local", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void AddingKeepsUnexpandedEntriesAsTheyAre()
    {
        var path = @"%USERPROFILE%\.dotnet\tools;C:\tools";
        Assert.Equal(path + ";" + Dir, UserPath.WithDir(path, Dir, Expand));
    }

    [Fact]
    public void AddingToAnEmptyPathGivesJustTheFolder()
    {
        Assert.Equal(Dir, UserPath.WithDir(null, Dir, Expand));
        Assert.Equal(Dir, UserPath.WithDir("", Dir, Expand));
    }

    [Fact]
    public void AddingDropsATrailingSeparatorFirst() =>
        Assert.Equal(@"C:\tools;" + Dir, UserPath.WithDir(@"C:\tools;", Dir, Expand));

    [Theory]
    [InlineData(@"C:\tools;C:\Users\me\AppData\Local\Programs\Snow")]
    [InlineData(@"C:\tools;c:\users\ME\AppData\Local\Programs\Snow\")]
    [InlineData(@"%LOCALAPPDATA%\Programs\Snow;C:\tools")]
    public void AFolderAlreadyOnThePathIsNotAddedAgain(string path) => Assert.Null(UserPath.WithDir(path, Dir, Expand));

    [Fact]
    public void RemovingTakesOnlyThatFolderAndKeepsTheRestUnexpanded() =>
        Assert.Equal(@"%USERPROFILE%\.dotnet\tools;C:\tools",
            UserPath.WithoutDir(@"%USERPROFILE%\.dotnet\tools;%LOCALAPPDATA%\Programs\Snow\;C:\tools", Dir, Expand));

    [Fact]
    public void RemovingAFolderThatIsNotThereChangesNothing()
    {
        Assert.Null(UserPath.WithoutDir(@"C:\tools;%USERPROFILE%\bin", Dir, Expand));
        Assert.Null(UserPath.WithoutDir(null, Dir, Expand));
    }
}
