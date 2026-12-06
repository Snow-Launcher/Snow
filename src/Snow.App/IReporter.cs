namespace Snow.App;

public interface IReporter
{
    void Info(string message);

    void Warn(string message);
}

public sealed class NullReporter : IReporter
{
    public static readonly NullReporter Instance = new();
    public void Info(string message) { }
    public void Warn(string message) { }
}
