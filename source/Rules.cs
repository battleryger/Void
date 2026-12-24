using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace VoidApp
{
    public class AppRule
    {
        public string Exe, Title, Path, Cpu = "Normal", Net = "";
        public int CapMB, ReserveMB, UpKbps = 1000;
        public bool IsEmpty { get { return CapMB == 0 && ReserveMB == 0 && Cpu == "Normal" && Net == ""; } }
        public string Describe()
        {
            var p = new List<string>();
            if (CapMB > 0) p.Add("RAM capped at " + Fmt.MB(CapMB));
            if (ReserveMB > 0) p.Add(Fmt.MB(ReserveMB) + " RAM kept for it");
            if (Cpu != "Normal") p.Add(Cpu.ToLower() + " CPU priority");
            if (Net == "High") p.Add("high internet priority");
            if (Net == "Limit") p.Add("upload limited to " + Fmt.Kbps(UpKbps));
            if (Net == "Block") p.Add("internet blocked");
            string s = string.Join(", ", p.ToArray());
            return s.Length == 0 ? "No limits" : char.ToUpper(s[0]) + s.Substring(1);
        }
    }
    public class RemovedStartup { public string Place, Name, Value, Kind, Title; }
    public class Config
    {
        public List<AppRule> Rules = new List<AppRule>();
        public List<RemovedStartup> Removed = new List<RemovedStartup>();
        public bool CloseToTray, Motion = true;
        public int Hotkey = 0x10000 | 0x76; // Shift + F7

        public static string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Void");
        static string File1 { get { return System.IO.Path.Combine(Dir, "settings.xml"); } }
        public static Config Load()
        {
            try { using (var f = File.OpenRead(File1)) return (Config)new XmlSerializer(typeof(Config)).Deserialize(f); }
            catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
            catch (Exception e) { Program.Log(e); try { File.Copy(File1, File1 + ".bad", true); } catch { } }
            return new Config();
        }
        public void Save()
        {
            Directory.CreateDirectory(Dir); string t = File1 + ".tmp";
            using (var f = File.Create(t)) new XmlSerializer(typeof(Config)).Serialize(f, this);
            if (File.Exists(File1)) File.Delete(File1); File.Move(t, File1);
        }
    }

    // Applies saved RAM and CPU limits to apps whenever they are running. Internet limits live in Windows itself.
    class Rules
    {
        readonly Config cfg;
        class Done { public bool Bad, NetBad, High; public int Kbps; public IntPtr Job; public DateTime Born; public long Min = -1, Max = -1; public string Cpu; }
        readonly Dictionary<long, Done> done = new Dictionary<long, Done>();
        public Rules(Config c) { cfg = c; }
        public AppRule Find(string exe)
        {
            lock (cfg) foreach (AppRule r in cfg.Rules) if (string.Equals(r.Exe, exe, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }
        public void Set(AppRule r)
        {
            lock (cfg)
            {
                cfg.Rules.RemoveAll(x => string.Equals(x.Exe, r.Exe, StringComparison.OrdinalIgnoreCase));
                if (!r.IsEmpty) cfg.Rules.Add(r);
                cfg.Save();
            }
        }
        static long Key(Proc p) { return p.Create ^ ((long)p.Pid << 40); }

        // Splits an app-wide amount between its processes by how much each one is using.
        public static long Share(long total, long ws, long sum, int n)
        {
            long floor = Math.Min(16L << 20, total / Math.Max(1, n));
            long free = Math.Max(0, total - floor * n);
            return floor + (sum > 0 ? (long)(free * ((double)ws / sum)) : free / Math.Max(1, n));
        }

        // An upload limit only covers connections opened after it is placed, so limited apps are caught within a fraction of a second of starting.
        // Processes they start inherit it. Does nothing unless such a limit is saved.
        volatile bool stop;
        public void Watch()
        {
            var t = new System.Threading.Thread(() =>
            {
                var known = new HashSet<int>(); var ids = new int[4096]; string sig = "";
                while (!stop)
                {
                    var want = new Dictionary<string, AppRule>(StringComparer.OrdinalIgnoreCase); string now = "";
                    lock (cfg) foreach (AppRule r in cfg.Rules) if ((r.Net == "Limit" || r.Net == "High") && !Actions.IsProtected(r.Exe)) { want[r.Exe] = r; now += r.Exe + "|"; }
                    if (now != sig) { sig = now; known.Clear(); }
                    if (want.Count == 0) { System.Threading.Thread.Sleep(500); continue; }
                    int used; // Listing IDs is nearly free; only processes that are new since last time are looked at.
                    if (Native.K32EnumProcesses(ids, ids.Length * 4, out used))
                    {
                        if (used == ids.Length * 4) { ids = new int[ids.Length * 2]; continue; }
                        var seen = new HashSet<int>(); for (int i = 0; i < used / 4; i++) { seen.Add(ids[i]); if (ids[i] > 4 && !known.Contains(ids[i])) try { Catch(ids[i], want); } catch (Exception e) { Program.Log(e); } }
                        known = seen;
                    }
                    System.Threading.Thread.Sleep(20);
                }
            });
            t.IsBackground = true; t.Name = "limit watch"; t.Priority = System.Threading.ThreadPriority.AboveNormal; t.Start();
        }
        void Catch(int pid, Dictionary<string, AppRule> want)
        {
            IntPtr h = Native.OpenProcess(Native.QUERY_LTD, false, pid); if (h == IntPtr.Zero) return; var p = new Proc(); p.Pid = pid; AppRule r;
            try
            {
                var sb = new System.Text.StringBuilder(1024); int len = sb.Capacity; if (!Native.QueryFullProcessImageNameW(h, 0, sb, ref len)) return;
                p.Name = System.IO.Path.GetFileName(sb.ToString()); long e, k, u; if (!want.TryGetValue(p.Name, out r) || !Native.GetProcessTimes(h, out p.Create, out e, out k, out u)) return;
            }
            finally { Native.CloseHandle(h); }
            lock (done)
            {
                if (stop || done.ContainsKey(Key(p))) return;
                var d = new Done(); d.Cpu = "Normal"; d.Min = d.Max = 0; d.Kbps = r.Net == "Limit" ? r.UpKbps : 0; d.High = r.Net == "High"; d.NetBad = !Actions.SetJob(p, ref d.Job, d.Kbps, d.High); d.Born = DateTime.UtcNow; done[Key(p)] = d;
            }
        }
        // On exit, lift the limits that only Void maintains, so nothing is left stuck on an app.
        public void Release()
        {
            stop = true;
            lock (done) foreach (Done d in done.Values) if (d.Job != IntPtr.Zero) { Actions.SetJob(null, ref d.Job, 0, false); Native.CloseHandle(d.Job); d.Job = IntPtr.Zero; }
        }
        public bool NetRefused(AppGroup g) { lock (done) foreach (Proc p in g.Procs) { Done d; if (done.TryGetValue(Key(p), out d) && d.NetBad) return true; } return false; }
        public bool Refused(AppGroup g) { lock (done) foreach (Proc p in g.Procs) { Done d; if (done.TryGetValue(Key(p), out d) && d.Bad) return true; } return false; }
        public string Enforce(Snapshot s) { lock (done) return EnforceCore(s); }
        string EnforceCore(Snapshot s)
        {
            string problem = null; var live = new HashSet<long>();
            foreach (AppGroup g in s.Apps)
            {
                AppRule r = Find(g.Name);
                foreach (Proc p in g.Procs) live.Add(Key(p));
                bool any = false; foreach (Proc p in g.Procs) any |= done.ContainsKey(Key(p));
                if ((r == null && !any) || g.IsProtected) continue;
                long cap = r == null ? 0 : (long)r.CapMB << 20, res = r == null ? 0 : (long)r.ReserveMB << 20;
                if (cap > 0 && res > cap) res = cap;
                string cpu = r == null ? "Normal" : r.Cpu;
                bool cpuDue = false;
                foreach (Proc p in g.Procs)
                {
                    Done d; if (!done.TryGetValue(Key(p), out d)) { done[Key(p)] = d = new Done(); d.Cpu = "Normal"; d.Min = d.Max = 0; }
                    long max = cap > 0 ? Share(cap, p.WorkingSet, g.WorkingSet, g.Procs.Count) : 0;
                    long min = res > 0 ? Share(res, p.WorkingSet, g.WorkingSet, g.Procs.Count) : 0;
                    if (min > 0 && max > 0) min = Math.Min(min, max - (1 << 20)); if (min < 0) min = 0;
                    if (Moved(d.Min, min) || Moved(d.Max, max))
                    {
                        d.Bad = !Actions.SetRam(p, min, max); if (d.Bad) problem = g.Title + ": Windows refused the RAM setting" + (res > 0 ? ". There may not be enough free RAM to keep that much for it" : "") + ".";
                        d.Min = min; d.Max = max;
                    }
                    if (d.Cpu != cpu) { cpuDue = true; d.Cpu = cpu; }
                }
                int kbps = r != null && r.Net == "Limit" ? r.UpKbps : 0; bool high = r != null && r.Net == "High";
                foreach (Proc p in g.Procs)
                {
                    Done d = done[Key(p)]; if (d.Kbps == kbps && d.High == high) continue; d.Kbps = kbps; d.High = high;
                    d.NetBad = !Actions.SetJob(p, ref d.Job, kbps, high); if (d.NetBad) problem = g.Title + ": Windows refused the internet setting for part of it. Restart " + g.Title + " and it should apply.";
                }
                if (cpuDue) { string e = Actions.SetCpu(g, cpu); if (e != null) problem = e; }
                if (r == null) foreach (Proc p in g.Procs) if (done[Key(p)].Job == IntPtr.Zero) done.Remove(Key(p));
            }
            var dead = new List<long>(); foreach (long k in done.Keys) if (!live.Contains(k) && (DateTime.UtcNow - done[k].Born).TotalSeconds > 6) dead.Add(k);
            foreach (long k in dead) { if (done[k].Job != IntPtr.Zero) Native.CloseHandle(done[k].Job); done.Remove(k); }
            return problem;
        }
        static bool Moved(long a, long b) { return a != b && (a == 0 || b == 0 || Math.Abs(a - b) > Math.Max(a / 10, 4L << 20)); }
    }

    static class Fmt
    {
        static string N(double v) { return v.ToString(v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##"); }
        public static string Bytes(double b)
        {
            if (b <= 0) return "0 MB"; if (b < 1048576) return (b / 1024).ToString("0") + " KB";
            if (b < 1073741824) return (b / 1048576).ToString("0") + " MB"; return (b / 1073741824).ToString(b < 107374182400 ? "0.0" : "0") + " GB";
        }
        public static string MB(int m) { return Bytes((double)m * 1048576); }
        public static string Rate(double b) { double k = b * 8 / 1000; return k < 1 ? "0" : k < 1000 ? k.ToString("0") + " Kbps" : N(k / 1000) + " Mbps"; }
        public static string Kbps(int k) { return k < 1000 ? k + " Kbps" : N(k / 1000.0) + " Mbps"; }
        public static string DiskRate(double b) { return b < 51200 ? "0" : N(b / 1048576) + " MB/s"; }
        public static string Pct(double p) { return p < 0.05 ? "0%" : p < 10 ? p.ToString("0.0") + "%" : p.ToString("0") + "%"; }
    }
}
