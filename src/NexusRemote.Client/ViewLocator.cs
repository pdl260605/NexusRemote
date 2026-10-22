using System;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using NexusRemote.Client.ViewModels;
using NexusRemote.Client.Views;

namespace NexusRemote.Client;

public class ViewLocator : IDataTemplate
{
    public Control? Build(object? param)
    {
        if (param is null)
            return null;

        if (param is RemoteDesktopSessionViewModel)
            return new RemoteDesktopView();

        if (param is RemoteTerminalSessionViewModel)
            return new RemoteTerminalView();

        var name = param.GetType().FullName!.Replace("ViewModel", "View", StringComparison.Ordinal);
        var type = Type.GetType(name);

        if (type != null)
        {
            return (Control)Activator.CreateInstance(type)!;
        }

        return new TextBlock { Text = "Not Found: " + name };
    }

    public bool Match(object? data)
    {
        return data is ViewModelBase;
    }
}
