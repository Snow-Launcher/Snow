using System.Text.RegularExpressions;

namespace Snow.Activation;

public static partial class CimDateTime
{
    [GeneratedRegex(@"^\d{14}\.\d{6}[+-]\d{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CimPattern();

    public static bool IsCim(string value) => CimPattern().IsMatch(value);

    public static string Format(DateTimeOffset value)
    {
        var offsetMinutes = (int)value.Offset.TotalMinutes;
        var sign = offsetMinutes < 0 ? '-' : '+';
        return string.Create(CultureInfo.InvariantCulture,
            $"{value:yyyyMMddHHmmss}.{value.Ticks % TimeSpan.TicksPerSecond / 10:D6}{sign}{Math.Abs(offsetMinutes):D3}");
    }

    public static bool TryNormalize(string value, out string cim)
    {
        if (IsCim(value)) { cim = value; return true; }
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            cim = Format(parsed);
            return true;
        }
        cim = "";
        return false;
    }
}
