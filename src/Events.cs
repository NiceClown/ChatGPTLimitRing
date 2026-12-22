using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LimitRing
{
    // This window is never shown. Shell notifications and private messages arrive
    // on the WinForms thread. No keyboard/mouse hooks and no code in Explorer.
    internal sealed class Events : NativeWindow, IDisposable
    {
        const int NewState = 0x8001;
        readonly int shellMessage = RegisterWindowMessage("SHELLHOOK");
        readonly int shellRestart = RegisterWindowMessage("TaskbarCreated");
        readonly WinEventProc eventProc;
        IntPtr locationHook, reorderHook, dragHook;
        uint pid;
        internal Action Update, Layout;
        readonly IntPtr mailbox;

        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string msg);
        [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr handle);
        [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr handle);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr dll, WinEventProc callback, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder name, int count);

        internal Events()
        {
            eventProc = OnLocation;
            CreateHandle(new CreateParams {
                Style = unchecked((int)0x80000000), ExStyle = Win.ToolWindow | Win.NoActivate
            });
            mailbox = Handle;
            Attach();
        }

        internal void Notify() { PostMessage(mailbox, NewState, IntPtr.Zero, IntPtr.Zero); }

        void Detach()
        {
            if (locationHook != IntPtr.Zero) UnhookWinEvent(locationHook);
            if (reorderHook != IntPtr.Zero) UnhookWinEvent(reorderHook);
            if (dragHook != IntPtr.Zero) UnhookWinEvent(dragHook);
            locationHook = reorderHook = dragHook = IntPtr.Zero;
        }

        internal void Attach()
        {
            uint shell;
            Win.GetWindowThreadProcessId(Win.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null), out shell);
            if (shell == pid && locationHook != IntPtr.Zero) return;
            Detach();
            pid = shell;
            if (pid == 0) return;
            RegisterShellHookWindow(Handle);
            // Out-of-context delivery, restricted to the shell. No desktop-wide
            // managed UIA subscriptions to property changes.
            locationHook = SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, eventProc, pid, 0, 2);
            reorderHook = SetWinEventHook(0x8004, 0x8004, IntPtr.Zero, eventProc, pid, 0, 2);
            dragHook = SetWinEventHook(0x8021, 0x8023, IntPtr.Zero, eventProc, pid, 0, 2);
        }

        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flag);

        void OnLocation(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (h == IntPtr.Zero || Layout == null) return;
            if (ev == 0x800B && (obj != 0 || child != 0)) return;
            h = GetAncestor(h, 2);
            var name = new System.Text.StringBuilder(48);
            GetClassName(h, name, name.Capacity);
            string cls = name.ToString();
            if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") {
                Layout();
                Notify();
            }
        }

        protected override void WndProc(ref Message msg)
        {
            if (msg.Msg == NewState) { if (Update != null) Update(); return; }
            if (msg.Msg == shellMessage && shellMessage != 0) {
                int change = msg.WParam.ToInt32() & 0x7fff;
                if (change == 1 || change == 2 || change == 4 || change == 13 || change == 14 || change == 16) {
                    if (Layout != null) Layout();
                    Notify();
                }
            } else if (msg.Msg == shellRestart || msg.Msg == 0x7e || msg.Msg == 0x1a || msg.Msg == 0x218) {
                if (Layout != null) Layout();
                Notify();
            } else if (msg.Msg == 0x11) { msg.Result = new IntPtr(1); return; }
            else if (msg.Msg == 0x16 && msg.WParam != IntPtr.Zero) { Application.ExitThread(); return; }
            base.WndProc(ref msg);
        }
        public void Dispose()
        {
            Layout = null;
            Update = null;
            Detach();
            DeregisterShellHookWindow(Handle);
            DestroyHandle();
        }
    }
}
