using Snow.App;
using Snow.Content.Social.Chat;
using Xunit;

namespace Snow.Core.Tests;

public class MessageAlertsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static ChatMessage Message(int second, string from) => new($"m{second}", from, "", $"text {second}", Start.AddSeconds(second));

    [Fact]
    public async Task A_burst_from_one_player_shows_once_and_then_as_a_sum()
    {
        var shown = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var hold = new ManualResetEventSlim();
        var alerts = new MessageAlerts((pd, _, text) =>
        {
            lock (shown) shown.Add($"{pd} {text}");
            hold.Wait(TimeSpan.FromSeconds(10));
            if (shown.Count == 2) done.SetResult();
        }, _ => true, _ => { }, TimeSpan.FromMilliseconds(300), CancellationToken.None);

        alerts.Add("2", "them", "first");
        Assert.True(SpinWait.SpinUntil(() => { lock (shown) return shown.Count == 1; }, TimeSpan.FromSeconds(10)));
        for (var i = 1; i <= 50; i++) alerts.Add("2", "them", $"text {i}");
        hold.Set();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["2 first", "2 50 new messages: text 50"], shown);
    }

    [Fact]
    public async Task A_message_read_in_the_meantime_shows_nothing_and_a_failure_does_not_stop_the_next()
    {
        var shown = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? problem = null;
        var alerts = new MessageAlerts((pd, _, _) =>
        {
            shown.Add(pd);
            if (pd == "fails") throw new InvalidOperationException("no service");
            done.SetResult();
        }, pd => pd != "read", text => problem = text, TimeSpan.Zero, CancellationToken.None);

        foreach (var pd in new[] { "read", "fails", "last" }) alerts.Add(pd, "", "hi");
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["fails", "last"], shown);
        Assert.Equal("no service", problem);
    }

    [Fact]
    public void A_new_chat_counts_only_what_they_wrote_recently_and_since_my_last_message()
    {
        Assert.Equal(["m1", "m2"], ChatConnection.FirstMessages([Message(2, "2"), Message(1, "2")], "1").Select(m => m.Id));
        Assert.Equal(["m3"], ChatConnection.FirstMessages([Message(3, "2"), Message(2, "1"), Message(1, "2")], "1").Select(m => m.Id));
        Assert.Equal(["m900"], ChatConnection.FirstMessages([Message(900, "2"), Message(1, "2")], "1").Select(m => m.Id));
        Assert.Empty(ChatConnection.FirstMessages([Message(2, "1"), Message(1, "2")], "1"));
        Assert.Empty(ChatConnection.FirstMessages([], "1"));
    }

    [Fact]
    public void A_long_preview_never_ends_in_half_an_emoji()
    {
        var preview = ChatConnection.Preview(new string('a', 138) + "😀" + new string('b', 20));

        Assert.Equal(new string('a', 138) + "…", preview);
        Assert.Equal(preview, Notifications.Printable(preview));
    }

    [Fact]
    public void Text_from_others_cannot_break_or_format_a_desktop_notification()
    {
        Assert.Equal("ab😀\n", Notifications.Printable("a\u0008\0b😀\n"));
        Assert.Equal("&lt;img src=x&gt; &amp;", Notifications.WithoutMarkup("<img src=x> &"));
        Assert.Equal(@"C:\\new \\074b\\076 \\", Notifications.NotifySendBody(@"C:\new \074b\076 \"));
        Assert.Equal(@"'--help it\'s \\ok'", Notifications.GVariantText(@"--help it's \ok"));
    }
}
