using System;
using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace NexusRemote.Core.Agent.Capture;

public class WindowsScreenCapturer : IScreenCapturer
{
    private const int SRCCOPY = 0x00CC0020;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int DIB_RGB_COLORS = 0;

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

    public byte[]? CaptureFrame(int quality = 75)
    {
        RefreshDimensions();

        IntPtr hdcSrc = GetDC(IntPtr.Zero);
        if (hdcSrc == IntPtr.Zero) return null;

        IntPtr hdcDest = CreateCompatibleDC(hdcSrc);
        IntPtr hBitmap = CreateCompatibleBitmap(hdcSrc, _width, _height);
        IntPtr hOld = SelectObject(hdcDest, hBitmap);

        try
        {
            BitBlt(hdcDest, 0, 0, _width, _height, hdcSrc, 0, 0, SRCCOPY);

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

            // Convert BGRA bytes to SKBitmap and encode to JPEG
            var info = new SKImageInfo(_width, _height, SKColorType.Bgra8888, SKAlphaType.Premul);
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

    public void Dispose()
    {
        _pixelBuffer = null;
    }
}
