using System.Windows.Input;

namespace Snow.Gui.ViewModels;

public sealed class Command(Action<object?> run, Func<object?, bool>? canRun = null) : ICommand
{
    public Command(Action run) : this(_ => run()) { }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canRun?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => run(parameter);

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
