using Snow.Core.Platform;

namespace Snow.App;

internal sealed class EaClientStubs(IReporter reporter, IWineEnvironment wine) : IDisposable
{
    private IDisposable? _general;
    private bool _generalWaiting;
    private readonly Dictionary<string, IDisposable?> _prefixStubs = new(StringComparer.Ordinal);

    public void ApplyGeneral()
    {
        if (wine.IsNeeded && !wine.PrefixExists)
        {
            _generalWaiting = true;
            return;
        }
        _general = EaStub.Apply(reporter);
    }

    public void ApplyForGamePrefix()
    {
        if (!wine.IsNeeded || (_general is null && !_generalWaiting) || !wine.PrefixExists) return;
        var prefix = wine.Prefix;
        lock (_prefixStubs)
        {
            if (prefix == wine.GeneralPrefix)
            {
                if (_general is null)
                {
                    _generalWaiting = false;
                    _general = EaStub.Apply(reporter);
                    return;
                }
                if (Snow.LocalServer.EaClientRedirect.HasLeftover) return;
                _general.Dispose();
                _general = EaStub.Apply(reporter);
                return;
            }
            if (_prefixStubs.TryGetValue(prefix, out var applied))
            {
                if (Snow.LocalServer.EaClientRedirect.HasLeftover) return;
                applied?.Dispose();
            }
            _prefixStubs[prefix] = EaStub.Apply(reporter);
        }
    }

    public void Dispose()
    {
        if (_general is not null) { _general.Dispose(); reporter.Info("Restored the EA client path."); }
        lock (_prefixStubs)
        {
            foreach (var stub in _prefixStubs.Values) stub?.Dispose();
            _prefixStubs.Clear();
        }
    }
}
