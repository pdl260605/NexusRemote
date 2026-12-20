using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using NexusRemote.Client.ViewModels;

namespace NexusRemote.Client.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();

        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= OnViewModelPropertyChanged;
            }
            _vm = DataContext as MainViewModel;
            if (_vm != null)
            {
                _vm.PropertyChanged += OnViewModelPropertyChanged;
            }
        };

        Closed += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= OnViewModelPropertyChanged;
                _vm.Dispose();
                _vm = null;
            }
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsPasswordPromptOpen) && _vm?.IsPasswordPromptOpen == true)
        {
            Dispatcher.UIThread.Post(() => PasswordPromptTextBox.Focus(), DispatcherPriority.Loaded);
        }
    }

    private void OnQuickConnectKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel vm && !vm.IsConnecting)
        {
            _ = vm.QuickConnectDesktopCommand.ExecuteAsync(null);
            e.Handled = true;
        }
    }

    private void OnAddModalKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        if (e.Key == Key.Escape)
        {
            vm.CancelAddModalCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            _ = vm.ConfirmAddModalCommand.ExecuteAsync(null);
            e.Handled = true;
        }
    }

    private void OnPasswordPromptKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        if (e.Key == Key.Escape)
        {
            vm.CancelPasswordPromptCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            _ = vm.ConfirmPasswordPromptCommand.ExecuteAsync(null);
            e.Handled = true;
        }
    }

    private void OnMeshModalKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel vm)
        {
            vm.CloseMeshVpnModalCommand.Execute(null);
            e.Handled = true;
        }
    }
}
