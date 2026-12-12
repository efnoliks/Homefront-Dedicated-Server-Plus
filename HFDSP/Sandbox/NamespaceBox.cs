using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Hfdsp.Sandbox
{
    internal sealed class NamespaceBox : IDisposable
    {
        private readonly KernelHandle job;
        private readonly string prefix = "HFDSP-" + Guid.NewGuid().ToString("N");

        internal NamespaceBox()
        {
            job = CreateJobObject(IntPtr.Zero, null);
            if (job.IsInvalid)
                throw Error("CreateJobObject");

            var limits = new JobLimits();
            limits.Basic.Flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(JobLimits))))
            {
                var error = Error("SetInformationJobObject");
                job.Dispose();
                throw error;
            }
        }

        internal BoxProcess Start(string executable, params string[] arguments)
        {
            return Start(executable, null, false, arguments);
        }

        internal BoxProcess Start(string executable, IDictionary<string, string> variables, bool hidden, params string[] arguments)
        {
            if (job.IsClosed)
                throw new ObjectDisposedException("NamespaceBox");

            executable = Path.GetFullPath(executable);
            string workingDirectory = ShortPath(Path.GetDirectoryName(executable));
            executable = Path.Combine(workingDirectory, Path.GetFileName(executable));
            var command = new StringBuilder();
            AppendArgument(command, executable);
            foreach (string argument in arguments)
            {
                command.Append(' ');
                AppendArgument(command, argument);
            }

            UIntPtr size = UIntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            if (size == UIntPtr.Zero)
                throw Error("InitializeProcThreadAttributeList");

            IntPtr attributes = Marshal.AllocHGlobal(checked((int)size.ToUInt64()));
            bool initialized = false;
            IntPtr data = IntPtr.Zero;
            IntPtr environment = IntPtr.Zero;
            try
            {
                if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size))
                    throw Error("InitializeProcThreadAttributeList");
                initialized = true;

                var info = new ObjectIsolation { Enabled = 1, Prefix = prefix };
                int dataSize = Marshal.SizeOf(typeof(ObjectIsolation));
                data = Marshal.AllocHGlobal(dataSize);
                Marshal.StructureToPtr(info, data, false);
                // PROC_THREAD_ATTRIBUTE_BNO_ISOLATION is a Win32 input attribute (19).
                if (!UpdateProcThreadAttribute(attributes, 0, new UIntPtr(0x00020013), data,
                        new UIntPtr((uint)dataSize), IntPtr.Zero, IntPtr.Zero))
                    throw Error("UpdateProcThreadAttribute(BNO isolation)");

                var startup = new StartupInfoEx();
                startup.Info.Size = Marshal.SizeOf(typeof(StartupInfoEx));
                if (hidden) startup.Info.Flags = 1; // STARTF_USESHOWWINDOW, SW_HIDE
                startup.Attributes = attributes;
                ProcessInfo process;
                uint creationFlags = 0x00000004 | 0x00080000 | 0x00000400;
                if (hidden) creationFlags |= 0x08000000; // CREATE_NO_WINDOW
                if (variables != null) environment = CreateEnvironment(variables);
                if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, false, creationFlags,
                        environment, workingDirectory, ref startup, out process))
                    throw Error("CreateProcess(BNO isolation)");

                using (var thread = new KernelHandle(process.Thread))
                {
                    var handle = new KernelHandle(process.Process);
                    try
                    {
                        if (!AssignProcessToJobObject(job, handle))
                            throw Error("AssignProcessToJobObject");
                        if (ResumeThread(thread) == uint.MaxValue)
                            throw Error("ResumeThread");
                        return new BoxProcess(handle, process.ProcessId);
                    }
                    catch
                    {
                        TerminateProcess(handle, 1);
                        handle.Dispose();
                        throw;
                    }
                }
            }
            finally
            {
                if (initialized)
                    DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
                Marshal.FreeHGlobal(data);
                Marshal.FreeHGlobal(environment);
            }
        }

        internal static string ShortPath(string path)
        {
            var buffer = new StringBuilder(path.Length + 1);
            uint length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
            return length > 0 && length < path.Length ? buffer.ToString() : path;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetShortPathName(string path, StringBuilder shortPath, uint capacity);

        public void Dispose()
        {
            job.Dispose();
        }

        private static IntPtr CreateEnvironment(IDictionary<string, string> variables)
        {
            var inherited = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
                inherited[(string)item.Key] = (string)item.Value;
            foreach (var item in variables) inherited[item.Key] = item.Value;
            var block = new StringBuilder();
            foreach (var item in inherited) block.Append(item.Key).Append('=').Append(item.Value).Append('\0');
            return Marshal.StringToHGlobalUni(block.ToString());
        }

        private static void AppendArgument(StringBuilder command, string argument)
        {
            if (argument.Length != 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            {
                command.Append(argument);
                return;
            }

            command.Append('"');
            int backslashes = 0;
            foreach (char character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }
                command.Append('\\', character == '"' ? 2 * backslashes + 1 : backslashes);
                command.Append(character);
                backslashes = 0;
            }
            command.Append('\\', 2 * backslashes);
            command.Append('"');
        }

        private static Win32Exception Error(string operation)
        {
            int code = Marshal.GetLastWin32Error();
            return new Win32Exception(code, operation + " failed (" + code + "): " + new Win32Exception(code).Message);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ObjectIsolation
        {
            public int Enabled;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 136)]
            public string Prefix;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public uint X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
            public ushort ShowWindow, ReservedSize;
            public IntPtr ReservedData, StdInput, StdOutput, StdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfoEx
        {
            public StartupInfo Info;
            public IntPtr Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process, Thread;
            public uint ProcessId, ThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicJobLimits
        {
            public long ProcessUserTime, JobUserTime;
            public uint Flags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobLimits
        {
            public BasicJobLimits Basic;
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
        }

        internal sealed class KernelHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public KernelHandle() : base(true) { }
            internal KernelHandle(IntPtr value) : this() { SetHandle(value); }
            protected override bool ReleaseHandle() { return CloseHandle(handle); }
        }

        internal sealed class BoxProcess : IDisposable
        {
            private readonly KernelHandle handle;
            internal uint Id { get; private set; }

            internal BoxProcess(KernelHandle handle, uint id)
            {
                this.handle = handle;
                Id = id;
            }

            internal bool Wait(uint milliseconds, out int exitCode)
            {
                exitCode = 0;
                uint result = WaitForSingleObject(handle, milliseconds);
                if (result == 258)
                    return false;
                uint code;
                if (result != 0 || !GetExitCodeProcess(handle, out code))
                    throw Error("Wait/GetExitCodeProcess");
                exitCode = unchecked((int)code);
                return true;
            }

            public void Dispose() { handle.Dispose(); }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern KernelHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(KernelHandle job, int informationClass, ref JobLimits limits, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, uint flags, ref UIntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, UIntPtr attribute, IntPtr data, UIntPtr size, IntPtr previous, IntPtr returnedSize);
        [DllImport("kernel32.dll")]
        private static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string application, StringBuilder command, IntPtr processAttributes,
            IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory,
            ref StartupInfoEx startup, out ProcessInfo process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(KernelHandle job, KernelHandle process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(KernelHandle thread);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(KernelHandle process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(KernelHandle handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(KernelHandle handle, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
