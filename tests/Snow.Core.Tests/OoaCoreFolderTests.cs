using Snow.Activation;

namespace Snow.Core.Tests;

public class OoaCoreFolderTests : IDisposable
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "snow-ooa-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_game)) Directory.Delete(_game, recursive: true);
    }

    private void Touch(params string[] parts)
    {
        var path = Path.Combine([_game, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
    }

    [Fact]
    public void Core_in_the_install_root_is_found()
    {
        Touch("Core", "activation.dll");

        Assert.Equal(Path.Combine(_game, "Core"), LicenseClient.FindCore(_game));
        Assert.Equal(OoaState.SignatureDecoded, LicenseClient.DetectState(_game));
    }

    [Fact]
    public void Core_beside_a_nested_exe_is_found()
    {
        Touch("Binaries", "Win32", "MassEffect3.exe");
        Touch("Binaries", "Win32", "Core", "Activation.exe");

        Assert.Equal(Path.Combine(_game, "Binaries", "Win32", "Core"), LicenseClient.FindCore(_game));
        Assert.Equal(OoaState.SignatureEncoded, LicenseClient.DetectState(_game));
    }

    [Fact]
    public void A_core_folder_without_activation_files_is_not_ooa()
    {
        Touch("Data", "Core", "readme.txt");

        Assert.Null(LicenseClient.FindCore(_game));
        Assert.Equal(OoaState.Disabled, LicenseClient.DetectState(_game));
    }
}
