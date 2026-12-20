using System;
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

    public int ScreenWidth => _width;
    public int ScreenHeight => _height;

    public WindowsScreenCapturer()
    {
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

    public byte[]? CaptureFrame(int quality = 75)
    {
        lock (_captureLock)
        {
            RefreshDimensions();

            IntPtr hdcSrc = GetDC(IntPtr.Zero);
            if (hdcSrc == IntPtr.Zero) return null;

            IntPtr hdcDest = CreateCompatibleDC(hdcSrc);
            IntPtr hBitmap = CreateCompatibleBitmap(hdcSrc, _width, _height);
            IntPtr hOld = SelectObject(hdcDest, hBitmap);

            try
            {
                if (!BitBlt(hdcDest, 0, 0, _width, _height, hdcSrc, 0, 0, SRCCOPY))
                    return null;

                // Overlay the actual Windows cursor so remote user sees pointer / I-beam / resize arrows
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
                    using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 10, 100));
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
