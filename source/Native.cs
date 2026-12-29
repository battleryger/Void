using System;
using System.Runtime.InteropServices;
using System.Text;

namespace VoidApp
{
    // Every Windows API that Void calls. All of these are user-mode calls made with administrator rights.
    static class Native
    {
        [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        [DllImport("ntdll.dll")] public static extern int NtQueryInformationProcess(IntPtr h, int cls, ref int val, int len, IntPtr ret);
        [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool K32EnumProcesses([Out] int[] ids, int bytes, out int used);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetProcessTimes(IntPtr h, out long c, out long e, out long k, out long u);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetPriorityClass(IntPtr h, uint cls);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetProcessWorkingSetSizeEx(IntPtr h, IntPtr min, IntPtr max, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int len);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottle p, int size);
        [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("kernel32.dll")] public static extern uint GetSystemFirmwareTable(uint sig, uint id, byte[] buf, uint size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateFileW(string n, uint a, uint s, IntPtr sec, uint d, uint f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inb, int inl, byte[] outb, int outl, out int ret, IntPtr ov);

        // Network limits placed directly on a running process. Needs no Windows QoS service and no restart.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateJobObjectW(IntPtr sec, string name);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetInformationJobObject(IntPtr job, int cls, ref NetRate r, int size);
        [StructLayout(LayoutKind.Sequential)] public struct NetRate { public ulong MaxBytesPerSecond; public uint Flags; public byte Dscp; }
        [StructLayout(LayoutKind.Sequential)] public struct PowerThrottle { public uint Version, ControlMask, StateMask; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MemStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, Ext; }

        public const uint TERMINATE = 1, SUSPEND = 0x800, SET_QUOTA = 0x100, SET_INFO = 0x200, QUERY = 0x400, QUERY_LTD = 0x1000;

        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint a, out IntPtr t);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValueW(string s, string n, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr t, bool dis, ref TokPriv p, int l, IntPtr a, IntPtr b);
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TokPriv { public int Count; public long Luid; public int Attr; }

        public static void EnablePrivileges()
        {
            IntPtr t;
            if (!OpenProcessToken(GetCurrentProcess(), 0x28, out t)) return;
            foreach (string n in new[] { "SeDebugPrivilege", "SeIncreaseWorkingSetPrivilege", "SeIncreaseBasePriorityPrivilege", "SeIncreaseQuotaPrivilege" })
            {
                TokPriv p = new TokPriv(); p.Count = 1; p.Attr = 2;
                if (LookupPrivilegeValueW(null, n, out p.Luid)) AdjustTokenPrivileges(t, false, ref p, 0, IntPtr.Zero, IntPtr.Zero);
            }
            CloseHandle(t);
        }

        // Performance counters
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhOpenQueryW(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] public static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref int size, ref int count, IntPtr buf);

        // Event tracing (per-app internet use)
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] public static extern uint StartTraceW(out ulong h, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] public static extern uint ControlTraceW(ulong h, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")] public static extern uint EnableTraceEx2(ulong h, ref Guid prov, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr p);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")] public static extern uint ProcessTrace(ulong[] h, uint n, IntPtr s, IntPtr e);
        [DllImport("advapi32.dll")] public static extern uint CloseTrace(ulong h);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void EventCb(IntPtr rec);

        // Graphics adapters (same source Task Manager uses; works for NVIDIA, AMD and Intel)
        [DllImport("gdi32.dll")] public static extern int D3DKMTEnumAdapters2(IntPtr p);
        [DllImport("gdi32.dll")] public static extern int D3DKMTQueryAdapterInfo(IntPtr p);
        [DllImport("gdi32.dll")] public static extern int D3DKMTCloseAdapter(ref uint h);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettingsW(string dev, int mode, byte[] dm);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, string l);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);

        // NVIDIA extras (nvml.dll ships with the NVIDIA driver; absent on other machines)
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr LoadLibraryExW(string n, IntPtr r, uint f);
        const CallingConvention C = CallingConvention.Cdecl;
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlInit_v2();
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetCount_v2(out uint n);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetName(IntPtr d, StringBuilder s, uint l);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlSystemGetDriverVersion(StringBuilder s, uint l);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetVbiosVersion(IntPtr d, StringBuilder s, uint l);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint t);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetPowerUsage(IntPtr d, out uint mw);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr d, out uint mw);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetClockInfo(IntPtr d, int type, out uint mhz);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetMaxClockInfo(IntPtr d, int type, out uint mhz);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetNumGpuCores(IntPtr d, out uint n);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetMemoryBusWidth(IntPtr d, out uint n);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr d, out uint n);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr d, out uint n);
        [DllImport("nvml.dll", CallingConvention = C)] public static extern int nvmlDeviceGetFanSpeed(IntPtr d, out uint pct);
    }
}
