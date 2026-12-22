using System;
using System.Diagnostics;
using System.IO;

internal static class Control
{
    static int Main()
    {
#if RESTART
        const string arg = "--restart";
#else
        const string arg = "--stop";
#endif
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string exe = Path.Combine(dir, "ChatGPTLimitRing.exe");
        if (!File.Exists(exe)) return 1;
        using (var p = Process.Start(new ProcessStartInfo(exe, arg) {
            UseShellExecute = false, WorkingDirectory = dir, CreateNoWindow = true
        })) {
#if RESTART
            return 0;
#else
            p.WaitForExit();
            return p.ExitCode;
#endif
        }
    }
}
