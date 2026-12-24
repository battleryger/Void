using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VoidApp
{
    static class Actions
    {
        // Ending, freezing or starving any of these can crash or lock Windows, so Void refuses.
        static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "System", "Registry", "Secure System", "Memory Compression", "MemCompression", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe",
            "services.exe", "lsass.exe", "LsaIso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "Idle", "vmmem", "vmmemWSL", "Void.exe" };
        public static bool IsProtected(string name) { return Protected.Contains(name) || name.StartsWith("Process "); }

        // Opens the process only if it is still the same one that was on screen (Windows reuses process IDs).
        // Start times are compared loosely: Windows can report the same process a hair differently depending on how you ask.
        static IntPtr Open(Proc p, uint access)
        {
            IntPtr h = Native.OpenProcess(access | Native.QUERY_LTD, false, p.Pid);
            if (h == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            long c, e, k, u;
            if (Native.GetProcessTimes(h, out c, out e, out k, out u) && p.Create != 0 && Math.Abs(c - p.Create) > 30000000L) { Native.CloseHandle(h); throw new Win32Exception(87); }
            return h;
        }
        static bool Critical(IntPtr h) { int v = 0; try { return Native.NtQueryInformationProcess(h, 29, ref v, 4, IntPtr.Zero) == 0 && v != 0; } catch { return false; } }

        // Runs an action on each process of an app. Returns null when all worked, otherwise the reason.
        static string Each(AppGroup g, uint access, Func<IntPtr, bool> act)
        {
            if (IsProtected(g.Name)) return g.Title + " is part of Windows. Changing it could crash your PC, so Void leaves it alone.";
            string err = null; int failed = 0;
            foreach (Proc p in g.Procs)
            {
                try
                {
                    IntPtr h = Open(p, access);
                    try
                    {
                        if (Critical(h)) { failed++; err = "Windows marks it as critical"; continue; }
                        if (!act(h)) { int code = Marshal.GetLastWin32Error(); failed++; err = code == 0 ? "Windows refused" : new Win32Exception(code).Message; }
                    }
                    finally { Native.CloseHandle(h); }
                }
                catch (Win32Exception e)
                {
                    if (e.NativeErrorCode == 87) continue; // already closed
                    failed++; err = e.NativeErrorCode == 5 ? "access denied. Anti-cheat and antivirus apps protect themselves" : e.Message;
                }
            }
            return failed == 0 ? null : g.Title + ": " + failed + " of " + g.Procs.Count + " could not be changed (" + err.TrimEnd('.') + ").";
        }

// Ends every running copy, looks again to make sure, and only then reports success. Takes up to a few seconds, so call it off the UI thread.
        public static string End(AppGroup g)
        {
            if (IsProtected(g.Name)) return g.Title + " is part of Windows. Ending it could crash your PC, so Void leaves it alone.";
            string name = g.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Name.Substring(0, g.Name.Length - 4) : g.Name, why = null; var first = new HashSet<int>(); bool cameBack = false;
            for (int round = 0; round < 4; round++)
            {
                List<int> alive = Alive(name); if (alive.Count == 0) { if (round > 0) System.Threading.Thread.Sleep(700); alive = Alive(name); if (alive.Count == 0) return null; }
                if (round == 0) first.UnionWith(alive); else foreach (int pid in alive) cameBack |= !first.Contains(pid);
                foreach (int pid in alive)
                {
                    IntPtr h = Native.OpenProcess(Native.TERMINATE | Native.QUERY_LTD, false, pid);
                    if (h == IntPtr.Zero) { int c = Marshal.GetLastWin32Error(); if (c != 87) why = Reason(c); continue; }
                    if (Critical(h)) why = "Windows marks it as critical"; else if (!Native.TerminateProcess(h, 1)) { int c = Marshal.GetLastWin32Error(); if (c != 5 || Alive(name).Contains(pid)) why = Reason(c); }
                    Native.CloseHandle(h);
                }
                for (int i = 0; i < 15 && Alive(name).Count > 0; i++) System.Threading.Thread.Sleep(100);
                if (round == 1) foreach (int pid in Alive(name)) if (first.Contains(pid) && why != "Windows marks it as critical") Run("taskkill.exe", "/F /T /PID " + pid);
            }
            List<int> left = Alive(name); if (left.Count == 0) { System.Threading.Thread.Sleep(cameBack ? 1500 : 300); left = Alive(name); } if (left.Count == 0) return null; bool stuck = left.Exists(first.Contains);
            if (!stuck && cameBack) return g.Title + " closed, but something opened it again right away. That's usually its launcher or a background service. End the launcher first, or stop its service on the Services page.";
            return g.Title + " is still running" + (why != null ? ": " + why : ". Windows didn't say why") + ".";
        }
        static string Reason(int code) { return code == 5 ? "Windows denied access. Anti-cheat, antivirus and some system apps protect themselves" : new Win32Exception(code).Message.TrimEnd('.'); }
        static List<int> Alive(string name)
        {
            var r = new List<int>(); foreach (Process p in Process.GetProcessesByName(name)) using (p) { bool gone = false; try { gone = p.HasExited; } catch { } if (!gone) r.Add(p.Id); } return r;
        }
        static readonly HashSet<long> frozen = new HashSet<long>();
        static long Key(Proc p) { return p.Create ^ ((long)p.Pid << 40); }
        public static bool IsFrozen(Proc p) { lock (frozen) return frozen.Contains(Key(p)); }
        public static string Suspend(AppGroup g)
        {
            string r = Each(g, Native.SUSPEND | Native.QUERY, h => Native.NtSuspendProcess(h) == 0);
            if (r != null) { Each(g, Native.SUSPEND | Native.QUERY, h => Native.NtResumeProcess(h) == 0); return r; } // never leave an app half frozen
            lock (frozen) foreach (Proc p in g.Procs) frozen.Add(Key(p)); return null;
        }
        public static string Resume(AppGroup g) { lock (frozen) foreach (Proc p in g.Procs) frozen.Remove(Key(p)); return Each(g, Native.SUSPEND | Native.QUERY, h => Native.NtResumeProcess(h) == 0); }

        public static string SetCpu(AppGroup g, string level)
        {
            uint cls = level == "High" ? 0x80u : level == "Low" ? 0x40u : 0x20u;
            return Each(g, Native.SET_INFO | Native.QUERY, h =>
            {
                bool ok = Native.SetPriorityClass(h, cls);
                try { var t = new Native.PowerThrottle(); t.Version = 1; t.ControlMask = level == "Low" ? 1u : 0u; t.StateMask = level == "Low" ? 1u : 0u; Native.SetProcessInformation(h, 4, ref t, 12); } catch { }
                return ok;
            });
        }

        // min/max of 0 means "not set". Limits are on physical RAM; anything above a cap is moved to the page file.
        public static bool SetRam(Proc p, long min, long max)
        {
            IntPtr h;
            try { h = Open(p, Native.SET_QUOTA | Native.QUERY); } catch (Win32Exception) { return false; }
            try
            {
                if (Critical(h)) return false;
                uint f = (min > 0 ? 1u : 2u) | (max > 0 ? 4u : 8u);
                long lo = min > 0 ? min : 204800, hi = max > 0 ? max : Math.Max(1413120, lo + (64L << 20));
                if (hi <= lo) hi = lo + (1 << 20);
                return Native.SetProcessWorkingSetSizeEx(h, new IntPtr(lo), new IntPtr(hi), f);
            }
            finally { Native.CloseHandle(h); }
        }

        static string Sys(string rel) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), rel); }
        public static string Run(string exe, string args)
        {
            try
            {
                var si = new ProcessStartInfo(Sys(exe), args); si.UseShellExecute = false; si.CreateNoWindow = true; si.RedirectStandardError = true; si.RedirectStandardOutput = true;
                using (Process p = Process.Start(si))
                {
                    var sb = new StringBuilder(); p.ErrorDataReceived += (o, e) => { if (e.Data != null) sb.AppendLine(e.Data); }; p.BeginErrorReadLine();
                    string so = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(30000)) return "Windows took too long to respond.";
                    p.WaitForExit();
                    if (p.ExitCode == 0) return null;
                    string t = (sb.ToString().Trim().Length > 0 ? sb.ToString() : so).Trim();
                    int nl = t.IndexOf('\n'); if (nl > 0) t = t.Substring(0, nl).Trim();
                    return t.Length > 0 ? t : exe + " failed with code " + p.ExitCode + ".";
                }
            }
            catch (Exception e) { return e.Message; }
        }

        static string Q(string s) { return "'" + s.Replace("'", "''").Replace("\u2018", "\u2018\u2018").Replace("\u2019", "\u2019\u2019") + "'"; }

        const string QosKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\QoS";
        // Windows ignores per-app upload limits and priority on home networks until this is set. It is read when the PC starts.
        static bool HomeQosOn() { try { object v = Microsoft.Win32.Registry.GetValue(QosKey, "Do not use NLA", null); return v != null && v.ToString() == "1"; } catch { return false; } }
        public static bool NeedsRestart;

        // mode: "", High, Limit, Block. Replaces whatever Void set for this app before.
        public static string SetNet(string exe, string path, string mode, int upKbps)
        {
            string qos = Q("Void " + exe), fw = Q("Void block " + exe);
            var c = new StringBuilder("$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';try{");
            c.Append("Get-NetQosPolicy -ErrorAction SilentlyContinue|Where-Object{$_.Name -eq " + qos + "}|Remove-NetQosPolicy -Confirm:$false;");
            c.Append("Get-NetFirewallRule -DisplayName " + fw + " -ErrorAction SilentlyContinue|Where-Object{$_.DisplayName -eq " + fw + "}|Remove-NetFirewallRule;");
            if (mode == "High") c.Append("New-NetQosPolicy -Name " + qos + " -AppPathNameMatchCondition " + Q(exe) + " -NetworkProfile All -DSCPAction 46|Out-Null;");
            if (mode == "Limit") c.Append("New-NetQosPolicy -Name " + qos + " -AppPathNameMatchCondition " + Q(exe) + " -NetworkProfile All -ThrottleRateActionBitsPerSecond " + (Math.Max(8, upKbps) * 1000L) + "|Out-Null;");
            if (mode == "Block")
            {
                if (path == null) return "Void can't find where " + exe + " is installed, so it can't block it.";
                foreach (string d in new[] { "Outbound", "Inbound" }) c.Append("New-NetFirewallRule -DisplayName " + fw + " -Direction " + d + " -Action Block -Program " + Q(path) + "|Out-Null;");
            }
            // Look again, so a setting Windows quietly dropped is never reported as saved.
            if (mode == "High" || mode == "Limit") c.Append("if(-not(Get-NetQosPolicy -ErrorAction SilentlyContinue|Where-Object{$_.Name -eq " + qos + "})){throw 'Windows did not keep the setting.'};");
            if (mode == "Block") c.Append("if(@(Get-NetFirewallRule -DisplayName " + fw + "|Where-Object{$_.Enabled -eq 'True'}).Count -lt 2){throw 'Windows Firewall did not keep the block.'};if(@(Get-NetFirewallProfile|Where-Object{$_.Enabled -eq 'False'}).Count -eq 3){throw 'Windows Firewall is turned off, so nothing can be blocked.'};");
            if ((mode == "High" || mode == "Limit") && !HomeQosOn()) { Microsoft.Win32.Registry.SetValue(QosKey, "Do not use NLA", "1", Microsoft.Win32.RegistryValueKind.String); NeedsRestart = true; }
            c.Append("}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}");
            return Run("WindowsPowerShell\\v1.0\\powershell.exe", "-NoProfile -NonInteractive -Command \"" + c.ToString().Replace("\"", "\\\"") + "\"");
        }
    }
}
