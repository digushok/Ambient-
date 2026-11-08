using System.Runtime.InteropServices;
using AmbiHub.Core;

namespace AmbiHub.Capture;

/// <summary>Последний запасной вариант: GDI StretchBlt. Медленнее и не видит часть игр, но работает везде.</summary>
public sealed class GdiCapture : IScreenCapture
{
    private readonly MonitorInfo _monitor;
    private readonly IntPtr _memDc, _bitmap, _old, _bits;
    private readonly int _w, _h;
    private long _lastTick;

    public string Name => "GDI (совместимый режим)";

    public GdiCapture(MonitorInfo monitor)
    {
        _monitor = monitor;
        _w = Math.Min(320, monitor.Width);
        _h = Math.Max(1, (int)Math.Round(_w / monitor.Aspect));
        var screen = Native.GetDC(IntPtr.Zero);
        _memDc = Native.CreateCompatibleDC(screen);
        var bmi = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = _w,
            biHeight = -_h,
            biPlanes = 1,
            biBitCount = 32,
        };
        _bitmap = Native.CreateDIBSection(screen, ref bmi, 0, out _bits, IntPtr.Zero, 0);
        Native.ReleaseDC(IntPtr.Zero, screen);
        if (_bitmap == IntPtr.Zero) throw new CaptureLostException("GDI: не удалось создать буфер");
        _old = Native.SelectObject(_memDc, _bitmap);
        Native.SetStretchBltMode(_memDc, Native.HALFTONE);
        Native.SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);
    }

    public bool Capture(int timeoutMs, ref Frame? frame)
    {
        // Ограничиваем частоту, GDI нагружает систему сильнее.
        var now = Environment.TickCount64;
        var wait = 33 - (now - _lastTick);
        if (wait > 0) Thread.Sleep((int)Math.Min(wait, timeoutMs));
        _lastTick = Environment.TickCount64;

        var screen = Native.GetDC(IntPtr.Zero);
        try
        {
            if (!Native.StretchBlt(_memDc, 0, 0, _w, _h, screen, _monitor.X, _monitor.Y, _monitor.Width, _monitor.Height, Native.SRCCOPY))
                throw new CaptureLostException("GDI: StretchBlt не удался");
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
        if (frame == null || frame.Width != _w || frame.Height != _h) frame = new Frame(_w, _h);
        Marshal.Copy(_bits, frame.Pixels, 0, _w * _h * 4);
        return true;
    }

    public void Dispose()
    {
        Native.SelectObject(_memDc, _old);
        Native.DeleteObject(_bitmap);
        Native.DeleteDC(_memDc);
    }
}
