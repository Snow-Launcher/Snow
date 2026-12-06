#pragma warning disable CA5351
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Snow.Content.Library;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record CloudSaveEntry(string Path, string? LocalFile, long? LocalSize, DateTimeOffset? LocalTime, long? CloudSize,
    DateTimeOffset? CloudTime, SaveSide Winner, bool Conflict);

public sealed class CloudSaves
{
    private sealed record Config(string SyncId, CloudSaveRules Rules);

    private readonly SnowSession _session;
    private readonly CloudSyncClient _client;
    private readonly CloudSaveStore _store;
    private readonly IWineEnvironment _wine;
    private readonly CloudSaveComparer _comparer;
    private readonly ISettingsStore _settings;
    private readonly ConcurrentDictionary<string, Config?> _configs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public CloudSaves(SnowSession session, IWineEnvironment wine, ISettingsStore settings)
        : this(session, new CloudSyncClient(session), new CloudSaveStore(), wine, settings) { }

    internal CloudSaves(SnowSession session, CloudSyncClient client, CloudSaveStore store, IWineEnvironment wine, ISettingsStore settings)
    {
        _settings = settings;
        _session = session;
        _client = client;
        _store = store;
        _wine = wine;
        _comparer = new CloudSaveComparer(new SaveRoots(wine));
    }

    public bool Enabled(string gameId)
    {
        var settings = _settings.Load();
        return settings.CloudSaves && !settings.CloudSavesOff.Contains(gameId, StringComparer.OrdinalIgnoreCase);
    }

