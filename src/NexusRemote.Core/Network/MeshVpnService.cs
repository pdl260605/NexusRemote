using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NexusRemote.Core.Network;

public class MeshPeerInfo
{
    public string HostName { get; set; } = string.Empty;
    public string DnsName { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public bool IsOnline { get; set; }
    public string Provider { get; set; } = "Tailscale";

    public string StatusBadge => IsOnline ? "ONLINE" : "OFFLINE";
    public string StatusColor => IsOnline ? "#10B981" : "#64748B";
    public string DisplayName => string.IsNullOrWhiteSpace(HostName) ? IpAddress : HostName;
}

public class MeshVpnStatus
{
    public bool IsTailscaleInstalled { get; set; }
    public bool IsTailscaleConnected { get; set; }
    public string TailscaleIp { get; set; } = string.Empty;
    public string TailscaleBackendState { get; set; } = "Not Installed";
    public string TailscaleAccount { get; set; } = string.Empty;

    public bool IsZeroTierInstalled { get; set; }
    public bool IsZeroTierConnected { get; set; }
    public string ZeroTierIp { get; set; } = string.Empty;
    public string ZeroTierNetworkId { get; set; } = string.Empty;

    public List<MeshPeerInfo> Peers { get; set; } = new();

    public bool IsAnyConnected => IsTailscaleConnected || IsZeroTierConnected;

    public string PrimaryProvider =>
        IsTailscaleConnected ? "Tailscale" :
        IsZeroTierConnected ? "ZeroTier" :
        string.Empty;

    public string PrimaryMeshIp =>
        IsTailscaleConnected ? TailscaleIp :
        IsZeroTierConnected ? ZeroTierIp :
        string.Empty;
}

public class MeshVpnService
{
    private const string TailscaleInstallerUrl = "https://pkgs.tailscale.com/stable/tailscale-setup-latest.exe";
    private const string ZeroTierInstallerUrl = "https://download.zerotier.com/dist/ZeroTier%20One.msi";

    public static string? FindTailscaleExecutable()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tailscale", "tailscale.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tailscale", "tailscale.exe")
            };

