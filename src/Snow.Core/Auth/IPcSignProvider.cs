namespace Snow.Core.Auth;

public interface IPcSignProvider
{
    Task<string> CreateAsync(CancellationToken cancellationToken);
}

public sealed class NotConfiguredPcSignProvider : IPcSignProvider
{
    public Task<string> CreateAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException(
            "The device signature (pc_sign) is not implemented yet. See PLAN.md, section 5.");
}
