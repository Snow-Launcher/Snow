using System.Security.Cryptography;
using System.Text.Json;

namespace Snow.Core.Battlelog;

public sealed class ServerPasswordStore(string path)
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly Lock _gate = new();
    private Dictionary<string, string>? _passwords;

    public static ServerPasswordStore CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "Snow", "server-passwords.bin"));

    public string? Find(string game, string serverGuid)
    {
        lock (_gate)
        {
            return Loaded().GetValueOrDefault(Key(game, serverGuid));
        }
    }

    public void Remember(string game, string serverGuid, string password)
    {
        if (password.Length == 0) return;
        lock (_gate)
        {
            var passwords = Loaded();
            if (passwords.GetValueOrDefault(Key(game, serverGuid)) == password) return;
            passwords[Key(game, serverGuid)] = password;
            Save(passwords);
        }
    }

    private static string Key(string game, string serverGuid) => game + "/" + serverGuid;

    private Dictionary<string, string> Loaded()
    {
        if (_passwords is not null) return _passwords;
        _passwords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return _passwords;
            var data = File.ReadAllBytes(path);
            var plain = OperatingSystem.IsWindows() ? ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser) : data;
            foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? [])
            {
                _passwords[key] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            Console.Error.WriteLine($"Snow: saved server passwords in {path} could not be read ({ex.Message}); Snow asks for them again.");
        }
        return _passwords;
    }

    private void Save(Dictionary<string, string> passwords)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(passwords);
        var data = OperatingSystem.IsWindows() ? ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser) : plain;
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerOnly;
            using (var stream = new FileStream(temp, options))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(stream.SafeFileHandle, OwnerOnly);
                stream.Write(data);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (IOException) { }
            Console.Error.WriteLine($"Snow: could not save the server password to {path} ({ex.Message}); it is kept until Snow closes.");
        }
    }
}
