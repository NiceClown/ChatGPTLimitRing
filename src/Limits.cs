using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace LimitRing
{
    internal sealed class Reading
    {
        public double Remaining;
        public int? Minutes;
        public long? Reset;
        public DateTime Received;
        public string Source;

        public static long UnixNow { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }
        public bool Fresh {
            get {
                TimeSpan age = DateTime.UtcNow - Received;
                return age.TotalSeconds >= -2 && age.TotalSeconds < 90 && (!Reset.HasValue || Reset.Value > UnixNow);
            }
        }
    }

    internal static class Quota
    {
        internal static object Field(Map obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) ? value : null;
        }

        static double? Number(object obj)
        {
            if (!(obj is int || obj is long || obj is decimal || obj is double)) return null;
            double value = Convert.ToDouble(obj, CultureInfo.InvariantCulture);
            return Double.IsNaN(value) || Double.IsInfinity(value) ? null : (double?)value;
        }

        // An update for a different bucket is irrelevant, not a zero-valued reading.
        internal static bool Parse(Map data, bool notification, out Reading reading)
        {
            reading = null;
            object buckets = Field(data, "rateLimitsByLimitId");
            Map bucket = buckets == null ? Field(data, "rateLimits") as Map : Field(buckets as Map, "codex") as Map;
            if (bucket == null) return !notification;
            object id = Field(bucket, "limitId");
            if (id != null && !String.Equals(id as string, "codex", StringComparison.OrdinalIgnoreCase))
                return !notification;
            Map window = Field(bucket, "primary") as Map;
            double? used = Number(Field(window, "usedPercent"));
            if (!used.HasValue || used.Value < 0 || used.Value > 100) return true;
            double? minutes = Number(Field(window, "windowDurationMins"));
            double? reset = Number(Field(window, "resetsAt"));
            if (reset.HasValue && (reset.Value <= Reading.UnixNow || reset.Value > 253402300799L)) return true;
            reading = new Reading {
                Remaining = 100.0 - used.Value,
                Minutes = minutes > 0 && minutes <= Int32.MaxValue ? (int?)minutes.Value : null,
                Reset = reset.HasValue ? (long?)reset.Value : null,
                Source = notification ? "updated" : "read", Received = DateTime.UtcNow
            };
            return true;
        }
    }

    internal static class CodexPackage
    {
        internal const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        internal const string AppId = Family + "!App";

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetPackagesByPackageFamily(string family, ref uint count,
            [Out] IntPtr[] names, ref uint length, IntPtr buffer);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder buffer);

        // Resolve the registered package each time, including after Store updates.
        // Never search the working directory or an arbitrary PATH for a CLI.
        internal static string CliPath()
        {
            uint count = 0, size = 0;
            if (GetPackagesByPackageFamily(Family, ref count, null, ref size, IntPtr.Zero) != 122 ||
                count == 0 || count > 256 || size > 65536) return null;
            IntPtr buffer = Marshal.AllocHGlobal((int)size * 2);
            try {
                IntPtr[] names = new IntPtr[count];
                if (GetPackagesByPackageFamily(Family, ref count, names, ref size, buffer) != 0) return null;
                for (int i = 0; i < count; i++) {
                    string name = Marshal.PtrToStringUni(names[i]);
                    uint n = 0;
                    if (GetPackagePathByFullName(name, ref n, null) != 122 || n > 32768) continue;
                    var path = new StringBuilder((int)n);
                    if (GetPackagePathByFullName(name, ref n, path) != 0) continue;
                    string exe = Path.Combine(path.ToString(), @"app\resources\codex.exe");
                    if (File.Exists(exe)) return exe;
                }
                return null;
            } finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    // This job owns only the app-server instance started by the ring.
    internal sealed class ServerJob : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Limits {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
            public ulong IoRead, IoWrite, IoOther, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }
        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr sa, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref Limits info, int bytes);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        IntPtr handle;
        internal bool Attach(Process p)
        {
            var info = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            handle = CreateJobObject(IntPtr.Zero, null);
            return handle != IntPtr.Zero && SetInformationJobObject(handle, 9, ref info, Marshal.SizeOf(info))
                  && AssignProcessToJobObject(handle, p.Handle);
        }
        public void Dispose() { if (handle != IntPtr.Zero) CloseHandle(handle); handle = IntPtr.Zero; }
    }

    internal sealed class LimitsFeed
    {
        internal const int PollSeconds = 45;
        internal volatile Reading Latest;
        internal volatile string State = "starting";
        internal volatile int Reads, Notifications, ServerPid;
        internal volatile bool InJob;
        readonly WaitHandle stop;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
        readonly Action changed;
        internal LimitsFeed(WaitHandle stopEvent, Action update) { stop = stopEvent; changed = update; }

        internal void Run()
        {
            int retry = 10;
            while (!stop.WaitOne(0)) {
                int before = Reads;
                try {
                    string cli = CodexPackage.CliPath();
                    if (cli == null) State = "package-unavailable";
                    else Serve(cli);
                } catch (Exception ex) { State = ex.GetType().Name; }
                Latest = null;
                changed();
                ServerPid = 0;
                InJob = false;
                if (Reads != before) retry = 10;
                if (stop.WaitOne(retry * 1000)) break;
                retry = Math.Min(60, retry * 2);
            }
        }

        void Serve(string path)
        {
            var start = new ProcessStartInfo(path, "app-server --listen stdio://") {
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var job = new ServerJob())
            using (Process p = Process.Start(start)) {
                try {
                    ServerPid = p.Id;
                    InJob = job.Attach(p);
                    p.BeginErrorReadLine(); // Drain without saving stdout, stderr or account details.
                    Communicate(p.StandardInput, p.StandardOutput);
                } finally {
                    try { p.StandardInput.Close(); } catch { }
                    try { if (!p.WaitForExit(1700)) p.Kill(); } catch { }
                }
            }
        }

        void Publish(Reading value)
        {
            Latest = value;
            State = value == null ? "quota-unavailable" : "ok";
            changed();
        }

        void Communicate(StreamWriter input, StreamReader output)
        {
            State = "initializing";
            input.AutoFlush = true;
            input.WriteLine(@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""chatgpt_limit_ring"",""version"":""1.0.0"",""title"":""ChatGPT Limit Ring""}}}");
            int id = 1;
            bool pending = true, newerEvent = false;
            DateTime deadline = DateTime.UtcNow.AddSeconds(18);
            DateTime next = DateTime.MinValue;
            Task<string> line = output.ReadLineAsync();
            while (!stop.WaitOne(0)) {
                DateTime now = DateTime.UtcNow;
                if (pending && (now > deadline || now < deadline.AddMinutes(-1))) throw new TimeoutException();
                Reading current = Latest;
                if (!pending && (now >= next || now < next.AddMinutes(-2) || (current != null && !current.Fresh))) {
                    input.WriteLine("{\"id\":" + (++id).ToString(CultureInfo.InvariantCulture) +
                        ",\"method\":\"account/rateLimits/read\"}");
                    deadline = now.AddSeconds(18);
                    next = now.AddSeconds(PollSeconds);
                    pending = true;
                    newerEvent = false;
                }
                // Sleep until input, shutdown, the next poll, or the quota reset.
                DateTime wake = pending ? deadline : next;
                if (!pending && current != null && current.Reset.HasValue) {
                    DateTime reset = DateTimeOffset.FromUnixTimeSeconds(current.Reset.Value).UtcDateTime;
                    if (reset < wake) wake = reset;
                }
                int delay = (int)Math.Max(1, Math.Min(60000, Math.Ceiling((wake - DateTime.UtcNow).TotalMilliseconds)));
                int resultIndex = WaitHandle.WaitAny(new[] { stop, ((IAsyncResult)line).AsyncWaitHandle }, delay);
                if (resultIndex == 0) return;
                if (resultIndex == WaitHandle.WaitTimeout) continue;
                string text = line.Result;
                line.Dispose();
                if (text == null) throw new EndOfStreamException();
                line = output.ReadLineAsync();
                if (String.IsNullOrWhiteSpace(text)) continue;
                Map message = json.DeserializeObject(text) as Map;
                string method = Quota.Field(message, "method") as string;
                Reading value;
                if (method == "account/rateLimits/updated") {
                    if (Quota.Parse(Quota.Field(message, "params") as Map, true, out value)) {
                        Publish(value);
                        Notifications++;
                        if (pending) newerEvent = true;
                    }
                } else if (method == "account/updated") {
                    Publish(null);
                    if (pending) newerEvent = true;
                    next = DateTime.MinValue;
                } else if (method == null && pending && Object.Equals(Quota.Field(message, "id"), id)) {
                    pending = false;
                    Map result = Quota.Field(message, "result") as Map;
                    if (id == 1) {
                        if (result == null) throw new InvalidDataException();
                        input.WriteLine(@"{""method"":""initialized""}");
                        State = "reading";
                    } else if (!newerEvent) {
                        Quota.Parse(result, false, out value);
                        Publish(value);
                        if (value != null) Reads++;
                    }
                }
            }
        }
    }
}
