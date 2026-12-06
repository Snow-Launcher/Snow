namespace Snow.Core.Battlelog;

public static class RtpHandshake
{
    private const uint YearFactor = 104729;
    private const uint MonthFactor = 224737;
    private const uint DayFactor = 350377;

    public static string Create() => Create(DateTime.UtcNow);

    internal static string Create(DateTime utcDate)
    {
        var mixed = unchecked(
            ((uint)utcDate.Year * YearFactor)
            ^ ((uint)utcDate.Month * MonthFactor)
            ^ ((uint)utcDate.Day * DayFactor));
        var code = mixed ^ (mixed << 16) ^ (mixed >> 16);
        return code.ToString(CultureInfo.InvariantCulture);
    }
}
