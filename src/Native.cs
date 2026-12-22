using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace LimitRing
{
    internal static class Win
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
            internal Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo
        {
            public int Size;
            public Rect Screen, Work;
            public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential, Pack=1)]
        internal struct Blend { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapInfo
        {
            public int Size, Width, Height;
            public short Planes, Bits;
            public uint Compression, SizeImage;
            public int XRes, YRes;
            public uint Colors, Important;
        }
        internal const int Transparent = 0x20, ToolWindow = 0x80, Layered = 0x80000, NoActivate = 0x08000000;
        internal const int Topmost = 0x8;
        [DllImport("user32.dll")] internal static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string caption);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref MonitorInfo info);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, uint attribute, out int result, int size);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flag);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")] internal static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Point dest,
            ref Size size, IntPtr src, ref Point origin, uint color, ref Blend blend, uint flags);
        [DllImport("gdi32.dll")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage,
            out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr bmp);
        [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr bmp);

        internal static bool BarIsVisible(IntPtr bar, out Rectangle rect)
        {
            Rect r;
            int cloaked;
            rect = Rectangle.Empty;
            if (!IsWindowVisible(bar) || !GetWindowRect(bar, out r) ||
                (DwmGetWindowAttribute(bar, 14, out cloaked, 4) == 0 && cloaked != 0)) return false;
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(bar, 0), ref info)) return false;
            rect = r.Bounds;
            return rect.Width > 0 && rect.Height > 0 && info.Screen.Bounds.Contains(rect);
        }

        // Hit-test the real shell at the icon and around it, without sending mouse input.
        internal static bool Exposed(IntPtr bar, Rectangle box)
        {
            for (int i = 0; i < 3; i++) {
                int x = i == 0 ? box.Left + box.Width / 2 : (i == 1 ? box.Left : box.Right - 1);
                for (int j = 0; j < 3; j++) {
                    int y = j == 0 ? box.Top + box.Height / 2 : (j == 1 ? box.Top : box.Bottom - 1);
                    if (GetAncestor(WindowFromPoint(new Point(x, y)), 2) != bar) return false;
                }
            }
            return true;
        }
    }
}
