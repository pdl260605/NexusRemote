using System;
using Avalonia.Controls;
using Avalonia.Threading;
using NexusRemote.Client.ViewModels;

namespace NexusRemote.Client.Views;

public partial class RemoteTerminalView : UserControl
{
    public RemoteTerminalView()
    {
        InitializeComponent();

        EmulatorControl.InputReceived += OnInputReceived;
        EmulatorControl.TerminalResized += OnTerminalResized;

        AttachedToVisualTree += (s, e) =>
        {
            Dispatcher.UIThread.Post(() => EmulatorControl.Focus(), DispatcherPriority.Loaded);
        };
    }

    private void OnInputReceived(string input)
    {
        if (DataContext is RemoteTerminalSessionViewModel vm)
        {
            vm.SelectedShellTab?.SendInput(input);
        }
    }

    private void OnTerminalResized(int cols, int rows)
    {
        if (DataContext is RemoteTerminalSessionViewModel vm)
        {
            vm.SelectedShellTab?.Resize(cols, rows);
        }
    }
}
