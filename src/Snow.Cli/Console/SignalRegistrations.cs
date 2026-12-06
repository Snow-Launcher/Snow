namespace Snow.Cli;

internal sealed class SignalRegistrations(IDisposable[] registrations) : IDisposable
{
    public void Dispose()
    {
        foreach (var registration in registrations) registration.Dispose();
    }
}
