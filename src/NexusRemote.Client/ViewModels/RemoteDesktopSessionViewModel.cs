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
    private string _resolutionText = "1920×1080";

    [ObservableProperty]
    private bool _isInputControlEnabled = true;

    [ObservableProperty]
    private string _qualityLabel = "Balanced";

    private int _qualityPresetIndex = 1; // 0=Low, 1=Balanced, 2=High, 3=Ultra
    private int _frameCount;
    private DateTime _lastFpsTime = DateTime.UtcNow;
    private DateTime _lastMouseMoveUtc = DateTime.MinValue;
    private Bitmap? _pendingBitmap;
    private int _pendingWidth;
    private int _pendingHeight;
    private int _uiRenderScheduled;

    public string InputToggleText => IsInputControlEnabled ? "🖱️ Control: ON" : "👁️ View Only";
    public string InputToggleColor => IsInputControlEnabled ? "#10B981" : "#F59E0B";

    partial void OnIsInputControlEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(InputToggleText));
        OnPropertyChanged(nameof(InputToggleColor));
    }

    public RemoteDesktopSessionViewModel(RemoteDevice device, AgentConnectionClient client)
        : base(device, SessionType.Desktop, client)
    {
        ScreenWidth = device.ScreenWidth > 0 ? device.ScreenWidth : 1920;
        ScreenHeight = device.ScreenHeight > 0 ? device.ScreenHeight : 1080;
        ResolutionText = $"{ScreenWidth}×{ScreenHeight}";
        IsConnected = true;
        StatusText = "Connected";

        client.FrameReceived += OnFrameReceived;

        // Immediately display the first frame if it arrived during ConnectAsync
        if (client.LatestFrame != null)
        {
            OnFrameReceived(client.LatestFrame);
        }
    }

    private void OnFrameReceived(ScreenFramePacket frame)
    {
        if (frame.Data == null || frame.Data.Length == 0) return;

        try
        {
            using var ms = new MemoryStream(frame.Data);
            var bitmap = new Bitmap(ms);

            // Coalesce burst frames: keep only the newest decoded bitmap so UI never lags over Internet
            var superseded = System.Threading.Interlocked.Exchange(ref _pendingBitmap, bitmap);
            superseded?.Dispose();
            System.Threading.Interlocked.Exchange(ref _pendingWidth, frame.Width);
            System.Threading.Interlocked.Exchange(ref _pendingHeight, frame.Height);

            if (System.Threading.Interlocked.CompareExchange(ref _uiRenderScheduled, 1, 0) == 0)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    System.Threading.Interlocked.Exchange(ref _uiRenderScheduled, 0);
                    var next = System.Threading.Interlocked.Exchange(ref _pendingBitmap, null);
                    if (next == null) return;

                    var old = CurrentFrame;
                    CurrentFrame = next;
                    old?.Dispose();

                    int w = System.Threading.Volatile.Read(ref _pendingWidth);
                    int h = System.Threading.Volatile.Read(ref _pendingHeight);
                    if (w > 0 && h > 0 && (ScreenWidth != w || ScreenHeight != h))
                    {
                        ScreenWidth = w;
                        ScreenHeight = h;
                        ResolutionText = $"{ScreenWidth}×{ScreenHeight}";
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
        }
        catch
        {
            // Ignore malformed frame
        }
    }

    /// <summary>
    /// Maps viewport pointer coordinates to exact remote screen pixels, accounting for Stretch="Uniform" letterboxing.
    /// </summary>
    public void SendPointerInput(
        InputEventType type,
        double viewportX,
        double viewportY,
        double viewportWidth,
        double viewportHeight,
        MouseButton button = MouseButton.None,
        int wheelDelta = 0)
    {
        if (!IsInputControlEnabled || !IsConnected || viewportWidth <= 0 || viewportHeight <= 0)
            return;

        // Throttle MouseMove to ~60Hz so TCP stream stays responsive and never floods
        if (type == InputEventType.MouseMove)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastMouseMoveUtc).TotalMilliseconds < 16)
                return;
            _lastMouseMoveUtc = now;
        }

        double imgW = ScreenWidth > 0 ? ScreenWidth : 1920;
        double imgH = ScreenHeight > 0 ? ScreenHeight : 1080;

        // Compute rendered image rect inside viewport (Stretch="Uniform")
        double scale = Math.Min(viewportWidth / imgW, viewportHeight / imgH);
        double renderedW = imgW * scale;
        double renderedH = imgH * scale;
        double offsetX = (viewportWidth - renderedW) / 2.0;
        double offsetY = (viewportHeight - renderedH) / 2.0;

        if (renderedW <= 0 || renderedH <= 0) return;

        double normX = Math.Clamp((viewportX - offsetX) / renderedW, 0.0, 1.0);
        double normY = Math.Clamp((viewportY - offsetY) / renderedH, 0.0, 1.0);

        int targetX = (int)Math.Round(normX * (imgW - 1));
        int targetY = (int)Math.Round(normY * (imgH - 1));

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

    public void SendKeyInput(bool isDown, int vkCode, bool ctrl = false, bool shift = false, bool alt = false)
    {
        if (!IsInputControlEnabled || !IsConnected || vkCode <= 0)
            return;

        var packet = new InputEventPacket
        {
            Type = isDown ? InputEventType.KeyDown : InputEventType.KeyUp,
            KeyCode = vkCode,
            Ctrl = ctrl,
            Shift = shift,
            Alt = alt
        };
        _ = Client.SendInputAsync(packet);
    }

    [RelayCommand]
    public void ToggleInputControl()
    {
        IsInputControlEnabled = !IsInputControlEnabled;
    }

    [RelayCommand]
    public void CycleQuality()
    {
        _qualityPresetIndex = (_qualityPresetIndex + 1) % 4;
        var (label, quality, fps) = _qualityPresetIndex switch
        {
            0 => ("Low (45%)", 45, 15),
            1 => ("Balanced", 75, 25),
            2 => ("High (85%)", 85, 30),
            _ => ("Ultra (95%)", 95, 30)
        };
        QualityLabel = label;
        _ = Client.SendQualityChangeAsync(quality, fps);
    }

    [RelayCommand]
    public void SendCtrlAltDel()
    {
        if (!IsInputControlEnabled || !IsConnected) return;
        // VK_CONTROL = 0x11, VK_MENU (Alt) = 0x12, VK_DELETE = 0x2E
        SendKeyInput(true, 0x11, ctrl: true);
        SendKeyInput(true, 0x12, alt: true);
        SendKeyInput(true, 0x2E);
        SendKeyInput(false, 0x2E);
        SendKeyInput(false, 0x12);
        SendKeyInput(false, 0x11);
    }

    public override void Dispose()
    {
        Client.FrameReceived -= OnFrameReceived;
        var pending = System.Threading.Interlocked.Exchange(ref _pendingBitmap, null);
        pending?.Dispose();
        CurrentFrame?.Dispose();
        CurrentFrame = null;
        base.Dispose();
    }
}
