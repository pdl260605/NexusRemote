using System;
using System.Linq;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusRemote.Client.Services;
using NexusRemote.Core.Agent.Services;

namespace NexusRemote.Client;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // 1. Check for command-line service / silent user-session background flags
        if (args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase) || a.Equals("-b", StringComparison.OrdinalIgnoreCase)))
        {
            RunSilentUserSessionAgent(args);
            return;
        }

        if (args.Any(a => a.Equals("--service", StringComparison.OrdinalIgnoreCase) || a.Equals("-s", StringComparison.OrdinalIgnoreCase)))
        {
            RunHeadlessService(args);
            return;
        }

        if (args.Any(a => a.Equals("--install-service", StringComparison.OrdinalIgnoreCase)))
        {
            bool ok = LocalAgentManager.InstallWindowsService();
            Console.WriteLine(ok ? "Service successfully installed." : "Failed to install service (ensure run as administrator).");
            return;
        }

        if (args.Any(a => a.Equals("--uninstall-service", StringComparison.OrdinalIgnoreCase)))
        {
            bool ok = LocalAgentManager.UninstallWindowsService();
            Console.WriteLine(ok ? "Service uninstalled." : "Failed to uninstall service.");
            return;
        }

        // 2. Default: Launch Avalonia Desktop GUI
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Runs the Agent silently with NO window inside the interactive user desktop session (Session 1).
    /// Unlike a Session 0 Windows Service, this supports FULL Remote Desktop capture + SendInput + ConPTY Terminal!
    /// </summary>
    private static void RunSilentUserSessionAgent(string[] args)
    {
        var builder = Host.CreateDefaultBuilder(args)
            .ConfigureServices((_, services) =>
            {
                services.AddHostedService<AgentService>();
            })
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.SetMinimumLevel(LogLevel.Warning);
            });

        var host = builder.Build();
        host.Run();
    }

    private static void RunHeadlessService(string[] args)
    {
        var builder = Host.CreateDefaultBuilder(args)
            .UseWindowsService()
            .UseSystemd()
            .ConfigureServices((hostContext, services) =>
            {
                services.AddHostedService<AgentService>();
            })
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddConsole();
                logging.SetMinimumLevel(LogLevel.Information);
            });

        var host = builder.Build();
        host.Run();
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
