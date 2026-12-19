namespace Snow.Gui.ViewModels;

public enum StepState { Pending, Current, Done, Failed }

public sealed class JoinStep(string title) : ObservableObject
{
    private string _title = title;
    private StepState _state;
    private string? _detail;

    public string Title { get => _title; set => Set(ref _title, value); }
    public string? Detail { get => _detail; set { if (Set(ref _detail, value)) OnPropertyChanged(nameof(HasDetail)); } }
    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public StepState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            foreach (var n in new[] { nameof(IsPending), nameof(IsCurrent), nameof(IsDone), nameof(IsFailed) }) OnPropertyChanged(n);
        }
    }

    public bool IsPending => State == StepState.Pending;
    public bool IsCurrent => State == StepState.Current;
    public bool IsDone => State == StepState.Done;
    public bool IsFailed => State == StepState.Failed;
}
