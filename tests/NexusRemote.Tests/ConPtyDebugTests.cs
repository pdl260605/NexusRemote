using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Agent.Terminal;
using Xunit;

namespace NexusRemote.Tests;

public class ConPtyDebugTests
{
    [Fact]
    public async Task ConPtyShell_Start_Debug()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        using var conPty = new ConPtyShell();
        bool ok = conPty.Start("cmd.exe /c echo ANTIGRAVITY_WORKS", 80, 24);
        int lastErr = Marshal.GetLastWin32Error();
        Assert.True(ok, $"ConPty.Start failed! Win32 Error: {lastErr}");

        var sb = new System.Text.StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        byte[] buf = new byte[1024];

        try
        {
            while (!cts.IsCancellationRequested)
            {
                int r = await conPty.OutputReader!.ReadAsync(buf, 0, buf.Length, cts.Token);
                if (r == 0) break;
                sb.Append(System.Text.Encoding.UTF8.GetString(buf, 0, r));
                if (sb.ToString().Contains("ANTIGRAVITY_WORKS")) break;
            }
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"OperationCanceledException! SB HAS ({sb.Length}): [{sb}]");
        }

        Assert.Contains("ANTIGRAVITY_WORKS", sb.ToString());
    }





    [Fact]
    public async Task TerminalSession_ConPty_Cmd_Input_Test()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        using var session = new TerminalSession();
        var sb = new System.Text.StringBuilder();
        var tcs = new TaskCompletionSource<bool>();

        session.OutputReceived += text =>
        {
            sb.Append(text);
            if (sb.ToString().Contains("HELLO_CONPTY"))
            {
                tcs.TrySetResult(true);
            }
        };

        session.Start("cmd", 80, 24);
        Assert.True(session.IsRunning);

        // Wait a short moment for cmd prompt
        await Task.Delay(300);

        // Send command
        await session.SendInputAsync("echo HELLO_CONPTY\r\n");

        // Wait for output
        var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        Assert.True(completedTask == tcs.Task, "Timeout waiting for HELLO_CONPTY! Output so far: " + sb.ToString());
    }

    [Fact]
    public async Task TerminalSession_ConPty_PowerShell_Input_Test()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        using var session = new TerminalSession();
        var sb = new System.Text.StringBuilder();
        var tcs = new TaskCompletionSource<bool>();

        session.OutputReceived += text =>
        {
            sb.Append(text);
            if (sb.ToString().Contains("PS_CONPTY_SUCCESS"))
            {
                tcs.TrySetResult(true);
            }
        };

        session.Start("powershell", 80, 24);
        Assert.True(session.IsRunning);

        // Wait a short moment for powershell prompt
        await Task.Delay(1000);

        // Send command
        await session.SendInputAsync("Write-Output PS_CONPTY_SUCCESS\r");

        // Wait for output
        var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        Assert.True(completedTask == tcs.Task, "Timeout waiting for PS_CONPTY_SUCCESS! Output so far: " + sb.ToString());
    }

    [Fact]
    public async Task TerminalSession_ConPty_WSL_Execution_Test()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        using var session = new TerminalSession();
        var sb = new System.Text.StringBuilder();
        var tcs = new TaskCompletionSource<bool>();

        session.OutputReceived += text =>
        {
            sb.Append(text);
            if (sb.ToString().Contains("WSL_IS_WORKING"))
            {
                tcs.TrySetResult(true);
            }
        };

        session.Start("powershell", 80, 24);
        Assert.True(session.IsRunning);

        await Task.Delay(1000);

        // Run wsl from powershell
        await session.SendInputAsync("wsl echo WSL_IS_WORKING\r");

        var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(8000));
        Assert.True(completedTask == tcs.Task, "Timeout waiting for WSL_IS_WORKING! Output so far: " + sb.ToString());
    }
}





