using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Bonsai.ClaudeCode.Terminal
{
    /// <summary>
    /// Represents a child process attached to a Windows pseudoconsole (ConPTY), with the
    /// console input and output exposed as UTF-8 byte streams carrying VT sequences.
    /// </summary>
    /// <remarks>
    /// Pseudoconsoles are available from Windows 10 version 1809. The pipes are serviced on
    /// background threads and every event is raised on one of those threads; nothing is
    /// marshaled to a user interface thread. The child process is assigned to a job object
    /// which terminates the whole process tree when the session is disposed.
    /// </remarks>
    public sealed class ConPtySession : IDisposable
    {
        const int DefaultColumns = 80;
        const int DefaultRows = 24;
        const int ReadBufferSize = 16384;
        const int ExitDrainTimeout = 2000;

        readonly object syncRoot = new object();
        readonly BlockingCollection<byte[]> inputQueue = new BlockingCollection<byte[]>();
        SafePseudoConsoleHandle pseudoConsole;
        SafeJobHandle job;
        SafeProcessHandle process;
        Thread readerThread;
        int columns = DefaultColumns;
        int rows = DefaultRows;
        int processId;
        int exitCode;
        volatile bool hasExited;
        volatile bool disposed;

        /// <summary>
        /// Occurs when the pseudoconsole writes output. The event is raised on a background thread.
        /// </summary>
        public event EventHandler<TerminalOutputEventArgs> OutputReceived;

        /// <summary>
        /// Occurs when the child process exits, after the remaining output has been drained.
        /// The event is raised on a background thread and is not raised after the session
        /// has been disposed.
        /// </summary>
        public event EventHandler Exited;

        /// <summary>
        /// Gets the number of columns of the pseudoconsole.
        /// </summary>
        public int Columns
        {
            get { return columns; }
        }

        /// <summary>
        /// Gets the number of rows of the pseudoconsole.
        /// </summary>
        public int Rows
        {
            get { return rows; }
        }

        /// <summary>
        /// Gets the identifier of the child process, or zero if the session has not started.
        /// </summary>
        public int ProcessId
        {
            get { return processId; }
        }

        /// <summary>
        /// Gets a value indicating whether the child process has exited.
        /// </summary>
        public bool HasExited
        {
            get { return hasExited; }
        }

        /// <summary>
        /// Gets the exit code of the child process. The value is only meaningful once
        /// <see cref="HasExited"/> is <see langword="true"/>.
        /// </summary>
        public int ExitCode
        {
            get { return exitCode; }
        }

        /// <summary>
        /// Starts the specified application attached to a new pseudoconsole, inheriting the
        /// environment of the current process.
        /// </summary>
        /// <param name="application">
        /// The application to run. A name without a path is resolved by the CreateProcess search
        /// order, which includes the PATH environment variable.
        /// </param>
        /// <param name="arguments">The command line arguments, already quoted as required.</param>
        /// <param name="workingDirectory">
        /// The working directory of the child process, or <see langword="null"/> to use the
        /// current directory.
        /// </param>
        public void Start(string application, string arguments, string workingDirectory)
        {
            Start(application, arguments, workingDirectory, null);
        }

        /// <summary>
        /// Starts the specified application attached to a new pseudoconsole, with the specified
        /// environment variables merged over the environment of the current process.
        /// </summary>
        /// <param name="application">
        /// The application to run. A name without a path is resolved by the CreateProcess search
        /// order, which includes the PATH environment variable.
        /// </param>
        /// <param name="arguments">The command line arguments, already quoted as required.</param>
        /// <param name="workingDirectory">
        /// The working directory of the child process, or <see langword="null"/> to use the
        /// current directory.
        /// </param>
        /// <param name="environment">
        /// The environment variables to add or replace in the child process; a <see langword="null"/>
        /// value removes the variable. If <see langword="null"/>, the environment is inherited unchanged.
        /// </param>
        public void Start(string application, string arguments, string workingDirectory, IDictionary<string, string> environment)
        {
            if (string.IsNullOrEmpty(application))
            {
                throw new ArgumentException("An application must be specified.", nameof(application));
            }

            lock (syncRoot)
            {
                if (disposed) throw new ObjectDisposedException(nameof(ConPtySession));
                if (process != null) throw new InvalidOperationException("The session has already been started.");
            }

            SafeFileHandle inputRead = null;
            SafeFileHandle inputWrite = null;
            SafeFileHandle outputRead = null;
            SafeFileHandle outputWrite = null;
            var attributeList = IntPtr.Zero;
            var environmentBlock = IntPtr.Zero;
            var started = false;
            try
            {
                if (!NativeMethods.CreatePipe(out inputRead, out inputWrite, IntPtr.Zero, 0) ||
                    !NativeMethods.CreatePipe(out outputRead, out outputWrite, IntPtr.Zero, 0))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create the pseudoconsole pipes.");
                }

                SafePseudoConsoleHandle console;
                var result = NativeMethods.CreatePseudoConsole(CreateCoord(columns, rows), inputRead, outputWrite, 0, out console);
                if (result != NativeMethods.S_OK)
                {
                    throw new Win32Exception(result, "Failed to create the pseudoconsole. Windows 10 version 1809 or later is required.");
                }

                lock (syncRoot)
                {
                    pseudoConsole = console;
                }

                // The pseudoconsole holds its own duplicates of the far ends of the pipes.
                inputRead.Dispose();
                outputWrite.Dispose();

                attributeList = CreateAttributeList(console);
                environmentBlock = CreateEnvironmentBlock(environment);
                var startupInfo = new NativeMethods.STARTUPINFOEX();
                startupInfo.StartupInfo.cb = Marshal.SizeOf(typeof(NativeMethods.STARTUPINFOEX));
                startupInfo.lpAttributeList = attributeList;

                // Null standard handles stop the child from inheriting redirected handles of
                // the host process instead of attaching to the pseudoconsole.
                startupInfo.StartupInfo.dwFlags = NativeMethods.STARTF_USESTDHANDLES;

                var creationFlags = NativeMethods.EXTENDED_STARTUPINFO_PRESENT | NativeMethods.CREATE_SUSPENDED;
                if (environmentBlock != IntPtr.Zero) creationFlags |= NativeMethods.CREATE_UNICODE_ENVIRONMENT;
                NativeMethods.PROCESS_INFORMATION processInfo;
                if (!NativeMethods.CreateProcess(
                    null,
                    BuildCommandLine(application, arguments),
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    creationFlags,
                    environmentBlock,
                    string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
                    ref startupInfo,
                    out processInfo))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to start '" + application + "'.");
                }

                var processHandle = new SafeProcessHandle(processInfo.hProcess, true);
                try
                {
                    var killOnCloseJob = CreateKillOnCloseJob();
                    lock (syncRoot)
                    {
                        job = killOnCloseJob;
                    }

                    if (!NativeMethods.AssignProcessToJobObject(killOnCloseJob, processInfo.hProcess))
                    {
                        var error = Marshal.GetLastWin32Error();
                        NativeMethods.TerminateJobObject(killOnCloseJob, 1);
                        NativeMethods.TerminateProcess(processInfo.hProcess, 1);
                        processHandle.Dispose();
                        throw new Win32Exception(error, "Failed to assign the child process to a job object.");
                    }

                    NativeMethods.ResumeThread(processInfo.hThread);
                }
                finally
                {
                    NativeMethods.CloseHandle(processInfo.hThread);
                }

                processId = processInfo.dwProcessId;
                lock (syncRoot)
                {
                    process = processHandle;
                }

                var outputStream = new FileStream(outputRead, FileAccess.Read, 1);
                var inputStream = new FileStream(inputWrite, FileAccess.Write, 1);
                readerThread = StartThread(ReadOutput, outputStream, "ConPTY output reader");
                StartThread(WriteInput, inputStream, "ConPTY input writer");
                StartThread(WaitForExit, processHandle, "ConPTY exit watcher");
                started = true;
            }
            finally
            {
                if (attributeList != IntPtr.Zero)
                {
                    NativeMethods.DeleteProcThreadAttributeList(attributeList);
                    Marshal.FreeHGlobal(attributeList);
                }

                if (environmentBlock != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(environmentBlock);
                }

                inputRead?.Dispose();
                outputWrite?.Dispose();
                if (!started)
                {
                    inputWrite?.Dispose();
                    outputRead?.Dispose();
                    lock (syncRoot)
                    {
                        pseudoConsole?.Dispose();
                        pseudoConsole = null;
                        job?.Dispose();
                        job = null;
                    }
                }
            }
        }

        /// <summary>
        /// Sends the specified text to the pseudoconsole input, encoded as UTF-8.
        /// </summary>
        /// <param name="text">The text to send, including any VT input sequences.</param>
        public void Write(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Write(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>
        /// Sends the specified raw bytes to the pseudoconsole input.
        /// </summary>
        /// <param name="data">The bytes to send.</param>
        public void Write(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length == 0) return;
            lock (syncRoot)
            {
                if (disposed) throw new ObjectDisposedException(nameof(ConPtySession));
                if (process == null) throw new InvalidOperationException("The session has not been started.");
                if (!inputQueue.IsAddingCompleted)
                {
                    inputQueue.Add(data);
                }
            }
        }

        /// <summary>
        /// Resizes the pseudoconsole. Before the session starts, sets the initial size.
        /// </summary>
        /// <param name="columns">The number of columns.</param>
        /// <param name="rows">The number of rows.</param>
        public void Resize(int columns, int rows)
        {
            if (columns < 1 || columns > short.MaxValue) throw new ArgumentOutOfRangeException(nameof(columns));
            if (rows < 1 || rows > short.MaxValue) throw new ArgumentOutOfRangeException(nameof(rows));
            lock (syncRoot)
            {
                if (columns == this.columns && rows == this.rows) return;
                this.columns = columns;
                this.rows = rows;
                if (pseudoConsole != null && !pseudoConsole.IsClosed)
                {
                    NativeMethods.ResizePseudoConsole(pseudoConsole, CreateCoord(columns, rows));
                }
            }
        }

        /// <summary>
        /// Terminates the child process and all of its descendants, and closes the pseudoconsole.
        /// </summary>
        public void Dispose()
        {
            lock (syncRoot)
            {
                if (disposed) return;
                disposed = true;
                inputQueue.CompleteAdding();
                if (job != null)
                {
                    NativeMethods.TerminateJobObject(job, 1);
                    job.Dispose();
                }

                // Closing the pseudoconsole terminates conhost, which ends the output stream.
                // The reader thread keeps draining meanwhile, so this cannot deadlock.
                pseudoConsole?.Dispose();
                if (process == null)
                {
                    inputQueue.Dispose();
                }
            }
        }

        void ReadOutput(object state)
        {
            var buffer = new byte[ReadBufferSize];
            using (var stream = (FileStream)state)
            {
                while (true)
                {
                    int count;
                    try
                    {
                        count = stream.Read(buffer, 0, buffer.Length);
                    }
                    catch (IOException)
                    {
                        break;
                    }

                    if (count <= 0) break;
                    var chunk = new byte[count];
                    Buffer.BlockCopy(buffer, 0, chunk, 0, count);
                    OutputReceived?.Invoke(this, new TerminalOutputEventArgs(chunk));
                }
            }
        }

        void WriteInput(object state)
        {
            using (var stream = (FileStream)state)
            {
                try
                {
                    foreach (var data in inputQueue.GetConsumingEnumerable())
                    {
                        stream.Write(data, 0, data.Length);
                        stream.Flush();
                    }
                }
                catch (IOException)
                {
                    // The pseudoconsole has closed its end of the input pipe.
                }
            }
        }

        void WaitForExit(object state)
        {
            using (var processHandle = (SafeProcessHandle)state)
            {
                NativeMethods.WaitForSingleObject(processHandle, NativeMethods.INFINITE);
                int code;
                if (NativeMethods.GetExitCodeProcess(processHandle, out code))
                {
                    exitCode = code;
                }
            }

            hasExited = true;
            lock (syncRoot)
            {
                // Remaining descendants are detached from the closed console; the job still
                // owns them and terminates them on dispose.
                pseudoConsole?.Dispose();
            }

            readerThread.Join(ExitDrainTimeout);
            if (!disposed)
            {
                Exited?.Invoke(this, EventArgs.Empty);
            }
        }

        static Thread StartThread(ParameterizedThreadStart start, object state, string name)
        {
            var thread = new Thread(start);
            thread.IsBackground = true;
            thread.Name = name;
            thread.Start(state);
            return thread;
        }

        static NativeMethods.COORD CreateCoord(int columns, int rows)
        {
            var size = new NativeMethods.COORD();
            size.X = (short)columns;
            size.Y = (short)rows;
            return size;
        }

        static IntPtr CreateAttributeList(SafePseudoConsoleHandle console)
        {
            var size = IntPtr.Zero;
            NativeMethods.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            var attributeList = Marshal.AllocHGlobal(size);
            if (!NativeMethods.InitializeProcThreadAttributeList(attributeList, 1, 0, ref size))
            {
                var error = Marshal.GetLastWin32Error();
                Marshal.FreeHGlobal(attributeList);
                throw new Win32Exception(error, "Failed to initialize the process attribute list.");
            }

            // The pseudoconsole attribute takes the handle value itself, not a pointer to it.
            if (!NativeMethods.UpdateProcThreadAttribute(
                attributeList,
                0,
                NativeMethods.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
                console.DangerousGetHandle(),
                (IntPtr)IntPtr.Size,
                IntPtr.Zero,
                IntPtr.Zero))
            {
                var error = Marshal.GetLastWin32Error();
                NativeMethods.DeleteProcThreadAttributeList(attributeList);
                Marshal.FreeHGlobal(attributeList);
                throw new Win32Exception(error, "Failed to set the pseudoconsole process attribute.");
            }

            return attributeList;
        }

        static SafeJobHandle CreateKillOnCloseJob()
        {
            var jobHandle = NativeMethods.CreateJobObject(IntPtr.Zero, null);
            if (jobHandle.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create a job object.");
            }

            var limits = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            limits.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (!NativeMethods.SetInformationJobObject(
                jobHandle,
                NativeMethods.JobObjectExtendedLimitInformation,
                ref limits,
                Marshal.SizeOf(typeof(NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION))))
            {
                var error = Marshal.GetLastWin32Error();
                jobHandle.Dispose();
                throw new Win32Exception(error, "Failed to configure the job object.");
            }

            return jobHandle;
        }

        static StringBuilder BuildCommandLine(string application, string arguments)
        {
            var commandLine = new StringBuilder();
            if (application.IndexOf(' ') >= 0 && !application.StartsWith("\"", StringComparison.Ordinal))
            {
                commandLine.Append('"').Append(application).Append('"');
            }
            else commandLine.Append(application);

            if (!string.IsNullOrEmpty(arguments))
            {
                commandLine.Append(' ').Append(arguments);
            }

            return commandLine;
        }

        static IntPtr CreateEnvironmentBlock(IDictionary<string, string> overrides)
        {
            if (overrides == null || overrides.Count == 0) return IntPtr.Zero;
            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                variables[(string)entry.Key] = (string)entry.Value;
            }

            foreach (var entry in overrides)
            {
                if (entry.Value == null) variables.Remove(entry.Key);
                else variables[entry.Key] = entry.Value;
            }

            var block = new StringBuilder();
            foreach (var entry in variables.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
            {
                block.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
            }

            // The block ends with an empty string; the marshaler appends the final terminator.
            block.Append('\0');
            return Marshal.StringToHGlobalUni(block.ToString());
        }
    }
}
