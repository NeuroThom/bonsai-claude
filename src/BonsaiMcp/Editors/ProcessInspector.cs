using System.Runtime.InteropServices;
using System.Text;

namespace BonsaiMcp.Editors;

/// <summary>The start-up parameters of another process, read from its process environment block.</summary>
/// <param name="CurrentDirectory">The process's current directory, without a trailing separator (except for a drive root).</param>
/// <param name="CommandLine">The raw command line.</param>
/// <param name="Arguments">The command line split the way <c>CommandLineToArgvW</c> splits it; element 0 is the executable.</param>
public sealed record ProcessParameters(string CurrentDirectory, string CommandLine, IReadOnlyList<string> Arguments);

/// <summary>
/// Reads the current directory and command line of a 64-bit process through
/// <c>NtQueryInformationProcess</c> and the PEB's <c>RTL_USER_PROCESS_PARAMETERS</c>. The current
/// directory is the ground truth for the editor's workflow directory: the editor sets it when the
/// directory changes and relaunches itself, so it is always the directory of the open workflow.
/// </summary>
public static class ProcessInspector
{
    const uint ProcessQueryInformation = 0x0400;
    const uint ProcessVmRead = 0x0010;
    const int ProcessBasicInformationClass = 0;

    // 64-bit layouts. PEB.ProcessParameters, then RTL_USER_PROCESS_PARAMETERS.CurrentDirectory.DosPath
    // and .CommandLine, each a UNICODE_STRING { ushort Length; ushort MaximumLength; <pad>; void* Buffer }.
    const int PebProcessParametersOffset = 0x20;
    const int ParametersCurrentDirectoryOffset = 0x38;
    const int ParametersCommandLineOffset = 0x70;
    const int ParametersBlockSize = 0x80;
    const int UnicodeStringBufferOffset = 8;

    /// <summary>
    /// Reads the parameters of a process; null when the process is gone, is 32-bit, denies access,
    /// or this process is not itself 64-bit.
    /// </summary>
    public static ProcessParameters? TryRead(int pid)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            return null;
        }

        var handle = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (!IsWow64Process(handle, out var isWow64) || isWow64)
            {
                return null;
            }

            var info = default(ProcessBasicInformation);
            var status = NtQueryInformationProcess(handle, ProcessBasicInformationClass, ref info, Marshal.SizeOf<ProcessBasicInformation>(), out _);
            if (status != 0 || info.PebBaseAddress == IntPtr.Zero)
            {
                return null;
            }

            var pointerBytes = new byte[IntPtr.Size];
            if (!TryRead(handle, info.PebBaseAddress + PebProcessParametersOffset, pointerBytes))
            {
                return null;
            }

            var parameters = (IntPtr)BitConverter.ToInt64(pointerBytes, 0);
            if (parameters == IntPtr.Zero)
            {
                return null;
            }

            var block = new byte[ParametersBlockSize];
            if (!TryRead(handle, parameters, block))
            {
                return null;
            }

            var currentDirectory = ReadUnicodeString(handle, block, ParametersCurrentDirectoryOffset);
            var commandLine = ReadUnicodeString(handle, block, ParametersCommandLineOffset);
            if (currentDirectory == null || commandLine == null)
            {
                return null;
            }

            return new ProcessParameters(TrimDirectory(currentDirectory), commandLine, SplitCommandLine(commandLine));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Splits a command line into arguments with the same rules as the C runtime (<c>CommandLineToArgvW</c>).</summary>
    public static IReadOnlyList<string> SplitCommandLine(string commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return [];
        }

        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero)
        {
            return [];
        }

        try
        {
            var args = new string[count];
            for (var i = 0; i < count; i++)
            {
                args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "";
            }

            return args;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    static string? ReadUnicodeString(IntPtr handle, byte[] block, int offset)
    {
        var length = BitConverter.ToUInt16(block, offset);
        var buffer = (IntPtr)BitConverter.ToInt64(block, offset + UnicodeStringBufferOffset);
        if (length == 0 || buffer == IntPtr.Zero)
        {
            return "";
        }

        var bytes = new byte[length];
        return TryRead(handle, buffer, bytes) ? Encoding.Unicode.GetString(bytes) : null;
    }

    static bool TryRead(IntPtr handle, IntPtr address, byte[] buffer)
    {
        return ReadProcessMemory(handle, address, buffer, buffer.Length, out var read) && read == buffer.Length;
    }

    static string TrimDirectory(string directory)
    {
        var trimmed = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // Keep the separator on a bare drive root, so "C:\" stays a directory rather than a drive-relative path.
        return trimmed.Length == 2 && trimmed[1] == ':' ? directory : trimmed;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessBasicInformation
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2a;
        public IntPtr Reserved2b;
        public IntPtr UniqueProcessId;
        public IntPtr Reserved3;
    }

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr processHandle, int informationClass, ref ProcessBasicInformation information, int informationLength, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadProcessMemory(IntPtr processHandle, IntPtr baseAddress, byte[] buffer, int size, out int bytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool IsWow64Process(IntPtr processHandle, out bool isWow64);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CommandLineToArgvW(string commandLine, out int argumentCount);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);
}
