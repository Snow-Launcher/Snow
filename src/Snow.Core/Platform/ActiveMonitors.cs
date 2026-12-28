using System.Runtime.InteropServices;

namespace Snow.Core.Platform;

public static class ActiveMonitors
{
    private const string X11 = "libX11.so.6";
    private const string Randr = "libXrandr.so.2";
    private static readonly Version FirstWithMonitors = new(1, 5);

    public static int? Count()
    {
        if (!OperatingSystem.IsLinux()) return null;
        try { return CountOnX11(); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private static int? CountOnX11()
    {
        var display = XOpenDisplay(0);
        if (display == 0) return null;
        try
        {
            if (XRRQueryExtension(display, out _, out _) == 0 || XRRQueryVersion(display, out var major, out var minor) == 0) return null;
            if (new Version(major, minor) < FirstWithMonitors) return null;
            var monitors = XRRGetMonitors(display, XDefaultRootWindow(display), 1, out var count);
            if (monitors != 0) XRRFreeMonitors(monitors);
            return count < 0 ? null : count;
        }
        finally { _ = XCloseDisplay(display); }
    }

    [DllImport(X11)]
    private static extern nint XOpenDisplay(nint name);

    [DllImport(X11)]
    private static extern int XCloseDisplay(nint display);

    [DllImport(X11)]
    private static extern nuint XDefaultRootWindow(nint display);

    [DllImport(Randr)]
    private static extern int XRRQueryExtension(nint display, out int eventBase, out int errorBase);

    [DllImport(Randr)]
    private static extern int XRRQueryVersion(nint display, out int major, out int minor);

    [DllImport(Randr)]
    private static extern nint XRRGetMonitors(nint display, nuint window, int activeOnly, out int count);

    [DllImport(Randr)]
    private static extern void XRRFreeMonitors(nint monitors);
}
