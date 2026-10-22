using System;
using SkiaSharp;

namespace NexusRemote.Core.Agent.Capture;

public interface IScreenCapturer : IDisposable
{
    int ScreenWidth { get; }
    int ScreenHeight { get; }
    byte[]? CaptureFrame(int quality = 75);
}
