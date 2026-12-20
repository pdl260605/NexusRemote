using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NexusRemote.Core.Agent.Terminal;

public class ConPtyShell : IDisposable
{
    private IntPtr _hPC = IntPtr.Zero;
    private IntPtr _hPipeInRead = IntPtr.Zero;
    private IntPtr _hPipeInWrite = IntPtr.Zero;
    private IntPtr _hPipeOutRead = IntPtr.Zero;
    private IntPtr _hPipeOutWrite = IntPtr.Zero;

    private ConPtyInterop.PROCESS_INFORMATION _processInfo;
    private FileStream? _inWriter;
    private FileStream? _outReader;
    private bool _isDisposed;

    public Stream? InputWriter => _inWriter;
    public Stream? OutputReader => _outReader;
    public bool IsRunning => _processInfo.hProcess != IntPtr.Zero;

    public bool Start(string commandLine, int cols = 120, int rows = 30)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;

        var sa = new ConPtyInterop.SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<ConPtyInterop.SECURITY_ATTRIBUTES>(),
            bInheritHandle = 1,
            lpSecurityDescriptor = IntPtr.Zero
        };

        // Create input pipe (Client -> ConPTY)
        if (!ConPtyInterop.CreatePipe(out _hPipeInRead, out _hPipeInWrite, ref sa, 0)) return false;

        // Create output pipe (ConPTY -> Client)
        if (!ConPtyInterop.CreatePipe(out _hPipeOutRead, out _hPipeOutWrite, ref sa, 0))
        {
            CleanupPipes();
            return false;
        }

        var size = new ConPtyInterop.COORD { X = (short)Math.Max(20, cols), Y = (short)Math.Max(5, rows) };
        int hr = ConPtyInterop.CreatePseudoConsole(size, _hPipeInRead, _hPipeOutWrite, 0, out _hPC);
        if (hr != ConPtyInterop.S_OK || _hPC == IntPtr.Zero)
        {
            CleanupPipes();
            return false;
        }

        // Close the pseudoconsole's ends in our process immediately; ConPTY duplicates them.
        if (_hPipeInRead != IntPtr.Zero) { ConPtyInterop.CloseHandle(_hPipeInRead); _hPipeInRead = IntPtr.Zero; }
        if (_hPipeOutWrite != IntPtr.Zero) { ConPtyInterop.CloseHandle(_hPipeOutWrite); _hPipeOutWrite = IntPtr.Zero; }

        // Initialize attribute list
        var lpSize = IntPtr.Zero;
        ConPtyInterop.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref lpSize);

        var lpAttributeList = Marshal.AllocHGlobal(lpSize);
        if (!ConPtyInterop.InitializeProcThreadAttributeList(lpAttributeList, 1, 0, ref lpSize))
        {
            Marshal.FreeHGlobal(lpAttributeList);
            CleanupPipes();
            return false;
        }

        if (!ConPtyInterop.UpdateProcThreadAttribute(
            lpAttributeList,
            0,
            (IntPtr)ConPtyInterop.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
            _hPC,
            (IntPtr)IntPtr.Size,
            IntPtr.Zero,
            IntPtr.Zero))
        {
            ConPtyInterop.DeleteProcThreadAttributeList(lpAttributeList);
            Marshal.FreeHGlobal(lpAttributeList);
            CleanupPipes();
            return false;
        }

        var siex = new ConPtyInterop.STARTUPINFOEX();
        siex.StartupInfo.cb = Marshal.SizeOf<ConPtyInterop.STARTUPINFOEX>();
        siex.StartupInfo.dwFlags = 0x00000100; // STARTF_USESTDHANDLES (disconnects from parent console)
        siex.StartupInfo.hStdInput = IntPtr.Zero;
        siex.StartupInfo.hStdOutput = IntPtr.Zero;
        siex.StartupInfo.hStdError = IntPtr.Zero;
        siex.lpAttributeList = lpAttributeList;

        var saProc = new ConPtyInterop.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<ConPtyInterop.SECURITY_ATTRIBUTES>() };
        var saThread = new ConPtyInterop.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<ConPtyInterop.SECURITY_ATTRIBUTES>() };

        bool created = ConPtyInterop.CreateProcess(
            null,
            commandLine,
            ref saProc,
            ref saThread,
            false, // bInheritHandles
            ConPtyInterop.EXTENDED_STARTUPINFO_PRESENT,
            IntPtr.Zero,
            null,
            ref siex,
            out _processInfo);

        ConPtyInterop.DeleteProcThreadAttributeList(lpAttributeList);
        Marshal.FreeHGlobal(lpAttributeList);

        if (!created)
        {
            CleanupPipes();
            return false;
        }

        // SafeHandles for .NET FileStreams
        var safeIn = new SafeFileHandle(_hPipeInWrite, ownsHandle: false);
        _inWriter = new FileStream(safeIn, FileAccess.Write, 4096, isAsync: false);

        var safeOut = new SafeFileHandle(_hPipeOutRead, ownsHandle: false);
        _outReader = new FileStream(safeOut, FileAccess.Read, 4096, isAsync: false);

        return true;
    }

    public bool WriteInput(byte[] data)
    {
        if (_hPipeInWrite == IntPtr.Zero) return false;
        return ConPtyInterop.WriteFile(_hPipeInWrite, data, (uint)data.Length, out _, IntPtr.Zero);
    }

    public void Resize(int cols, int rows)
    {
        if (_hPC != IntPtr.Zero)
        {
            var size = new ConPtyInterop.COORD { X = (short)Math.Max(20, cols), Y = (short)Math.Max(5, rows) };
            ConPtyInterop.ResizePseudoConsole(_hPC, size);
        }
    }

    private void CleanupPipes()
    {
        if (_hPipeInRead != IntPtr.Zero) { ConPtyInterop.CloseHandle(_hPipeInRead); _hPipeInRead = IntPtr.Zero; }
        if (_hPipeInWrite != IntPtr.Zero) { ConPtyInterop.CloseHandle(_hPipeInWrite); _hPipeInWrite = IntPtr.Zero; }
        if (_hPipeOutRead != IntPtr.Zero) { ConPtyInterop.CloseHandle(_hPipeOutRead); _hPipeOutRead = IntPtr.Zero; }
        if (_hPipeOutWrite != IntPtr.Zero) { ConPtyInterop.CloseHandle(_hPipeOutWrite); _hPipeOutWrite = IntPtr.Zero; }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        try { _inWriter?.Dispose(); } catch { }
        try { _outReader?.Dispose(); } catch { }

        if (_hPC != IntPtr.Zero)
        {
            ConPtyInterop.ClosePseudoConsole(_hPC);
            _hPC = IntPtr.Zero;
        }

        CleanupPipes();

        if (_processInfo.hProcess != IntPtr.Zero)
        {
            try { ConPtyInterop.TerminateProcess(_processInfo.hProcess, 0); } catch { }
            ConPtyInterop.CloseHandle(_processInfo.hProcess);
            _processInfo.hProcess = IntPtr.Zero;
        }
        if (_processInfo.hThread != IntPtr.Zero)
        {
            ConPtyInterop.CloseHandle(_processInfo.hThread);
            _processInfo.hThread = IntPtr.Zero;
        }
    }
}
