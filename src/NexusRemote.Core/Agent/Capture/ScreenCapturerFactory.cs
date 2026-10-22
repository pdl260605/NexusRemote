using System;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace NexusRemote.Core.Agent.Capture;

public static class ScreenCapturerFactory
{
    public static IScreenCapturer Create()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return new WindowsScreenCapturer();
        }

        return new FallbackScreenCapturer();
    }
}

public class FallbackScreenCapturer : IScreenCapturer
{
    public int ScreenWidth => 1920;
    public int ScreenHeight => 1080;

    public byte[]? CaptureFrame(int quality = 75)
    {
        using var surface = SKSurface.Create(new SKImageInfo(ScreenWidth, ScreenHeight));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(24, 24, 27));

        using var bgPaint = new SKPaint
        {
            Color = new SKColor(39, 39, 42),
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };
        canvas.DrawRoundRect(50, 50, ScreenWidth - 100, ScreenHeight - 100, 16, 16, bgPaint);

        using var fontLarge = new SKFont { Size = 36 };
        using var fontMedium = new SKFont { Size = 22 };

        using var textPaint = new SKPaint
        {
            Color = new SKColor(59, 130, 246),
            IsAntialias = true
        };

        canvas.DrawText("NexusRemote Agent - Headless Linux/Container Mode", 100, 150, SKTextAlign.Left, fontLarge, textPaint);

        textPaint.Color = new SKColor(156, 163, 175);
        canvas.DrawText($"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}", 100, 220, SKTextAlign.Left, fontMedium, textPaint);
        canvas.DrawText($"OS: {RuntimeInformation.OSDescription}", 100, 260, SKTextAlign.Left, fontMedium, textPaint);
        canvas.DrawText("Running unattended in background service.", 100, 300, SKTextAlign.Left, fontMedium, textPaint);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }

    public void Dispose() { }
}
