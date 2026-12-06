namespace Snow.Cli;

internal sealed class ConsoleDownloadProgress : IProgress<DownloadStats>, IDisposable
{
    private long _lastTick;

    public void Report(DownloadStats s)
    {
        lock (ConsoleReporter.Gate)
        {
            var now = Environment.TickCount64;
            if (!(s.FilesDone == s.FilesTotal || now - _lastTick >= 150)) return;
            _lastTick = now;
            var pct = s.BytesTotal > 0 ? (double)s.BytesDone / s.BytesTotal * 100 : 100;
            Console.Write($"\r  {s.FilesDone}/{s.FilesTotal} files  {DiskSpace.Human(s.BytesDone)}/{DiskSpace.Human(s.BytesTotal)}  {pct:0.0}%      ");
            ConsoleReporter.ProgressLineOpen = true;
        }
    }

    public void Dispose()
    {
        lock (ConsoleReporter.Gate)
        {
            if (ConsoleReporter.ProgressLineOpen) Console.WriteLine();
            ConsoleReporter.ProgressLineOpen = false;
        }
    }
}
