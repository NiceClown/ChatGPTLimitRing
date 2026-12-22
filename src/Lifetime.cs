using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace LimitRing
{
    // The only process snapshot contains process names and parent IDs. Never
    // inspect command lines, window titles, app data or the user's conversations.
    internal sealed class Owner : WaitHandle
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Entry {
            public uint Size, Usage, Id;
            public UIntPtr Heap;
            public uint Module, Threads, Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string Name;
        }
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool Process32First(IntPtr snapshot, ref Entry entry);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool Process32Next(IntPtr snapshot, ref Entry entry);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid, out uint session);
        [DllImport("kernel32.dll")] static extern SafeWaitHandle OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetApplicationUserModelId(SafeWaitHandle process, ref uint length, StringBuilder id);
        internal uint Id { get; private set; }

        Owner(uint id, SafeWaitHandle handle) { Id = id; SafeWaitHandle = handle; }

        static bool IsApp(SafeWaitHandle handle)
        {
            uint n = 256;
            var id = new StringBuilder((int)n);
            return GetApplicationUserModelId(handle, ref n, id) == 0 &&
                String.Equals(id.ToString(), CodexPackage.AppId, StringComparison.OrdinalIgnoreCase);
        }

        internal static Owner Find(HashSet<uint> exited)
        {
            uint session;
            if (!ProcessIdToSessionId(GetCurrentProcessId(), out session)) return null;
            IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot == new IntPtr(-1)) return null;
            var candidates = new Dictionary<uint, uint>();
            try {
                var e = new Entry { Size = (uint)Marshal.SizeOf(typeof(Entry)) };
                if (!Process32First(snapshot, ref e)) return null;
                do {
                    uint sid;
                    if (String.Equals(e.Name, "ChatGPT.exe", StringComparison.OrdinalIgnoreCase) &&
                        ProcessIdToSessionId(e.Id, out sid) && sid == session)
                        candidates[e.Id] = e.Parent;
                } while (Process32Next(snapshot, ref e));
            } finally { CloseHandle(snapshot); }

            foreach (var item in candidates) {
                // Electron helpers share the AUMID. Reject the app's child processes
                // even if they briefly outlive the instance they belong to.
                if (candidates.ContainsKey(item.Value) || exited.Contains(item.Value) || exited.Contains(item.Key)) continue;
                var handle = OpenProcess(0x101000, false, item.Key); // SYNCHRONIZE | QUERY_LIMITED_INFORMATION
                if (!handle.IsInvalid && IsApp(handle)) {
                    var owner = new Owner(item.Key, handle);
                    if (!owner.WaitOne(0)) return owner;
                    owner.Dispose();
                } else handle.Dispose();
            }
            return null;
        }
    }

    internal sealed class Lifetime
    {
        readonly EventWaitHandle stop;
        readonly Action notify;
        readonly HashSet<uint> exited = new HashSet<uint>();
        internal volatile uint OwnerId;
        Owner owner;
        internal Lifetime(EventWaitHandle stopEvent, Action wake) { stop = stopEvent; notify = wake; }

        internal bool Bind(bool launched)
        {
            int tries = launched ? 9 : 1;
            do {
                owner = Owner.Find(exited);
                if (owner != null) { OwnerId = owner.Id; return true; }
            } while (--tries > 0 && !stop.WaitOne(400));
            return false;
        }

        internal void Run()
        {
            try {
                for (;;) {
                    using (owner) {
                        if (WaitHandle.WaitAny(new WaitHandle[] { stop, owner }) == 0) return;
                        exited.Add(owner.Id);
                    }
                    // If another main instance is still alive, follow that instance.
                    if (!Bind(false)) break;
                }
            } catch { }
            OwnerId = 0;
            stop.Set();
            notify();
        }
    }
}
