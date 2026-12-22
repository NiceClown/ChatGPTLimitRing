using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace LimitRing
{
    internal static class Program
    {
        const string Key = @"Local\ChatGPTLimitRing.2p2nqsd0c76g0.";
        [STAThread]
        static int Main(string[] args)
        {
            string command = args.Length == 0 ? "" : args[0].ToLowerInvariant();
            if (command != "" && command != "--stop" && command != "--restart" && command != "--status" && command != "--with-chatgpt") return 2;
            using (var mutex = new Mutex(false, Key + "Singleton"))
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, Key + "Stop"))
            using (var inspect = new EventWaitHandle(false, EventResetMode.AutoReset, Key + "Inspect"))
            using (var written = new EventWaitHandle(false, EventResetMode.AutoReset, Key + "Written")) {
                bool own = false;
                try {
                    try { own = mutex.WaitOne(0); } catch (AbandonedMutexException) { own = true; }
                    if (command == "--status") { if (own) return 3; written.Reset(); inspect.Set(); return written.WaitOne(3000) ? 0 : 5; }
                    if (!own && (command == "--stop" || command == "--restart" ||
                        (command == "--with-chatgpt" && stop.WaitOne(0)))) {
                        stop.Set();
                        try { own = mutex.WaitOne(8000); } catch (AbandonedMutexException) { own = true; }
                        if (!own) return 4;
                    }
                    if (!own || command == "--stop") return 0;
                    stop.Reset();
                    Win.SetThreadDpiAwarenessContext(new IntPtr(-4));
                    using (var events = new Events()) {
                        var lifetime = new Lifetime(stop, events.Notify);
                        if (!lifetime.Bind(command == "--with-chatgpt")) return 0;
                        var owner = new Thread(lifetime.Run) { IsBackground = true, Name = "ChatGPT lifetime" };
                        var bars = new Taskbars(stop, events.Notify);
                        var feed = new LimitsFeed(stop, events.Notify);
                        var locate = new Thread(bars.Run) { IsBackground = true, Name = "Taskbar UIA" };
                        var rates = new Thread(feed.Run) { IsBackground = true, Name = "Codex quota" };
                        var rings = new List<Ring>();
                        using (var timer = new Timer { Interval = 1000 }) {
                            events.Layout = bars.Refresh;
                            events.Update = delegate {
                                if (stop.WaitOne(0)) { Application.ExitThread(); return; }
                                try {
                                    var anchors = bars.Current;
                                    var reading = feed.Latest;
                                    bool usable = reading != null && reading.Fresh;
                                    for (int n = 0; n < anchors.Length; n++) {
                                        if (n >= rings.Count) rings.Add(new Ring());
                                        if (usable && anchors[n].Exposed()) rings[n].Show(anchors[n], reading.Remaining);
                                        else rings[n].Hide();
                                    }
                                    for (int n = anchors.Length; n < rings.Count; n++) rings[n].Hide();
                                    if (inspect.WaitOne(0)) {
                                        Status(feed, usable ? reading : null, anchors, rings, bars, lifetime);
                                        written.Set();
                                    }
                                } catch { foreach (Ring ring in rings) ring.Hide(); }
                            };
                            timer.Tick += delegate { events.Attach(); events.Update(); };
                            locate.SetApartmentState(ApartmentState.MTA);
                            owner.Start();
                            locate.Start();
                            rates.Start();
                            timer.Start();
                            try { Application.Run(); }
                            finally {
                                timer.Stop();
                                stop.Set();
                                foreach (Ring ring in rings) ring.Dispose();
                                rates.Join(3000);
                                locate.Join(1000);
                                owner.Join(500);
                            }
                        }
                    }
                    return 0;
                } finally { if (own) mutex.ReleaseMutex(); }
            }
        }

        // Only an explicit --status request writes a diagnostic snapshot.
        static void Status(LimitsFeed feed, Reading reading, Anchor[] anchors, List<Ring> rings, Taskbars bars, Lifetime lifetime)
        {
            var items = new List<object>();
            for (int n = 0; n < anchors.Length; n++) {
                Anchor a = anchors[n];
                items.Add(new {
                    bar = a.Bar.ToInt64(), dpi = a.Dpi, button = a.Button.ToString(), icon = a.Icon.ToString(),
                    surface = a.Surface.ToString(), visible = rings[n].Visible, hwnd = rings[n].Handle.ToInt64()
                });
            }
            var state = new {
                checkedUtc = DateTime.UtcNow.ToString("o"), ownerPid = lifetime.OwnerId, serverPid = feed.ServerPid, managedJob = feed.InJob,
                feed = feed.State, pollSeconds = LimitsFeed.PollSeconds, reads = feed.Reads, updates = feed.Notifications,
                geometryChecks = bars.Checks, fullScans = bars.Discoveries, layoutEvents = bars.LayoutEvents,
                sample = reading == null ? null : new {
                    receivedUtc = reading.Received.ToString("o"), source = reading.Source, remaining = reading.Remaining,
                    minutes = reading.Minutes
                }, targets = items
            };
            try {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "status.json");
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(state));
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
