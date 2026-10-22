using System;
using Avalonia.Controls;
using Avalonia.Input;
using NexusRemote.Client.ViewModels;
using ProtoButton = NexusRemote.Core.Protocol.MouseButton;
using NexusRemote.Core.Protocol;

namespace NexusRemote.Client.Views;

public partial class RemoteDesktopView : UserControl
{
    public RemoteDesktopView()
    {
        InitializeComponent();
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (DataContext is not RemoteDesktopSessionViewModel vm) return;
        var pt = e.GetPosition(ViewportPanel);
        vm.SendPointerInput(InputEventType.MouseMove, pt.X, pt.Y, ViewportPanel.Bounds.Width, ViewportPanel.Bounds.Height);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not RemoteDesktopSessionViewModel vm) return;
        var pt = e.GetPosition(ViewportPanel);
        var props = e.GetCurrentPoint(ViewportPanel).Properties;

        var btn = ProtoButton.None;
        if (props.IsLeftButtonPressed) btn = ProtoButton.Left;
        else if (props.IsRightButtonPressed) btn = ProtoButton.Right;
        else if (props.IsMiddleButtonPressed) btn = ProtoButton.Middle;

        vm.SendPointerInput(InputEventType.MouseDown, pt.X, pt.Y, ViewportPanel.Bounds.Width, ViewportPanel.Bounds.Height, btn);
        Focus();
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is not RemoteDesktopSessionViewModel vm) return;
        var pt = e.GetPosition(ViewportPanel);
        var updateKind = e.GetCurrentPoint(ViewportPanel).Properties.PointerUpdateKind;

        var btn = ProtoButton.None;
        if (updateKind == PointerUpdateKind.LeftButtonReleased) btn = ProtoButton.Left;
        else if (updateKind == PointerUpdateKind.RightButtonReleased) btn = ProtoButton.Right;
        else if (updateKind == PointerUpdateKind.MiddleButtonReleased) btn = ProtoButton.Middle;

        vm.SendPointerInput(InputEventType.MouseUp, pt.X, pt.Y, ViewportPanel.Bounds.Width, ViewportPanel.Bounds.Height, btn);
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not RemoteDesktopSessionViewModel vm) return;
        var pt = e.GetPosition(ViewportPanel);
        int delta = (int)(e.Delta.Y * 120);
        vm.SendPointerInput(InputEventType.MouseWheel, pt.X, pt.Y, ViewportPanel.Bounds.Width, ViewportPanel.Bounds.Height, wheelDelta: delta);
    }
}
