using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VoidApp
{
    // Runs Void's real code against throwaway programs on a real copy of Windows. Used by the GitHub workflow, not part of the app.
    static class SelfTest
    {
        static int failed; static readonly List<string> lines = new List<string>();
        static void Check(string what, bool ok, string detail) { if (!ok) failed++; string l = (ok ? "PASS " : "FAIL ") + what + " (" + detail + ")"; lines.Add(l); Console.WriteLine(l); }
        static void Info(string s) { lines.Add("INFO " + s); Console.WriteLine("INFO " + s); }
        static string dir = AppDomain.CurrentDomain.BaseDirectory;
        static Process Kid(string exe, string args) { string p = Path.Combine(dir, exe); if (!File.Exists(p)) File.Copy(Process.GetCurrentProcess().MainModule.FileName, p); return Process.Start(new ProcessStartInfo(p, args) { UseShellExecute = false, CreateNoWindow = true }); }
        static long Ws(params Process[] ps) { long t = 0; foreach (Process p in ps) { p.Refresh(); t += p.WorkingSet64; } return t >> 20; }
        static double Cpu(Process p, int ms) { p.Refresh(); double a = p.TotalProcessorTime.TotalMilliseconds; Thread.Sleep(ms); p.Refresh(); return p.TotalProcessorTime.TotalMilliseconds - a; }
        static AppGroup Find(Sampler s, string exe) { s.Sample(); Thread.Sleep(300); return s.Sample().Apps.Find(g => g.Name == exe); }

        static int Main(string[] a)
        {
            if (a.Length > 0 && a[0] == "ram") { var b = new byte[400 << 20]; var r = new Random(); while (true) { for (int i = 0; i < b.Length; i += 4096) b[i]++; Thread.Sleep(5); } }
            if (a.Length > 0 && a[0] == "hog") { var l = new List<byte[]>(); try { while (true) { var m = new Native.MemStatus(); m.Length = 64; Native.GlobalMemoryStatusEx(ref m); if (l.Count > 0 && m.AvailPage < 3UL << 30) break; var b = new byte[256 << 20]; for (int i = 0; i < b.Length; i += 4096) b[i] = 1; l.Add(b); } } catch (OutOfMemoryException) { } while (true) { foreach (var b in l) for (int i = 0; i < b.Length; i += 4096) b[i]++; } }
            if (a.Length > 0 && a[0] == "guard") { while (true) { if (Process.GetProcessesByName("Phoenix").Length == 0) Process.Start(new ProcessStartInfo(Path.Combine(dir, "Phoenix.exe"), "idle") { UseShellExecute = false }); Thread.Sleep(50); } }
            if (a.Length > 0 && a[0] == "idle") { Thread.Sleep(600000); return 0; }
            if (a.Length > 0 && a[0] == "uploop") { while (true) { Upload(40000000); Thread.Sleep(50); } }
            if (a.Length > 0 && a[0] == "uplate") { return Upload(int.Parse(a[1])); }
            if (a.Length > 0 && a[0] == "up") return Upload(int.Parse(a[1]));
            try { Run(); } catch (Exception e) { Check("test run finished", false, e.ToString()); }
            File.WriteAllLines(Path.Combine(dir, "results.txt"), lines.ToArray()); return failed;
        }
        // Prints upload speed in kilobits per second, or -1 when the internet can't be reached.
        static int Upload(int bytes)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; ServicePointManager.Expect100Continue = false; var q = (HttpWebRequest)WebRequest.Create("https://speed.cloudflare.com/__up"); q.Method = "POST"; q.ContentLength = bytes; q.AllowWriteStreamBuffering = false; q.Timeout = q.ReadWriteTimeout = 60000; q.ContentType = "application/octet-stream";
                Stopwatch w; using (Stream s = q.GetRequestStream()) { w = Stopwatch.StartNew(); var b = new byte[16384]; for (int n = 0; n < bytes; n += b.Length) s.Write(b, 0, Math.Min(b.Length, bytes - n)); } using (q.GetResponse()) { }
                Console.WriteLine((long)(bytes * 8.0 / w.Elapsed.TotalMilliseconds)); return 0;
            }
            catch (Exception e) { Console.WriteLine("-1 " + e.Message); return 1; }
        }
        static int Speed(int bytes) { return Speed("up", bytes); }
        static int Speed(string how, int bytes)
        {
            string p = Path.Combine(dir, "NetKid.exe"); if (!File.Exists(p)) File.Copy(Process.GetCurrentProcess().MainModule.FileName, p);
            using (Process k = Process.Start(new ProcessStartInfo(p, how + " " + bytes) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })) { string o = k.StandardOutput.ReadToEnd().Trim(); k.WaitForExit(); Info("NetKid says " + o); return int.Parse(o.Split(' ')[0]); }
        }

        static void Run()
        {
            Native.EnablePrivileges(); Info(Environment.OSVersion.ToString()); var sam = new Sampler();
            // ---- seeing and ending apps
            Process v1 = Kid("Victim.exe", "ram"), v2 = Kid("Victim.exe", "ram"); Thread.Sleep(3000); AppGroup g = Find(sam, "Victim.exe");
            Check("sees both copies of a program", g != null && g.Procs.Count == 2, g == null ? "not found" : g.Procs.Count + " found"); if (g == null) return;
            foreach (Proc p in g.Procs) { IntPtr h = Native.OpenProcess(Native.QUERY_LTD, false, p.Pid); long c, e, k, u; Native.GetProcessTimes(h, out c, out e, out k, out u); Native.CloseHandle(h); Info("start time difference " + (c - p.Create) + " ticks"); }
            Check("CPU and RAM readings", g.Cpu > 0.5 && g.Ram > 700L << 20, Fmt.Pct(g.Cpu) + ", " + Fmt.Bytes(g.Ram));

            string err = Actions.Suspend(g); double cf = Cpu(v1, 1500); AppGroup fz = Find(sam, "Victim.exe"); Check("freeze", err == null && cf < 20 && fz.Suspended, err ?? cf + " ms CPU while frozen");
            err = Actions.Resume(g); cf = 0; for (int i = 0; i < 10 && cf < 30; i++) cf += Cpu(v1, 1500); Check("unfreeze", err == null && cf >= 30, err ?? cf + " ms CPU after");

            // ---- RAM
            var cfg = new Config(); var rules = new Rules(cfg); var rule = new AppRule { Exe = "Victim.exe", Title = "Victim", CapMB = 300 }; rules.Set(rule); long before = Ws(v1, v2), peak = 0; string bad = null;
            for (int i = 0; i < 6; i++) { bad = rules.Enforce(sam.Sample()) ?? bad; Thread.Sleep(700); } for (int i = 0; i < 10; i++) { peak = Math.Max(peak, Ws(v1, v2)); Thread.Sleep(200); }
            Check("RAM limit of 300 MB holds while the app fights it", bad == null && peak <= 320, bad ?? "was " + before + " MB, peak after " + peak + " MB");
            rules.Set(new AppRule { Exe = "Victim.exe", Title = "Victim" }); bad = rules.Enforce(sam.Sample()); Thread.Sleep(6000); long after = Ws(v1, v2); Check("RAM reset gives it back", bad == null && after > 600, bad ?? after + " MB");
            rules.Set(new AppRule { Exe = "Victim.exe", Title = "Victim", ReserveMB = 512 }); bad = null; for (int i = 0; i < 3; i++) { bad = rules.Enforce(sam.Sample()) ?? bad; Thread.Sleep(300); }
            // Same program twice: one with RAM kept for it, one without. Both sit frozen while another app eats all the memory.
            Process ct = Kid("Control.exe", "ram"); Thread.Sleep(2500); AppGroup cg = Find(sam, "Control.exe"); Actions.Suspend(g); Actions.Suspend(cg); Process hog = Kid("Hog.exe", "hog"); Thread.Sleep(45000); long kept = Ws(v1, v2), lost = Ws(ct); hog.Kill(); hog.WaitForExit(); Actions.Resume(g); Actions.End(cg);
            Check("RAM kept for an app survives another app eating it all", bad == null && kept >= 480, bad ?? kept + " MB kept of 512; the same app without it was left with " + lost + " MB"); rules.Set(new AppRule { Exe = "Victim.exe", Title = "Victim" }); rules.Enforce(sam.Sample());
            rules.Set(new AppRule { Exe = "Victim.exe", Title = "Victim", Cpu = "High" }); rules.Enforce(sam.Sample()); v1.Refresh(); Check("CPU priority", v1.PriorityClass == ProcessPriorityClass.High, v1.PriorityClass.ToString());

            err = Actions.End(Find(sam, "Victim.exe")); Check("End app", err == null && Process.GetProcessesByName("Victim").Length == 0, err ?? "all gone");
            Process ph = Kid("Phoenix.exe", "idle"), gd = Kid("Guard.exe", "guard"); Thread.Sleep(1000); err = Actions.End(Find(sam, "Phoenix.exe")); Check("End app notices a relaunch", err != null && err.Contains("opened it again"), err ?? "claimed success"); gd.Kill(); Thread.Sleep(200); foreach (Process p in Process.GetProcessesByName("Phoenix")) p.Kill();

            // ---- internet
            sam.Start(); Thread.Sleep(3000); int free = Speed(20000000); double seen = 0; int looks = 0; bool on = false; Process nk = Kid("NetKid.exe", "uploop"); Snapshot prev = null;
            for (int i = 0; i < 100; i++) { Thread.Sleep(200); Snapshot q = sam.Last; if (q == null || q == prev) continue; prev = q; on = q.NetPerApp; AppGroup n = q.Apps.Find(x => x.Name == "NetKid.exe"); if (n != null) { looks++; seen = Math.Max(seen, n.Up); } } nk.Kill();
            Check("per-app internet use is measured", seen > 100000, Fmt.Rate(seen) + ", tracking on: " + on + ", readings with the app open: " + looks); string kid = Path.Combine(dir, "NetKid.exe");
            // Limits placed on the program itself, with no Windows QoS policy present.
            sam.Rules = rules; rules.Watch();
            // The app times its own upload, starting the moment it opens.
            foreach (int cap in new[] { 1000, 3000, 8000, 2000, 5000, 1000, 3000, 8000, 2000, 5000 })
            {
                rules.Set(new AppRule { Exe = "NetKid.exe", Title = "NetKid", Net = "Limit", UpKbps = cap }); double total = 0; bool go = true; var w = new Thread(() => { Snapshot last = null; while (go) { Snapshot q = sam.Last; if (q != null && q != last) { last = q; AppGroup n = q.Apps.Find(x => x.Name == "NetKid.exe"); if (n != null) total += n.Up; } Thread.Sleep(50); } }); w.Start();
                int bytes = cap * 125 * 6; int own = Speed("uplate", bytes); Thread.Sleep(1200); go = false; w.Join(); Info("cap " + cap + ": app timed itself at " + own + " Kbps; it sent " + bytes / 1000 + " KB and Void counted " + (total / 1000).ToString("0") + " KB"); Check("upload limit of " + cap + " Kbps without Windows QoS", own > cap * 0.7 && own < cap * 1.25, "app measured " + own + " Kbps");
            }
            Process me = Process.GetCurrentProcess(); sam.Rules = null; sam.Idle = true; Thread.Sleep(3000); Info("cost of watching for limited apps: " + (Cpu(me, 5000) / 50).ToString("0.0") + "% of one core"); sam.Idle = false; sam.Rules = rules; Thread.Sleep(1500);
            rules.Set(new AppRule { Exe = "NetKid.exe", Title = "NetKid", Net = "High" }); Process hk = Kid("NetKid.exe", "idle"); Thread.Sleep(3000); Snapshot hs = sam.Last; AppGroup ha = hs.Apps.Find(x => x.Name == "NetKid.exe"); Check("priority without Windows QoS", ha != null && !rules.NetRefused(ha), ha == null ? "app not seen" : "ok"); hk.Kill(); hk.WaitForExit();
            // Reset while the app is open and limited.
            rules.Set(new AppRule { Exe = "NetKid.exe", Title = "NetKid", Net = "Limit", UpKbps = 1000 }); Process lk = Kid("NetKid.exe", "uploop"); Thread.Sleep(5000); double open = 0, held = sam.Last.Apps.Find(x => x.Name == "NetKid.exe").Up * 8 / 1000; rules.Set(new AppRule { Exe = "NetKid.exe", Title = "NetKid" }); Snapshot prev2 = null;
            for (int i = 0; i < 60; i++) { Thread.Sleep(200); Snapshot q = sam.Last; if (q == prev2) continue; prev2 = q; AppGroup n = q.Apps.Find(x => x.Name == "NetKid.exe"); if (n != null) open = Math.Max(open, n.Up * 8 / 1000); }
            Check("reset lifts it from a running app", held < 2500 && open > 4000, held.ToString("0") + " Kbps before, " + open.ToString("0") + " after"); lk.Kill(); lk.WaitForExit(); sam.Rules = null; rules.Release();
            err = Actions.SetNet("NetKid.exe", kid, "Limit", 2000); Check("lasting upload limit where Windows supports it", err == null && Actions.Lasts, err ?? "ok"); Thread.Sleep(3000); int slow = Speed(1500000); bool works = slow > 0 && slow < 3500; Info("upload limit without a restart: " + (works ? "WORKS" : "NOT YET") + ", free " + free + " Kbps, limited to 2000 gave " + slow + " Kbps");
            err = Actions.SetNet("NetKid.exe", kid, "High", 0); Check("lasting high priority where Windows supports it", err == null && Actions.Lasts, err ?? "ok");
            err = Actions.SetNet("NetKid.exe", kid, "Block", 0); Thread.Sleep(1500); int blocked = Speed(200000); Check("block cuts the app off", err == null && blocked < 0, err ?? "result " + blocked);
            err = Actions.SetNet("NetKid.exe", kid, "", 0); Thread.Sleep(1500); int back = Speed(5000000); Check("internet reset gives it back", err == null && back > 3500, err ?? back + " Kbps"); sam.Stop();

            // ---- shortcut and hardware
            using (var f = new Form()) { bool ok = Native.RegisterHotKey(f.Handle, 1, 0x4004, 0x76); Check("Shift+F7 can be registered", ok, ok ? "ok" : "error " + Marshal.GetLastWin32Error()); if (ok) Native.UnregisterHotKey(f.Handle, 1); }
            Hardware.Load(); Hardware.PollGpus(); var hw = Hardware.GpuGroups(); hw.AddRange(Hardware.Groups); foreach (SpecGroup x in hw) { var t = new List<string>(); foreach (Spec q in x.Specs) t.Add(q.K + "=" + q.V); Info(x.Kind + " " + x.Title + ": " + string.Join("; ", t.ToArray())); }
            Check("hardware details", Hardware.Groups.Count >= 5, Hardware.Groups.Count + " groups"); Info("startup entries " + Startup.List(cfg).Count + ", services " + Services.List().Count);
        }
    }
}
