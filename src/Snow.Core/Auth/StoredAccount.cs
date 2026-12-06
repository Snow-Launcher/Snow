namespace Snow.Core.Auth;

public sealed record StoredAccount(string Id, string? DisplayName, string? PersonaId, TokenSet Tokens);

public sealed record AccountSummary(string Id, string? DisplayName, bool IsActive, bool TokenValid, bool Renewable = false)
{
    public string? ReadError { get; init; }
}

public sealed class AccountUnreadableException : IOException
{
    public AccountUnreadableException(string path, string reason, Exception? inner = null)
        : base($"The account file {path} could not be read: {reason}", inner)
    {
        FilePath = path;
    }

    public string FilePath { get; }
}
