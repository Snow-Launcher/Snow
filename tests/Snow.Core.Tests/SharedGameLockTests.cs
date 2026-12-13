using System.Text;
using Snow.Core.Platform;

namespace Snow.Core.Tests;

public class SharedGameLockTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData((1 << 20) - 10, true)]
    [InlineData((2 << 20) + 7, true)]
    [InlineData(-1, false)]
    public void A_game_uses_the_lock_when_its_program_names_it(int at, bool uses)
    {
        var file = Path.Combine(Path.GetTempPath(), "snow-lock-" + Guid.NewGuid().ToString("N"));
        var program = new byte[3 << 20];
        if (at >= 0) Encoding.ASCII.GetBytes(SharedGameLock.Name).CopyTo(program, at);
        try
        {
            File.WriteAllBytes(file, program);
            Assert.Equal(uses, SharedGameLock.Uses(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void A_missing_program_uses_no_lock() => Assert.False(SharedGameLock.Uses(Path.Combine(Path.GetTempPath(), "snow-no-such-game.exe")));

    [Fact]
    public void The_lock_is_held_while_it_exists()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = @"Local\snow-lock-" + Guid.NewGuid().ToString("N");
        Assert.False(SharedGameLock.IsHeld(name));
        using (new Mutex(false, name)) Assert.True(SharedGameLock.IsHeld(name));
        Assert.False(SharedGameLock.IsHeld(name));
    }

    [Theory]
    [InlineData("vu", "Venice Unleashed")]
    [InlineData("vu,bfh", "Battlefield Hardline")]
    [InlineData("", "another Battlefield or Battlefront game")]
    public void A_running_game_is_named_before_vu_whose_server_holds_no_lock(string running, string named) =>
        Assert.Equal(named, SharedGameLock.Holder(running.Split(',').Contains));
}
