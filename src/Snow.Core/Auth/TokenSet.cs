namespace Snow.Core.Auth;

public sealed record TokenSet(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAtUtc)
{
    public bool IsExpired(TimeSpan safetyMargin) => DateTimeOffset.UtcNow + safetyMargin >= ExpiresAtUtc;
}
