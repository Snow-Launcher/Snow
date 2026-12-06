using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed class LaunchLanguage(IWineEnvironment wine, ISettingsStore settingsStore)
{
    public string Apply(GameProfile profile, string installDir, IReporter reporter)
    {
        using var wineScope = wine.ForGame(profile.Id);
        var settings = settingsStore.Load();
        var locale = settings.LanguageFor(profile, installDir);
        var (wanted, _) = settings.LanguageSource(profile);
        reporter.Info(locale.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            ? $"Language: {locale}."
            : $"Language: {locale} ({profile.DisplayName} has no {wanted}).");
        return locale;
    }
}
