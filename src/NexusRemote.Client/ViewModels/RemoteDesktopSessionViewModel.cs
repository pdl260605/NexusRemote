using System;
using System.IO;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexusRemote.Client.Services;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;

namespace NexusRemote.Client.ViewModels;

public partial class RemoteDesktopSessionViewModel : SessionTabViewModel
{
    [ObservableProperty]
    private Bitmap? _currentFrame;

    [ObservableProperty]
    private int _fps;

    [ObservableProperty]
    private int _screenWidth = 1920;

    [ObservableProperty]
    private int _screenHeight = 1080;

    [ObservableProperty]
    private string _resolutionText = "1920x1080";

    private int _frameCount;
    private DateTime _lastFpsTime = DateTime.UtcNow;

    public RemoteDesktopSessionViewModel(RemoteDevice device, AgentConnectionClient client)
        : base(device, SessionType.Desktop, client)
    {
        ScreenWidth = device.ScreenWidth > 0 ? device.ScreenWidth : 1920;
        ScreenHeight = device.ScreenHeight > 0 ? device.ScreenHeight : 1080;
        ResolutionText = $"{ScreenWidth}x{ScreenHeight}";
        IsConnected = true;
        StatusText = "Connected";

        client.FrameReceived += OnFrameReceived;
    }

    private void OnFrameReceived(ScreenFramePacket frame)
    {
        if (frame.Data == null || frame.Data.Length == 0) return;

        try
        {
            using var ms = new MemoryStream(frame.Data);
            var bitmap = new Bitmap(ms);

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var old = CurrentFrame;
                CurrentFrame = bitmap;
                old?.Dispose();

                if (frame.Width > 0 && frame.Height > 0)
                {
                    ScreenWidth = frame.Width;
                    ScreenHeight = frame.Height;
                    ResolutionText = $"{ScreenWidth}x{ScreenHeight}";
                }

                _frameCount++;
                var now = DateTime.UtcNow;
                if ((now - _lastFpsTime).TotalSeconds >= 1.0)
                {
                    Fps = _frameCount;
                    _frameCount = 0;
                    _lastFpsTime = now;
                }
            });
        }
        catch
        {
            // Frame decode error
        }
    }

    public void SendPointerInput(InputEventType type, double controlX, double controlY, double controlWidth, double controlHeight, MouseButton button = MouseButton.None, int wheelDelta = 0)
    {
        if (controlWidth <= 0 || controlHeight <= 0) return;

        // Map control (X, Y) to remote screen (X, Y)
        int targetX = (int)Math.Clamp(controlX / controlWidth * ScreenWidth, 0, ScreenWidth);
        int targetY = (int)Math.Clamp(controlY / controlHeight * ScreenHeight, 0, ScreenHeight);

        var packet = new InputEventPacket
        {
            Type = type,
            X = targetX,
            Y = targetY,
            Button = button,
            WheelDelta = wheelDelta
        };

        _ = Client.SendInputAsync(packet);
    }

    public void SendKeyInput(bool isDown, int keyCode, bool ctrl = false, bool shift = false, bool alt = false)
    {
        var packet = new InputEventPacket
        {
            Type = isDown ? InputEventType.KeyDown : InputEventType.KeyUp,
            KeyCode = keyCode,
            Ctrl = ctrl,
            Shift = shift,
            Alt = alt
        };
        _ = Client.SendInputAsync(packet);
    }

    [RelayCommand]
    public void SendCtrlAltDel()
    {
        // VK_CONTROL = 17, VK_MENU (Alt) = 18, VK_DELETE = 46
        SendKeyInput(true, 17, ctrl: true);
        SendKeyInput(true, 18, alt: true);
        SendKeyInput(true, 46);
        SendKeyInput(false, 46);
        SendKeyInput(false, 18);
        SendKeyInput(false, 17);
    }

    public override void Dispose()
    {
        Client.FrameReceived -= OnFrameReceived;
        CurrentFrame?.Dispose();
        CurrentFrame = null;
        base.Dispose();
    }
}
