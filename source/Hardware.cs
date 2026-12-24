using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VoidApp
{
    class Spec { public string K, V; public Spec(string k, string v) { K = k; V = v; } }
    class SpecGroup
    {
        public string Title, Kind; public List<Spec> Specs = new List<Spec>();
        public void Add(string k, string v) { if (!string.IsNullOrEmpty(v) && v.Trim().Length > 0) Specs.Add(new Spec(k, v.Trim())); }
    }
    class GpuInfo
    {
        public string Name; public uint LuidLo; public int LuidHi; public uint Handle; public long Dedicated, Shared; public IntPtr Nv;
        public double Temp, Watts, WattLimit, CoreMhz, MemMhz, MaxCore, MaxMem, PowerPct; public int FanRpm, FanPct;
        public string PcieNow;
        public List<Spec> Static = new List<Spec>();
    }

    static class Hardware
    {
        public static List<GpuInfo> Gpus = new List<GpuInfo>();
        public static List<SpecGroup> Groups = new List<SpecGroup>();
        public static long MaxVram; public static volatile bool Ready; static bool nvml;

        public static double BaseMhz() { try { return Convert.ToDouble(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0)); } catch { return 0; } }
        static string Reg(string key, string val) { try { object o = Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, val, null); return o == null ? null : o.ToString().Trim(); } catch { return null; } }
        static void Try(Action a) { try { a(); } catch (Exception e) { Program.Log(e); } }

        public static void Load()
        {
            Try(LoadGpus); Try(LoadNvml);
            foreach (GpuInfo g in Gpus) MaxVram = Math.Max(MaxVram, g.Dedicated);
            var smbios = new List<byte[]>(); var strs = new List<string[]>(); Try(() => ReadSmbios(smbios, strs));
            Try(() => Cpu(smbios, strs)); Try(() => Memory(smbios, strs)); Try(Disks); Try(Screens); Try(Network); Try(() => Machine(smbios, strs));
            Ready = true;
        }

        // ---- graphics
        static int Query(uint h, int type, IntPtr data, int size)
        {
            IntPtr q = Marshal.AllocHGlobal(24);
            Marshal.WriteInt32(q, 0, (int)h); Marshal.WriteInt32(q, 4, type); Marshal.WriteIntPtr(q, 8, data); Marshal.WriteInt64(q, 16, size);
            int r = Native.D3DKMTQueryAdapterInfo(q); Marshal.FreeHGlobal(q); return r;
        }
        static IntPtr Zeroed(int n) { IntPtr p = Marshal.AllocHGlobal(n); for (int i = 0; i < n; i++) Marshal.WriteByte(p, i, 0); return p; }

        static void LoadGpus()
        {
            IntPtr arr = Zeroed(20 * 32), e = Zeroed(16);
            Marshal.WriteInt32(e, 0, 32); Marshal.WriteIntPtr(e, 8, arr);
            int n = 0; try { if (Native.D3DKMTEnumAdapters2(e) == 0) n = Marshal.ReadInt32(e, 0); } catch (EntryPointNotFoundException) { }
            for (int i = 0; i < n; i++)
            {
                IntPtr a = new IntPtr(arr.ToInt64() + i * 20); var g = new GpuInfo();
                g.Handle = (uint)Marshal.ReadInt32(a, 0); g.LuidLo = (uint)Marshal.ReadInt32(a, 4); g.LuidHi = Marshal.ReadInt32(a, 8);
                IntPtr reg = Zeroed(2080), seg = Zeroed(24);
                if (Query(g.Handle, 8, reg, 2080) == 0) g.Name = Marshal.PtrToStringUni(reg);
                if (Query(g.Handle, 3, seg, 24) == 0) { g.Dedicated = Marshal.ReadInt64(seg, 0); g.Shared = Marshal.ReadInt64(seg, 16); }
                Marshal.FreeHGlobal(reg); Marshal.FreeHGlobal(seg);
                bool dup = Gpus.Exists(x => x.LuidLo == g.LuidLo && x.LuidHi == g.LuidHi);
                if (dup || string.IsNullOrEmpty(g.Name) || g.Name.Contains("Basic Render")) { Native.D3DKMTCloseAdapter(ref g.Handle); continue; }
                Gpus.Add(g);
            }
            Marshal.FreeHGlobal(arr); Marshal.FreeHGlobal(e);
            const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(cls))
                if (k != null) foreach (string sub in k.GetSubKeyNames())
                {
                    if (sub.Length != 4) continue;
                    using (RegistryKey d = k.OpenSubKey(sub))
                    {
                        if (d == null) continue; string name = d.GetValue("DriverDesc") as string; if (name == null) continue;
                        GpuInfo g = Gpus.Find(x => x.Name == name);
                        if (g == null)
                        {
                            if (n > 0) continue;
                            g = new GpuInfo(); g.Name = name; Gpus.Add(g);
                        }
                        object mem = d.GetValue("HardwareInformation.qwMemorySize"); if (g.Dedicated == 0 && mem is long) g.Dedicated = (long)mem;
                        if (g.Static.Count > 0) continue;
                        Add(g, "Maker", d.GetValue("ProviderName") as string); Add(g, "Driver version", d.GetValue("DriverVersion") as string);
                        Add(g, "Driver date", d.GetValue("DriverDate") as string);
                    }
                }
            Gpus.Sort((x, y) => y.Dedicated.CompareTo(x.Dedicated));
        }
        static void Add(GpuInfo g, string k, string v) { if (!string.IsNullOrEmpty(v)) g.Static.Add(new Spec(k, v)); }

        static void LoadNvml()
        {
            if (!Gpus.Exists(x => x.Name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)) return;
            // Load only from the system folder so a stray nvml.dll beside the app is never used.
            if (Native.LoadLibraryExW(Path.Combine(Environment.SystemDirectory, "nvml.dll"), IntPtr.Zero, 0) == IntPtr.Zero) return;
            uint n; if (Native.nvmlInit_v2() != 0 || Native.nvmlDeviceGetCount_v2(out n) != 0) return;
            nvml = true; var drv = new StringBuilder(96); Native.nvmlSystemGetDriverVersion(drv, 96);
            for (uint i = 0; i < n; i++)
            {
                IntPtr d; var nm = new StringBuilder(128); uint v;
                if (Native.nvmlDeviceGetHandleByIndex_v2(i, out d) != 0 || Native.nvmlDeviceGetName(d, nm, 128) != 0) continue;
                GpuInfo g = Gpus.Find(x => x.Nv == IntPtr.Zero && Clean(x.Name) == Clean(nm.ToString())); if (g == null) continue;
                g.Nv = d; Add(g, "NVIDIA driver", drv.ToString());
                if (Native.nvmlDeviceGetNumGpuCores(d, out v) == 0) Add(g, "CUDA cores", v.ToString("N0"));
                if (Native.nvmlDeviceGetMemoryBusWidth(d, out v) == 0) Add(g, "Memory bus", v + "-bit");
                var b = new StringBuilder(64); if (Native.nvmlDeviceGetVbiosVersion(d, b, 64) == 0) Add(g, "Video BIOS", b.ToString());
                if (Native.nvmlDeviceGetMaxClockInfo(d, 0, out v) == 0) g.MaxCore = v;
                if (Native.nvmlDeviceGetMaxClockInfo(d, 2, out v) == 0) g.MaxMem = v;
            }
        }
        static string Clean(string s) { return s.ToUpperInvariant().Replace("NVIDIA", "").Replace(" ", ""); }

        // Called only while the Hardware page is open: asking a laptop GPU for its sensors keeps it from sleeping.
        public static void PollGpus()
        {
            foreach (GpuInfo g in Gpus)
            {
                if (g.Handle != 0)
                {
                    IntPtr p = Zeroed(64);
                    try
                    {
                        if (Query(g.Handle, 62, p, 64) == 0)
                        {
                            g.FanRpm = Marshal.ReadInt32(p, 48); g.PowerPct = Marshal.ReadInt32(p, 52) / 10.0; g.Temp = Marshal.ReadInt32(p, 56) / 10.0;
                            g.MemMhz = Marshal.ReadInt64(p, 8) / 1e6; if (g.Nv == IntPtr.Zero) g.MaxMem = Marshal.ReadInt64(p, 16) / 1e6;
                        }
                    }
                    catch { }
                    Marshal.FreeHGlobal(p);
                    if (g.Nv == IntPtr.Zero)
                    {
                        p = Zeroed(64);
                        try { if (Query(g.Handle, 61, p, 56) == 0) { g.CoreMhz = Marshal.ReadInt64(p, 8) / 1e6; g.MaxCore = Marshal.ReadInt64(p, 16) / 1e6; } } catch { }
                        Marshal.FreeHGlobal(p);
                    }
                }
                if (nvml && g.Nv != IntPtr.Zero)
                    try
                    {
                        uint v, w;
                        if (Native.nvmlDeviceGetTemperature(g.Nv, 0, out v) == 0) g.Temp = v;
                        g.Watts = Native.nvmlDeviceGetPowerUsage(g.Nv, out v) == 0 ? v / 1000.0 : 0;
                        if (Native.nvmlDeviceGetEnforcedPowerLimit(g.Nv, out v) == 0) g.WattLimit = v / 1000.0;
                        if (Native.nvmlDeviceGetClockInfo(g.Nv, 0, out v) == 0) g.CoreMhz = v;
                        if (Native.nvmlDeviceGetClockInfo(g.Nv, 2, out v) == 0) g.MemMhz = v;
                        if (Native.nvmlDeviceGetFanSpeed(g.Nv, out v) == 0) g.FanPct = (int)v;
                        if (Native.nvmlDeviceGetCurrPcieLinkGeneration(g.Nv, out v) == 0 && Native.nvmlDeviceGetCurrPcieLinkWidth(g.Nv, out w) == 0) g.PcieNow = "Gen " + v + ", " + w + " lanes";
                    }
                    catch { }
            }
        }

        public static List<SpecGroup> GpuGroups()
        {
            var r = new List<SpecGroup>();
            foreach (GpuInfo g in Gpus)
            {
                var s = new SpecGroup(); s.Kind = "GPU"; s.Title = g.Name;
                if (g.Temp > 0) s.Add("Temperature", g.Temp.ToString("0") + " \u00B0C");
                if (g.CoreMhz > 0) s.Add("Core clock", g.CoreMhz.ToString("0") + (g.MaxCore > 0 ? " of " + g.MaxCore.ToString("0") : "") + " MHz");
                if (g.MemMhz > 0) s.Add("Memory clock", g.MemMhz.ToString("0") + (g.MaxMem > 0 ? " of " + g.MaxMem.ToString("0") : "") + " MHz");
                if (g.Watts > 0) s.Add("Power draw", g.Watts.ToString("0") + (g.WattLimit > 0 ? " of " + g.WattLimit.ToString("0") : "") + " W"); else if (g.PowerPct > 0) s.Add("Power draw", g.PowerPct.ToString("0") + "% of limit");
                if (g.FanRpm > 0) s.Add("Fan", g.FanRpm + " RPM"); else if (g.FanPct > 0) s.Add("Fan", g.FanPct + "%");
                if (g.Dedicated > 0) s.Add("VRAM", Fmt.Bytes(g.Dedicated)); if (g.Shared > 0) s.Add("Can borrow from RAM", Fmt.Bytes(g.Shared));
                s.Add("PCIe link now", g.PcieNow);
                s.Specs.AddRange(g.Static); r.Add(s);
            }
            return r;
        }

        // ---- everything else, read from the PC's own firmware tables
        static void ReadSmbios(List<byte[]> outb, List<string[]> outs)
        {
            const uint sig = 0x52534D42; uint n = Native.GetSystemFirmwareTable(sig, 0, null, 0); if (n < 8) return;
            byte[] b = new byte[n]; Native.GetSystemFirmwareTable(sig, 0, b, n);
            int at = 8, end = Math.Min(b.Length, 8 + BitConverter.ToInt32(b, 4));
            while (at + 4 <= end)
            {
                int len = b[at + 1]; if (len < 4 || at + len > end) break;
                var rec = new byte[len]; Array.Copy(b, at, rec, 0, len); int p = at + len; var ss = new List<string>();
                while (p < end && b[p] != 0) { int q = p; while (q < end && b[q] != 0) q++; ss.Add(Encoding.ASCII.GetString(b, p, q - p).Trim()); p = q + 1; }
                if (ss.Count == 0) p++; p++;
                outb.Add(rec); outs.Add(ss.ToArray()); if (rec[0] == 127) break; at = p;
            }
        }
        static string Str(byte[] r, string[] s, int off) { if (off >= r.Length) return null; int i = r[off]; string v = i > 0 && i <= s.Length ? s[i - 1] : null; return v == null || v.StartsWith("To Be Filled") || v == "Default string" ? null : v; }
        static int W(byte[] r, int o) { return o + 1 < r.Length ? BitConverter.ToUInt16(r, o) : 0; }

        static void Cpu(List<byte[]> t, List<string[]> s)
        {
            var g = new SpecGroup(); g.Kind = "CPU"; g.Title = Reg(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "Processor";
            int cores = 0;
            for (int i = 0; i < t.Count; i++) if (t[i][0] == 4 && t[i].Length > 0x25)
                {
                    int c = t[i][0x23]; if (c == 255 && t[i].Length > 0x2B) c = W(t[i], 0x2A); cores += c;
                    if (g.Specs.Count == 0) { g.Add("Socket", Str(t[i], s[i], 4)); }
                }
            if (cores > 0) g.Specs.Insert(0, new Spec("Cores", cores.ToString()));
            g.Specs.Insert(cores > 0 ? 1 : 0, new Spec("Threads", Environment.ProcessorCount.ToString()));
            if (BaseMhz() > 0) g.Add("Base speed", (BaseMhz() / 1000).ToString("0.00") + " GHz");
            g.Add("Maker", (Reg(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "VendorIdentifier") ?? "").Replace("GenuineIntel", "Intel").Replace("AuthenticAMD", "AMD"));
            Groups.Add(g);
        }
        static void Memory(List<byte[]> t, List<string[]> s)
        {
            var m = new Native.MemStatus(); m.Length = 64; Native.GlobalMemoryStatusEx(ref m);
            var g = new SpecGroup(); g.Kind = "RAM"; g.Title = Fmt.Bytes(m.TotalPhys) + " usable memory"; int slots = 0, used = 0;
            for (int i = 0; i < t.Count; i++) if (t[i][0] == 17)
                {
                    slots++; byte[] r = t[i]; long mb = W(r, 0x0C); if (mb == 0 || mb == 0xFFFF) continue;
                    if (mb == 0x7FFF && r.Length > 0x1F) mb = BitConverter.ToInt32(r, 0x1C); else if ((mb & 0x8000) != 0) mb = (mb & 0x7FFF) / 1024;
                    used++; int speed = W(r, 0x20); if (speed == 0) speed = W(r, 0x15);
                    string type = r.Length > 0x12 ? DdrName(r[0x12]) : "";
                    g.Add(Str(r, s[i], 0x10) ?? "Stick " + used, (Fmt.MB((int)mb) + " " + type + (speed > 0 ? " at " + speed + " MT/s" : "") + " " + Str(r, s[i], 0x17) + " " + Str(r, s[i], 0x1A)).Replace(".0 GB", " GB").Trim());
                }
            if (slots > 0) g.Add("Slots", used + " of " + slots + " used");
            Groups.Add(g);
        }
        static string DdrName(int t) { switch (t) { case 0x18: return "DDR3"; case 0x1A: return "DDR4"; case 0x1B: return "LPDDR"; case 0x1C: return "LPDDR2"; case 0x1D: return "LPDDR3"; case 0x1E: return "LPDDR4"; case 0x22: return "DDR5"; case 0x23: return "LPDDR5"; default: return ""; } }

        static void Disks()
        {
            var g = new SpecGroup(); g.Kind = "DISK"; g.Title = "Storage";
            for (int i = 0; i < 16; i++)
            {
                IntPtr h = Native.CreateFileW(@"\\.\PhysicalDrive" + i, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h.ToInt64() == -1) continue;
                try
                {
                    byte[] o = new byte[1024]; int n; string name = "Drive " + i, bus = "";
                    if (Native.DeviceIoControl(h, 0x2D1400, new byte[12], 12, o, o.Length, out n, IntPtr.Zero))
                    {
                        string v = Ansi(o, BitConverter.ToInt32(o, 12)), p = Ansi(o, BitConverter.ToInt32(o, 16)); if ((v + p).Trim().Length > 0) name = (v + " " + p).Trim();
                        int bt = BitConverter.ToInt32(o, 28); bus = bt == 17 ? "NVMe" : bt == 11 ? "SATA" : bt == 7 ? "USB" : bt == 8 ? "RAID" : "";
                    }
                    byte[] geo = new byte[256]; string size = "";
                    if (Native.DeviceIoControl(h, 0x700A0, null, 0, geo, geo.Length, out n, IntPtr.Zero)) size = Fmt.Bytes(BitConverter.ToInt64(geo, 24));
                    g.Add(name, (size + " " + bus).Trim());
                }
                finally { Native.CloseHandle(h); }
            }
            foreach (DriveInfo d in DriveInfo.GetDrives()) try { if (d.IsReady && d.DriveType == DriveType.Fixed) g.Add("Drive " + d.Name.TrimEnd('\\'), Fmt.Bytes(d.TotalFreeSpace) + " free of " + Fmt.Bytes(d.TotalSize)); } catch { }
            Groups.Add(g);
        }
        static string Ansi(byte[] b, int off) { if (off <= 0 || off >= b.Length) return ""; int e = off; while (e < b.Length && b[e] != 0) e++; return Encoding.ASCII.GetString(b, off, e - off).Trim(); }

        static void Screens()
        {
            var g = new SpecGroup(); g.Kind = "SCREEN"; g.Title = "Displays"; int i = 0;
            foreach (Screen sc in Screen.AllScreens)
            {
                byte[] dm = new byte[220]; BitConverter.GetBytes((ushort)220).CopyTo(dm, 68); i++;
                if (!Native.EnumDisplaySettingsW(sc.DeviceName, -1, dm)) continue;
                int w = BitConverter.ToInt32(dm, 172), h = BitConverter.ToInt32(dm, 176), hz = BitConverter.ToInt32(dm, 184), best = hz;
                for (int m = 0; m < 2000; m++) { byte[] x = new byte[220]; BitConverter.GetBytes((ushort)220).CopyTo(x, 68); if (!Native.EnumDisplaySettingsW(sc.DeviceName, m, x)) break; if (BitConverter.ToInt32(x, 172) == w && BitConverter.ToInt32(x, 176) == h) best = Math.Max(best, BitConverter.ToInt32(x, 184)); }
                g.Add("Display " + i + (sc.Primary ? " (main)" : ""), w + " x " + h + " at " + hz + " Hz");
                if (best > hz) g.Add("Faster refresh available", best + " Hz, set it in Windows display settings");
            }
            Groups.Add(g);
        }
        static void Network()
        {
            var g = new SpecGroup(); g.Kind = "NET"; g.Title = "Network";
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                g.Add(n.Name, n.Description + (n.Speed > 0 ? ", link speed " + Fmt.Kbps((int)Math.Min(int.MaxValue, n.Speed / 1000)) : ""));
            }
            Groups.Add(g);
        }
        static void Machine(List<byte[]> t, List<string[]> s)
        {
            var g = new SpecGroup(); g.Kind = "PC"; g.Title = "This PC";
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i][0] == 1) { g.Add("Model", Str(t[i], s[i], 4) + " " + Str(t[i], s[i], 5)); }
                if (t[i][0] == 2 && !g.Specs.Exists(x => x.K == "Motherboard")) g.Add("Motherboard", Str(t[i], s[i], 4) + " " + Str(t[i], s[i], 5));
                if (t[i][0] == 0) g.Add("BIOS", Str(t[i], s[i], 5) + " " + Str(t[i], s[i], 8));
            }
            const string cv = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"; int build; int.TryParse(Reg(cv, "CurrentBuild"), out build);
            string os = Reg(cv, "ProductName") ?? "Windows"; if (build >= 22000) os = os.Replace("Windows 10", "Windows 11");
            g.Add("Windows", os + " " + Reg(cv, "DisplayVersion") + (build > 0 ? " (build " + build + ")" : ""));
            PowerStatus p = SystemInformation.PowerStatus;
            if ((p.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0 && p.BatteryLifePercent <= 1) g.Add("Battery", (p.BatteryLifePercent * 100).ToString("0") + "% when Void opened");
            Groups.Add(g);
        }
    }
}
