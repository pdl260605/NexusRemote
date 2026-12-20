using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace NexusRemote.Core.Agent.Capture;

public class WindowsScreenCapturer : IScreenCapturer
{
    private const int SRCCOPY = 0x00CC0020;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int DIB_RGB_COLORS = 0;
    private const int CURSOR_SHOWING = 0x00000001;
    private const int DI_NORMAL = 0x0003;

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    private readonly object _captureLock = new();
    private int _width;
    private int _height;
    private byte[]? _pixelBuffer;
    private readonly bool _isSessionZero;

    public int ScreenWidth => _width;
    public int ScreenHeight => _height;

    public WindowsScreenCapturer()
    {
        try
        {
            _isSessionZero = Process.GetCurrentProcess().SessionId == 0;
        }
        catch
        {
            _isSessionZero = false;
        }
        RefreshDimensions();
    }

    private void RefreshDimensions()
    {
        _width = GetSystemMetrics(SM_CXSCREEN);
        _height = GetSystemMetrics(SM_CYSCREEN);

        if (_width <= 0) _width = 1920;
        if (_height <= 0) _height = 1080;

        int bufferSize = _width * _height * 4;
        if (_pixelBuffer == null || _pixelBuffer.Length != bufferSize)
        {
            _pixelBuffer = new byte[bufferSize];
        }
    }

    private static void DrawCursorOnDc(IntPtr hdcDest)
    {
        try
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            if (!GetCursorInfo(ref ci) || ci.flags != CURSOR_SHOWING || ci.hCursor == IntPtr.Zero)
                return;

            int x = ci.ptScreenPos.x;
            int y = ci.ptScreenPos.y;

            if (GetIconInfo(ci.hCursor, out var iconInfo))
            {
                x -= iconInfo.xHotspot;
                y -= iconInfo.yHotspot;
                if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
                if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
            }

            DrawIconEx(hdcDest, x, y, ci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
        }
        catch
        {
            // Ignore cursor drawing errors
        }
    }

    private byte[] RenderDiagnosticFrame(string headline, string detail1, string detail2, int quality)
    {
        int w = 1280;
        int h = 720;
        _width = w;
        _height = h;

        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(11, 17, 29));

        using var cardPaint = new SKPaint { Color = new SKColor(19, 28, 46), IsAntialias = true };
        canvas.DrawRoundRect(80, 120, w - 160, h - 240, 18, 18, cardPaint);

        using var borderPaint = new SKPaint
        {
            Color = new SKColor(239, 68, 68),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2,
            IsAntialias = true
        };
        canvas.DrawRoundRect(80, 120, w - 160, h - 240, 18, 18, borderPaint);

        using var titleFont = new SKFont { Size = 30 };
        using var bodyFont = new SKFont { Size = 20 };
        using var smallFont = new SKFont { Size = 16 };

        using var titlePaint = new SKPaint { Color = new SKColor(248, 113, 113), IsAntialias = true };
        using var bodyPaint = new SKPaint { Color = new SKColor(226, 232, 240), IsAntialias = true };
        using var mutedPaint = new SKPaint { Color = new SKColor(148, 163, 184), IsAntialias = true };

        canvas.DrawText(headline, 130, 210, SKTextAlign.Left, titleFont, titlePaint);
        canvas.DrawText(detail1, 130, 285, SKTextAlign.Left, bodyFont, bodyPaint);
        canvas.DrawText(detail2, 130, 330, SKTextAlign.Left, bodyFont, bodyPaint);
        canvas.DrawText($"Host: {Environment.MachineName}  |  Session ID: {Process.GetCurrentProcess().SessionId}  |  {DateTime.Now:HH:mm:ss}",
            130, 440, SKTextAlign.Left, smallFont, mutedPaint);
        canvas.DrawText("Tip: Remote Terminal (ConPTY) works even in Session 0 / Locked screen.",
            130, 480, SKTextAlign.Left, smallFont, mutedPaint);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 40, 90));
        return data.ToArray();
    }

    public byte[]? CaptureFrame(int quality = 75)
    {
        lock (_captureLock)
        {
            // Windows Session 0 Isolation blocks GDI screen capture & SendInput for Windows Services!
            if (_isSessionZero)
            {
                return RenderDiagnosticFrame(
                    "Desktop Unavailable: Agent is running in Windows Session 0 (Service)",
                    "Windows blocks screen capture & mouse control inside Session 0 services.",
                    "On the remote PC: click 'Service' in the updated NexusRemote.exe (or run NexusRemote.exe directly).",
                    quality);
            }

            RefreshDimensions();

            IntPtr hdcSrc = GetDC(IntPtr.Zero);
            if (hdcSrc == IntPtr.Zero)
            {
                return RenderDiagnosticFrame(
                    "Desktop Capture Paused (Screen Locked or UAC Prompt Active)",
                    "Windows temporarily restricts desktop capture during Lock Screen / UAC prompts.",
                    "Unlock the remote desktop or dismiss the UAC dialog to resume live video.",
                    quality);
            }

            IntPtr hdcDest = CreateCompatibleDC(hdcSrc);
            IntPtr hBitmap = CreateCompatibleBitmap(hdcSrc, _width, _height);
            IntPtr hOld = SelectObject(hdcDest, hBitmap);

            try
            {
                if (!BitBlt(hdcDest, 0, 0, _width, _height, hdcSrc, 0, 0, SRCCOPY))
                {
                    return RenderDiagnosticFrame(
                        "Desktop Capture Paused (Secure Desktop / Locked Screen)",
                        "Windows GDI BitBlt was blocked (screen locked, RDP minimized, or UAC secure desktop).",
                        "Unlock the remote PC screen or click inside the desktop session to resume streaming.",
                        quality);
                }

                DrawCursorOnDc(hdcDest);

                var bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
                bmi.bmiHeader.biWidth = _width;
                bmi.bmiHeader.biHeight = -_height; // Top-down DIB
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB

                if (_pixelBuffer == null || _pixelBuffer.Length != _width * _height * 4)
                {
                    _pixelBuffer = new byte[_width * _height * 4];
                }

                int lines = GetDIBits(hdcDest, hBitmap, 0, (uint)_height, _pixelBuffer, ref bmi, DIB_RGB_COLORS);
                if (lines == 0) return null;

                var info = new SKImageInfo(_width, _height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                using var bitmap = new SKBitmap();
                GCHandle handle = GCHandle.Alloc(_pixelBuffer, GCHandleType.Pinned);
                try
                {
                    bitmap.InstallPixels(info, handle.AddrOfPinnedObject(), info.RowBytes);
                    using var image = SKImage.FromBitmap(bitmap);
                    using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 15, 100));
                    return data.ToArray();
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                SelectObject(hdcDest, hOld);
                DeleteObject(hBitmap);
                DeleteDC(hdcDest);
                ReleaseDC(IntPtr.Zero, hdcSrc);
            }
        }
    }

    public void Dispose()
    {
        lock (_captureLock)
        {
            _pixelBuffer = null;
        }
    }
}
