using System.Security.Cryptography;
using System.Text.Json;

namespace Snow.Core.Auth;

public sealed class AccountStore
{
    private const string Extension = ".acct";

    private readonly string _accountsDir;
    private readonly string _activeFile;
    private readonly string _legacyTokenFile;
    private readonly List<string> _problems = new();

    public AccountStore(string baseDir)
    {
        _accountsDir = Path.Combine(baseDir, "accounts");
        _activeFile = Path.Combine(_accountsDir, "active.txt");
        _legacyTokenFile = Path.Combine(baseDir, "tokens.bin");
    }

    public IReadOnlyList<string> Problems
    {
        get { lock (_problems) return _problems.ToArray(); }
    }

    public static AccountStore CreateDefault()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        var baseDir = Path.Combine(local, "Snow");
        var legacyDir = Path.Combine(local, "BF3Launcher");
        string? moveProblem = null;
        if (!Directory.Exists(baseDir) && Directory.Exists(legacyDir))
        {
            try { Directory.Move(legacyDir, baseDir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                moveProblem = $"Could not move the old data folder {legacyDir} to {baseDir}: {ex.Message}. Accounts stored there are not loaded.";
            }
        }
        var store = new AccountStore(baseDir);
        if (moveProblem is not null) store.AddProblem(moveProblem);
        return store;
    }

