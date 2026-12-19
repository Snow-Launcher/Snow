using Snow.App;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class GameViewModel
{
    public LanguageOption? Language
    {
        get => _language;
        set
        {
            if (value is null || value == _language || Profile is null) return;
            if (value.Installed) UseLanguage(value);
            else if (value.Downloading) OnPropertyChanged(nameof(Language));
            else UiTask.Run(DownloadLanguageAsync(value));
        }
    }

    private void UseLanguage(LanguageOption language)
    {
        _language = language;
        OnPropertyChanged(nameof(Language));
        var id = Profile!.Id;
        _settings.Update(s => s with { GameLanguages = new(s.GameLanguages) { [id] = language.Locale } });
        UiTask.Run(AppHost.SettingsChangedAsync());
        _reporter.Info($"{Name} will run in {language.Label}.");
        UiTask.Run(SetInGameAsync(Profile!, language));
    }

    private async Task SetInGameAsync(GameProfile profile, LanguageOption language)
    {
        if (string.Equals(GameLanguage.Current(profile), language.Locale, StringComparison.OrdinalIgnoreCase)) return;
        if (!await Task.Run(() => GameLanguage.Set(profile, language.Locale)))
            _reporter.Warn($"Couldn't set {language.Label} in {Name}'s settings; Snow still starts it in {language.Label}.");
    }

    private async Task DownloadLanguageAsync(LanguageOption language)
    {
        OnPropertyChanged(nameof(Language));
        if (Profile is not { } p) return;
        if (await _ui.AskAsync($"Download {language.Label}?", $"{Name} has {language.Label} voice and text files that aren't on this PC yet. Snow downloads them, then the game runs in it.",
                new DialogChoice("Cancel"), new DialogChoice("Download", Primary: true)) != "Download") return;
        if (!_host.Queue(new Snow.App.DownloadJob { Kind = JobKind.Language, Game = p.Id, Label = $"{Name}: {language.Label}", Filter = language.Locale })) return;
        _wantedLanguage = language.Locale;
        ReplaceLanguage(language with { Downloading = true });
    }

    private void ReplaceLanguage(LanguageOption option)
    {
        var index = Languages.ToList().FindIndex(l => string.Equals(l.Locale, option.Locale, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) Languages[index] = option;
        OnPropertyChanged(nameof(Language));
    }

    private bool IsOurLanguageJob(Snow.App.DownloadJob job) =>
        job.Kind == JobKind.Language && Profile is { } p && string.Equals(job.Game, p.Id, StringComparison.OrdinalIgnoreCase);

    private void LanguageJobEnded(Snow.App.DownloadJob job)
    {
        if (Install is not { } install || job.Filter is not { } locale) return;
        var on = GameLanguage.Installed(install.InstallDir).Contains(locale, StringComparer.OrdinalIgnoreCase);
        if (Languages.FirstOrDefault(l => string.Equals(l.Locale, locale, StringComparison.OrdinalIgnoreCase)) is not { } option) return;
        var now = option with { Installed = on, Downloading = false };
        ReplaceLanguage(now);
        if (on && string.Equals(_wantedLanguage, locale, StringComparison.OrdinalIgnoreCase))
        {
            _wantedLanguage = null;
            UseLanguage(now);
        }
    }

    public bool CloudSavesAvailable { get; }
}
