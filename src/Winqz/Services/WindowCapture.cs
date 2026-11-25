using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Winqz.Services;

/// <summary>
/// Grabs a still image of a window, even when it is behind other windows or moved off-screen.
/// Minimized windows stop drawing, so they cannot be captured — the app hides windows off-screen instead.
/// </summary>
public static class WindowCapture
{
    public static BitmapSource? Capture(IntPtr hwnd, int maxWidth)
    {
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || Native.IsIconic(hwnd)) return null;
        if (!Native.GetClientRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0) return null;

        IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        IntPtr smallDc = IntPtr.Zero, smallBmp = IntPtr.Zero, smallOld = IntPtr.Zero;
        try
        {
            screenDc = Native.GetDC(IntPtr.Zero);
            memDc = Native.CreateCompatibleDC(screenDc);
            bmp = Native.CreateCompatibleBitmap(screenDc, rect.Width, rect.Height);
            old = Native.SelectObject(memDc, bmp);

            // PW_CLIENTONLY (1) | PW_RENDERFULLCONTENT (2): works for DirectX windows on Windows 8.1+.
            if (!Native.PrintWindow(hwnd, memDc, 1 | Native.PW_RENDERFULLCONTENT)) return null;

            Native.SelectObject(memDc, old);
            old = IntPtr.Zero;

            // Shrink while converting (one step, no extra WPF transform), so each frame is cheap for the UI.
            var size = rect.Width > maxWidth
                ? BitmapSizeOptions.FromWidthAndHeight(maxWidth, Math.Max(1, (int)Math.Round(rect.Height * (double)maxWidth / rect.Width)))
                : BitmapSizeOptions.FromEmptyOptions();
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, size);
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (smallOld != IntPtr.Zero) Native.SelectObject(smallDc, smallOld);
            if (smallBmp != IntPtr.Zero) Native.DeleteObject(smallBmp);
            if (smallDc != IntPtr.Zero) Native.DeleteDC(smallDc);
            if (old != IntPtr.Zero) Native.SelectObject(memDc, old);
            if (bmp != IntPtr.Zero) Native.DeleteObject(bmp);
            if (memDc != IntPtr.Zero) Native.DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>Moves a window just past the right edge of the virtual screen so it keeps rendering but is out of the way.</summary>
    public static void HideOffscreen(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
        const int SM_XVIRTUALSCREEN = 76, SM_CXVIRTUALSCREEN = 78;
        var right = Native.GetSystemMetrics(SM_XVIRTUALSCREEN) + Native.GetSystemMetrics(SM_CXVIRTUALSCREEN);
        Native.SetWindowPos(hwnd, IntPtr.Zero, right + 200, 100, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    public static void Resize(IntPtr hwnd, int width, int height)
    {
        if (hwnd == IntPtr.Zero) return;
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
        const uint SWP_NOMOVE = 0x2;
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, width, height, SWP_NOMOVE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>Lays windows out in an even grid over the primary screen's work area.</summary>
    public static void Tile(IReadOnlyList<IntPtr> windows)
    {
        if (windows.Count == 0) return;
        var area = SystemParameters.WorkArea; // in DIPs
        var dpi = Native.GetDpiForSystem() / 96.0;
        int cols = (int)Math.Ceiling(Math.Sqrt(windows.Count));
        int rows = (int)Math.Ceiling(windows.Count / (double)cols);
        int w = (int)(area.Width * dpi / cols), h = (int)(area.Height * dpi / rows);
        for (var i = 0; i < windows.Count; i++)
        {
            var hwnd = windows[i];
            if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
            Native.SetWindowPos(hwnd, IntPtr.Zero, (int)(area.Left * dpi) + (i % cols) * w, (int)(area.Top * dpi) + (i / cols) * h, w, h,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
    }

    public static void BringToFront(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
        if (Native.GetWindowRect(hwnd, out var r))
        {
            const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;
            var sw = Native.GetSystemMetrics(SM_CXSCREEN);
            var sh = Native.GetSystemMetrics(SM_CYSCREEN);
            if (r.Left >= sw || r.Top >= sh || r.Right <= 0)
                Native.SetWindowPos(hwnd, IntPtr.Zero, Math.Max(0, (sw - r.Width) / 2), Math.Max(0, (sh - r.Height) / 2), 0, 0,
                    Native.SWP_NOSIZE | Native.SWP_NOZORDER);
        }
        Native.SetForegroundWindow(hwnd);
    }
}
