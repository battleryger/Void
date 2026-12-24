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
        static IntPtr Open(Proc p, uint access)
        {
            IntPtr h = Native.OpenProcess(access | Native.QUERY_LTD, false, p.Pid);
            if (h == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            long c, e, k, u;
            if (Native.GetProcessTimes(h, out c, out e, out k, out u) && p.Create != 0 && c != p.Create) { Native.CloseHandle(h); throw new Win32Exception(87); }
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

        public static string End(AppGroup g) { return Each(g, Native.TERMINATE | Native.QUERY, h => Native.TerminateProcess(h, 1)); }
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
            c.Append("}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}");
            return Run("WindowsPowerShell\\v1.0\\powershell.exe", "-NoProfile -NonInteractive -Command \"" + c.ToString().Replace("\"", "\\\"") + "\"");
        }
    }
}
