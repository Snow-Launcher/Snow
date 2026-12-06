namespace Snow.Core.Auth;

public sealed record OAuthOptions
{
    public Uri AuthorizeEndpoint { get; init; } = new("https://accounts.ea.com/connect/auth");
    public Uri TokenEndpoint { get; init; } = new("https://accounts.ea.com/connect/token");
    public string ClientId { get; init; } = "JUNO_PC_CLIENT";

    public string? ClientSecret { get; init; } =
        "4mRLtYMb6vq9qglomWEaT4ChxsXWcyqbQpuBNfMPOYOiDmYYQmjuaBsF2Zp0RyVeWkfqhE9TuGgAw7te";

    public Uri RedirectUri { get; init; } = new("qrc:///html/login_successful.html");

    public Uri LocalCallback { get; init; } = new("http://127.0.0.1:31033/auth");
}