            foreach (var c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }
        }
        else
        {
            string[] unixCandidates = { "/usr/bin/tailscale", "/usr/local/bin/tailscale" };
            foreach (var c in unixCandidates)
            {
                if (File.Exists(c)) return c;
            }
        }

        return FindInPath(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "tailscale.exe" : "tailscale");
    }

    public static string? FindZeroTierCli()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ZeroTier", "One", "zerotier-cli.bat"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "ZeroTier", "One", "zerotier-cli.bat"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ZeroTier", "One", "zerotier-cli.bat")
            };

            foreach (var c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }
        }
        else
        {
            string[] unixCandidates = { "/usr/sbin/zerotier-cli", "/usr/bin/zerotier-cli", "/usr/local/bin/zerotier-cli" };
            foreach (var c in unixCandidates)
            {
                if (File.Exists(c)) return c;
            }
        }

        return FindInPath(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "zerotier-cli.bat" : "zerotier-cli");
    }

    private static string? FindInPath(string executableName)
    {
        try
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(pathEnv)) return null;

            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string full = Path.Combine(dir.Trim(), executableName);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
        }
        catch { }

        return null;
    }

    public async Task<MeshVpnStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var status = new MeshVpnStatus();

        // 1. Check active network adapters first (instant & never requires elevation)
        var meshAdapters = NetworkHelper.GetMeshVpnInterfaces();
        var tsAdapter = meshAdapters.FirstOrDefault(a => a.Provider == "Tailscale");
        var ztAdapter = meshAdapters.FirstOrDefault(a => a.Provider == "ZeroTier");

        if (tsAdapter != null)
        {
            status.IsTailscaleInstalled = true;
            status.IsTailscaleConnected = true;
            status.TailscaleIp = tsAdapter.IpAddress;
            status.TailscaleBackendState = "Running";
        }

        if (ztAdapter != null)
        {
            status.IsZeroTierInstalled = true;
            status.IsZeroTierConnected = true;
            status.ZeroTierIp = ztAdapter.IpAddress;
        }

        // 2. Query Tailscale CLI for exact state + peer list
        string? tsExe = FindTailscaleExecutable();
        if (!string.IsNullOrEmpty(tsExe))
        {
            status.IsTailscaleInstalled = true;
            var (exitCode, stdout, _) = await RunProcessCaptureAsync(tsExe, "status --json", 3500, ct).ConfigureAwait(false);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                ParseTailscaleStatusJson(stdout, status);
            }
            else if (!status.IsTailscaleConnected)
            {
                status.TailscaleBackendState = "Stopped / Needs Login";
            }
        }

        // 3. Check ZeroTier CLI presence
        string? ztCli = FindZeroTierCli();
        if (!string.IsNullOrEmpty(ztCli))
        {
            status.IsZeroTierInstalled = true;
        }

        return status;
    }

    /// <summary>
    /// Parses `tailscale status --json` output into MeshVpnStatus including self IP and all Tailnet peers.
    /// </summary>
    public static void ParseTailscaleStatusJson(string json, MeshVpnStatus status)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("BackendState", out var stateEl))
            {
                status.TailscaleBackendState = stateEl.GetString() ?? "Unknown";
                status.IsTailscaleConnected = status.TailscaleBackendState.Equals("Running", StringComparison.OrdinalIgnoreCase);
            }

            if (root.TryGetProperty("TailscaleIPs", out var ipsEl) && ipsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var ipEl in ipsEl.EnumerateArray())
                {
                    string? ip = ipEl.GetString();
                    if (!string.IsNullOrEmpty(ip) && !ip.Contains(':'))
                    {
                        status.TailscaleIp = ip;
                        break;
                    }
                }
            }
            else if (root.TryGetProperty("Self", out var selfEl) &&
                     selfEl.TryGetProperty("TailscaleIPs", out var selfIpsEl) &&
                     selfIpsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var ipEl in selfIpsEl.EnumerateArray())
                {
                    string? ip = ipEl.GetString();
                    if (!string.IsNullOrEmpty(ip) && !ip.Contains(':'))
                    {
                        status.TailscaleIp = ip;
                        break;
                    }
                }
            }

            if (root.TryGetProperty("CurrentTailnet", out var tailnetEl) &&
                tailnetEl.TryGetProperty("Name", out var tnNameEl))
            {
                status.TailscaleAccount = tnNameEl.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("Peer", out var peersEl) && peersEl.ValueKind == JsonValueKind.Object)
            {
                var peers = new List<MeshPeerInfo>();
                foreach (var prop in peersEl.EnumerateObject())
                {
                    var peerObj = prop.Value;
                    string ipv4 = string.Empty;
                    if (peerObj.TryGetProperty("TailscaleIPs", out var pIps) && pIps.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in pIps.EnumerateArray())
                        {
                            string? candidate = item.GetString();
                            if (!string.IsNullOrEmpty(candidate) && !candidate.Contains(':'))
                            {
                                ipv4 = candidate;
                                break;
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(ipv4)) continue;

                    string hostName = peerObj.TryGetProperty("HostName", out var hn) ? hn.GetString() ?? "" : "";
                    string dnsName = peerObj.TryGetProperty("DNSName", out var dn) ? (dn.GetString() ?? "").TrimEnd('.') : "";
                    string os = peerObj.TryGetProperty("OS", out var osEl) ? osEl.GetString() ?? "" : "";
                    bool online = peerObj.TryGetProperty("Online", out var onEl) && onEl.ValueKind == JsonValueKind.True;

                    peers.Add(new MeshPeerInfo
                    {
                        HostName = hostName,
                        DnsName = dnsName,
                        IpAddress = ipv4,
                        OperatingSystem = os,
                        IsOnline = online,
                        Provider = "Tailscale"
                    });
                }

                status.Peers = peers.OrderByDescending(p => p.IsOnline).ThenBy(p => p.DisplayName).ToList();
            }
        }
        catch
        {
            // Ignore malformed json
        }
    }

    public async Task<(bool Success, string Message)> InstallTailscaleAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return (false, "Automatic installer is currently supported on Windows. On Linux/macOS run: curl -fsSL https://tailscale.com/install.sh | sh");
        }

        // 1. Try winget first (fast, verified Microsoft Package Manager)
        string? winget = FindInPath("winget.exe");
        if (!string.IsNullOrEmpty(winget))
        {
            progress?.Report("Installing Tailscale via Windows Package Manager (winget)...");
            var (code, stdout, stderr) = await RunProcessCaptureAsync(
                winget,
                "install --id Tailscale.Tailscale -e --accept-package-agreements --accept-source-agreements --silent",
                180_000,
                ct).ConfigureAwait(false);

            if (code == 0 || FindTailscaleExecutable() != null)
            {
                return (true, "Tailscale installed successfully! Click 'Sign In / Connect' to get your Mesh VPN IP.");
            }
        }

        // 2. Fallback: download official signed Tailscale setup directly
        try
        {
            progress?.Report("Downloading official Tailscale installer...");
            string tempExe = Path.Combine(Path.GetTempPath(), "tailscale-setup-latest.exe");

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            using (var resp = await http.GetAsync(TailscaleInstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = new FileStream(tempExe, FileMode.Create, FileAccess.Write, FileShare.None);
                await resp.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
            }

            progress?.Report("Running Tailscale installer (please approve Administrator UAC prompt)...");
            var startInfo = new ProcessStartInfo
            {
                FileName = tempExe,
                Arguments = "/quiet",
                Verb = "runas",
                UseShellExecute = true
            };

            using var proc = Process.Start(startInfo);
            if (proc != null)
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            }

            if (FindTailscaleExecutable() != null)
            {
                return (true, "Tailscale installed successfully! Click 'Sign In / Connect' to activate Mesh VPN.");
            }

            return (false, "Tailscale installer finished, but executable was not detected yet. Try clicking Refresh.");
        }
        catch (Exception ex)
        {
            return (false, $"Tailscale installation failed: {ex.Message}");
        }
    }

    public async Task<(bool Success, string Message)> InstallZeroTierAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return (false, "Automatic installer is currently supported on Windows. On Linux run: curl -s https://install.zerotier.com | sudo bash");
        }

        string? winget = FindInPath("winget.exe");
        if (!string.IsNullOrEmpty(winget))
        {
            progress?.Report("Installing ZeroTier One via Windows Package Manager (winget)...");
            var (code, _, _) = await RunProcessCaptureAsync(
                winget,
                "install --id ZeroTier.ZeroTierOne -e --accept-package-agreements --accept-source-agreements --silent",
                180_000,
                ct).ConfigureAwait(false);

            if (code == 0 || FindZeroTierCli() != null)
            {
                return (true, "ZeroTier One installed successfully! Enter your 16-character Network ID and click Join.");
            }
        }

        try
        {
            progress?.Report("Downloading official ZeroTier One MSI installer...");
            string tempMsi = Path.Combine(Path.GetTempPath(), "ZeroTierOne.msi");

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            using (var resp = await http.GetAsync(ZeroTierInstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = new FileStream(tempMsi, FileMode.Create, FileAccess.Write, FileShare.None);
                await resp.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
            }

            progress?.Report("Running ZeroTier One installer (please approve UAC prompt)...");
            var startInfo = new ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = $"/i \"{tempMsi}\" /passive",
                Verb = "runas",
                UseShellExecute = true
            };

            using var proc = Process.Start(startInfo);
            if (proc != null)
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            }

            if (FindZeroTierCli() != null)
            {
                return (true, "ZeroTier One installed successfully! Enter your Network ID to join.");
            }

            return (false, "ZeroTier installer exited without detecting CLI. Try clicking Refresh.");
        }
        catch (Exception ex)
        {
            return (false, $"ZeroTier installation failed: {ex.Message}");
        }
    }

    public async Task<(bool Success, string Message)> ConnectTailscaleAsync(string? authKey = null, CancellationToken ct = default)
    {
        string? tsExe = FindTailscaleExecutable();
        if (string.IsNullOrEmpty(tsExe))
        {
            return (false, "Tailscale is not installed. Click 'Install Tailscale' first.");
        }

        // Only pass --unattended when an authKey is supplied; interactive login uses plain `up`
        string args = string.IsNullOrWhiteSpace(authKey)
            ? "up"
            : $"up --unattended --authkey={authKey.Trim()}";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = tsExe,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Failed to launch tailscale CLI.");

            string? loginUrl = null;
            var urlFoundTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var lines = new List<string>();

            async Task DrainAsync(StreamReader reader)
            {
                try
                {
                    while (true)
                    {
                        string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                        if (line == null) break;
                        lock (lines) lines.Add(line);
                        var match = Regex.Match(line, @"https://login\.tailscale\.com/\S+");
                        if (match.Success)
                        {
                            loginUrl = match.Value;
                            urlFoundTcs.TrySetResult(loginUrl);
                        }
                    }
                }
                catch { }
            }

            var outTask = DrainAsync(proc.StandardOutput);
            var errTask = DrainAsync(proc.StandardError);
            var exitTask = proc.WaitForExitAsync(ct);

            var winner = await Task.WhenAny(urlFoundTcs.Task, exitTask, Task.Delay(6000, ct)).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(loginUrl))
            {
                OpenUrlInBrowser(loginUrl);
                return (true, "Opened Tailscale sign-in page in your browser. Complete sign-in, then click Refresh.");
            }

            if (winner == exitTask)
            {
                await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
                if (proc.ExitCode == 0)
                {
                    return (true, "Tailscale connected! Your Mesh VPN IP is ready.");
                }

                string err;
                lock (lines) err = string.Join(" ", lines).Trim();

                if (err.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
                    err.Contains("admin", StringComparison.OrdinalIgnoreCase) ||
                    err.Contains("operator", StringComparison.OrdinalIgnoreCase))
                {
                    var elevated = new ProcessStartInfo
                    {
                        FileName = tsExe,
                        Arguments = args,
                        Verb = "runas",
                        UseShellExecute = true
                    };
                    Process.Start(elevated);
                    return (true, "Launched Tailscale connection with Administrator privileges. Click Refresh once signed in.");
                }

                return (false, string.IsNullOrEmpty(err) ? "Tailscale connect failed." : err);
            }

            // Still waiting: open Tailscale tray GUI as well
            string guiExe = Path.Combine(Path.GetDirectoryName(tsExe) ?? "", "tailscale-ipn.exe");
            if (File.Exists(guiExe))
            {
                try { Process.Start(new ProcessStartInfo { FileName = guiExe, UseShellExecute = true }); } catch { }
            }
            return (true, "Tailscale sign-in started. Finish logging in via browser or Tailscale tray icon, then click Refresh.");
        }
        catch (Exception ex)
        {
            return (false, $"Error connecting Tailscale: {ex.Message}");
        }
    }

    /// <summary>
    /// Diagnoses end-to-end connectivity to a remote Mesh VPN peer (Tailscale ping + TCP port check).
    /// </summary>
    public async Task<(bool Reachable, string Diagnosis)> DiagnosePeerConnectionAsync(string targetHost, int port = 52100, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(targetHost))
            return (false, "Enter a target Tailscale/ZeroTier IP (e.g. 100.x.y.z) first.");

        string host = targetHost.Trim();
        bool tsPingOk = false;
        string tsPingDetail = string.Empty;

        // 1. Run `tailscale ping` if Tailscale is installed
        string? tsExe = FindTailscaleExecutable();
        if (!string.IsNullOrEmpty(tsExe))
        {
            var (code, stdout, stderr) = await RunProcessCaptureAsync(tsExe, $"ping --c 1 --timeout 4s {host}", 5500, ct).ConfigureAwait(false);
            string combined = (stdout + "\n" + stderr).Trim();
            if (code == 0 && combined.Contains("pong", StringComparison.OrdinalIgnoreCase))
            {
                tsPingOk = true;
                tsPingDetail = combined.Split('\n').FirstOrDefault(l => l.Contains("pong", StringComparison.OrdinalIgnoreCase))?.Trim() ?? "pong received";
            }
            else if (!string.IsNullOrWhiteSpace(combined))
            {
                tsPingDetail = combined.Split('\n').FirstOrDefault()?.Trim() ?? combined;
            }
        }

        // 2. Test TCP port 52100 reachability
        var sw = Stopwatch.StartNew();
        bool tcpOk = false;
        string tcpErr = string.Empty;
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();
            tcpOk = true;
        }
        catch (OperationCanceledException)
        {
            tcpErr = "TCP timeout (port blocked by Firewall or peer unreachable)";
        }
        catch (Exception ex)
        {
            tcpErr = ex.Message;
        }

        if (tcpOk)
        {
            string via = tsPingOk ? $" ({tsPingDetail})" : string.Empty;
            return (true, $"✅ Connected! {host}:{port} is reachable in {sw.ElapsedMilliseconds}ms{via}. Ready for Remote Desktop & Terminal!");
        }

        if (tsPingOk)
        {
            return (false,
                $"⚠️ Tailscale tunnel WORKS ({tsPingDetail}), BUT TCP port {port} is BLOCKED!\n" +
                $"Fix on the REMOTE PC ({host}):\n" +
                $"1) Click '🛡️ Firewall' in NexusRemote (or run allow-firewall.bat as Administrator).\n" +
                $"2) Make sure NexusRemote is running (Agent ONLINE).");
        }

        if (!string.IsNullOrEmpty(tsExe))
        {
            return (false,
                $"❌ Tailscale cannot reach {host} ({tsPingDetail}).\n" +
                $"Check:\n" +
                $"1) BOTH PCs must sign into the SAME Tailscale account (or share the device in Tailscale Admin Console).\n" +
                $"2) Verify the remote PC is Online in Tailscale and its 100.x.y.z IP is correct.");
        }

        return (false, $"❌ Cannot connect to {host}:{port}: {tcpErr}");
    }

    public async Task<(bool Success, string Message)> DisconnectTailscaleAsync(CancellationToken ct = default)
    {
        string? tsExe = FindTailscaleExecutable();
        if (string.IsNullOrEmpty(tsExe)) return (false, "Tailscale is not installed.");

        var (code, _, stderr) = await RunProcessCaptureAsync(tsExe, "down", 8000, ct).ConfigureAwait(false);
        return code == 0
            ? (true, "Tailscale disconnected.")
            : (false, string.IsNullOrWhiteSpace(stderr) ? "Could not disconnect Tailscale." : stderr.Trim());
    }

    public async Task<(bool Success, string Message)> JoinZeroTierNetworkAsync(string networkId, CancellationToken ct = default)
    {
        string cleanId = (networkId ?? string.Empty).Trim();
        if (!Regex.IsMatch(cleanId, @"^[0-9a-fA-F]{16}$"))
        {
            return (false, "Invalid ZeroTier Network ID. Must be a 16-character hexadecimal ID (e.g. 8056c2e21c000001).");
        }

        string? ztCli = FindZeroTierCli();
        if (string.IsNullOrEmpty(ztCli))
        {
            return (false, "ZeroTier One is not installed. Click 'Install ZeroTier' first.");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{ztCli}\" join {cleanId}\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true
            };
            using var p = Process.Start(startInfo);
            if (p != null) await p.WaitForExitAsync(ct).ConfigureAwait(false);

            return (true, $"Joined ZeroTier network {cleanId}. Authorize this device in ZeroTier Central, then click Refresh.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to join ZeroTier network: {ex.Message}");
        }
    }

    private static void OpenUrlInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch { }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessCaptureAsync(
        string fileName,
        string arguments,
        int timeoutMs,
        CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return (-1, string.Empty, "Failed to start process");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(cts.Token);

            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            string stdout = await outTask.ConfigureAwait(false);
            string stderr = await errTask.ConfigureAwait(false);

            return (proc.ExitCode, stdout, stderr);
        }
        catch
        {
            return (-1, string.Empty, string.Empty);
        }
    }
}