    public void Set(string? gameId, bool on)
    {
        _settings.Update(settings =>
        {
            if (gameId is null) return settings with { CloudSaves = on };
            var off = settings.CloudSavesOff.Where(g => !g.Equals(gameId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!on) off.Add(gameId);
            return settings with { CloudSavesOff = off, CloudSaves = settings.CloudSaves || on };
        });
    }

    public Func<SaveConflict, CancellationToken, Task<SaveChoice>> Ask { get; set; } = SaveConflictDialog.AskAsync;

    private static readonly TimeSpan PreLaunchCheckLimit = TimeSpan.FromSeconds(20);

    public async Task BeforeLaunchAsync(GameProfile profile, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (!Enabled(profile.Id)) return;
        try
        {
            IReadOnlyList<CloudSaveEntry>? entries;
            using (var quick = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                quick.CancelAfter(PreLaunchCheckLimit);
                entries = await StatusAsync(profile, quick.Token).ConfigureAwait(false);
            }
            if (entries is null) return;
            var differ = entries.Where(e => e.Conflict && e.LocalSize is not null && e.CloudSize is not null).ToList();
            if (differ.Count > 0)
            {
                var ask = reporter is IAskingReporter asking
                    ? (asking.CanAsk ? AskThrough(asking) : (_, _) => Task.FromResult(SaveChoice.NotNow))
                    : Ask;
                var choice = await ask(new SaveConflict(profile.DisplayName, differ.Count, differ.Max(e => e.LocalTime), differ.Max(e => e.CloudTime)),
                    cancellationToken).ConfigureAwait(false);
                switch (choice)
                {
                    case SaveChoice.Cloud:
                        await PullAsync(profile, reporter, cloudWins: true, cancellationToken).ConfigureAwait(false);
                        return;
                    case SaveChoice.Local:
                        await PushAsync(profile, reporter, localWins: true, cancellationToken).ConfigureAwait(false);
                        return;
                    default:
                        reporter.Info($"Cloud saves: your {profile.DisplayName} saves here and in the cloud differ; not synced this time. " +
                                      $"Keep the cloud's: snow cloud {profile.Id} pull --force. Keep yours: snow cloud {profile.Id} push --force.");
                        return;
                }
            }
            await PullAsync(profile, reporter, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or SalGraphQlException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            reporter.Warn($"Cloud saves: couldn't sync before the start ({ex.Message}); the game uses the files it has.");
        }
    }

    private static readonly string[] SaveChoices = { "Cloud", "This PC", "Not now" };

    private static Func<SaveConflict, CancellationToken, Task<SaveChoice>> AskThrough(IAskingReporter asking) => async (conflict, ct) =>
        await asking.AskAsync(conflict.Question, SaveChoices, ct).ConfigureAwait(false) switch
        {
            "Cloud" => SaveChoice.Cloud,
            "This PC" => SaveChoice.Local,
            _ => SaveChoice.NotNow,
        };

    public async Task AfterPlayAsync(GameProfile profile, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (!Enabled(profile.Id)) return;
        try { await PushAsync(profile, reporter, cancellationToken: cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException or InvalidOperationException or SalGraphQlException)
        {
            reporter.Warn($"Cloud saves: couldn't upload ({ex.Message}); it's tried again after the next time you play.");
        }
    }

    public async Task<bool> HasCloudSavesAsync(GameProfile profile, CancellationToken cancellationToken = default) =>
        await ConfigAsync(profile, cancellationToken).ConfigureAwait(false) is not null;

    public async Task<IReadOnlyList<CloudSaveEntry>?> StatusAsync(GameProfile profile, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(profile.Id);
        if (await ConfigAsync(profile, cancellationToken).ConfigureAwait(false) is not { } config) return null;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var sync = await _client.LockAsync(config.SyncId, write: false, cancellationToken).ConfigureAwait(false);
            return _comparer.Compare(config.Rules, sync.Files, _store.LoadState(profile.Id)).Select(c => c.Entry).ToList();
        }
        finally { Gate.Release(); }
    }

    public async Task<bool> PullAsync(GameProfile profile, IReporter reporter, bool cloudWins = false, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(profile.Id);
        if (await ConfigAsync(profile, cancellationToken).ConfigureAwait(false) is not { } config) return true;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var sync = await _client.LockAsync(config.SyncId, write: false, cancellationToken).ConfigureAwait(false);
            var compared = _comparer.Compare(config.Rules, sync.Files, _store.LoadState(profile.Id));
            var fetch = compared.Where(c => c.Cloud is not null && c.Entry.LocalFile is not null)
                .Where(c => cloudWins ? c.Local != c.Cloud!.Md5 : c.Entry.Winner == SaveSide.Cloud).ToList();
            var state = _store.LoadState(profile.Id);
            foreach (var c in compared.Where(c => c.Entry.Winner == SaveSide.Same && c.Cloud is not null)) state[c.Entry.Path] = c.Cloud!.Md5;
            var undecided = compared.Count(c => c.Entry.Winner == SaveSide.Choose);
            if (undecided > 0 && !cloudWins) reporter.Warn(Undecided(profile, undecided));
            if (fetch.Count == 0)
            {
                _store.SaveState(profile.Id, state);
                return true;
            }

            var urls = await CloudSyncClient.AuthorizeAsync(sync, fetch.Select(c => ("GET", c.Cloud!.Href, (string?)null, (string?)null)).ToList(), cancellationToken).ConfigureAwait(false);
            string? backup = null;
            var fetched = 0;
            var failed = 0;
            for (var i = 0; i < fetch.Count; i++)
            {
                var c = fetch[i];
                if (!urls.TryGetValue(i.ToString(System.Globalization.CultureInfo.InvariantCulture), out var url)) { failed++; continue; }
                var bytes = await CloudSyncClient.DownloadAsync(url.Url, c.Cloud!.Md5, cancellationToken).ConfigureAwait(false);
                if (bytes is null) { failed++; reporter.Warn($"Cloud saves: {ShortName(c.Entry.Path)} didn't arrive intact; kept the one here."); continue; }
                if (File.Exists(c.Entry.LocalFile)) _store.Backup(profile.Id, c.Entry.Path, c.Entry.LocalFile!, ref backup);
                CloudSaveStore.WriteWhole(c.Entry.LocalFile!, bytes, c.Cloud.LastModified);
                state[c.Entry.Path] = c.Cloud.Md5;
                fetched++;
            }
            _store.SaveState(profile.Id, state);
            reporter.Info($"Cloud saves: {fetched} file(s) from the cloud{(backup is null ? "" : $" (the replaced ones are in {backup})")}" +
                          $"{(failed > 0 ? $", {failed} failed" : "")}.");
            return failed == 0;
        }
        finally { Gate.Release(); }
    }

    public async Task<bool> PushAsync(GameProfile profile, IReporter reporter, bool localWins = false, CancellationToken cancellationToken = default)
    {
        using var wineScope = _wine.ForGame(profile.Id);
        if (await ConfigAsync(profile, cancellationToken).ConfigureAwait(false) is not { } config) return true;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var sync = await _client.LockAsync(config.SyncId, write: true, cancellationToken).ConfigureAwait(false);
            var compared = _comparer.Compare(config.Rules, sync.Files, _store.LoadState(profile.Id));
            var send = compared.Where(c => c.Local is not null && (localWins || c.Local != c.Cloud?.Md5 && c.Entry.Winner == SaveSide.Local)).ToList();
            var skipped = compared.Count(c => c.Local is not null && c.Cloud is not null && c.Entry.Winner == SaveSide.Cloud);
            var undecided = compared.Count(c => c.Entry.Winner == SaveSide.Choose);
            if (undecided > 0 && !localWins) reporter.Warn(Undecided(profile, undecided));
            var state = _store.LoadState(profile.Id);
            if (send.Count == 0)
            {
                MarkPushed(state, [], compared);
                _store.SaveState(profile.Id, state);
                if (skipped > 0) reporter.Info($"Cloud saves: the cloud has newer copies of {skipped} file(s); they're fetched before the next start.");
                return true;
            }

            string? backup = null;
            var conflicted = send.Where(c => c.Cloud is not null && c.Cloud.Md5 != c.Local).ToList();
            if (conflicted.Count > 0)
            {
                var saved = await CloudSyncClient.AuthorizeAsync(sync, conflicted.Select(c => ("GET", c.Cloud!.Href, (string?)null, (string?)null)).ToList(), cancellationToken).ConfigureAwait(false);
                for (var i = 0; i < conflicted.Count; i++)
                    if (saved.TryGetValue(i.ToString(System.Globalization.CultureInfo.InvariantCulture), out var u) &&
                        await CloudSyncClient.DownloadAsync(u.Url, conflicted[i].Cloud!.Md5, cancellationToken).ConfigureAwait(false) is { } old)
                        _store.BackupBytes(profile.Id, conflicted[i].Entry.Path, old, ref backup);
            }

            var now = DateTimeOffset.UtcNow;
            var uploads = new List<(CloudSaveFile File, byte[] Bytes)>();
            foreach (var c in send)
            {
                var bytes = await File.ReadAllBytesAsync(c.Entry.LocalFile!, cancellationToken).ConfigureAwait(false);
                var md5 = MD5.HashData(bytes);
                uploads.Add((new CloudSaveFile(CloudSaveManifest.ContentHref(bytes.Length, md5), bytes.Length, Convert.ToBase64String(md5), c.Entry.Path,
                    c.Cloud?.Created ?? now, File.GetLastWriteTimeUtc(c.Entry.LocalFile!)), CloudSyncClient.Gzip(bytes)));
            }
            var manifest = sync.Files.Where(f => uploads.All(u => !u.File.Path.Equals(f.Path, StringComparison.OrdinalIgnoreCase)))
                .Concat(uploads.Select(u => u.File)).ToList();
            var manifestBytes = Encoding.UTF8.GetBytes(CloudSaveManifest.Write(manifest));

            var requests = uploads.Select(u => ("PUT", u.File.Href, (string?)Convert.ToBase64String(MD5.HashData(u.Bytes)), (string?)"binary/octet-stream"))
                .Append(("PUT", "manifest.xml", Convert.ToBase64String(MD5.HashData(manifestBytes)), "text/xml")).ToList();
            var targets = await CloudSyncClient.AuthorizeAsync(sync, requests, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < requests.Count; i++)
            {
                var id = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var body = i < uploads.Count ? uploads[i].Bytes : manifestBytes;
                if (!targets.TryGetValue(id, out var target) ||
                    !await CloudSyncClient.UploadAsync(target, body, requests[i].Item3, requests[i].Item4, gzip: i < uploads.Count, cancellationToken).ConfigureAwait(false))
                {
                    reporter.Warn($"Cloud saves: uploading {(i < uploads.Count ? ShortName(uploads[i].File.Path) : "the file list")} failed; the cloud keeps its copy.");
                    return false;
                }
            }
            MarkPushed(state, uploads.Select(u => u.File), compared);
            _store.SaveState(profile.Id, state);
            reporter.Info($"Cloud saves: {uploads.Count} file(s) uploaded{(backup is null ? "" : $" (the cloud's previous copies are in {backup})")}.");
            return true;
        }
        finally { Gate.Release(); }
    }

    internal static void MarkPushed(Dictionary<string, string> state, IEnumerable<CloudSaveFile> uploaded, IEnumerable<ComparedSave> compared)
    {
        foreach (var c in compared.Where(c => c.Entry.Winner == SaveSide.Same && c.Cloud is not null)) state[c.Entry.Path] = c.Cloud!.Md5;
        foreach (var f in uploaded) state[f.Path] = f.Md5;
    }

    private async Task<Config?> ConfigAsync(GameProfile profile, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(profile.OfferId)) return null;
        if (_configs.TryGetValue(profile.OfferId, out var known)) return known;
        using var sal = await _session.CreateSalAsync(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("not signed in");
        var offers = await new ContentService(sal).GetLegacyCatalogRawAsync(new[] { profile.OfferId }, null, cancellationToken).ConfigureAwait(false);
        Config? config = null;
        if (offers.ValueKind == JsonValueKind.Array && offers.GetArrayLength() > 0)
        {
            var o = offers[0];
            string? Str(string name) => o.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number
                ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
            var rules = CloudSaveRules.Parse(Str("cloudSaveConfigurationOverride"));
            if (!rules.IsEmpty && Str("primaryMasterTitleId") is { Length: > 0 } master && Str("multiplayerId") is { Length: > 0 } multiplayer)
                config = new Config($"{master}_{multiplayer}", rules);
        }
        _configs[profile.OfferId] = config;
        return config;
    }

    private static string Undecided(GameProfile profile, int count) =>
        $"Cloud saves: {count} file(s) of {profile.DisplayName} differ from the cloud and were never synced, so they're left as they are. " +
        $"Keep the cloud's: snow cloud {profile.Id} pull --force. Keep yours: snow cloud {profile.Id} push --force. (Either way the other is backed up.)";

    private static string ShortName(string cloudPath) => cloudPath[(cloudPath.LastIndexOf('/') + 1)..];
}
