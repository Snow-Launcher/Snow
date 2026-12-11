using Snow.App;
using Snow.Content.Social.Chat;
using Xunit;

namespace Snow.Core.Tests;

public class ChatBookTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);

    private static ChatMessage Message(int n, string from = "2") => new($"m{n}", from, "them", $"text {n}", Start.AddMinutes(n));

    private static ChatBook With(params int[] loaded)
    {
        var book = new ChatBook();
        book.Learn("2", "them", "ch", 0);
        if (loaded.Length > 0) book.Latest("2", loaded.Select(n => Message(n)).ToList(), full: true);
        return book;
    }

    private static string Ids(ChatBook book) => string.Join(" ", book.Get("2")!.Messages.Select(m => m.Id));

    private sealed class MemorySettings : ISettingsStore
    {
        private SnowSettings _settings = new();
        public string FilePath => "";
        public SnowSettings Load() => _settings;
        public void Save(SnowSettings settings) => _settings = settings;
    }

    [Fact]
    public void A_closed_chat_stays_closed_until_a_newer_message_or_until_it_is_opened()
    {
        var settings = new MemorySettings();
        var chat = new ChatConnection(null!, settings, new Notifications(settings), NullReporter.Instance, CancellationToken.None);
        chat.Book.Learn("2", "them", "ch", 0, Start.AddMinutes(1));
        Assert.False(chat.IsClosed("2"));

        chat.CloseChat("2");
        Assert.True(chat.IsClosed("2"));
        chat.Book.Receive("2", Message(2), counts: true);
        Assert.False(chat.IsClosed("2"));

        chat.CloseChat("2");
        Assert.True(chat.IsClosed("2"));
        chat.ReopenChat("2");
        Assert.False(chat.IsClosed("2"));
    }

    [Fact]
    public void The_answer_to_a_sent_message_and_its_echo_count_once()
    {
        var book = With();

        Assert.True(book.Receive("2", Message(1, "1"), counts: false));
        Assert.False(book.Receive("2", Message(1, "1"), counts: false));

        Assert.Equal("m1", Ids(book));
    }

    [Fact]
    public void Unread_messages_count_until_read()
    {
        var book = With();
        book.Receive("2", Message(1), counts: true);
        book.Receive("2", Message(2), counts: true);

        Assert.Equal(2, book.Get("2")!.Unread);
        Assert.True(book.Read("2"));
        Assert.False(book.Read("2"));
        Assert.Equal(0, book.Get("2")!.Unread);
    }

    [Fact]
    public void Earlier_messages_go_on_top_until_a_page_is_not_full()
    {
        var book = With(5, 4);

        book.Earlier("2", [Message(3), Message(2)], full: true);
        Assert.Equal("m2 m3 m4 m5", Ids(book));
        Assert.True(book.Get("2")!.HasEarlier);

        book.Earlier("2", [Message(1)], full: false);
        Assert.Equal("m1 m2 m3 m4 m5", Ids(book));
        Assert.False(book.Get("2")!.HasEarlier);
    }

    [Fact]
    public void An_earlier_page_with_nothing_new_ends_the_history()
    {
        var book = With(1, 2);

        book.Earlier("2", [Message(1)], full: true);

        Assert.False(book.Get("2")!.HasEarlier);
    }

    [Fact]
    public void After_a_reconnect_missed_messages_join_the_known_ones()
    {
        var book = With(1, 2);

        book.Latest("2", [Message(3), Message(2)], full: true);

        Assert.Equal("m1 m2 m3", Ids(book));
    }

    [Fact]
    public void After_a_long_break_known_messages_behind_the_gap_are_loaded_again_on_request()
    {
        var book = With(1, 2);

        book.Latest("2", [Message(8), Message(9)], full: true);

        Assert.Equal("m8 m9", Ids(book));
        Assert.True(book.Get("2")!.HasEarlier);
    }

    [Fact]
    public void A_new_channel_for_the_same_friend_replaces_the_old_one()
    {
        var book = With(1);

        book.Learn("2", null, "ch2");

        Assert.Equal("2", book.PdOf("ch2"));
        Assert.False(book.Get("2")!.Loaded);
        Assert.Equal("them", book.Get("2")!.Name);
    }

    [Theory]
    [InlineData("one\n\n  two ", "one two")]
    public void A_notification_shows_the_message_in_one_line(string text, string shown) => Assert.Equal(shown, ChatConnection.Preview(text));

    [Fact]
    public void A_long_message_is_cut_in_the_notification() => Assert.Equal(140, ChatConnection.Preview(new string('x', 500)).Length);
}
