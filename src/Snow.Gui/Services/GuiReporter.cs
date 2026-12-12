using Avalonia.Threading;
using Snow.App;

namespace Snow.Gui.Services;

public sealed record StatusMessage(string Text, bool Warning, DateTime At);

public sealed record LogLine(DateTime At, bool Warning, bool Background, string Text)
{
    public string Time => At.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public override string ToString() => $"{Time} {(Warning ? "!" : " ")} {Text}";
}

public sealed class GuiReporter : IAskingReporter
{
    private const int Kept = 5000;
    private readonly AppUi _ui;
    private readonly SnowLog _file;
    private readonly object _gate = new();
    private readonly List<LogLine> _log = new();

    public GuiReporter(AppUi ui, SnowLog file)
    {
        _ui = ui;
        _file = file;
        Background = new QuietReporter(this);
    }

    public event Action<StatusMessage>? Said;

    public event Action<LogLine>? Logged;

    public IAskingReporter Background { get; }

    public bool CanAsk => _ui.Ask is not null;

    public string? LastWarning { get; private set; }

    public IReadOnlyList<LogLine> Log { get { lock (_gate) return _log.ToList(); } }

    public void Info(string message) => Add(message, false, background: false);

    public void Warn(string message) => Add(message, true, background: false);

    public async Task<string?> AskAsync(string question, IReadOnlyList<string> choices, CancellationToken cancellationToken)
    {
        var options = choices.Select((c, i) => new DialogChoice(c, Primary: i == 0)).ToArray();
        return await Dispatcher.UIThread.InvokeAsync(() => _ui.AskAsync("Snow", question, options)).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private void Add(string message, bool warning, bool background)
    {
        Console.WriteLine(warning ? "! " + message : message);
        if (warning) LastWarning = message;
        var line = new LogLine(DateTime.Now, warning, background, message);
        lock (_gate)
        {
            _log.Add(line);
            if (_log.Count > Kept) _log.RemoveRange(0, _log.Count - Kept);
        }
        _file.Write(line.At, warning, message);
        Dispatcher.UIThread.Post(() =>
        {
            Logged?.Invoke(line);
            if (warning || !background) Said?.Invoke(new StatusMessage(message, warning, line.At));
        });
    }

    private sealed class QuietReporter(GuiReporter owner) : IAskingReporter
    {
        public bool CanAsk => owner.CanAsk;
        public void Info(string message) => owner.Add(message, false, background: true);
        public void Warn(string message) => owner.Add(message, true, background: true);
        public Task<string?> AskAsync(string question, IReadOnlyList<string> choices, CancellationToken cancellationToken) =>
            owner.AskAsync(question, choices, cancellationToken);
    }
}
