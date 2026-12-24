using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace VoidApp
{
    class Proc
    {
        public int Pid, Ppid; public string Name; public long Create;
        public double Cpu, Gpu, Disk, Down, Up; public long Ram, Vram, WorkingSet;
        public bool Suspended;
    }

    class AppGroup
    {
        public string Name, Title, Path; public Image Icon;
        public List<Proc> Procs = new List<Proc>();
        public double Cpu, Gpu, Disk, Down, Up; public long Ram, Vram, WorkingSet;
        public bool Suspended, IsWindows, IsProtected;
        public double Net { get { return Down + Up; } }
    }

    class Snapshot
    {
        public List<AppGroup> Apps = new List<AppGroup>();
        public int ProcCount;
        public double Cpu, CpuMhz, Gpu, Disk, Down, Up; public long RamUsed, RamTotal, VramUsed, VramTotal;
        public bool GpuData, NetPerApp;
        public string Enforcement;
    }

    class FileInfoCache
    {
        class Entry { public string Title; public Image Icon; }
        readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        public void Get(string path, string name, out string title, out Image icon)
        {
            title = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
            icon = null;
            if (path == null) return;
            Entry e;
            if (!map.TryGetValue(path, out e))
            {
                e = new Entry(); e.Title = title;
                try { string d = FileVersionInfo.GetVersionInfo(path).FileDescription; if (!string.IsNullOrEmpty(d) && d.Trim().Length > 1) e.Title = d.Trim(); } catch { }
                try { using (Icon i = Icon.ExtractAssociatedIcon(path)) if (i != null) e.Icon = i.ToBitmap(); } catch { }
                map[path] = e;
            }
            title = e.Title; icon = e.Icon;
        }
    }

    // One wildcard performance counter, read as name -> value.
    class Pdh
    {
        IntPtr q; readonly List<IntPtr> counters = new List<IntPtr>();
        public Pdh() { try { if (Native.PdhOpenQueryW(null, IntPtr.Zero, out q) != 0) q = IntPtr.Zero; } catch { q = IntPtr.Zero; } }
        public int Add(string path)
        {
            IntPtr c = IntPtr.Zero;
            if (q != IntPtr.Zero) try { if (Native.PdhAddEnglishCounterW(q, path, IntPtr.Zero, out c) != 0) c = IntPtr.Zero; } catch { c = IntPtr.Zero; }
            counters.Add(c); return counters.Count - 1;
        }
        public void Collect() { if (q != IntPtr.Zero) try { Native.PdhCollectQueryData(q); } catch { } }
        public List<KeyValuePair<string, double>> Read(int i)
        {
            var r = new List<KeyValuePair<string, double>>();
            if (counters[i] == IntPtr.Zero) return r;
            IntPtr buf = IntPtr.Zero;
            try
            {
                int size = 0, n = 0; const uint fmt = 0x200 | 0x8000; // double, no 100% cap
                uint rc = Native.PdhGetFormattedCounterArrayW(counters[i], fmt, ref size, ref n, IntPtr.Zero);
                if (rc != 0x800007D2 || size <= 0) return r;
                size += 4096; buf = Marshal.AllocHGlobal(size);
                if (Native.PdhGetFormattedCounterArrayW(counters[i], fmt, ref size, ref n, buf) != 0) return r;
                for (int k = 0; k < n; k++)
                {
                    IntPtr p = new IntPtr(buf.ToInt64() + k * 24L);
                    if ((uint)Marshal.ReadInt32(p, 8) > 1) continue;
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16));
                    r.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)), v));
                }
            }
            catch { }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
            return r;
        }
        public double First(int i) { var r = Read(i); return r.Count > 0 ? r[0].Value : 0; }
    }

    // Counts bytes sent and received per process from Windows' own network event stream.
    class NetTrace
    {
        const string Session = "VoidNetTrace";
        static readonly Guid Provider = new Guid("7DD42A49-5329-4832-8DFD-43D979153A88");
        readonly Dictionary<int, long[]> bytes = new Dictionary<int, long[]>();
        ulong session, trace; Native.EventCb cb; public volatile bool Running;

        static IntPtr Props()
        {
            int size = 120 + 1024; IntPtr p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(p, i, 0);
            Marshal.WriteInt32(p, 0, size); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000);
            Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 1);
            Marshal.WriteInt32(p, 116, 120);
            return p;
        }
        static void StopSession() { IntPtr p = Props(); try { Native.ControlTraceW(0, Session, p, 1); } catch { } Marshal.FreeHGlobal(p); }

        public void Start()
        {
            Thread t = new Thread(Run); t.IsBackground = true; t.Name = "net trace"; t.Start();
        }
        void Run()
        {
            try
            {
                StopSession();
                IntPtr p = Props(); uint rc = Native.StartTraceW(out session, Session, p); Marshal.FreeHGlobal(p);
                if (rc != 0) return;
                Guid g = Provider;
                if (Native.EnableTraceEx2(session, ref g, 1, 4, 0x30, 0, 0, IntPtr.Zero) != 0) { StopSession(); return; }
                IntPtr lf = Marshal.AllocHGlobal(448);
                for (int i = 0; i < 448; i += 4) Marshal.WriteInt32(lf, i, 0);
                cb = OnEvent;
                Marshal.WriteIntPtr(lf, 8, Marshal.StringToHGlobalUni(Session));
                Marshal.WriteInt32(lf, 28, 0x100 | 0x10000000);
                Marshal.WriteIntPtr(lf, 424, Marshal.GetFunctionPointerForDelegate(cb));
                trace = Native.OpenTraceW(lf);
                if (trace == ulong.MaxValue || trace == 0xFFFFFFFF) { StopSession(); return; }
                Running = true;
                Native.ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
            Running = false;
        }
        void OnEvent(IntPtr rec)
        {
            int id = (ushort)Marshal.ReadInt16(rec, 40), dir;
            switch (id)
            {
                case 10: case 26: case 42: case 58: dir = 1; break; // sent
                case 11: case 27: case 43: case 59: dir = 0; break; // received
                default: return;
            }
            if ((ushort)Marshal.ReadInt16(rec, 86) < 8) return;
            IntPtr d = Marshal.ReadIntPtr(rec, 96);
            int pid = Marshal.ReadInt32(d, 0); long n = (uint)Marshal.ReadInt32(d, 4);
            lock (bytes) { long[] b; if (!bytes.TryGetValue(pid, out b)) bytes[pid] = b = new long[2]; b[dir] += n; }
        }
        public Dictionary<int, long[]> Take()
        {
            lock (bytes) { var r = new Dictionary<int, long[]>(bytes); bytes.Clear(); return r; }
        }
        public void Stop() { if (session != 0) StopSession(); }
    }

    class Sampler
    {
        class Prev { public long Cpu, Io, Create; }
        Dictionary<int, Prev> prev = new Dictionary<int, Prev>();
        readonly Dictionary<long, string> paths = new Dictionary<long, string>();
        readonly FileInfoCache files = new FileInfoCache();
        readonly NetTrace net = new NetTrace();
        readonly Pdh pdh = new Pdh();
        readonly int cGpu, cDed, cAdp, cPerf, cDisk;
        readonly Stopwatch sw = Stopwatch.StartNew();
        long lastTicks, lastRx = -1, lastTx; int bufSize = 1 << 20;
        readonly int cores = Environment.ProcessorCount;
        readonly double baseMhz;
        readonly string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        public event Action<Snapshot> Updated;
        public Rules Rules; volatile bool stop; bool idle;
        // While Void is hidden it only does what saved limits need: fewer readings, no graphics counters.
        public bool Idle { get { return idle; } set { if (idle == value) return; idle = value; if (!value) wake.Set(); } }
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        public Snapshot Last;

        public Sampler()
        {
            cGpu = pdh.Add("\\GPU Engine(*)\\Utilization Percentage");
            cDed = pdh.Add("\\GPU Process Memory(*)\\Dedicated Usage");
            cAdp = pdh.Add("\\GPU Adapter Memory(*)\\Dedicated Usage");
            cPerf = pdh.Add("\\Processor Information(_Total)\\% Processor Performance");
            cDisk = pdh.Add("\\PhysicalDisk(_Total)\\Disk Bytes/sec");
            baseMhz = Hardware.BaseMhz();
        }
        public void Start()
        {
            net.Start();
            Thread t = new Thread(Loop); t.IsBackground = true; t.Name = "sampler"; t.Start();
        }
        public void Stop() { stop = true; wake.Set(); net.Stop(); }
        public void Refresh() { wake.Set(); }

        void Loop()
        {
            while (!stop)
            {
                try
                {
                    Snapshot s = Sample();
                    if (Rules != null) s.Enforcement = Rules.Enforce(s);
                    Last = s;
                    Action<Snapshot> u = Updated; if (u != null) u(s);
                }
                catch (Exception e) { Program.Log(e); }
                wake.WaitOne(idle ? 2500 : 1000);
            }
        }

        static int PidOf(string inst)
        {
            if (!inst.StartsWith("pid_")) return -1;
            int e = inst.IndexOf('_', 4), pid;
            return e > 0 && int.TryParse(inst.Substring(4, e - 4), out pid) ? pid : -1;
        }

        public Snapshot Sample()
        {
            var s = new Snapshot();
            long now = sw.ElapsedTicks; double dt = lastTicks == 0 ? 0 : (now - lastTicks) / (double)Stopwatch.Frequency; lastTicks = now;
            if (dt > 0 && dt < 0.05) { dt = 0.05; }
            var mem = new Native.MemStatus(); mem.Length = 64; Native.GlobalMemoryStatusEx(ref mem);
            s.RamTotal = (long)mem.TotalPhys; s.RamUsed = (long)(mem.TotalPhys - mem.AvailPhys);

            if (!idle) pdh.Collect();
            var vram = new Dictionary<int, double>(); var gpu = new Dictionary<int, double>();
            var perEngine = new Dictionary<string, double>(); var total = new Dictionary<string, double>();
            foreach (var kv in pdh.Read(cDed)) { int pid = PidOf(kv.Key); if (pid < 0) continue; double v; vram.TryGetValue(pid, out v); vram[pid] = v + kv.Value; }
            foreach (var kv in pdh.Read(cGpu))
            {
                int pid = PidOf(kv.Key); if (pid < 0) continue; s.GpuData = true;
                double v; perEngine.TryGetValue(kv.Key, out v); perEngine[kv.Key] = v + kv.Value;
                int cut = kv.Key.IndexOf("luid_"); string eng = cut > 0 ? kv.Key.Substring(cut) : kv.Key;
                total.TryGetValue(eng, out v); total[eng] = v + kv.Value;
            }
            foreach (var kv in perEngine) { int pid = PidOf(kv.Key); double v; gpu.TryGetValue(pid, out v); if (kv.Value > v) gpu[pid] = kv.Value; }
            foreach (var kv in total) if (kv.Value > s.Gpu) s.Gpu = kv.Value;
            s.Gpu = Math.Min(100, s.Gpu);
            foreach (var kv in pdh.Read(cAdp)) { s.GpuData = true; if (kv.Value > s.VramUsed) s.VramUsed = (long)kv.Value; }
            s.VramTotal = Hardware.MaxVram;
            double perf = pdh.First(cPerf); s.CpuMhz = perf > 0 ? baseMhz * perf / 100 : baseMhz;
            s.Disk = pdh.First(cDisk);

            var traffic = net.Take(); s.NetPerApp = net.Running;
            var list = ReadProcesses(dt, s);
            s.ProcCount = list.Count;
            var groups = new Dictionary<string, AppGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (Proc p in list)
            {
                double v; if (vram.TryGetValue(p.Pid, out v)) p.Vram = (long)v;
                if (gpu.TryGetValue(p.Pid, out v)) p.Gpu = Math.Min(100, v);
                long[] b; if (dt > 0 && traffic.TryGetValue(p.Pid, out b)) { p.Down = b[0] / dt; p.Up = b[1] / dt; }
                AppGroup g;
                if (!groups.TryGetValue(p.Name, out g)) { groups[p.Name] = g = new AppGroup(); g.Name = p.Name; g.Suspended = true; }
                g.Procs.Add(p); g.Cpu += p.Cpu; g.Gpu = Math.Min(100, g.Gpu + p.Gpu); g.Disk += p.Disk; g.Down += p.Down; g.Up += p.Up;
                g.Ram += p.Ram; g.Vram += p.Vram; g.WorkingSet += p.WorkingSet; g.Suspended &= p.Suspended;
                if (g.Path == null) g.Path = PathOf(p);
            }
            foreach (AppGroup g in groups.Values)
            {
                files.Get(g.Path, g.Name, out g.Title, out g.Icon);
                g.IsProtected = Actions.IsProtected(g.Name);
                g.IsWindows = g.IsProtected || g.Path == null || g.Path.StartsWith(winDir, StringComparison.OrdinalIgnoreCase);
                s.Apps.Add(g);
            }
            NetTotals(s, dt);
            return s;
        }

        string PathOf(Proc p)
        {
            if (p.Pid <= 4) return null;
            long key = p.Create ^ ((long)p.Pid << 40); string path;
            if (paths.TryGetValue(key, out path)) return path;
            if (paths.Count > 5000) paths.Clear();
            IntPtr h = Native.OpenProcess(Native.QUERY_LTD, false, p.Pid);
            if (h != IntPtr.Zero)
            {
                var sb = new StringBuilder(1024); int len = sb.Capacity;
                if (Native.QueryFullProcessImageNameW(h, 0, sb, ref len)) path = sb.ToString();
                Native.CloseHandle(h);
            }
            paths[key] = path; return path;
        }

        void NetTotals(Snapshot s, double dt)
        {
            try
            {
                long rx = 0, tx = 0;
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    IPv4InterfaceStatistics st = n.GetIPv4Statistics(); rx += st.BytesReceived; tx += st.BytesSent;
                }
                if (lastRx >= 0 && dt > 0) { s.Down = Math.Max(0, rx - lastRx) / dt; s.Up = Math.Max(0, tx - lastTx) / dt; }
                lastRx = rx; lastTx = tx;
            }
            catch { }
        }

        List<Proc> ReadProcesses(double dt, Snapshot s)
        {
            var r = new List<Proc>(); var next = new Dictionary<int, Prev>(); IntPtr buf;
            while (true)
            {
                buf = Marshal.AllocHGlobal(bufSize); int need;
                int st = Native.NtQuerySystemInformation(5, buf, bufSize, out need);
                if (st == 0) break;
                Marshal.FreeHGlobal(buf);
                if (st != unchecked((int)0xC0000004)) throw new Exception("Windows did not return the process list (0x" + st.ToString("X") + ").");
                bufSize = Math.Max(bufSize * 2, need + 65536);
            }
            try
            {
                long at = buf.ToInt64(); double busy = 0;
                while (true)
                {
                    IntPtr p = new IntPtr(at); int off = Marshal.ReadInt32(p, 0), threads = Marshal.ReadInt32(p, 4);
                    int pid = (int)Marshal.ReadInt64(p, 80);
                    var x = new Proc(); x.Pid = pid; x.Ppid = (int)Marshal.ReadInt64(p, 88); x.Create = Marshal.ReadInt64(p, 32);
                    int nl = (ushort)Marshal.ReadInt16(p, 56); IntPtr np = Marshal.ReadIntPtr(p, 64);
                    x.Name = np == IntPtr.Zero || nl == 0 ? (pid == 4 ? "System" : "Process " + pid) : Marshal.PtrToStringUni(np, nl / 2);
                    long cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48), io = Marshal.ReadInt64(p, 232) + Marshal.ReadInt64(p, 240);
                    x.WorkingSet = Marshal.ReadInt64(p, 144); x.Ram = Marshal.ReadInt64(p, 8); if (x.Ram <= 0) x.Ram = x.WorkingSet;
                    if (threads > 0)
                    {
                        x.Suspended = true;
                        for (int i = 0; i < threads && x.Suspended; i++)
                        { int b = 256 + i * 80; if (Marshal.ReadInt32(p, b + 68) != 5 || Marshal.ReadInt32(p, b + 72) != 5) x.Suspended = false; }
                    }
                    x.Suspended |= Actions.IsFrozen(x);
                    Prev o;
                    if (dt > 0 && prev.TryGetValue(pid, out o) && o.Create == x.Create)
                    {
                        x.Cpu = Math.Max(0, Math.Min(100, (cpu - o.Cpu) / 1e7 / dt / cores * 100)); x.Disk = Math.Max(0, (io - o.Io) / dt);
                    }
                    var n = new Prev(); n.Cpu = cpu; n.Io = io; n.Create = x.Create; next[pid] = n;
                    if (pid != 0) { r.Add(x); busy += x.Cpu; }
                    if (off == 0) break; at += off;
                }
                s.Cpu = Math.Min(100, busy);
            }
            finally { Marshal.FreeHGlobal(buf); }
            prev = next; return r;
        }
    }
}
