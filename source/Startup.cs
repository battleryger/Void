using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security;
using System.ServiceProcess;
using System.Security.Principal;
using Microsoft.Win32;

namespace VoidApp
{
    class StartupItem
    {
        public string Title, Name, Value, Place, Kind = "String"; public bool Enabled = true; public RemovedStartup Removed;
        public string State { get { return Removed != null ? "Removed" : Enabled ? "On" : "Off"; } }
        public string Who { get { return Place.EndsWith("User") ? "Just you" : "Everyone"; } }
    }

    static class Startup
    {
        const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", Approved = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        static readonly string[] Places = { "Run User", "Run Machine", "Run32 Machine", "Folder User", "Folder Machine" };
        static string BackupDir { get { return Path.Combine(Config.Dir, "removed startup"); } }

        static RegistryKey Hive(string place) { return RegistryKey.OpenBaseKey(place.EndsWith("User") ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, place.StartsWith("Run32") ? RegistryView.Registry32 : RegistryView.Registry64); }
        static RegistryKey ApprovedKey(string place, bool write)
        {
            using (RegistryKey h = RegistryKey.OpenBaseKey(place.EndsWith("User") ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64))
            { string k = Approved + (place.StartsWith("Folder") ? "StartupFolder" : place.StartsWith("Run32") ? "Run32" : "Run"); return write ? h.CreateSubKey(k) : h.OpenSubKey(k); }
        }
        static string Folder(string place) { return Environment.GetFolderPath(place.EndsWith("User") ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup); }

        public static List<StartupItem> List(Config cfg)
        {
            var r = new List<StartupItem>();
            foreach (string place in Places)
                try
                {
                    var found = new List<StartupItem>();
                    if (place.StartsWith("Folder"))
                    {
                        string dir = Folder(place); if (!Directory.Exists(dir)) continue;
                        foreach (string f in Directory.GetFiles(dir)) { string n = Path.GetFileName(f); if (n.ToLower() == "desktop.ini") continue; var i = new StartupItem(); i.Name = n; i.Value = f; i.Title = Path.GetFileNameWithoutExtension(n); i.Place = place; found.Add(i); }
                    }
                    else using (RegistryKey h = Hive(place)) using (RegistryKey k = h.OpenSubKey(RunKey))
                            if (k != null) foreach (string n in k.GetValueNames())
                                { if (n.Length == 0) continue; var i = new StartupItem(); i.Name = i.Title = n; i.Value = (k.GetValue(n, "", RegistryValueOptions.DoNotExpandEnvironmentNames) ?? "").ToString(); i.Kind = k.GetValueKind(n).ToString(); i.Place = place; found.Add(i); }
                    using (RegistryKey a = ApprovedKey(place, false))
                        foreach (StartupItem i in found) { byte[] b = a == null ? null : a.GetValue(i.Name) as byte[]; if (b != null && b.Length > 0) i.Enabled = (b[0] & 1) == 0; }
                    r.AddRange(found);
                }
                catch (Exception e) { Program.Log(e); }
            foreach (RemovedStartup x in cfg.Removed) { var i = new StartupItem(); i.Removed = x; i.Title = x.Title; i.Name = x.Name; i.Value = x.Value; i.Place = x.Place; i.Kind = x.Kind; r.Add(i); }
            return r;
        }

        // Uses the same on/off switch as Task Manager, so the two always agree.
        public static void SetEnabled(StartupItem i, bool on)
        {
            byte[] b = new byte[12]; b[0] = (byte)(on ? 2 : 3); if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(b, 4);
            using (RegistryKey a = ApprovedKey(i.Place, true)) a.SetValue(i.Name, b, RegistryValueKind.Binary);
        }
        public static void Remove(StartupItem i, Config cfg)
        {
            var x = new RemovedStartup(); x.Place = i.Place; x.Name = i.Name; x.Value = i.Value; x.Kind = i.Kind; x.Title = i.Title;
            if (i.Place.StartsWith("Folder"))
            {
                Directory.CreateDirectory(BackupDir); x.Value = Path.Combine(BackupDir, Guid.NewGuid().ToString("N") + Path.GetExtension(i.Name));
                File.Copy(i.Value, x.Value); cfg.Removed.Add(x); cfg.Save(); File.Delete(i.Value);
            }
            else { cfg.Removed.Add(x); cfg.Save(); using (RegistryKey h = Hive(i.Place)) using (RegistryKey k = h.OpenSubKey(RunKey, true)) k.DeleteValue(i.Name, false); }
        }
        public static void Restore(StartupItem i, Config cfg)
        {
            RemovedStartup x = i.Removed;
            if (x.Place.StartsWith("Folder")) File.Move(x.Value, Path.Combine(Folder(x.Place), Path.GetFileName(x.Name)));
            else using (RegistryKey h = Hive(x.Place)) using (RegistryKey k = h.CreateSubKey(RunKey)) k.SetValue(x.Name, x.Value, x.Kind == "ExpandString" ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            cfg.Removed.Remove(x); cfg.Save();
        }
    }

