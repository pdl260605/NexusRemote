using System;
using Avalonia.Controls;
using Avalonia.Threading;
using NexusRemote.Client.ViewModels;

namespace NexusRemote.Client.Views;

public partial class RemoteTerminalView : UserControl
{
    private RemoteTerminalSessionViewModel? _boundVm;

    public RemoteTerminalView()
    {
        InitializeComponent();

        EmulatorControl.InputReceived += OnInputReceived;
        EmulatorControl.TerminalResized += OnTerminalResized;

        DataContextChanged += (_, _) =>
        {
            if (_boundVm != null)
            {
                _boundVm.FocusRequested -= OnFocusRequested;
            }
            _boundVm = DataContext as RemoteTerminalSessionViewModel;
            if (_boundVm != null)
            {
                _boundVm.FocusRequested += OnFocusRequested;
                var (cols, rows) = EmulatorControl.GetGridDimensions();
                _boundVm.UpdateTerminalSize(cols, rows);
            }
        };

        AttachedToVisualTree += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                EmulatorControl.Focus();
                if (_boundVm != null)
                {
                    var (cols, rows) = EmulatorControl.GetGridDimensions();
                    _boundVm.UpdateTerminalSize(cols, rows);
                }
            }, DispatcherPriority.Loaded);
        };
    }

    private void OnFocusRequested()
    {
        Dispatcher.UIThread.Post(() => EmulatorControl.Focus());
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
            vm.UpdateTerminalSize(cols, rows);
        }
    }
}
