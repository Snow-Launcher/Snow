namespace Snow.Gui.ViewModels;

public static class UiTask
{
    public static event Action<Exception>? Failed;

    public static void Run(Task work) => _ = ObserveAsync(work);

    private static async Task ObserveAsync(Task work)
    {
        try { await work.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Report(ex); }
    }

    private static void Report(Exception ex)
    {
        Console.Error.WriteLine($"Snow: background task failed: {ex}");
        Snow.App.ErrorLog.Write("background task failed", ex);
        Failed?.Invoke(ex);
    }
}
