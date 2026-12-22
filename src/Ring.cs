using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LimitRing
{
    internal static class Paint
    {
        // One premultiplied BGRA surface. The centre and everything outside the
        // stroke have zero alpha. Angle increases clockwise from twelve o'clock.
        internal static byte[] Pixels(Anchor a, double remaining)
        {
            int side = a.Surface.Width;
            byte[] pixels = new byte[side * side * 4];
            double scale = a.Dpi / 96.0;
            double halfWidth = scale;
            double radius = a.Diameter * 0.5 - halfWidth;
            double sweep = 2 * Math.PI * remaining / 100;
            double endX = radius * Math.Sin(sweep), endY = -radius * Math.Cos(sweep);
            const int samples = 8;
            const double total = samples * samples;
            for (int y = 0; y < side; y++) {
                for (int x = 0; x < side; x++) {
                    double cx = x - a.CenterX, cy = y - a.CenterY;
                    double mid = Math.Sqrt((cx + 0.5) * (cx + 0.5) + (cy + 0.5) * (cy + 0.5));
                    if (Math.Abs(mid - radius) > halfWidth + 0.75) continue;
                    int filled = 0, track = 0;
                    for (int iy = 0; iy < samples; iy++) {
                        for (int ix = 0; ix < samples; ix++) {
                            double dx = cx + (ix + 0.5) / samples, dy = cy + (iy + 0.5) / samples;
                            double dist = Math.Abs(Math.Sqrt(dx * dx + dy * dy) - radius);
                            if (dist > halfWidth) continue;
                            double angle = Math.Atan2(dx, -dy);
                            if (angle < 0) angle += Math.PI * 2;
                            bool cap = dx * dx + (dy + radius) * (dy + radius) <= halfWidth * halfWidth ||
                                (dx - endX) * (dx - endX) + (dy - endY) * (dy - endY) <= halfWidth * halfWidth;
                            if (remaining > 0 && (angle <= sweep || cap)) filled++;
                            else if (dist <= halfWidth) track++;
                        }
                    }
                    int i = (y * side + x) * 4;
                    // White progress and a translucent neutral track on the dark taskbar.
                    byte white = (byte)Math.Round((filled * 255.0 + track * 41.0) / total);
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = white;
                }
            }
            return pixels;
        }
    }

    internal sealed class Ring : NativeWindow, IDisposable
    {
        internal bool Visible { get; private set; }
        Anchor last;
        double percentage = -1;
        internal Ring()
        {
            CreateHandle(new CreateParams {
                Caption = "ChatGPTLimitRing",
                Style = unchecked((int)0x80000000), // WS_POPUP
                ExStyle = Win.Layered | Win.Transparent | Win.NoActivate | Win.ToolWindow,
                Width = 1, Height = 1
            });
        }

        protected override void WndProc(ref Message msg)
        {
            if (msg.Msg == 0x84) { msg.Result = new IntPtr(-1); return; } // HTTRANSPARENT
            if (msg.Msg == 0x21) { msg.Result = new IntPtr(3); return; }  // MA_NOACTIVATE
            if (msg.Msg == 0x11) { msg.Result = new IntPtr(1); return; }  // allow session end
            if (msg.Msg == 0x16 && msg.WParam != IntPtr.Zero) { Application.ExitThread(); return; }
            if (msg.Msg == 0x2e0 || msg.Msg == 0x7e) { Hide(); last = null; return; }
            base.WndProc(ref msg);
        }

        internal void Hide()
        {
            if (Visible) Win.ShowWindow(Handle, 0);
            Visible = false;
        }

        internal void Show(Anchor target, double remaining)
        {
            if (last != null && last.Bar != target.Bar) Hide();
            if (last == null || last.Surface != target.Surface || last.Dpi != target.Dpi ||
                last.CenterX != target.CenterX || last.CenterY != target.CenterY ||
                last.Diameter != target.Diameter || percentage != remaining) {
                if (!Draw(target, remaining)) { Hide(); last = null; return; }
                percentage = remaining;
                last = target;
            }
            // Stay immediately above the taskbar, below windows that already cover it.
            IntPtr previous = Win.GetWindow(target.Bar, 3); // GW_HWNDPREV
            if (previous == Handle && Visible) return;
            IntPtr after = previous;
            bool topmost = (Win.GetWindowLong(target.Bar, -20) & Win.Topmost) != 0;
            if (previous == IntPtr.Zero)
                after = topmost ? new IntPtr(-1) : IntPtr.Zero;
            else if (!topmost && (Win.GetWindowLong(previous, -20) & Win.Topmost) != 0)
                after = new IntPtr(-2);
            uint flags = 0x1 | 0x2 | 0x10 | 0x40 | 0x200; // NOSIZE, NOMOVE, NOACTIVATE, SHOWWINDOW, NOOWNERZORDER
            if (previous == Handle) flags |= 0x4;
            if (!Win.SetWindowPos(Handle, after, 0, 0, 0, 0, flags)) { Hide(); return; }
            Visible = true;
        }

        bool Draw(Anchor target, double remaining)
        {
            var dest = target.Surface.Location;
            var size = target.Surface.Size;
            var source = Point.Empty;
            var mode = new Win.Blend { Alpha = 255, Format = 1 };
            var info = new Win.BitmapInfo {
                Size = Marshal.SizeOf(typeof(Win.BitmapInfo)), Width = size.Width, Height = -size.Height,
                Planes = 1, Bits = 32
            };
            IntPtr dc = Win.CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            IntPtr bmp = IntPtr.Zero, old = IntPtr.Zero, bits;
            try {
                bmp = Win.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero || bits == IntPtr.Zero) return false;
                byte[] pixels = Paint.Pixels(target, remaining);
                Marshal.Copy(pixels, 0, bits, pixels.Length);
                old = Win.SelectObject(dc, bmp);
                return old != IntPtr.Zero && Win.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dest,
                    ref size, dc, ref source, 0, ref mode, 2);
            } finally {
                if (old != IntPtr.Zero) Win.SelectObject(dc, old);
                if (bmp != IntPtr.Zero) Win.DeleteObject(bmp);
                Win.DeleteDC(dc);
            }
        }

        public void Dispose() { Hide(); DestroyHandle(); }
    }
}
