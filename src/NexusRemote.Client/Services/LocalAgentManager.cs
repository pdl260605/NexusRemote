using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Agent.Config;
using NexusRemote.Core.Agent.Services;
using NexusRemote.Core.Network;
using NexusRemote.Core.Security;

namespace NexusRemote.Client.Services;

public class LocalAgentManager : IDisposable
{
    private static LocalAgentManager? _instance;
    public static LocalAgentManager Instance => _instance ??= new LocalAgentManager();

    private AgentConfig _config;
    private AgentService? _agentService;
    private CancellationTokenSource? _serviceCts;

    public AgentConfig Config => _config;
    public string DeviceId => _config.DeviceId;
    public string Password => _config.Password;
    public int Port => _config.ListenPort;
    public bool IsRunning => _agentService != null;
    public string LocalIpAddress => NetworkHelper.GetPrimaryLanIpAddress().ToString();
    public List<string> AllIpAddresses => NetworkHelper.GetAllLocalIpAddresses().Select(ip => ip.ToString()).ToList();

    public event Action? StateChanged;

    public LocalAgentManager()
    {
        _config = AgentConfig.LoadOrCreate();
    }

    public void Start()
    {
        if (IsRunning) return;

        _serviceCts = new CancellationTokenSource();
        _agentService = new AgentService(config: _config);

        Task.Run(async () =>
        {
            try
            {
                await _agentService.StartAsync(_serviceCts.Token).ConfigureAwait(false);
                StateChanged?.Invoke();
            }
            catch
            {
                Stop();
            }
        });

        StateChanged?.Invoke();
    }

    public void Stop()
    {
        if (!IsRunning) return;

        try
        {
            _serviceCts?.Cancel();
            _agentService?.Dispose();
        }
        catch { }
        finally
        {
            _agentService = null;
            _serviceCts?.Dispose();
            _serviceCts = null;
            StateChanged?.Invoke();
        }
    }

    public void RegeneratePassword()
    {
        _config.Password = CryptoService.GenerateRandomPassword(8);
        _config.Save();
        StateChanged?.Invoke();
    }

    public void UpdatePassword(string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword)) return;
        _config.Password = newPassword.Trim();
        _config.Save();
        StateChanged?.Invoke();
    }

    public static bool ConfigureWindowsFirewall()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        try
        {
            string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;

            // Remove any existing blocking rules for NexusRemote and add explicit inbound allow rules for TCP 52100 & UDP 52101
            string script =
                "Remove-NetFirewallRule -DisplayName 'nexusremote.exe' -ErrorAction SilentlyContinue; " +
                "Remove-NetFirewallRule -DisplayName 'nexusremote.agent.exe' -ErrorAction SilentlyContinue; " +
                "Remove-NetFirewallRule -DisplayName 'NexusRemote Agent (TCP 52100)' -ErrorAction SilentlyContinue; " +
                "Remove-NetFirewallRule -DisplayName 'NexusRemote Agent (UDP 52101)' -ErrorAction SilentlyContinue; " +
                "New-NetFirewallRule -DisplayName 'NexusRemote Agent (TCP 52100)' -Direction Inbound -LocalPort 52100 -Protocol TCP -Action Allow -Profile Any; " +
                "New-NetFirewallRule -DisplayName 'NexusRemote Agent (UDP 52101)' -Direction Inbound -LocalPort 52101 -Protocol UDP -Action Allow -Profile Any;";

            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                script += $" New-NetFirewallRule -DisplayName 'NexusRemote Application' -Direction Inbound -Program '{exePath}' -Action Allow -Profile Any;";
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            using var p = Process.Start(startInfo);
            p?.WaitForExit(8000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool InstallWindowsService()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        try
        {
            // Auto configure firewall during service installation
            ConfigureWindowsFirewall();

            string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exePath)) return false;

            // Use sc.exe create "NexusRemote" binPath= "\"C:\path\to\NexusRemote.exe\" --service" start= auto
            var startInfo = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"create \"NexusRemote\" binPath= \"\\\"{exePath}\\\" --service\" start= auto displayname= \"NexusRemote Unattended Agent\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            using var p = Process.Start(startInfo);
            p?.WaitForExit(5000);

            // Start service
            var startProc = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "start \"NexusRemote\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };
            using var p2 = Process.Start(startProc);
            p2?.WaitForExit(5000);

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool UninstallWindowsService()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        try
        {
            var stopInfo = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "stop \"NexusRemote\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };
            using var p1 = Process.Start(stopInfo);
            p1?.WaitForExit(5000);

            var deleteInfo = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "delete \"NexusRemote\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };
            using var p2 = Process.Start(deleteInfo);
            p2?.WaitForExit(5000);

            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
