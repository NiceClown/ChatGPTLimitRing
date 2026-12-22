using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

internal static class Integration
{
    const string Prefix = "ChatGPTLimitRing | ";
    const string Query = @"<QueryList><Query Id=""0"" Path=""Microsoft-Windows-AppModel-Runtime/Admin""><Select Path=""Microsoft-Windows-AppModel-Runtime/Admin"">*[System[Provider[@Name='Microsoft-Windows-AppModel-Runtime'] and EventID=201] and EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']]</Select></Query></QueryList>";

    [STAThread]
    static int Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string exe = Path.Combine(dir, "ChatGPTLimitRing.exe");
        try {
            string user = WindowsIdentity.GetCurrent().User.Value;
            string name = "ChatGPTLimitRing-" + user;
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            dynamic root = service.GetFolder(@"\");
            dynamic previous = null;
            try { previous = root.GetTask(name); }
            catch (Exception e) {
                if ((uint)e.HResult != 0x80070002 && (uint)e.HResult != 0x8004130f) throw;
            }
            if (previous != null) {
                string description = previous.Definition.RegistrationInfo.Description;
                string previousPath = previous.Definition.Actions.Item(1).Path;
                if (description == null || !description.StartsWith(Prefix, StringComparison.Ordinal) ||
                    !String.Equals(previousPath, exe, StringComparison.OrdinalIgnoreCase)) return 6;
            }
#if DISABLE
            if (previous != null) root.DeleteTask(name, 0);
            if (!File.Exists(exe)) return 0;
            using (Process p = Process.Start(new ProcessStartInfo(exe, "--stop") {
                CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = dir
            })) {
                p.WaitForExit();
                return p.ExitCode;
            }
#else
            if (!File.Exists(exe)) return 1;
            dynamic d = service.NewTask(0);
            d.RegistrationInfo.Description = Prefix + "Show the remaining Codex quota around the ChatGPT taskbar icon when ChatGPT starts.";
            d.Principal.UserId = user;
            d.Principal.LogonType = 3; // TASK_LOGON_INTERACTIVE_TOKEN
            d.Principal.RunLevel = 0;
            d.Settings.Enabled = true;
            d.Settings.ExecutionTimeLimit = "PT0S";
            d.Settings.DisallowStartIfOnBatteries = false;
            d.Settings.StopIfGoingOnBatteries = false;
            d.Settings.StartWhenAvailable = false;
            d.Settings.AllowDemandStart = true;
            // A second activation while the previous process is shutting down
            // gets a chance to take over. The session mutex enforces one ring.
            d.Settings.MultipleInstances = 0;
            dynamic trigger = d.Triggers.Create(0);
            trigger.Subscription = Query;
            trigger.Delay = "PT1S";
            trigger.Enabled = true;
            dynamic action = d.Actions.Create(0);
            action.Path = exe;
            action.WorkingDirectory = dir;
            action.Arguments = "--with-chatgpt";
            dynamic registered = root.RegisterTaskDefinition(name, d, previous == null ? 2 : 4, user, null, 3, null);
            if (!registered.Enabled) return 7;
            if (Process.GetProcessesByName("ChatGPT").Length != 0) registered.Run(null);
            return 0;
#endif
        } catch (Exception ex) { return Marshal.GetHRForException(ex); }
    }
}
