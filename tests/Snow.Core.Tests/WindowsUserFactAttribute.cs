namespace Snow.Core.Tests;

public sealed class WindowsUserFactAttribute : FactAttribute
{
    public WindowsUserFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only";
        else if (Environment.IsPrivilegedProcess) Skip = "An administrator may change every folder";
    }
}