    class ServiceItem { public string Name, Title, State; public bool CanStop; }
    static class Services
    {
        public static List<ServiceItem> List()
        {
            var r = new List<ServiceItem>();
            foreach (ServiceController s in ServiceController.GetServices())
                using (s) try
                    {
                        var i = new ServiceItem(); i.Name = s.ServiceName; i.Title = s.DisplayName; ServiceControllerStatus st = s.Status;
                        i.State = st == ServiceControllerStatus.Running ? "Running" : st == ServiceControllerStatus.Stopped ? "Stopped" : st == ServiceControllerStatus.Paused ? "Paused" : "Changing";
                        i.CanStop = st == ServiceControllerStatus.Running && s.CanStop; r.Add(i);
                    }
                    catch { }
            r.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase)); return r;
        }
        public static string Do(string name, bool stop, bool start)
        {
            try
            {
                using (var s = new ServiceController(name))
                {
                    if (stop && s.Status != ServiceControllerStatus.Stopped) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20)); }
                    if (start) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20)); }
                }
                return null;
            }
            catch (System.ServiceProcess.TimeoutException) { return "The service is taking a while. Check again in a moment."; }
            catch (Exception e) { return (e.InnerException ?? e).Message; }
        }
    }

    // Both options point at a copy in Program Files, so moving or deleting the download can't break Ctrl+Shift+Esc.
    static class Integration
    {
        const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe";
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Void"); } }
        public static string Installed { get { return Path.Combine(Dir, "Void.exe"); } }
        static void Install()
        {
            string me = Assembly.GetExecutingAssembly().Location; Directory.CreateDirectory(Dir);
            if (!string.Equals(me, Installed, StringComparison.OrdinalIgnoreCase)) File.Copy(me, Installed, true);
        }
        static RegistryKey Lm() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }
        static string Debugger() { using (RegistryKey h = Lm()) using (RegistryKey k = h.OpenSubKey(Ifeo)) return k == null ? null : k.GetValue("Debugger") as string; }
        public static bool ReplacesTaskManager { get { try { string d = Debugger(); return d != null && d.IndexOf("Void.exe", StringComparison.OrdinalIgnoreCase) >= 0; } catch { return false; } } }
        public static string ReplaceTaskManager(bool on)
        {
            try
            {
                string d = Debugger();
                if (on)
                {
                    if (d != null && !ReplacesTaskManager) return "Another app already replaces Task Manager. Turn that off first.";
                    Install(); using (RegistryKey h = Lm()) using (RegistryKey k = h.CreateSubKey(Ifeo)) k.SetValue("Debugger", "\"" + Installed + "\"");
                }
                else if (ReplacesTaskManager) using (RegistryKey h = Lm()) using (RegistryKey k = h.OpenSubKey(Ifeo, true)) k.DeleteValue("Debugger", false);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
        public static bool StartsWithWindows { get { return File.Exists(Path.Combine(Environment.SystemDirectory, @"Tasks\Void")); } }
        public static string StartWithWindows(bool on)
        {
            try
            {
                if (!on) return Actions.Run("schtasks.exe", "/delete /tn Void /f");
                Install(); string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name), tmp = Path.Combine(Config.Dir, "task.xml"); Directory.CreateDirectory(Config.Dir);
                File.WriteAllText(tmp, "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers><LogonTrigger><UserId>" + user + "</UserId></LogonTrigger></Triggers><Principals><Principal id=\"A\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals><Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings><Actions Context=\"A\"><Exec><Command>" + SecurityElement.Escape(Installed) + "</Command><Arguments>--tray</Arguments></Exec></Actions></Task>", System.Text.Encoding.Unicode);
                try { return Actions.Run("schtasks.exe", "/create /tn Void /xml \"" + tmp + "\" /f"); } finally { File.Delete(tmp); }
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
