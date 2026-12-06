using Snow.Core.Battlelog;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record CoopChoice(string Mission, string Difficulty);

public sealed class CoopMissionOption(string id, string name, bool chosen) : ObservableObject
{
    private bool _chosen = chosen;

    public string Id { get; } = id;
    public string Name { get; } = name;
    public bool Chosen { get => _chosen; set => Set(ref _chosen, value); }
}

public sealed class CoopDialogViewModel : ObservableObject
{
    public const string AnyMission = "any";

    private readonly TaskCompletionSource<CoopChoice?> _answer = new();
    private string _difficulty = "NORMAL";

    public CoopDialogViewModel()
    {
        Missions = [new CoopMissionOption(AnyMission, "Any mission", chosen: true),
            .. JoinService.CoopMissions.Select(m => new CoopMissionOption(m.Id, m.Name, chosen: false))];
        StartCommand = new Command(() => _answer.TrySetResult(new CoopChoice(Missions.FirstOrDefault(m => m.Chosen)?.Id ?? AnyMission, _difficulty)));
        CancelCommand = new Command(() => _answer.TrySetResult(null));
    }

    public Task<CoopChoice?> Answer => _answer.Task;

    public IReadOnlyList<CoopMissionOption> Missions { get; }

    public bool Easy { get => _difficulty == "EASY"; set { if (value) SetDifficulty("EASY"); } }
    public bool Normal { get => _difficulty == "NORMAL"; set { if (value) SetDifficulty("NORMAL"); } }
    public bool Hard { get => _difficulty == "HARD"; set { if (value) SetDifficulty("HARD"); } }

    public Command StartCommand { get; }
    public Command CancelCommand { get; }

    private void SetDifficulty(string difficulty)
    {
        if (_difficulty == difficulty) return;
        _difficulty = difficulty;
        OnPropertyChanged(nameof(Easy));
        OnPropertyChanged(nameof(Normal));
        OnPropertyChanged(nameof(Hard));
    }
}
