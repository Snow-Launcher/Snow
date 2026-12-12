namespace Snow.App;

public sealed class ProgramFile
{
    private readonly string? _path;
    private readonly (DateTime Written, long Length)? _started;

    public ProgramFile(string? path)
    {
        _path = path;
        _started = Stamp();
    }

    public static ProgramFile Running()
    {
        var path = Environment.ProcessPath;
        return new ProgramFile(path is not null && File.Exists(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + ".dll")) ? null : path);
    }

    public bool Replaced => _started is { } started && Stamp() is { } now && now != started;

    private (DateTime Written, long Length)? Stamp()
    {
        try { return _path is not null && new FileInfo(_path) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
