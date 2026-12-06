namespace Snow.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "Only owns a SemaphoreSlim used through WaitAsync, which allocates no handle to free.")]
internal sealed class FriendGravatars(FriendLocator locator)
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyDictionary<string, string> _hashes = new Dictionary<string, string>();
    private DateTime _loadedAt = DateTime.MinValue;

    public async Task<string?> ForAsync(string? name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (DateTime.UtcNow - _loadedAt > KeepFor)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (DateTime.UtcNow - _loadedAt > KeepFor)
                {
                    var hashes = await locator.GravatarHashesAsync(cancellationToken).ConfigureAwait(false);
                    if (hashes.Count > 0) _hashes = hashes;
                    _loadedAt = DateTime.UtcNow;
                }
            }
            finally { _gate.Release(); }
        }
        return _hashes.GetValueOrDefault(name.ToLowerInvariant());
    }
}
