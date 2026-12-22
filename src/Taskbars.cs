using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace LimitRing
{
    internal sealed class Anchor
    {
        internal IntPtr Bar;
        internal Rectangle BarBounds, Button, Icon, Surface;
        internal int Dpi;
        internal double CenterX, CenterY, Diameter;
        internal long Tick;

        internal bool Exposed()
        {
            Rectangle current;
            return Stopwatch.GetTimestamp() - Tick < 6 * Stopwatch.Frequency &&
                   Win.BarIsVisible(Bar, out current) && current == BarBounds &&
                   Win.GetDpiForWindow(Bar) == Dpi && Win.Exposed(Bar, Surface);
        }

        internal static Anchor Create(IntPtr bar, Rectangle bounds, Rectangle button, Rectangle icon, int dpi)
        {
            if (dpi < 72 || dpi > 768 || !bounds.Contains(button) || !button.Contains(icon)) return null;
            double scale = dpi / 96.0;
            int size = Math.Max(icon.Width, icon.Height);
            if (size < scale * 12 || size > scale * 48 || Math.Abs(icon.Width - icon.Height) > 2 * scale)
                return null;
            double x = icon.X + icon.Width * 0.5, y = icon.Y + icon.Height * 0.5;
            double margin = Math.Min(Math.Min(x - button.Left, button.Right - x),
                                     Math.Min(y - button.Top, button.Bottom - y));
            double diameter = Math.Min(size + 8 * scale, 2 * (margin - scale));
            if (diameter - size < 5 * scale) return null;
            int side = (int)Math.Ceiling(diameter) + 2;
            var surface = new Rectangle((int)Math.Floor(x - side * 0.5), (int)Math.Floor(y - side * 0.5), side, side);
            if (!button.Contains(surface)) return null;
            return new Anchor {
                Bar = bar, BarBounds = bounds, Button = button, Icon = icon, Surface = surface,
                Dpi = dpi, Diameter = diameter, CenterX = x - surface.X, CenterY = y - surface.Y,
                Tick = Stopwatch.GetTimestamp()
            };
        }
    }

    // Cross-process UI Automation runs exclusively on an MTA thread. The UI drops
    // old geometry if Explorer stalls. No titles, desktop-wide searches or pixel matching.
    internal sealed class Taskbars
    {
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        const string ButtonId = "Appid: " + CodexPackage.AppId;
        const string TaskButton = "Taskbar.TaskListButtonAutomationPeer";
        static readonly Anchor[] Empty = new Anchor[0];
        internal volatile Anchor[] Current = Empty;
        readonly WaitHandle stop;
        readonly AutoResetEvent layout = new AutoResetEvent(false);
        readonly Action changed;
        internal volatile int Checks, Discoveries, LayoutEvents;
        internal void Refresh() { layout.Set(); }
        readonly Dictionary<IntPtr, BarCache> cache = new Dictionary<IntPtr, BarCache>();
        readonly Condition condition = new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, ButtonId, PropertyConditionFlags.IgnoreCase),
            new PropertyCondition(AutomationElement.ClassNameProperty, TaskButton));
        sealed class Pair { public AutomationElement Button, Icon; }
        sealed class BarCache
        {
            internal uint Pid;
            internal long Refresh;
            internal List<Pair> Pairs = new List<Pair>();
        }

        internal Taskbars(WaitHandle stopEvent, Action update)
        {
            stop = stopEvent;
            changed = update;
        }

        internal void Run()
        {
            Win.SetThreadDpiAwarenessContext(new IntPtr(-4));
            var waits = new WaitHandle[] { stop, layout };
            bool settling = false;
            try {
                while (!stop.WaitOne(0)) {
                    try { Current = Locate(); Checks++; }
                    catch { cache.Clear(); Current = Empty; }
                    changed();
                    // A short second pass catches the end of the shell's layout animation.
                    // In steady state check cached geometry only once per four seconds.
                    int index = WaitHandle.WaitAny(waits, settling ? 420 : (Current.Length == 0 ? 3000 : 4000));
                    if (index == 0) break;
                    settling = index == 1;
                    if (settling) {
                        LayoutEvents++;
                        if (stop.WaitOne(95)) break;
                    }
                }
            } finally { cache.Clear(); }
        }

        Anchor[] Locate()
        {
            uint shellPid;
            Win.GetWindowThreadProcessId(GetShellWindow(), out shellPid);
            if (shellPid == 0) { cache.Clear(); return Empty; }
            var stale = new List<IntPtr>(cache.Keys);
            var found = new List<Anchor>();
            foreach (string cls in new string[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" }) {
                IntPtr bar = IntPtr.Zero;
                for (int n = 0; n < 32; n++) {
                    bar = Win.FindWindowEx(IntPtr.Zero, bar, cls, null);
                    if (bar == IntPtr.Zero) break;
                    uint pid;
                    Win.GetWindowThreadProcessId(bar, out pid);
                    Rectangle bounds;
                    if (pid != shellPid || !Win.BarIsVisible(bar, out bounds)) continue;
                    stale.Remove(bar);
                    try { LocateOnBar(bar, pid, bounds, found); }
                    catch { cache.Remove(bar); }
                }
            }
            foreach (IntPtr h in stale) cache.Remove(h);
            return found.ToArray();
        }

        void LocateOnBar(IntPtr bar, uint pid, Rectangle bounds, List<Anchor> found)
        {
            BarCache data;
            long now = Stopwatch.GetTimestamp();
            if (!cache.TryGetValue(bar, out data) || data.Pid != pid || data.Refresh <= now) {
                cache.Remove(bar);
                Discoveries++;
                data = new BarCache { Pid = pid };
                AutomationElement root = AutomationElement.FromHandle(bar);
                foreach (AutomationElement button in root.FindAll(TreeScope.Descendants, condition)) {
                    if (button.Current.ProcessId != pid || button.Current.ControlType != ControlType.Button) continue;
                    // The raw Icon child stays centred on the logo even for a wide, labelled button.
                    var walker = TreeWalker.RawViewWalker;
                    AutomationElement child = walker.GetFirstChild(button);
                    for (int i = 0; child != null && i < 16; i++, child = walker.GetNextSibling(child)) {
                        if (child.Current.AutomationId == "Icon" && child.Current.ControlType == ControlType.Image) {
                            data.Pairs.Add(new Pair { Button = button, Icon = child });
                            break;
                        }
                    }
                }
                data.Refresh = now + Stopwatch.Frequency * (data.Pairs.Count == 0 ? 4 : 120);
                cache[bar] = data;
            }

            int dpi = (int)Win.GetDpiForWindow(bar);
            foreach (Pair pair in data.Pairs) {
                var button = pair.Button.Current;
                var image = pair.Icon.Current;
                if (!String.Equals(button.AutomationId, ButtonId, StringComparison.OrdinalIgnoreCase) ||
                    image.AutomationId != "Icon") {
                    cache.Remove(bar);
                    layout.Set();
                    continue;
                }
                if (button.IsOffscreen || image.IsOffscreen) continue;
                Rectangle outer = PixelRect(button.BoundingRectangle);
                Rectangle icon = PixelRect(image.BoundingRectangle);
                Anchor target = Anchor.Create(bar, bounds, outer, icon, dpi);
                if (target == null) continue;
                if (!found.Exists(item => item.Bar == bar && item.Surface.IntersectsWith(target.Surface)))
                    found.Add(target);
            }
        }

        static Rectangle PixelRect(System.Windows.Rect r)
        {
            if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) return Rectangle.Empty;
            return Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top),
                (int)Math.Round(r.Right), (int)Math.Round(r.Bottom));
        }
    }
}
