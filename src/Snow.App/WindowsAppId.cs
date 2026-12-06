using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Snow.App;

[SupportedOSPlatform("windows")]
public static class WindowsAppId
{
    public const string Id = "Snow.Launcher";

    private const int SmCxSmIcon = 49;

    private static string IconFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "app-icon.png");

    public static bool Register()
    {
        try
        {
            var file = IconFile;
            if (IcoFrame(2 * Math.Max(16, GetSystemMetrics(SmCxSmIcon))) is { } png &&
                (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(png)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, png);
            }
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{Id}", writable: true);
            if (key.GetValue("DisplayName") as string != "Snow") key.SetValue("DisplayName", "Snow");
            if (File.Exists(file) && key.GetValue("IconUri") as string != file) key.SetValue("IconUri", file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static byte[]? IcoFrame(int wanted)
    {
        using var stream = typeof(WindowsAppId).Assembly.GetManifestResourceStream("Snow.App.logo.ico");
        if (stream is null) return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        var frames = Enumerable.Range(0, BitConverter.ToUInt16(bytes, 4)).Select(i => 6 + 16 * i)
            .Select(e => (Size: bytes[e] == 0 ? 256 : bytes[e], Length: BitConverter.ToInt32(bytes, e + 8), Offset: BitConverter.ToInt32(bytes, e + 12)))
            .OrderBy(f => f.Size).ToList();
        if (frames.Count == 0) return null;
        var frame = frames.FirstOrDefault(f => f.Size >= wanted);
        if (frame == default) frame = frames[^1];
        return bytes.AsSpan(frame.Offset, frame.Length).ToArray();
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private const int GpsReadWrite = 2;
    private const int GpsDefault = 0;
    private const ushort VtLpwstr = 31;
    private static readonly Guid PropertyStoreIid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly PropertyKey AppUserModelId = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    public static bool IsStamped(string shortcut)
    {
        if (!File.Exists(shortcut) || Open(shortcut, GpsDefault) is not { } store) return false;
        try
        {
            var key = AppUserModelId;
            if (store.GetValue(ref key, out var value) != 0) return false;
            try { return value.Vt == VtLpwstr && Marshal.PtrToStringUni(value.Pointer) == Id; }
            finally { _ = PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    public static bool Stamp(string shortcut)
    {
        if (!File.Exists(shortcut) || Open(shortcut, GpsReadWrite) is not { } store) return false;
        var value = new PropVariant { Vt = VtLpwstr, Pointer = Marshal.StringToCoTaskMemUni(Id) };
        try
        {
            var key = AppUserModelId;
            return store.SetValue(ref key, ref value) == 0 && store.Commit() == 0;
        }
        finally
        {
            _ = PropVariantClear(ref value);
            Marshal.ReleaseComObject(store);
        }
    }

    public static void UseForProcess() => _ = SetCurrentProcessExplicitAppUserModelID(Id);

    private static IPropertyStore? Open(string path, int flags)
    {
        var iid = PropertyStoreIid;
        return SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, flags, ref iid, out var store) == 0 ? store : null;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public IntPtr Pointer;
        [FieldOffset(16)] public IntPtr Rest;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, int flags, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
