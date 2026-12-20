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

    public static async Task<(bool IsAllowed, bool HasBlockingRule, string Summary)> CheckWindowsFirewallAsync()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return (true, false, "Firewall OK");

        try
        {
            const string checkScript = @"
$rules = Get-NetFirewallRule -Direction Inbound -Enabled True -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match 'nexusremote' }
$hasBlock = $false
$hasPortAllow = $false
foreach ($r in $rules) {
    if ($r.Action -eq 'Block') { $hasBlock = $true }
    if ($r.Action -eq 'Allow' -and ($r.DisplayName -match '52100' -or $r.DisplayName -match 'NexusRemote App')) { $hasPortAllow = $true }
}
Write-Output ""BLOCK=$hasBlock;ALLOW=$hasPortAllow""
";
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(checkScript));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return (true, false, "Unknown");

            using var cts = new CancellationTokenSource(4000);
            string output = await p.StandardOutput.ReadToEndAsync(cts.Token).ConfigureAwait(false);
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);

            bool hasBlock = output.Contains("BLOCK=True", StringComparison.OrdinalIgnoreCase);
            bool hasAllow = output.Contains("ALLOW=True", StringComparison.OrdinalIgnoreCase);

            if (hasBlock)
                return (false, true, "Windows Firewall has BLOCK rules for NexusRemote! Remote PCs (LAN & Tailscale) cannot connect until you click '🛡️ Firewall'.");
            if (!hasAllow)
                return (false, false, "TCP port 52100 is not yet allowed in Windows Firewall. Click '🛡️ Firewall' so remote PCs can connect.");

            return (true, false, "Windows Firewall allows TCP 52100 & UDP 52101 across all profiles (LAN & Mesh VPN).");
        }
        catch
        {
            return (true, false, "Firewall status unavailable");
        }
    }

    public static bool ConfigureWindowsFirewall()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        try
        {
            string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            string escapedExe = exePath.Replace("'", "''");

            // Remove EVERY blocking or stale rule matching *nexusremote* (case-insensitive) and add clean Allow rules on Profile Any
            string script = $@"
Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object {{ $_.DisplayName -match 'nexusremote' }} | Remove-NetFirewallRule -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName 'NexusRemote Agent (TCP 52100)' -Direction Inbound -LocalPort 52100 -Protocol TCP -Action Allow -Profile Any -EdgeTraversalPolicy Allow | Out-Null
New-NetFirewallRule -DisplayName 'NexusRemote Agent (UDP 52101)' -Direction Inbound -LocalPort 52101 -Protocol UDP -Action Allow -Profile Any | Out-Null
";
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                script += $"New-NetFirewallRule -DisplayName 'NexusRemote App' -Direction Inbound -Program '{escapedExe}' -Action Allow -Profile Any -EdgeTraversalPolicy Allow | Out-Null\n";
            }

            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            using var p = Process.Start(startInfo);
            p?.WaitForExit(10000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Installs NexusRemote as an elevated silent background agent inside the interactive user session (Session 1)
    /// via Windows Task Scheduler (so BOTH Remote Desktop capture + SendInput AND Remote Terminal work unattended!),
    /// and removes any legacy Session 0 sc.exe service that would block GDI screen capture.
    /// </summary>
    public static bool InstallWindowsService()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        try
        {
            string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exePath)) return false;
            string escapedExe = exePath.Replace("'", "''");

            string script = $@"
# 1. Remove any legacy Session 0 Windows Service (Session 0 blocks Remote Desktop screen capture!)
sc.exe stop NexusRemote 2>$null | Out-Null
sc.exe delete NexusRemote 2>$null | Out-Null

# 2. Configure Firewall (remove all blocking rules + allow TCP 52100 & UDP 52101)
Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object {{ $_.DisplayName -match 'nexusremote' }} | Remove-NetFirewallRule -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName 'NexusRemote Agent (TCP 52100)' -Direction Inbound -LocalPort 52100 -Protocol TCP -Action Allow -Profile Any -EdgeTraversalPolicy Allow | Out-Null
New-NetFirewallRule -DisplayName 'NexusRemote Agent (UDP 52101)' -Direction Inbound -LocalPort 52101 -Protocol UDP -Action Allow -Profile Any | Out-Null
New-NetFirewallRule -DisplayName 'NexusRemote App' -Direction Inbound -Program '{escapedExe}' -Action Allow -Profile Any -EdgeTraversalPolicy Allow | Out-Null

# 3. Register interactive User-Session background logon task (runs silently in Session 1 with FULL Desktop + Terminal support!)
$action = New-ScheduledTaskAction -Execute '{escapedExe}' -Argument '--background'
$trigger = New-ScheduledTaskTrigger -AtLogOn
$principal = New-ScheduledTaskPrincipal -GroupId 'BUILTIN\Users' -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 0)
Register-ScheduledTask -TaskName 'NexusRemote Unattended Agent' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
";

            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            using var p = Process.Start(startInfo);
            p?.WaitForExit(12000);
            return p?.ExitCode == 0;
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
            const string script = @"
sc.exe stop NexusRemote 2>$null | Out-Null
sc.exe delete NexusRemote 2>$null | Out-Null
Unregister-ScheduledTask -TaskName 'NexusRemote Unattended Agent' -Confirm:$false -ErrorAction SilentlyContinue
";
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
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

    public void Dispose()
    {
        Stop();
    }
}
