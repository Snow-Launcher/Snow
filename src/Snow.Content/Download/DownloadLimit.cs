namespace Snow.Content.Download;

public static class DownloadLimit
{
    public static long? Parse(string text)
    {
        var t = text.Trim().ToUpperInvariant().Replace("/S", "", StringComparison.Ordinal).Replace("B", "", StringComparison.Ordinal);
        if (t is "OFF" or "NONE" or "0" or "") return 0;
        var factor = t.EndsWith('G') ? 1L << 30 : t.EndsWith('M') ? 1L << 20 : t.EndsWith('K') ? 1L << 10 : 1L << 20;
        var number = t.TrimEnd('G', 'M', 'K');
        return double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0
            ? (long)(n * factor) : null;
    }

    public static string Describe(long bytesPerSecond) => bytesPerSecond <= 0 ? "off"
        : bytesPerSecond >= 1 << 20 ? $"{bytesPerSecond / (double)(1 << 20):0.#} MB/s".Replace(',', '.') : $"{bytesPerSecond / 1024} KB/s";
}
