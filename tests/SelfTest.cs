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
            if (a.Length > 0 && a[0] == "hold") { using (new FileStream(a[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Thread.Sleep(600000); return 0; }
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

        static void Put(string p, int size) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, new byte[size]); }
        static string Junk(string root, out Process inside, out Process outside, string precious)
        {
            Directory.CreateDirectory(root); Put(root + @"\big.bin", 5 << 20); for (int i = 0; i < 50; i++) Put(root + @"\small\s" + i + ".txt", 1000); Put(root + @"\ro.txt", 10); File.SetAttributes(root + @"\ro.txt", FileAttributes.ReadOnly | FileAttributes.Hidden); Put(root + @"\save.dat", 100);
            string deep = root; for (int i = 0; i < 12; i++) deep += @"\a_rather_long_folder_name_" + i; Actions.Run("cmd.exe", "/c mkdir \"\\\\?\\" + deep + "\""); Disk.FindData fd; IntPtr h = Native.CreateFileW(Disk.L(deep + @"\deep.txt"), 0x40000000, 0, IntPtr.Zero, 2, 0, IntPtr.Zero); if (h.ToInt64() != -1) Native.CloseHandle(h);
            Actions.Run("cmd.exe", "/c mklink /J \"" + root + "\\shortcut\" \"" + precious + "\"");
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, root + @"\Game.exe"); inside = Process.Start(new ProcessStartInfo(root + @"\Game.exe", "idle") { UseShellExecute = false, WorkingDirectory = root, CreateNoWindow = true }); outside = Kid("Holder.exe", "hold \"" + root + "\\save.dat\""); Thread.Sleep(1200); return root;
        }
        static void FilesTests()
        {
            string b = Path.Combine(Path.GetPathRoot(dir), "VoidFileTest"), precious = b + @"\precious"; Put(precious + @"\photo.jpg", 3 << 20); Process i1, o1;
            string j = Junk(b + @"\junk", out i1, out o1, precious); long exe = new FileInfo(j + @"\Game.exe").Length; var sc = new DiskScan(new[] { b }); sc.Run(); Node n = sc.Find(j); long want = (5 << 20) + 50 * 1000 + 10 + 100 + exe;
            Check("scan adds sizes up exactly and doesn't follow links", n != null && n.Size == want && n.Count == 55, n == null ? "not found" : n.Size + " of " + want + " bytes, " + n.Count + " files");
            bool plain = false; try { Directory.Delete(j, true); plain = true; } catch { } Check("a normal delete fails on it", !plain && Directory.Exists(j), "as expected, it's in use");
            if (!File.Exists(j + @"\big.bin")) Put(j + @"\big.bin", 5 << 20); var w = Stopwatch.StartNew(); Removal r = Remover.Delete(j, true, false, IntPtr.Zero); i1.WaitForExit(2000); o1.WaitForExit(2000);
            Check("delete closes the apps and removes the folder", r.Error == null && !r.AfterRestart && !Disk.Exists(j) && i1.HasExited && o1.HasExited, (r.Error ?? "gone") + ", closed " + string.Join("+", r.Closed.ToArray()) + ", " + w.ElapsedMilliseconds + " ms"); Check("what a link points to survives", File.Exists(precious + @"\photo.jpg"), "photo still there");
            Process i2, o2; string k = Junk(b + @"\junk2", out i2, out o2, precious); foreach (string d in Directory.GetDirectories(k, "a_rather*")) Remover.Delete(d, true, false, IntPtr.Zero); r = null; var t = new Thread(() => r = Remover.Delete(k, true, true, IntPtr.Zero)); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(60000); Check("Recycle Bin works on a folder in use", r != null && r.Error == null && !Disk.Exists(k) && File.Exists(precious + @"\photo.jpg"), r == null ? "timed out" : r.Error ?? "moved, closed " + string.Join("+", r.Closed.ToArray()));
            Put(b + @"\one.dat", 2 << 20); Process o3 = Kid("Holder.exe", "hold \"" + b + "\\one.dat\""); Thread.Sleep(1000); r = Remover.Delete(b + @"\one.dat", false, false, IntPtr.Zero); Check("a single locked file", r.Error == null && !File.Exists(b + @"\one.dat"), r.Error ?? "gone");
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), me = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); var bad = new List<string>(); int asked = 0;
            foreach (string p in new[] { "C:", "C:\\", win, win + @"\System32", win.ToUpper() + @"\explorer.exe", win + @"\System32\drivers\etc", pf, pf + " (x86)", @"C:\PROGRA~1", @"C:\PROGRA~1\COMMON~1", @"C:\ProgramData", @"C:\ProgramData\Microsoft\Windows", @"C:\Users", me, me + @"\Desktop", me + @"\AppData", me + @"\AppData\Local", me + @"\Documents", me + @"\Downloads", me + @"\NTUSER.DAT", @"C:\Users\Public", @"C:\System Volume Information", @"C:\pagefile.sys", @"C:\$Recycle.Bin", @"C:\Recovery", pf + @"\WindowsApps\x", b + @"\..\Windows", win + "\\" + new string('a', 200) + "\\" + new string('b', 200), dir.TrimEnd('\\'), @"\\server\share\x" }) { asked++; if (Remover.Guard(p) == null) bad.Add(p); }
            Check("Windows and personal folders are off limits", bad.Count == 0, bad.Count == 0 ? "all " + asked + " refused" : "NOT refused: " + string.Join(", ", bad.ToArray())); r = Remover.Delete(win + @"\System32\drivers", true, false, IntPtr.Zero); Check("delete itself refuses too", r.Error != null && Directory.Exists(win + @"\System32\drivers"), r.Error ?? "?");
            foreach (string p in new[] { @"C:\Games\X", me + @"\Downloads\big.zip", me + @"\AppData\Local\SomeGame", pf + @"\SomeApp", win + @"\Temp\x", me + @"\AppData\Local\Temp\a~1.tmp" }) if (Remover.Guard(p) != null) bad.Add(p + ": " + Remover.Guard(p)); Check("ordinary things are allowed", bad.Count == 0, bad.Count == 0 ? "6 of 6" : string.Join(", ", bad.ToArray()));
            string wide = Environment.GetEnvironmentVariable("VOID_FULL_SCAN") == "1" ? Path.GetPathRoot(win) : win; var full = new DiskScan(new[] { wide }); full.Run(); var di = new DriveInfo(Path.GetPathRoot(win)); Info(wide + ": " + full.Files.ToString("N0") + " files, " + Fmt.Bytes(full.Bytes) + " (Windows says " + Fmt.Bytes(di.TotalSize - di.TotalFreeSpace) + " used) in " + full.Time.Elapsed.TotalSeconds.ToString("0.0") + " s, " + (GC.GetTotalMemory(true) >> 20) + " MB memory"); Check("scans hundreds of thousands of files", full.Files > 50000 && full.Biggest(10).Count == 10, full.Biggest(1)[0].Path); Check("installed apps", Installed.List(full).Count > 3, Installed.List(full).Count + " found");
            Remover.Delete(b, true, false, IntPtr.Zero); Check("cleans up", !Directory.Exists(b), "");
        }

        static string Acf(string id, string name, string dir) { return "\"AppState\"\n{\n\t\"appid\"\t\t\"" + id + "\"\n\t\"name\"\t\t\"" + name + "\"\n\t\"StateFlags\"\t\t\"4\"\n\t\"installdir\"\t\t\"" + dir + "\"\n\t\"UserConfig\"\n\t{\n\t}\n}\n"; }
        // A made-up Steam and Epic with every situation that matters, including a game deleted from one drive and installed on another.
        static void GhostTests()
        {
            string b = Path.Combine(Path.GetPathRoot(dir), "VoidGhostTest"), s1 = b + @"\Steam", s2 = b + @"\DriveD\SteamLibrary", s3 = b + @"\Forgotten", ep = b + @"\EpicList", eg = b + @"\Epic Games"; if (Directory.Exists(b)) Directory.Delete(b, true);
            Action<string, string> game = (lib, name) => Put(lib + @"\steamapps\common\" + name + @"\data.pak", 3 << 20); Action<string, string, string, string> acf = (lib, id, name, d) => { Directory.CreateDirectory(lib + @"\steamapps"); File.WriteAllText(lib + @"\steamapps\appmanifest_" + id + ".acf", Acf(id, name, d)); };
            game(s1, "Good Game"); acf(s1, "100", "Good Game", "good game"); game(s1, "Moved Game"); game(s2, "Moved Game"); acf(s2, "200", "Moved Game", "Moved Game"); game(s1, "Dead Game"); game(s1, "Twice"); acf(s1, "300", "Twice", "Twice"); game(s2, "Twice"); acf(s2, "300", "Twice", "Twice"); game(s1, "Steamworks Shared");
            Put(s1 + @"\steamapps\shadercache\999\x.bin", 2 << 20); Put(s1 + @"\steamapps\shadercache\100\x.bin", 2 << 20); Put(s1 + @"\steamapps\shadercache\777\x.bin", 2 << 20); Put(s2 + @"\steamapps\workshop\content\888\m.bin", 2 << 20); game(s3, "Forgotten Game"); acf(s3, "400", "Forgotten Game", "Forgotten Game");
            File.WriteAllText(s1 + @"\steamapps\libraryfolders.vdf", ("\"libraryfolders\"\n{\n\"0\"\n{\n\"path\" \"" + s1.Replace("\\", "\\\\") + "\"\n\"apps\"\n{\n\"100\" \"1\"\n}\n}\n\"1\"\n{\n\"path\" \"" + s2.Replace("\\", "\\\\") + "\"\n\"apps\"\n{\n\"200\" \"1\"\n\"300\" \"1\"\n}\n}\n\"2\"\n{\n\"path\" \"Q:\\\\Unplugged\"\n\"apps\"\n{\n\"777\" \"1\"\n}\n}\n}\n"));
            Put(eg + @"\Epic Good\.egstore\a.bin", 10); Put(eg + @"\Epic Good\g.pak", 3 << 20); Put(eg + @"\Epic Gone\.egstore\a.bin", 10); Put(eg + @"\Epic Gone\g.pak", 3 << 20); Directory.CreateDirectory(ep); File.WriteAllText(ep + @"\1.item", "{ \"DisplayName\": \"x\", \"InstallLocation\": \"" + (eg + @"\Epic Good").Replace("\\", "\\\\") + "\" }");
            var sc = new DiskScan(new[] { b }); sc.Run(); var got = Ghosts.Find(sc, s1.Replace('\\', '/').ToLowerInvariant(), ep, false); var said = new List<string>(); foreach (Ghost g in got) said.Add(g.N.Path.Substring(b.Length + 1) + "=" + g.Kind); said.Sort(StringComparer.OrdinalIgnoreCase); string all = string.Join("; ", said.ToArray());
            var want = new List<string> { @"Steam\steamapps\common\Moved Game=Old copy", @"Steam\steamapps\common\Twice=Old copy", @"Steam\steamapps\common\Dead Game=Leftover", @"Steam\steamapps\shadercache\999=Leftover", @"DriveD\SteamLibrary\steamapps\workshop\content\888=Leftover", @"Forgotten\steamapps\common\Forgotten Game=Check first", @"Epic Games\Epic Gone=Leftover" }; want.Sort(StringComparer.OrdinalIgnoreCase);
            Check("finds exactly the ghosts", all == string.Join("; ", want.ToArray()), all); Ghost mv = got.Find(g => g.N.Name == "Moved Game"); Check("explains the moved game", mv != null && mv.Why == "Steam runs Moved Game from " + b.Substring(0, 2), mv == null ? "?" : mv.Why);
            if (mv != null) { Removal rm = Remover.Delete(mv.N.Path, true, false, IntPtr.Zero); Check("deleting the ghost leaves the real copy", rm.Error == null && !Directory.Exists(s1 + @"\steamapps\common\Moved Game") && File.Exists(s2 + @"\steamapps\common\Moved Game\data.pak"), rm.Error ?? "ok"); }
            File.WriteAllText(s1 + @"\steamapps\appmanifest_100.acf", "\"AppState\"\n{\n\"appid\" \"10"); sc = new DiskScan(new[] { b }); sc.Run(); got = Ghosts.Find(sc, s1, ep, false); Check("a damaged Steam list means no guesses", !got.Exists(g => g.N.Path.StartsWith(s1, StringComparison.OrdinalIgnoreCase)), got.Count + " elsewhere");
            Remover.Delete(b, true, false, IntPtr.Zero); var pfs = new DiskScan(new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) }); pfs.Run(); var w = Stopwatch.StartNew(); got = Ghosts.Find(pfs); foreach (Ghost g in got) Info("this machine: " + g.N.Path + " = " + g.Kind + ", " + Fmt.Bytes(g.N.Size)); Info("looked up references in " + w.ElapsedMilliseconds + " ms"); Check("never certain about Program Files folders", got.TrueForAll(g => g.Kind == "Check first"), got.Count + " listed"); Check("installed programs aren't ghosts", !got.Exists(g => g.N.Name == "Git" || g.N.Name == "7-Zip" || g.N.Name == "Google" || g.N.Name == "Mozilla Firefox" || g.N.Name == "nodejs"), "ok");
        }

        static void Run()
        {
            Native.EnablePrivileges(); FilesTests(); GhostTests();
            Info(Environment.OSVersion.ToString()); var sam = new Sampler();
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
