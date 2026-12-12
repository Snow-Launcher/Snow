# Chat goes over EA's RTM service

Status: Accepted

## Context
The EA app's friends chat still runs over RTM (`rtm.tnt-ea.com:9000`), the service ADR 0043 described for presence.
Its web frontend ships the complete protobuf descriptors, so the messages are known exactly, and its code shows how
the EA app uses them:
- Frames are a 4-byte big-endian length and a protobuf message. Two messages share the connection. In
  `rtm.protocol.Communication` only field 1 (`v1`) is set; it holds the request id (1) and the body. In
  `antelope.protocol.Communication` field 1 is a header `{ type = 1, requestId = 2 }` and the body is field 2 to 14.
  So any top-level field other than 1 means the second one.
- Over the first: login (46), channel list (42, answered by 18), members (11, answered by 12), start a chat (9),
  mark read (43), heartbeat (20), and the pushes notification (8), membership change (25), session notification (40)
  and reconnect request (14). Over the second: subscribe (8/9), publish text (4/6), history (12/13) and the push of a
  channel message (7).
- A chat between two friends is a channel of type 2 (INVITE_CHANNEL) with two members. The EA app asks for and starts
  them as cross-game chats. Starting one sends both players a `CHAT_INVITE` notification whose JSON payload names the
  channel and its members.
- Line breaks travel as `(%!)`, and received text is HTML-escaped. History comes newest first, up to 30 at a time.
- EA's server config limits marking as read to one per three seconds.
- Checked live on 2026-12-11 with two own accounts:
  - Sessions of one account stay connected side by side, but only a few: further sign-ins are refused with
    `SESSION_LIMIT_EXCEEDED`. Dropped connections keep counting for a while; a logout request (14 in the second message)
    frees the session at once.
  - Publishing and marking as read only work in a session that subscribed to the channel. EA answers an update without a
    subscription, but ignores it.
  - The account's own messages count as unread too. A new chat can be listed with 0 unread although the other side wrote.
  - Two players who aren't friends can start a chat and write to each other.

## Decision
- `ChatClient` speaks this protocol with the small protobuf codec presence already uses. `ChatConnection` runs it in
  the app's host next to presence (not in `snow serve`, which has nowhere to read or answer a message): it lists the conversations, subscribes to them and reconnects after 10 s to 5 min. The
  wait only resets after a connection that lasted a minute, so two sessions that end each other don't do so quickly.
  It never ends another session of the account, and waits five minutes when one ends Snow's.
- Chat signs out when it disconnects, so switching accounts doesn't use up the sessions, also when EA asks
  it to reconnect.
- A listed chat whose last message is the other side's and newer than the last-read time counts as unread, whatever EA
  counted; one whose last message is the account's own doesn't. Messages that waited while Snow was away show as unread
  only, without a notification.
- Anyone can be written to, from the player search, their player page, a friend request and the player menus of servers and battle reports. A scoreboard only
  has the name, so the player is looked up on EA first, and the chat shows the name EA has. Chats with players who aren't friends are listed under "Other chats".
  A setting hides messages from everyone but friends and players the account wrote to (`messagedPlayers`).
  Both this list and `closedChats` are kept per EA account, since the other side can write to several of them.
- Every section of the friends panel folds on a click on its label, which the settings keep (`foldedFriendSections`).
- Other chats can be closed. Snow then keeps the time of the newest message (`closedChats`) and hides the chat until a
  newer one arrives or the chat is opened again. It doesn't use EA's leave request, whose effect on the messages and the
  other side isn't known, so a chat is only closed on that PC.
- The box above the friends list searches EA's players while typing, from three letters on. The exact EA ID is only
  looked up on Enter, because EA limits that lookup.
- Friends and blocked players are taken over whenever the friends list loads, so a block works at once.
- The friends list is a panel on the right of the window, open by default and folded in windows too narrow for it. A
  click on a friend opens the chat.
- Chat is on in every status except Offline. Invisible friends can chat, as in the EA app.
- Opening a chat with a friend you never wrote to sends nothing. The conversation is started with the first message,
  because starting one notifies the friend.
- `ChatBook` keeps the conversations in memory only, one per friend. Messages are not saved or logged. The answer to
  a sent message and its echo are the same message by id. After a reconnect the newest page is loaded again; when it
  doesn't reach the known messages, those are dropped and loaded again from the history.
- Messages count as read only while their chat is open and loaded and Snow's window is active. Reads on another device
  are taken over. What EA is told keeps the time of the newest message seen, since the update can wait behind others,
  and stays queued while chat is disconnected.
- A chat someone starts while Snow runs is loaded once it's subscribed to: its first message can be published before
  that, and then isn't pushed.
- A message shows as a notification of the kind `messages`, with Reply in the app. Each player gets one at most every
  5 s, which then names the number of messages, as Windows needs a process per notification and anyone can write. The
  text is the other side's, so control characters are removed, and on Linux it can neither be an option of
  `notify-send`/`gdbus` nor markup. `notify-send` decodes C escapes in the body (not the title), so `\074b\076` would
  become `<b>` after the escaping; backslashes are therefore doubled for it, and only for it. The bell doesn't list them, since
  the friends button and list show unread messages.
- Conversations with more than two members, and with blocked players, are left out.

## Consequences
- Friends on the EA app and on Snow can write to each other.
- Not included: group chats, typing indicators, and writing from `snow` in a terminal.
- The setting only hides messages in Snow; EA still delivers them, and other clients show them.
- The 1000-character limit in the input is Snow's; EA's isn't known. A message EA refuses stays in the input with
  EA's reason.
- Field numbers are EA's and can change without notice.

## Where
- `src/Snow.Content/Social/Chat/` (`ChatClient`, `ChatMessages`)
- `src/Snow.App/ChatBook.cs`, `src/Snow.App/Host/ChatConnection.cs`
- `src/Snow.Gui/ViewModels/ChatViewModel.cs`, `src/Snow.Gui/Views/ChatPanel.axaml`
- `tests/Snow.Core.Tests/ChatClientTests.cs`, `tests/Snow.Core.Tests/ChatBookTests.cs`
