using Snow.App;

namespace Snow.Core.Tests;

public sealed class StartupDefaultsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-defaults-" + Guid.NewGuid().ToString("N"));

    public StartupDefaultsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private SettingsStore Store() => new(Path.Combine(_dir, "settings.json"));

    [Fact]
    public void A_new_install_starts_at_login_and_updates_itself()
    {
        var settings = Store().Load();

        Assert.True(settings.StartAtLogin);
        Assert.True(settings.SelfUpdate);
    }

    [Fact]
    public void The_login_entry_is_created_once_on_a_new_install()
    {
        var store = Store();
        var created = new List<string>();

        Assert.True(Autostart.ApplyDefault(store, "/opt/snow/snow-app", (on, app) => created.Add($"{on} {app}")));
        Assert.False(Autostart.ApplyDefault(store, "/opt/snow/snow-app", (on, app) => created.Add($"{on} {app}")));

        Assert.Equal(["True /opt/snow/snow-app"], created);
        Assert.True(store.Load().StartAtLoginApplied);
    }

    [Fact]
    public void Someone_who_turned_it_off_gets_no_login_entry()
    {
        var store = Store();
        store.Update(s => s with { StartAtLogin = false });
        var created = false;

        Assert.False(Autostart.ApplyDefault(store, "/opt/snow/snow-app", (_, _) => created = true));
        Assert.False(created);
    }
}
