using System.Text;
using Snow.Core.Game;

namespace Snow.Core.Tests;

public class GameWatcherStreamTests
{
    private static byte[] Message(string key, string value)
    {
        var k = Encoding.ASCII.GetBytes(key + "\0");
        var v = Encoding.ASCII.GetBytes(value + "\0");
        return [0, 0, 0, 0, (byte)k.Length, .. k, (byte)v.Length, (byte)(v.Length >> 8), .. v];
    }

    private sealed class Trickle(byte[] data, int step) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(step, buffer.Length)], cancellationToken);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4096)]
    public async Task States_split_across_reads_come_out_whole(int step)
    {
        byte[] data = [.. Message("StateChanged", "State_Starting State_ClaimReservation 0"), .. Message("StateChanged", "State_Game State_ClaimReservation 42")];
        var seen = new List<string>();

        var stopped = await GameWatcher.ReadStatesAsync(new Trickle(data, step), (kind, detail) => { if (kind == "state") seen.Add(detail); }, CancellationToken.None);

        Assert.False(stopped);
        Assert.Equal(["StateChanged : State_Starting State_ClaimReservation 0", "StateChanged : State_Game State_ClaimReservation 42"], seen);
    }

    [Fact]
    public async Task A_value_longer_than_255_bytes_comes_out_whole()
    {
        var reason = "ERR_DISCONNECT_GAME_KICKEDBYADMIN 0 23 -1 " + new string('x', 400);
        byte[] data = [.. Message("Alert", reason), .. Message("StateChanged", "State_Ready")];
        var seen = new List<string>();

        await GameWatcher.ReadStatesAsync(new Trickle(data, 100), (kind, detail) => { if (kind == "state") seen.Add(detail); }, CancellationToken.None);

        Assert.Equal(["Alert : " + reason, "StateChanged : State_Ready"], seen);
    }
}
