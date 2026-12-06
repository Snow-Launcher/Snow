using System.Text;

namespace Snow.Cli;

internal static class PlainConsole
{
    public static void UseWhereSymbolsDontPrint()
    {
        if (!OperatingSystem.IsWindows() || Console.OutputEncoding.CodePage == Encoding.UTF8.CodePage) return;
        Console.SetOut(new Writer(Console.Out));
        Console.SetError(new Writer(Console.Error));
    }

    internal static string Strip(string text) =>
        text.IndexOfAny(Marks) < 0 ? text : string.Concat(text.Where(c => Array.IndexOf(Marks, c) < 0));

    private static readonly char[] Marks = ['™', '®'];

    private sealed class Writer(TextWriter inner) : TextWriter
    {
        public override Encoding Encoding => inner.Encoding;

        public override IFormatProvider FormatProvider => inner.FormatProvider;

        public override void Write(char value)
        {
            if (Array.IndexOf(Marks, value) < 0) inner.Write(value);
        }

        public override void Write(string? value) => inner.Write(value is null ? null : Strip(value));

        public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

        public override void WriteLine(string? value) => inner.WriteLine(value is null ? null : Strip(value));

        public override void Flush() => inner.Flush();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
