using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NexusRemote.Core.Agent.Terminal;

public class TerminalSession : IDisposable
{
    private Process? _process;
    private StreamWriter? _inputWriter;
    private ConPtyShell? _conPty;
    private CancellationTokenSource? _cts;
    private bool _isDisposed;

    public string SessionId { get; set; } = "default";
    public event Action<string>? OutputReceived;
    public event Action? Exited;

    public bool IsRunning => (_conPty != null && _conPty.IsRunning) || (_process != null && !_process.HasExited);

    public void Start(string preferredShell = "powershell", int cols = 120, int rows = 30)
    {
        _cts = new CancellationTokenSource();

        string shellCmd;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            if (preferredShell.Equals("cmd", StringComparison.OrdinalIgnoreCase))
                shellCmd = "cmd.exe /Q";
            else if (preferredShell.Equals("wsl", StringComparison.OrdinalIgnoreCase) || preferredShell.Equals("bash", StringComparison.OrdinalIgnoreCase))
                shellCmd = "wsl.exe";
            else
                shellCmd = "powershell.exe -NoLogo";

            // 1. Try Windows ConPTY first for full interactive pseudo console
            try
            {
                var conPty = new ConPtyShell();
                if (conPty.Start(shellCmd, cols, rows))
                {
                    _conPty = conPty;
                    _ = ReadConPtyOutputAsync(_conPty.OutputReader!, _cts.Token);
                    return;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TerminalSession.Start ConPty FAILED] {ex}");
            }
        }
        else
        {
            shellCmd = File.Exists("/bin/bash") ? "/bin/bash -i" : "/bin/sh -i";
        }

        // 2. Standard process pipes fallback
        StartProcessFallback(shellCmd);
    }

    private void StartProcessFallback(string shellCmd)
    {
        string[] parts = shellCmd.Split(' ', 2);
        string fileName = parts[0];
        string args = parts.Length > 1 ? parts[1] : string.Empty;

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = args,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.EnvironmentVariables["TERM"] = "xterm-256color";

        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _process.Exited += (s, e) => Exited?.Invoke();

        if (!_process.Start())
        {
            throw new InvalidOperationException("Failed to spawn shell process");
        }

        _inputWriter = _process.StandardInput;
        _ = ReadStreamAsync(_process.StandardOutput, _cts!.Token);
        _ = ReadStreamAsync(_process.StandardError, _cts.Token);
    }

    public async Task SendInputAsync(string input)
    {
        if (_isDisposed) return;

        if (_conPty != null && _conPty.IsRunning)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(input);
            _conPty.WriteInput(bytes);
            return;
        }

        if (_inputWriter != null && IsRunning)
        {
            try
            {
                await _inputWriter.WriteAsync(input).ConfigureAwait(false);
                await _inputWriter.FlushAsync().ConfigureAwait(false);
            }
            catch { }
        }
    }

    public void Resize(int cols, int rows)
    {
        _conPty?.Resize(cols, rows);
    }

    private async Task ReadConPtyOutputAsync(Stream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested && stream.CanRead)
            {
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                if (read == 0) break;

                string text = Encoding.UTF8.GetString(buffer, 0, read);
                OutputReceived?.Invoke(text);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ReadConPtyOutputAsync ERROR] {ex}");
        }
        finally
        {
            Exited?.Invoke();
        }
    }

    private async Task ReadStreamAsync(StreamReader reader, CancellationToken ct)
    {
        char[] buffer = new char[4096];
        try
        {
            while (!ct.IsCancellationRequested && IsRunning)
            {
                int read = await reader.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0) break;

                string text = new string(buffer, 0, read);
                OutputReceived?.Invoke(text);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _cts?.Cancel();

        try { _conPty?.Dispose(); } catch { }
        try
        {
            if (_process != null && !_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
            _process?.Dispose();
        }
        catch { }
        finally
        {
            _cts?.Dispose();
        }
    }
}
