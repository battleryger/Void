using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace VoidApp
{
    static class Disk
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        public struct FindData { public uint Attr; public long C, A, W; public uint SizeHi, SizeLo, Tag, R1; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr FindFirstFileExW(string p, int info, out FindData d, int op, IntPtr f, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool FindNextFileW(IntPtr h, out FindData d);
        [DllImport("kernel32.dll")] public static extern bool FindClose(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern uint GetCompressedFileSizeW(string p, out uint hi);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool DeleteFileW(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool RemoveDirectoryW(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetFileAttributesW(string p, uint a);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern uint GetFileAttributesW(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool MoveFileExW(string a, string b, int f);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] public static extern int RmStartSession(out uint h, int f, StringBuilder key);
        [DllImport("rstrtmgr.dll")] public static extern int RmEndSession(uint h);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] public static extern int RmRegisterResources(uint h, uint n, string[] files, uint a, IntPtr apps, uint s, IntPtr svcs);
        [DllImport("rstrtmgr.dll")] public static extern int RmGetList(uint h, out uint need, ref uint n, [In, Out] RmInfo[] a, ref uint why);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        public struct RmInfo { public int Pid; public long Start; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string App; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service; public int Type; public uint Status, Session; public int Restartable; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ShOp { public IntPtr Wnd; public uint Func; public string From, To; public ushort Flags; public int Aborted; public IntPtr Map; public string Title; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHFileOperationW(ref ShOp op);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBinW(IntPtr w, string root, uint f);

        public const uint DIR = 0x10, REPARSE = 0x400;
        // Lifts the 260-character limit on paths.
        public static string L(string p) { return p.StartsWith(@"\\") ? p : @"\\?\" + p; }
        // Links and junctions point somewhere else. They are never followed: not when measuring, and above all not when deleting.
        public static bool IsLink(uint attr, uint tag) { return (attr & REPARSE) != 0 && (tag & 0x20000000) != 0; }
        public static List<FindData> Read(string dir, out int err)
        {
            var r = new List<FindData>(); FindData d; err = 0; IntPtr h = FindFirstFileExW(L(dir.TrimEnd('\\')) + "\\*", 1, out d, 0, IntPtr.Zero, 2);
            if (h.ToInt64() == -1) { err = Marshal.GetLastWin32Error(); if (err == 2 || err == 3) err = 0; return r; }
            try { do { if (d.Name != "." && d.Name != "..") r.Add(d); } while (FindNextFileW(h, out d)); } finally { FindClose(h); }
            return r;
        }
        public static bool Exists(string p) { return GetFileAttributesW(L(p)) != 0xFFFFFFFF; }
    }

    // A folder, or a file of 1 MB and up. Smaller files are only counted, so a drive with millions of them stays light.
    class Node
    {
        public string Name; public Node Parent; public List<Node> Kids; public bool Dir, Link, Denied, Rest; public volatile bool Gone; public long Size, Count, SmallSize, SmallCount;
        public string Path { get { if (Parent == null) return Name; string p = Parent.Path; return p.EndsWith("\\") ? p + Name : p + "\\" + Name; } }
    }

    class DiskScan
    {
        public readonly List<Node> Drives = new List<Node>(); public volatile bool Stop; public bool Done; public long Files, Bytes, Denied, Target; int pending;
        readonly ConcurrentStack<Node> work = new ConcurrentStack<Node>(); public readonly Stopwatch Time = Stopwatch.StartNew();
        public const long Small = 1 << 20;
        // Launcher marks noticed along the way, for finding ghosts afterwards.
        public readonly ConcurrentBag<Node> SteamApps = new ConcurrentBag<Node>(), EpicMarks = new ConcurrentBag<Node>(), Gog = new ConcurrentBag<Node>(), Ubi = new ConcurrentBag<Node>();

        public DiskScan(IEnumerable<string> roots)
        {
            foreach (string r in roots) { var n = new Node(); n.Name = r; n.Dir = true; Drives.Add(n); }
        }
        public static List<DriveInfo> Ready()
        {
            var r = new List<DriveInfo>(); foreach (DriveInfo d in DriveInfo.GetDrives()) try { if ((d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.IsReady && d.TotalSize > 0) r.Add(d); } catch { } return r;
        }
        public void Run()
        {
            foreach (Node d in Drives) { Interlocked.Increment(ref pending); work.Push(d); }
            var ts = new List<Thread>(); int n = Math.Max(2, Math.Min(8, Environment.ProcessorCount));
            for (int i = 0; i < n; i++) { var t = new Thread(Work); t.IsBackground = true; t.Priority = ThreadPriority.BelowNormal; t.Start(); ts.Add(t); }
            foreach (Thread t in ts) t.Join(); Time.Stop(); Done = true;
        }
        void Work()
        {
            Node n; while (!Stop && Volatile.Read(ref pending) > 0)
            {
                if (!work.TryPop(out n)) { Thread.Sleep(1); continue; }
                try { One(n); } catch (Exception e) { Program.Log(e); } finally { Interlocked.Decrement(ref pending); }
            }
        }
        void One(Node n)
        {
            string path = n.Path; int err; var kids = new List<Node>(); long size = 0, count = 0;
            foreach (Disk.FindData d in Disk.Read(path, out err))
            {
                bool link = Disk.IsLink(d.Attr, d.Tag);
                if ((d.Attr & Disk.DIR) != 0) { var k = new Node(); k.Name = d.Name; k.Parent = n; k.Dir = true; k.Link = link; kids.Add(k); if (!link) { if (string.Equals(d.Name, "steamapps", StringComparison.OrdinalIgnoreCase)) SteamApps.Add(k); else if (string.Equals(d.Name, ".egstore", StringComparison.OrdinalIgnoreCase)) EpicMarks.Add(n); } if (!link) { Interlocked.Increment(ref pending); work.Push(k); } continue; }
                long s = link ? 0 : (long)d.SizeHi << 32 | d.SizeLo; count++;
                if (d.Name.EndsWith(".info", StringComparison.OrdinalIgnoreCase) && d.Name.StartsWith("goggame-", StringComparison.OrdinalIgnoreCase)) Gog.Add(n); else if (string.Equals(d.Name, "uplay_install.manifest", StringComparison.OrdinalIgnoreCase)) Ubi.Add(n);
                if ((d.Attr & 0x401000) != 0) s = 0; // lives in the cloud, takes no room here
                else if ((d.Attr & 0xA00) != 0 && s > 0) { uint hi, lo = Disk.GetCompressedFileSizeW(Disk.L(System.IO.Path.Combine(path, d.Name)), out hi); if (lo != 0xFFFFFFFF || Marshal.GetLastWin32Error() == 0) s = (long)hi << 32 | lo; }
                size += s;
                if (s >= Small) { var k = new Node(); k.Name = d.Name; k.Parent = n; k.Size = s; k.Count = 1; kids.Add(k); } else { n.SmallSize += s; n.SmallCount++; }
            }
            if (err != 0) { n.Denied = true; Interlocked.Increment(ref Denied); }
            lock (n) n.Kids = kids;
            Add(n, size, count); Interlocked.Add(ref Files, count); Interlocked.Add(ref Bytes, size);
        }
        public static void Add(Node n, long size, long count) { for (; n != null; n = n.Parent) { Interlocked.Add(ref n.Size, size); Interlocked.Add(ref n.Count, count); if (n.Gone) break; } } // a scan may still be finishing inside a deleted folder; that no longer counts
        public static void Drop(Node n) { if (n.Parent == null) return; lock (n.Parent) { if (n.Parent.Kids == null || !n.Parent.Kids.Remove(n)) return; } n.Gone = true; Add(n.Parent, -n.Size, -n.Count); }
        public static List<Node> Children(Node n)
        {
            var r = new List<Node>(); lock (n) if (n.Kids != null) r.AddRange(n.Kids);
            if (n.SmallCount > 0) { var s = new Node(); s.Parent = n; s.Rest = true; s.Name = n.SmallCount.ToString("N0") + (n.SmallCount == 1 ? " small file" : " small files"); s.Size = n.SmallSize; s.Count = n.SmallCount; r.Add(s); }
            r.Sort((a, b) => b.Size.CompareTo(a.Size)); return r;
        }
        public List<Node> Biggest(int max)
        {
            var all = new List<Node>(); var q = new List<Node>(Drives);
            while (q.Count > 0) { Node n = q[q.Count - 1]; q.RemoveAt(q.Count - 1); lock (n) if (n.Kids != null) foreach (Node k in n.Kids) if (k.Dir) q.Add(k); else all.Add(k); }
            all.Sort((a, b) => b.Size.CompareTo(a.Size)); if (all.Count > max) all.RemoveRange(max, all.Count - max); return all;
        }
        public Node Find(string path)
        {
            if (string.IsNullOrEmpty(path)) return null; foreach (Node d in Drives)
            {
                if (!path.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)) continue; Node n = d;
                foreach (string part in path.Substring(d.Name.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries)) { Node next = null; lock (n) if (n.Kids != null) next = n.Kids.Find(k => string.Equals(k.Name, part, StringComparison.OrdinalIgnoreCase)); if (next == null) return null; n = next; }
                return n;
            }
            return null;
        }
    }

    class Removal { public string Error; public bool AfterRestart; public List<string> Closed = new List<string>(); }

    static class Remover
    {
        static string F(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
        static bool Same(string a, string b) { return !string.IsNullOrEmpty(b) && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        public static bool Under(string p, string dir) { return !string.IsNullOrEmpty(dir) && p.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }

        // C:\PROGRA~1 and friends are second names for real folders, which would slip past the checks below.
        static bool LongName(ref string p) { if (!ShortName(p)) return true; var sb = new StringBuilder(32768); uint n = GetLongPathNameW(Disk.L(p), sb, (uint)sb.Capacity); if (n == 0) return !Disk.Exists(p); if (n > sb.Capacity) return false; string l = sb.ToString(); p = l.StartsWith(@"\\?\") ? l.Substring(4) : l; return true; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetLongPathNameW(string a, StringBuilder b, uint n);
        static bool ShortName(string p) { foreach (string x in p.Split('\\')) { int i = x.IndexOf('~'); if (i > 0 && i + 1 < x.Length && char.IsDigit(x[i + 1]) && x.Length <= 12) return true; } return false; }
        // Why something must not be deleted, or null when it's fine. Checked again right before deleting.
        public static string Guard(string path)
        {
            string p = path.TrimEnd('\\'); if (p.Contains("/") || (p + "\\").Contains("\\..\\") || (p + "\\").Contains("\\.\\") || (p.IndexOf('~') >= 0 && LongName(ref p) == false)) return "Void can't read that location.";
            if (p.Length <= 2 || p.StartsWith(@"\\")) return "That's a whole drive. Open it and pick what to delete inside.";
            string root = p.Substring(0, 3), rest = p.Substring(3), top = rest.Split('\\')[0].ToLowerInvariant(), sys = F(Environment.SpecialFolder.Windows), needs = "Windows needs this to run, so Void won't delete it.";
            if (Under(p, System.IO.Path.Combine(sys, "Temp"))) return null;
            if (Same(p, sys)) return needs + " It also looks bigger here than it is, because Windows lists many of its files twice.";
            if (Under(p, sys) || (top == "windows" && Disk.Exists(root + @"Windows\System32"))) return needs;
            if (Array.IndexOf(new[] { "system volume information", "recovery", "boot", "efi", "$winreagent", "config.msi", "bootmgr", "bootnxt", "documents and settings", "pagefile.sys", "swapfile.sys", "dumpstack.log.tmp" }, top) >= 0) return needs;
            if (top == "hiberfil.sys") return "This is Windows' sleep file. To remove it, use Run a command with: powercfg /h off";
            if (top == "$recycle.bin") return "That's the Recycle Bin. Use Empty Recycle Bin instead.";
            string pf = F(Environment.SpecialFolder.ProgramFiles), pf86 = F(Environment.SpecialFolder.ProgramFilesX86), pd = F(Environment.SpecialFolder.CommonApplicationData), me = F(Environment.SpecialFolder.UserProfile), users = string.IsNullOrEmpty(me) ? null : System.IO.Path.GetDirectoryName(me);
            foreach (string b in new[] { pf, pf86 })
            {
                if (string.IsNullOrEmpty(b)) continue; foreach (string s in new[] { "WindowsApps", "Common Files", "Windows NT", "Windows Defender", "Windows Defender Advanced Threat Protection", "WindowsPowerShell", "ModifiableWindowsApps" }) if (Same(p, b + "\\" + s) || (Under(p, b + "\\" + s) && s != "Common Files")) return s == "WindowsApps" ? "Microsoft Store apps live here. Remove them from Installed apps in Windows Settings." : needs;
            }
            if (Same(p, pd + @"\Microsoft") || Under(p, pd + @"\Microsoft") || Same(p, pd + @"\Packages")) return needs;
            const string shared = "Lots of things live in this folder. Open it and pick what to delete inside.";
            foreach (string s in new[] { pf, pf86, pd, users, me, F(Environment.SpecialFolder.ApplicationData), F(Environment.SpecialFolder.LocalApplicationData), F(Environment.SpecialFolder.DesktopDirectory), F(Environment.SpecialFolder.MyDocuments), F(Environment.SpecialFolder.MyPictures), F(Environment.SpecialFolder.MyVideos), F(Environment.SpecialFolder.MyMusic), me + @"\Downloads", me + @"\AppData", me + @"\AppData\LocalLow", me + @"\OneDrive", me + @"\AppData\Local\Microsoft", me + @"\AppData\Local\Packages", me + @"\AppData\Roaming\Microsoft", me + @"\AppData\Local\Programs" })
                if (!string.IsNullOrEmpty(s) && s.Length > 3 && (Same(p, s) || Under(s, p))) return shared;
            if (users != null && Under(p, users) && p.Substring(users.Length).Trim('\\').IndexOf('\\') < 0) return "That's a whole Windows account. Open it and pick what to delete inside.";
            if (Under(p, me) && System.IO.Path.GetFileName(p).StartsWith("NTUSER.DAT", StringComparison.OrdinalIgnoreCase)) return needs;
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location; if (Same(p, exe) || Under(exe, p)) return "Void is running from there.";
            return null;
        }
        public static bool InCloud(string p) { foreach (string v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }) { string d = Environment.GetEnvironmentVariable(v); if (!string.IsNullOrEmpty(d) && Under(p, d)) return true; } return false; }

        // ---- finding and closing whatever is in the way
        class User { public int Pid; public string Name, Service; }
        static List<User> RunningFrom(string path, bool dir)
        {
            var r = new List<User>();
            foreach (Process p in Process.GetProcesses()) using (p)
                {
                    IntPtr h = Native.OpenProcess(Native.QUERY_LTD, false, p.Id); if (h == IntPtr.Zero) continue; var sb = new StringBuilder(2048); int n = sb.Capacity; bool ok = Native.QueryFullProcessImageNameW(h, 0, sb, ref n); Native.CloseHandle(h);
                    if (ok && (dir ? Under(sb.ToString(), path) : Same(sb.ToString(), path))) { var u = new User(); u.Pid = p.Id; u.Name = System.IO.Path.GetFileName(sb.ToString()); r.Add(u); }
                }
            return r;
        }
        static List<User> UsersOf(List<string> files)
        {
            var r = new List<User>();
            for (int at = 0; at < files.Count && at < 4000; at += 200)
            {
                uint s; if (Disk.RmStartSession(out s, 0, new StringBuilder(64)) != 0) return r;
                try
                {
                    string[] part = files.GetRange(at, Math.Min(200, files.Count - at)).ToArray(); if (Disk.RmRegisterResources(s, (uint)part.Length, part, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0) continue;
                    uint need = 0, n = 0, why = 0; int rc = Disk.RmGetList(s, out need, ref n, null, ref why);
                    for (int tries = 0; rc == 234 && tries < 5; tries++)
                    {
                        n = need + 4; var a = new Disk.RmInfo[n]; rc = Disk.RmGetList(s, out need, ref n, a, ref why); if (rc != 0) continue;
                        for (int i = 0; i < n; i++) { int pid = a[i].Pid; if (r.Exists(x => x.Pid == pid)) continue; var u = new User(); u.Pid = pid; u.Service = a[i].Type == 3 ? a[i].Service : null; try { using (Process p = Process.GetProcessById(pid)) u.Name = p.ProcessName + ".exe"; } catch { continue; } r.Add(u); }
                    }
                }
                finally { Disk.RmEndSession(s); }
            }
            return r;
        }
        // Closes them. Returns the name of one that wouldn't close, or null.
        static string CloseAll(List<User> us, List<string> closed)
        {
            string stuck = null;
            foreach (User u in us)
            {
                if (u.Pid == Process.GetCurrentProcess().Id) continue;
                if (!string.IsNullOrEmpty(u.Service)) { if (Services.Do(u.Service, true, false) == null) { if (!closed.Contains(u.Service)) closed.Add(u.Service); continue; } }
                if (string.Equals(u.Name, "explorer.exe", StringComparison.OrdinalIgnoreCase)) { continue; } // lets go by itself; closing it would take the taskbar with it
                if (Actions.IsProtected(u.Name) || !Actions.Kill(u.Pid)) { stuck = u.Name; continue; }
                string nice = System.IO.Path.GetFileNameWithoutExtension(u.Name); if (!closed.Contains(nice)) closed.Add(nice);
            }
            return stuck;
        }
        static void Walk(string dir, List<string> files, List<string> dirs, int max)
        {
            var q = new List<string> { dir };
            while (q.Count > 0) { string d = q[q.Count - 1]; q.RemoveAt(q.Count - 1); dirs.Add(d); int e; foreach (Disk.FindData f in Disk.Read(d, out e)) { string p = d.TrimEnd('\\') + "\\" + f.Name; if ((f.Attr & Disk.DIR) != 0) { if (Disk.IsLink(f.Attr, f.Tag)) files.Add(p + "\\"); else q.Add(p); } else files.Add(p); if (files.Count > max) return; } }
        }
        static bool Locked(string f)
        {
            if (f.EndsWith("\\")) return false; IntPtr h = Native.CreateFileW(Disk.L(f), 0x10000, 7, IntPtr.Zero, 3, 0x200000 | 0x2000000, IntPtr.Zero);
            if (h.ToInt64() != -1) { Native.CloseHandle(h); return false; } int e = Marshal.GetLastWin32Error(); return e == 32 || e == 33;
        }
        // Frees a file or folder before anything is touched, so a delete never stops halfway because of an open app.
        public static string Free(string path, bool dir, List<string> closed)
        {
            string stuck = null;
            for (int round = 0; round < 5; round++)
            {
                var us = RunningFrom(path, dir); var files = new List<string>(); if (dir) Walk(path, files, new List<string>(), 400000); else files.Add(path);
                var held = files.FindAll(Locked); if (!dir && held.Count == 0) held.Add(path); foreach (User u in UsersOf(held)) if (!us.Exists(x => x.Pid == u.Pid)) us.Add(u);
                if (us.Count == 0) return held.Count > 0 && Locked(held[0]) ? "" : null;
                stuck = CloseAll(us, closed); Thread.Sleep(250); if (us.TrueForAll(u => string.Equals(u.Name, "explorer.exe", StringComparison.OrdinalIgnoreCase))) return null;
                if (stuck != null && round >= 1) return stuck + " is using it and can't be closed. Anti-cheat, antivirus and Windows' own processes protect themselves.";
            }
            return stuck == null ? "" : stuck + " keeps using it.";
        }

        public static Removal Delete(string path, bool dir, bool recycle, IntPtr owner)
        {
            var r = new Removal(); r.Error = Guard(path); if (r.Error != null) return r;
            uint at = Disk.GetFileAttributesW(Disk.L(path)); if (at == 0xFFFFFFFF) return r; // already gone
            if ((at & Disk.DIR) != 0 && (at & Disk.REPARSE) != 0) { int e; string up = System.IO.Path.GetDirectoryName(path); foreach (Disk.FindData f in Disk.Read(up, out e)) if (string.Equals(f.Name, System.IO.Path.GetFileName(path), StringComparison.OrdinalIgnoreCase) && Disk.IsLink(f.Attr, f.Tag)) { if (!Disk.RemoveDirectoryW(Disk.L(path))) r.Error = Why(Marshal.GetLastWin32Error()); return r; } }
            string held = Free(path, dir, r.Closed); if (!string.IsNullOrEmpty(held)) { r.Error = held; return r; }
            if (recycle)
            {
                if (path.Length > 250) { r.Error = "Its path is too long for the Recycle Bin. Choose Delete for good instead."; return r; }
                for (int i = 0; i < 3; i++)
                {
                    var op = new Disk.ShOp(); op.Wnd = owner; op.Func = 3; op.From = path + "\0\0"; op.Flags = 0x40 | 0x10 | 0x400 | 0x4 | 0x4000; // undo, no prompts, warn only if it can't be undone
                    int rc = Disk.SHFileOperationW(ref op); if (!Disk.Exists(path)) return r; if (op.Aborted != 0 && rc == 0) { r.Error = "Cancelled. Nothing was deleted."; return r; } Free(path, dir, r.Closed); Thread.Sleep(300);
                }
                r.Error = "Windows couldn't move all of it to the Recycle Bin. Choose Delete for good instead."; return r;
            }
            var left = new List<KeyValuePair<string, int>>();
            for (int round = 0; round < 5; round++)
            {
                left.Clear(); Wipe(path, dir, left); if (!Disk.Exists(path)) return r;
                Free(path, dir, r.Closed); var us = UsersOf(left.ConvertAll(x => x.Key).FindAll(x => !x.EndsWith("\\"))); CloseAll(us, r.Closed); Thread.Sleep(200 + 200 * round);
                if (us.Count == 0 && left.Count > 0 && left.TrueForAll(x => x.Value == 5) && round >= 1) break; // permissions, not an open app
            }
            // Still open somewhere that can't be closed: Windows removes those on the next start. Never used to get around permissions.
            int blocked = 0; foreach (var x in left) { string f = x.Key; if (x.Value == 32 || x.Value == 33 || (x.Value == 5 && !f.EndsWith("\\") && UsersOf(new List<string> { f }).Count > 0)) { if (Disk.MoveFileExW(f, null, 4)) { r.AfterRestart = true; continue; } } if (x.Value != 145) blocked++; }
            if (blocked > 0) r.Error = (left.Count > 0 && blocked == left.Count ? "" : "Most of it is gone, but ") + blocked.ToString("N0") + (blocked == 1 ? " item" : " items") + " couldn't be deleted: " + Why(left.Find(x => x.Value != 145).Value) + ".";
            else if (r.AfterRestart && dir) { var dirs = new List<string>(); Walk(path, new List<string>(), dirs, int.MaxValue); dirs.Sort((a, b) => b.Length.CompareTo(a.Length)); foreach (string d in dirs) Disk.MoveFileExW(d, null, 4); }
            else if (!r.AfterRestart && Disk.Exists(path)) r.Error = "Something keeps putting files back in it. End that app first, then try again.";
            return r;
        }
        static string Why(int e) { return e == 5 ? "Windows doesn't allow it, even for administrators" : e == 19 ? "the drive is write-protected" : new Win32Exception(e).Message.TrimEnd('.'); }
        static void Wipe(string path, bool dir, List<KeyValuePair<string, int>> left)
        {
            if (!dir) { One(path, left); return; } var files = new List<string>(); var dirs = new List<string>(); Walk(path, files, dirs, int.MaxValue);
            foreach (string f in files) One(f, left); dirs.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string d in dirs) { if (Disk.RemoveDirectoryW(Disk.L(d))) continue; int e = Marshal.GetLastWin32Error(); if (e == 5) { Disk.SetFileAttributesW(Disk.L(d), Disk.DIR); if (Disk.RemoveDirectoryW(Disk.L(d))) continue; e = Marshal.GetLastWin32Error(); } if (e != 2 && e != 3) left.Add(new KeyValuePair<string, int>(d + "\\", e)); }
        }
        static void One(string f, List<KeyValuePair<string, int>> left)
        {
            if (f.EndsWith("\\")) { if (!Disk.RemoveDirectoryW(Disk.L(f.TrimEnd('\\')))) left.Add(new KeyValuePair<string, int>(f, Marshal.GetLastWin32Error())); return; } // a link: remove it, never what it points to
            if (Disk.DeleteFileW(Disk.L(f))) return; int e = Marshal.GetLastWin32Error(); if (e == 2 || e == 3) return;
            if (e == 5) { Disk.SetFileAttributesW(Disk.L(f), 0x80); if (Disk.DeleteFileW(Disk.L(f))) return; e = Marshal.GetLastWin32Error(); }
            left.Add(new KeyValuePair<string, int>(f, e));
        }
        public static string EmptyBin(IntPtr w) { int rc = Disk.SHEmptyRecycleBinW(w, null, 7); return rc == 0 || rc == unchecked((int)0x8000FFFF) ? null : "Windows couldn't empty the Recycle Bin."; }
    }

    class InstalledApp { public string Name, Maker, Folder, Command, Key; public long Size; public bool Measured; }
    static class Installed
    {
        public static List<InstalledApp> List(DiskScan scan)
        {
            var r = new List<InstalledApp>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in new[] { new { H = RegistryHive.LocalMachine, V = RegistryView.Registry64 }, new { H = RegistryHive.LocalMachine, V = RegistryView.Registry32 }, new { H = RegistryHive.CurrentUser, V = RegistryView.Registry64 } })
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(h.H, h.V)) using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        if (k != null) foreach (string sub in k.GetSubKeyNames()) using (RegistryKey a = k.OpenSubKey(sub))
                                {
                                    if (a == null) continue; string name = a.GetValue("DisplayName") as string, cmd = a.GetValue("UninstallString") as string; object sc = a.GetValue("SystemComponent");
                                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(cmd) || (sc is int && (int)sc == 1) || a.GetValue("ParentKeyName") != null || !seen.Add(name)) continue;
                                    var i = new InstalledApp(); i.Name = name.Trim(); i.Maker = a.GetValue("Publisher") as string ?? ""; i.Command = cmd; i.Key = h.H + "|" + h.V + "|" + sub; i.Folder = ((a.GetValue("InstallLocation") as string) ?? "").Trim('"', ' ').TrimEnd('\\');
                                    object es = a.GetValue("EstimatedSize"); if (es is int) i.Size = (long)(uint)(int)es << 10; Node n = scan == null || i.Folder.Length < 4 ? null : scan.Find(i.Folder); if (n != null && n.Size > 0 && Remover.Guard(i.Folder) == null) { i.Size = n.Size; i.Measured = true; } r.Add(i);
                                }
                }
                catch (Exception e) { Program.Log(e); }
            return r;
        }
        // Closes the app, then starts its own uninstaller, which also cleans up shortcuts and settings a plain delete would leave behind.
        public static string Remove(InstalledApp i, List<string> closed)
        {
            if (i.Folder.Length > 3 && Directory.Exists(i.Folder) && Remover.Guard(i.Folder) == null) { string e = Remover.Free(i.Folder, true, closed); if (!string.IsNullOrEmpty(e)) return i.Name + ": " + e; }
            string c = Environment.ExpandEnvironmentVariables(i.Command).Trim(), exe, args = "";
            if (c.StartsWith("\"")) { int q = c.IndexOf('"', 1); if (q < 0) return "Its uninstaller is missing."; exe = c.Substring(1, q - 1); args = c.Substring(q + 1).Trim(); }
            else { int x = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); if (x < 0) { exe = c; } else { exe = c.Substring(0, x + 4); args = c.Substring(x + 4).Trim(); } }
            if (System.IO.Path.GetFileNameWithoutExtension(exe).Equals("msiexec", StringComparison.OrdinalIgnoreCase)) { exe = System.IO.Path.Combine(Environment.SystemDirectory, "msiexec.exe"); args = args.Replace("/I{", "/X{").Replace("/i{", "/X{").Replace("/I {", "/X{"); }
            try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }); return null; } catch (Exception e) { return "Couldn't start " + i.Name + "'s uninstaller: " + e.Message; }
        }
    }
}
