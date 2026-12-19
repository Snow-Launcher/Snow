using Snow.LocalServer;
using Snow.LocalServer.Lsx;

namespace Snow.App;

public sealed class LsxHost : IDisposable
{
    private readonly LsxAccount _account;
    private readonly bool _verbose;
    private readonly IReporter _reporter;
    private readonly object _lock = new();
    private LsxServer? _server;

    public LsxHost(LsxAccount account, IReporter reporter, bool verbose = false)
    {
        _account = account;
        _reporter = reporter;
        _verbose = verbose;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Per host by design; the port may become configurable.")]
    public int Port => LsxServer.DefaultPort;

    public bool IsListening { get { lock (_lock) return _server?.IsListening == true; } }

    public bool EnsureStarted()
    {
        lock (_lock)
        {
            if (_server is null)
            {
                _server = new LsxServer(_account, _verbose);
                _server.UnknownRequest += (contentId, request) =>
                    _reporter.Info($"[lsx] A game ({contentId}) asked for something Snow doesn't answer yet: {request}");
                _server.AcceptLoopFailed += ex => _reporter.Warn($"LSX stopped answering games ({ex.GetType().Name}: {ex.Message}). Starting a game again restarts it.");
            }
            if (_server.IsListening) return true;
            try
            {
                _server.Start(Port);
                _reporter.Info($"LSX server listening on 127.0.0.1:{Port} (standing in for the EA app).");
                return true;
            }
            catch (Exception ex)
            {
                _reporter.Warn($"LSX could not bind :{Port} (the EA app, or another Snow, running?): {ex.Message}");
                return false;
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _server?.Stop();
            _server = null;
        }
    }
}

public static class EaStub
{
    public static IDisposable? Apply(IReporter reporter)
    {
        if (StubIsPersistent())
        {
            if (EaClientRedirect.IsApplied)
            {
                reporter.Info("EA client stub already applied.");
                return NoRestore.Instance;
            }
            reporter.Warn("The EA app put its own path back in the registry, so games will start it. " +
                          "Snow's app repairs the EA stub (it asks for admin rights once).");
            return null;
        }
        var inner = new EaClientRedirect();
        var stub = new InPrefix(inner, Snow.Core.Platform.Wine.Config);
        if (!inner.Apply(out var message))
        {
            reporter.Warn($"EA client stub NOT applied: {message}");
            stub.Dispose();
            return null;
        }
        reporter.Info($"EA client stub: {message}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => stub.Dispose();
        return stub;
    }

    private static bool StubIsPersistent() => !Snow.Core.Platform.Wine.IsNeeded && EaClientRedirect.HasLeftover;

    private sealed class NoRestore : IDisposable
    {
        public static readonly NoRestore Instance = new();
        public void Dispose() { }
    }

    private sealed class InPrefix(IDisposable inner, Snow.Core.Platform.WineConfig config) : IDisposable
    {
        public void Dispose()
        {
            using (Snow.Core.Platform.Wine.Use(config)) inner.Dispose();
        }
    }
}
