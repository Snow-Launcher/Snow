namespace Snow.Core.Tests;

public sealed class LinuxOnlyFactAttribute : FactAttribute
{
    public LinuxOnlyFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "Linux only: Wine, Proton and Unix paths don't apply on Windows.";
    }
}
