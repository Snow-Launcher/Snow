using System.Collections.ObjectModel;
using Snow.App;
using Snow.Content.Social;

namespace Snow.Gui.ViewModels;

public sealed record FriendRow(EaPlayer Player, string Status, bool InGame, bool Online, bool CanJoin, Command Join)
{
    public required PlayerMenu Menu { get; init; }

    public string? ServerDetail { get; init; }
    public bool HasServerDetail => ServerDetail is not null;

    public AvatarView? Avatar { get; init; }

    public bool IsFriend { get; init; } = true;
    public Command? Close { get; init; }
    public Command? Add { get; init; }
    public bool CanAdd { get; init; }
    public string AddText { get; init; } = "";
    public bool IsFavorite { get; init; }
    public string FavoriteText => IsFavorite ? "Remove from favorites" : "Add to favorites";
    public Command? ToggleFavorite { get; init; }
    public Command? Message { get; init; }
    public bool CanMessage => Message is not null;
    public Command? Open => Message ?? Menu.OpenEaProfile;
    public int Unread { get; init; }
    public bool HasUnread => Unread > 0;
    public Command? Remove { get; init; }

    public string Name => Player.DisplayName;
    public bool Offline => !Online;
    public bool IsAway { get; init; }

    public bool LooksLike(FriendRow other) =>
        Player == other.Player && Status == other.Status && InGame == other.InGame && Online == other.Online && CanJoin == other.CanJoin && IsAway == other.IsAway
        && ServerDetail == other.ServerDetail && IsFavorite == other.IsFavorite && Unread == other.Unread && CanMessage == other.CanMessage && Avatar == other.Avatar && IsFriend == other.IsFriend && CanAdd == other.CanAdd && AddText == other.AddText;
}

public sealed record BlockedRow(EaPlayer Player, Command Unblock)
{
    public string Name => Player.DisplayName;
}

public sealed record PlayerMenu(Command Message, Command OpenEaProfile, Command OpenProfile, Command CopyName, Command Block);

public sealed record SentRow(EaPlayer Player, Command Withdraw)
{
    public PlayerMenu? Menu { get; init; }
    public AvatarView? Avatar { get; init; }
    public string Name => Player.DisplayName;
}

public sealed record RequestRow(EaPlayer Player, Command Accept, Command Decline)
{
    public PlayerMenu? Menu { get; init; }
    public AvatarView? Avatar { get; init; }
    public string Name => Player.DisplayName;
}

public sealed record ResultRow(EaPlayer Player, string Relation, PlayerMenu Menu, Command Add)
{
    public AvatarView? Avatar { get; init; }
    public bool CanAdd { get; init; }
    public string AddTip { get; init; } = "";
    public string Name => Player.DisplayName;
    public bool HasRelation => Relation.Length > 0;
}

public sealed class FriendSection : ObservableObject
{
    private bool _isOpen;
    private int _count;

    public FriendSection(string title, ISettingsStore settings)
    {
        Title = title;
        _isOpen = !settings.Load().FoldedFriendSections.Contains(title);
        ToggleCommand = new Command(() =>
        {
            IsOpen = !IsOpen;
            settings.Update(s =>
            {
                var folded = s.FoldedFriendSections.Where(t => t != title).ToList();
                if (!IsOpen) folded.Add(title);
                return s with { FoldedFriendSections = folded };
            });
        });
    }

    public string Title { get; }
    public int Count { get => _count; set => Set(ref _count, value); }
    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }
    public Command ToggleCommand { get; }
    public ObservableCollection<FriendRow> Friends { get; } = new();
}