    public async Task SaveAsync(StoredAccount account, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_accountsDir);
        var plain = JsonSerializer.SerializeToUtf8Bytes(account);
        await WriteProtectedAsync(PathFor(account.Id), plain, cancellationToken).ConfigureAwait(false);
    }

    public async Task<StoredAccount?> LoadAsync(string id, CancellationToken cancellationToken)
    {
        var path = PathFor(id);
        if (!File.Exists(path))
        {
            return null;
        }
        var plain = await ReadProtectedAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<StoredAccount>(plain)
                   ?? throw new AccountUnreadableException(path, "the file holds no account");
        }
        catch (JsonException ex)
        {
            throw new AccountUnreadableException(path, ex.Message, ex);
        }
    }

    public async Task<IReadOnlyList<AccountSummary>> ListAsync(CancellationToken cancellationToken)
    {
        await EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var active = GetActiveId();
        var list = new List<AccountSummary>();
        if (Directory.Exists(_accountsDir))
        {
            foreach (var file in Directory.EnumerateFiles(_accountsDir, "*" + Extension).OrderBy(f => f))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                StoredAccount? account;
                try
                {
                    account = await LoadAsync(id, cancellationToken).ConfigureAwait(false);
                }
                catch (AccountUnreadableException ex)
                {
                    list.Add(new AccountSummary(id, null, id == active, false) { ReadError = ex.Message });
                    continue;
                }
                if (account is null) continue;
                list.Add(new AccountSummary(
                    account.Id, account.DisplayName, account.Id == active, !account.Tokens.IsExpired(TimeSpan.Zero),
                    !string.IsNullOrEmpty(account.Tokens.RefreshToken)));
            }
        }
        return list;
    }

    public void Delete(string id)
    {
        var path = PathFor(id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        if (GetActiveId() == id)
        {
            var next = Directory.Exists(_accountsDir)
                ? Directory.EnumerateFiles(_accountsDir, "*" + Extension).OrderBy(f => f)
                    .Select(Path.GetFileNameWithoutExtension).FirstOrDefault()
                : null;
            if (next is null) { if (File.Exists(_activeFile)) File.Delete(_activeFile); }
            else SetActiveId(next);
        }
    }

    public string? GetActiveId()
    {
        if (File.Exists(_activeFile))
        {
            var id = File.ReadAllText(_activeFile).Trim();
            if (id.Length > 0 && File.Exists(PathFor(id))) return id;
        }
        return Directory.Exists(_accountsDir)
            ? Directory.EnumerateFiles(_accountsDir, "*" + Extension).OrderBy(f => f)
                .Select(Path.GetFileNameWithoutExtension).FirstOrDefault()
            : null;
    }

    public void SetActiveId(string id)
    {
        if (!File.Exists(PathFor(id)))
        {
            throw new InvalidOperationException($"No account '{id}'.");
        }
        Directory.CreateDirectory(_accountsDir);
        Snow.Core.IO.AtomicFile.WriteAllText(_activeFile, id);
    }

    public async Task<StoredAccount?> GetActiveAsync(CancellationToken cancellationToken)
    {
        await EnsureMigratedAsync(cancellationToken).ConfigureAwait(false);
        var id = GetActiveId();
        return id is null ? null : await LoadAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> FindIdByPersonaIdAsync(string personaId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(personaId) || !Directory.Exists(_accountsDir))
        {
            return null;
        }
        foreach (var file in Directory.EnumerateFiles(_accountsDir, "*" + Extension))
        {
            StoredAccount? account;
            try
            {
                account = await LoadAsync(Path.GetFileNameWithoutExtension(file), cancellationToken).ConfigureAwait(false);
            }
            catch (AccountUnreadableException)
            {
                continue;
            }
            if (account?.PersonaId == personaId)
            {
                return account.Id;
            }
        }
        return null;
    }

    public string NextFreeSlot()
    {
        var used = new HashSet<string>();
        if (Directory.Exists(_accountsDir))
        {
            foreach (var f in Directory.EnumerateFiles(_accountsDir, "*" + Extension))
            {
                used.Add(Path.GetFileNameWithoutExtension(f));
            }
        }
        for (var n = 1; ; n++)
        {
            if (!used.Contains(n.ToString(CultureInfo.InvariantCulture))) return n.ToString(CultureInfo.InvariantCulture);
        }
    }

    private async Task EnsureMigratedAsync(CancellationToken cancellationToken)
    {
        var hasAccounts = Directory.Exists(_accountsDir)
                          && Directory.EnumerateFiles(_accountsDir, "*" + Extension).Any();
        if (hasAccounts || !File.Exists(_legacyTokenFile))
        {
            return;
        }
        TokenSet? tokens;
        try
        {
            var plain = await ReadProtectedAsync(_legacyTokenFile, cancellationToken).ConfigureAwait(false);
            tokens = JsonSerializer.Deserialize<TokenSet>(plain);
        }
        catch (Exception ex) when (ex is AccountUnreadableException or JsonException)
        {
            AddProblem($"Could not import the old sign-in from {_legacyTokenFile}: {ex.Message}. Sign in again; the old file is kept.");
            return;
        }
        if (tokens is null)
        {
            AddProblem($"The old sign-in file {_legacyTokenFile} holds no tokens. Sign in again; the old file is kept.");
            return;
        }
        await SaveAsync(new StoredAccount("1", null, null, tokens), cancellationToken).ConfigureAwait(false);
        SetActiveId("1");
    }

    private void AddProblem(string problem)
    {
        lock (_problems)
        {
            if (!_problems.Contains(problem)) _problems.Add(problem);
        }
    }

    private string PathFor(string id) => Path.Combine(_accountsDir, Sanitize(id) + Extension);

    private static string Sanitize(string id)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            id = id.Replace(c, '_');
        }
        return id.Length == 0 ? "_" : id;
    }

    private static async Task WriteProtectedAsync(string path, byte[] plain, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = OperatingSystem.IsWindows()
            ? ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser)
            : plain;

        var temp = path + ".tmp";
        var fileOptions = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            fileOptions.UnixCreateMode = OwnerOnly;
        }
        try
        {
            await using (var stream = new FileStream(temp, fileOptions))
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(stream.SafeFileHandle, OwnerOnly);
                }
                await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (IOException) { }
            throw;
        }
    }

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private static async Task<byte[]> ReadProtectedAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return OperatingSystem.IsWindows()
                ? ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser)
                : data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new AccountUnreadableException(path, ex.Message, ex);
        }
    }
}
