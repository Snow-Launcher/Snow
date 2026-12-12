using System.Collections.ObjectModel;
using Snow.Core.Platform;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record LogSource(string Name, string? File)
{
    public bool IsSnow => File is null;
}

public sealed class LogsViewModel : ObservableObject
{
    private const int FileTail = 400_000;
    private readonly GuiReporter _reporter;
    private readonly AppUi _ui;
    private LogSource? _selected;
    private bool _warningsOnly;
    private string _text = "";

    public LogsViewModel(GuiReporter reporter, AppUi ui)
    {
        _reporter = reporter;
        _ui = ui;
        RefreshCommand = new Command(Refresh);
        CopyCommand = new Command(() => UiTask.Run(_ui.CopyAsync(Text)));
        OpenFolderCommand = new Command(() => AppUi.OpenFolder(DetachedStart.LogFolder));
        reporter.Logged += line => { if (_selected?.IsSnow == true && (!_warningsOnly || line.Warning)) Text += line + Environment.NewLine; };
    }

    public ObservableCollection<LogSource> Sources { get; } = new();
    public Command RefreshCommand { get; }
    public Command CopyCommand { get; }
    public Command OpenFolderCommand { get; }

    public LogSource? Selected { get => _selected; set { if (Set(ref _selected, value)) { OnPropertyChanged(nameof(CanFilter)); Load(); } } }
    public bool CanFilter => _selected?.IsSnow == true;
    public bool WarningsOnly { get => _warningsOnly; set { if (Set(ref _warningsOnly, value)) Load(); } }
    public string Text { get => _text; private set => Set(ref _text, value); }

    public void Refresh()
    {
        var keep = _selected?.Name;
        Sources.Clear();
        Sources.Add(new LogSource("Snow", null));
        try
        {
            if (Directory.Exists(DetachedStart.LogFolder))
                foreach (var file in Directory.EnumerateFiles(DetachedStart.LogFolder, "*.log").OrderByDescending(File.GetLastWriteTimeUtc))
                    Sources.Add(new LogSource(NameOf(file), file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _selected = null;
        Selected = Sources.FirstOrDefault(s => s.Name == keep) ?? Sources[0];
    }

    private static string NameOf(string file) => Path.GetFileName(file) switch
    {
        Snow.App.SnowLog.FileName => "Snow, saved",
        Snow.App.SnowLog.OlderFileName => "Snow, saved (older)",
        _ => Path.GetFileNameWithoutExtension(file),
    };

    private void Load()
    {
        if (_selected is not { } source) { Text = ""; return; }
        if (source.File is not { } file)
        {
            var lines = _reporter.Log.Where(l => !_warningsOnly || l.Warning);
            Text = string.Concat(lines.Select(l => l + Environment.NewLine));
            return;
        }
        Text = ReadTail(file);
    }

    private static string ReadTail(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var skipped = Math.Max(0, stream.Length - FileTail);
            stream.Seek(skipped, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            return skipped > 0 ? "(older lines left out)\n" + text[(text.IndexOf('\n') + 1)..] : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"Couldn't read {file}: {ex.Message}"; }
    }
}
