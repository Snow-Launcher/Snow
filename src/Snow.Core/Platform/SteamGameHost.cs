using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Snow.Core.Battlelog;

namespace Snow.Core.Platform;

public static class SteamGameHost
{
    public const string Argument = "--start-in-steam";

    private const string OrderVariable = "SNOW_STEAM_GAME";
    private const string Note = "note ";
    private const string Starting = "starting";
    private const string Started = "started";
    private const string NotStarted = "failed ";
    private const int StandardInput = -10;
    private const int StandardOutput = -11;
    private const int StandardError = -12;
    private const uint Inheritable = 1;

    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);

    internal sealed record Order(string AppId, string FileName, string Arguments, string WorkingDirectory);

    public sealed record Outcome(bool GameStarted, IReadOnlyList<string> Notes);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int which);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    [SupportedOSPlatform("windows")]
    public static async Task<Outcome> StartAsync(ProcessStartInfo game, string steamAppId)
    {
        if (Environment.ProcessPath is not { } self) return new Outcome(false, ["Steam isn't told about the game: Snow's own program wasn't found."]);
        var start = new ProcessStartInfo(self, Argument)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        start.Environment.Clear();
        foreach (var (key, value) in game.Environment) start.Environment[key] = value;
        start.Environment[OrderVariable] = JsonSerializer.Serialize(new Order(steamAppId, game.FileName, game.Arguments, game.WorkingDirectory));
        try
        {
            using var host = Process.Start(start);
            if (host is null) return new Outcome(false, ["Steam isn't told about the game: its helper didn't start."]);
            return await ListenAsync(host.StandardOutput, StartWait, () => Stop(host)).ConfigureAwait(false);
        }
        catch (System.ComponentModel.Win32Exception ex) { return new Outcome(false, [$"Steam isn't told about the game: its helper didn't start ({ex.Message})."]); }
    }

    internal static async Task<Outcome> ListenAsync(TextReader output, TimeSpan wait, Action stop)
    {
        var notes = new List<string>();
        var starting = false;
        using var late = new CancellationTokenSource(wait);
        using var stopping = late.Token.Register(stop);
        while (await output.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith(Note, StringComparison.Ordinal)) notes.Add(line[Note.Length..]);
            else if (line == Starting) starting = true;
            else if (line == Started) return new Outcome(true, notes);
            else if (line.StartsWith(NotStarted, StringComparison.Ordinal))
            {
                notes.Add($"Steam's helper couldn't start the game: {line[NotStarted.Length..]}");
                return new Outcome(false, notes);
            }
        }
        if (starting) throw new InvalidOperationException("Snow's helper for Steam ended while it was starting the game. Try again.");
        notes.Add("Steam isn't told about the game: its helper ended early.");
        return new Outcome(false, notes);
    }

    private static void Stop(Process host)
    {
        try { host.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    internal static Order? TakeOrder()
    {
        var text = Environment.GetEnvironmentVariable(OrderVariable);
        Environment.SetEnvironmentVariable(OrderVariable, null);
        try { return text is null ? null : JsonSerializer.Deserialize<Order>(text); }
        catch (JsonException) { return null; }
    }

    public static int Run()
    {
        if (!OperatingSystem.IsWindows() || TakeOrder() is not { } order) return 2;
        foreach (var handle in new[] { StandardInput, StandardOutput, StandardError }) SetHandleInformation(GetStdHandle(handle), Inheritable, 0);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };

        var asGiven = SteamPresence.AppVariables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        using var presence = SteamPresence.Register(order.AppId, out var problem);
        output.WriteLine(Note + (presence is null ? $"Steam won't show the game as running: {problem}." : $"Steam shows the game as running (app {order.AppId})."));
        if (presence is null)
            foreach (var (name, value) in asGiven) Environment.SetEnvironmentVariable(name, value);
        else output.WriteLine(Note + (SteamPresence.LoadOverlay() is { } overlayProblem ? $"Steam's overlay won't work in the game: {overlayProblem}." : "Steam's overlay is passed on to the game."));

        output.WriteLine(Starting);
        Process game;
        try
        {
            game = Process.Start(new ProcessStartInfo(order.FileName, order.Arguments) { WorkingDirectory = order.WorkingDirectory, UseShellExecute = false })
                   ?? throw new InvalidOperationException("it didn't start");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            output.WriteLine(NotStarted + ex.Message.ReplaceLineEndings(" "));
            return 1;
        }
        output.WriteLine(Started);
        if (presence is null) return 0;

        using (game) game.WaitForExit();
        while (GameLauncher.IsAnyRunningUnder(order.WorkingDirectory)) Thread.Sleep(CheckEvery);
        return 0;
    }
}
