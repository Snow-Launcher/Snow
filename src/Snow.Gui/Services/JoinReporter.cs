using Avalonia.Threading;
using Snow.App;

namespace Snow.Gui.Services;

public sealed class JoinReporter(GuiReporter inner, Action<JoinUpdate> onStep) : IAskingReporter, IJoinReporter
{
    public bool CanAsk => inner.CanAsk;
    public void Info(string message) => inner.Info(message);
    public void Warn(string message) => inner.Warn(message);
    public Task<string?> AskAsync(string question, IReadOnlyList<string> choices, CancellationToken cancellationToken) =>
        inner.AskAsync(question, choices, cancellationToken);
    public void Join(JoinUpdate update) => Dispatcher.UIThread.Post(() => onStep(update));
}
