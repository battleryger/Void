using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VoidApp
{
    // Something still on a drive that nothing uses any more.
    class Ghost
    {
        public Node N; public string Why, Kind; // Old copy: the same game is installed elsewhere. Leftover: its launcher has no such game. Check first: probably, but look before deleting.
        public Ghost(Node n, string kind, string why) { N = n; Kind = kind; Why = why; }
    }

    // Valve's text format: "key" "value" and "key" { ... }.
    class Vdf
    {
        public string Value; public Dictionary<string, Vdf> Kids = new Dictionary<string, Vdf>(StringComparer.OrdinalIgnoreCase);
        public Vdf this[string k] { get { Vdf v; return Kids.TryGetValue(k, out v) ? v : null; } }
        public string Text(string k) { Vdf v = this[k]; return v == null ? null : v.Value; }
        public static Vdf Parse(string s)
        {
            var root = new Vdf(); var up = new List<Vdf> { root }; string key = null;
            foreach (Match m in Regex.Matches(s, "\"((?:[^\"\\\\]|\\\\.)*)\"|([{}])"))
            {
                Vdf at = up[up.Count - 1];
                if (m.Groups[2].Value == "{") { if (key == null) throw new FormatException(); var k = new Vdf(); at.Kids[key] = k; up.Add(k); key = null; }
                else if (m.Groups[2].Value == "}") { if (up.Count == 1 || key != null) throw new FormatException(); up.RemoveAt(up.Count - 1); }
                else { string t = Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1"); if (key == null) key = t; else { var k = new Vdf(); k.Value = t; at.Kids[key] = k; key = null; } }
            }
            if (up.Count != 1 || key != null) throw new FormatException(); // cut off: better to know nothing than to guess
            return root;
        }
    }

    static class Ghosts
    {
        static string Norm(string p) { return (p ?? "").Replace('/', '\\').TrimEnd('\\').ToLowerInvariant(); }
        static string Reg(RegistryHive h, RegistryView v, string key, string val) { try { using (RegistryKey b = RegistryKey.OpenBaseKey(h, v)) using (RegistryKey k = b.OpenSubKey(key)) return k == null ? null : k.GetValue(val) as string; } catch { return null; } }
        public static string SteamPath() { return Reg(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Valve\Steam", "SteamPath") ?? Reg(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"); }
        public static string EpicPath() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests"); }

        public static List<Ghost> Find(DiskScan scan) { return Find(scan, SteamPath(), EpicPath(), true); }
        public static List<Ghost> Find(DiskScan scan, string steam, string epic, bool apps)
        {
            var r = new List<Ghost>();
            foreach (Action a in new Action[] { () => Steam(scan, steam, r), () => Epic(scan, epic, r), () => Listed(scan, r, scan.Gog, "GOG", GogGames()), () => Listed(scan, r, scan.Ubi, "Ubisoft", UbiGames()), () => { if (apps) Programs(scan, r); } })
                try { a(); } catch (Exception e) { Program.Log(e); } // one launcher being odd shouldn't hide the others
            r.RemoveAll(g => g.N.Size < 1 << 20 || Remover.Guard(g.N.Path) != null);
            r.RemoveAll(g => r.Exists(o => o != g && Remover.Under(g.N.Path, o.N.Path))); // already covered by the folder around it
            r.Sort((x, y) => y.N.Size.CompareTo(x.N.Size)); return r;
        }

        // ---- Steam
        class Library { public string Root; public Node Apps; public bool Known, Clear = true; public HashSet<string> Listed; public Dictionary<string, string> Dirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Names = new Dictionary<string, string>(); }
        static void Steam(DiskScan scan, string steam, List<Ghost> r)
        {
            var libs = new List<Library>(); bool listOk = false;
            if (!string.IsNullOrEmpty(steam))
                foreach (string f in new[] { @"steamapps\libraryfolders.vdf", @"config\libraryfolders.vdf" })
                {
                    string p = Path.Combine(steam.Replace('/', '\\'), f); if (listOk || !File.Exists(p)) continue; Vdf v; try { v = Vdf.Parse(File.ReadAllText(p))["libraryfolders"]; } catch (Exception e) { Program.Log(e); continue; } if (v == null) continue; listOk = true;
                    foreach (var kv in v.Kids) { string at = kv.Value.Text("path") ?? kv.Value.Value; if (at == null || at.IndexOf(':') != 1) continue; var l = new Library(); l.Root = at; l.Known = true; Vdf own = kv.Value["apps"]; if (own != null) l.Listed = new HashSet<string>(own.Kids.Keys); libs.Add(l); }
                    if (!libs.Exists(l => Norm(l.Root) == Norm(steam))) { var l = new Library(); l.Root = steam.Replace('/', '\\'); l.Known = true; libs.Add(l); }
                }
            // Libraries Steam has forgotten about, found by the scan itself.
            foreach (Node n in scan.SteamApps) { string root = n.Parent == null ? null : n.Parent.Path; if (root == null || scan.Find(n.Path) != n) continue; Library l = libs.Find(x => Norm(x.Root) == Norm(root)); if (l == null) libs.Add(l = new Library { Root = root }); l.Apps = n; }

            var where = new Dictionary<string, List<Library>>(); // app number -> libraries that have it
            foreach (Library l in libs)
            {
                string dir = Path.Combine(l.Root, "steamapps"); if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "appmanifest_*.acf"))
                {
                    try
                    {
                        Vdf a = Vdf.Parse(File.ReadAllText(f))["AppState"]; string id = a.Text("appid"), into = a.Text("installdir"); if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(into)) { l.Clear = false; continue; }
                        l.Dirs[into.Replace('/', '\\').Split('\\')[0]] = id; l.Names[id] = a.Text("name") ?? into; List<Library> w; if (!where.TryGetValue(id, out w)) where[id] = w = new List<Library>(); w.Add(l);
                    }
                    catch (Exception e) { Program.Log(e); l.Clear = false; } // can't read one: don't call anything here a ghost
                }
            }
            bool allClear = libs.TrueForAll(l => l.Clear); var owned = new HashSet<string>(where.Keys); foreach (Library l in libs) if (l.Listed != null) owned.UnionWith(l.Listed); // includes games on drives that aren't plugged in
            foreach (Library l in libs)
            {
                if (l.Apps == null || !l.Clear) continue; Node common = scan.Find(Path.Combine(l.Apps.Path, "common"));
                if (common != null) foreach (Node g in DiskScan.Children(common))
                    {
                        if (!g.Dir || g.Link || string.Equals(g.Name, "Steamworks Shared", StringComparison.OrdinalIgnoreCase) || string.Equals(g.Name, "Steam Controller Configs", StringComparison.OrdinalIgnoreCase)) continue; string id;
                        if (l.Dirs.TryGetValue(g.Name, out id))
                        {
                            // Two libraries both claim it. Steam's own list says which one it really uses.
                            Library real = where[id].Find(o => o != l && o.Known && o.Listed != null && o.Listed.Contains(id) && Directory.Exists(Path.Combine(o.Root, "steamapps\\common\\" + DirOf(o, id))));
                            if (real != null && (!l.Known || (l.Listed != null && !l.Listed.Contains(id)))) r.Add(new Ghost(g, "Old copy", "Steam runs " + real.Names[id] + " from " + Drive(real.Root)));
                            else if (!l.Known && listOk) r.Add(new Ghost(g, "Check first", "Steam no longer uses this library folder")); continue;
                        }
                        Library other = libs.Find(o => o != l && o.Known && o.Dirs.ContainsKey(g.Name) && Directory.Exists(Path.Combine(o.Root, "steamapps\\common\\" + g.Name)));
                        if (other != null) r.Add(new Ghost(g, "Old copy", "Steam runs " + other.Names[other.Dirs[g.Name]] + " from " + Drive(other.Root)));
                        else r.Add(new Ghost(g, listOk && l.Known ? "Leftover" : "Check first", listOk ? "Steam has no game that uses this folder" : "Steam isn't installed, but this is one of its games"));
                    }
                if (!listOk || !allClear) continue;
                foreach (var part in new[] { new { D = "shadercache", W = "Shader files for a game you no longer have" }, new { D = @"workshop\content", W = "Workshop mods for a game you no longer have" }, new { D = "downloading", W = "Unfinished download of a game you no longer have" } })
                { Node d = scan.Find(Path.Combine(l.Apps.Path, part.D)); if (d == null) continue; foreach (Node g in DiskScan.Children(d)) if (g.Dir && !g.Link && Regex.IsMatch(g.Name, @"^\d{2,}$") && !owned.Contains(g.Name)) r.Add(new Ghost(g, "Leftover", part.W)); }
            }
        }
        static string DirOf(Library l, string id) { foreach (var kv in l.Dirs) if (kv.Value == id) return kv.Key; return "?"; }
        static string Drive(string root) { return root.Substring(0, 2).ToUpperInvariant(); }

        // ---- other launchers: folders that carry a launcher's mark but aren't on its list
        static void Epic(DiskScan scan, string dir, List<Ghost> r)
        {
            var have = new List<string>(); bool there = Directory.Exists(dir);
            if (there) foreach (string f in Directory.GetFiles(dir, "*.item", SearchOption.AllDirectories)) { Match m = Regex.Match(File.ReadAllText(f), "\"InstallLocation\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""); if (!m.Success) return; have.Add(Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")); }
            Marked(scan, r, scan.EpicMarks, have, "Epic", there);
        }
        static void Marked(DiskScan scan, List<Ghost> r, IEnumerable<Node> marks, List<string> have, string who, bool sure)
        {
            foreach (Node g in marks)
            {
                if (g.Parent == null) continue; string p = Norm(g.Path); if (scan.Find(g.Path) != g || have.Exists(h => Norm(h) == p || Remover.Under(p, Norm(h)) || Remover.Under(Norm(h), p))) continue;
                string twin = have.Find(h => string.Equals(Path.GetFileName(Norm(h)), g.Name, StringComparison.OrdinalIgnoreCase) && Directory.Exists(h.Replace('/', '\\')));
                if (twin != null) r.Add(new Ghost(g, "Old copy", who + " runs it from " + Drive(twin))); else r.Add(new Ghost(g, sure ? "Leftover" : "Check first", who + " has no game that uses this folder"));
            }
        }
        static void Listed(DiskScan scan, List<Ghost> r, IEnumerable<Node> marks, string who, List<string> have) { Marked(scan, r, marks, have, who, false); }
        static List<string> SubValues(string key, string val)
        {
            var r = new List<string>(); using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)) using (RegistryKey k = b.OpenSubKey(key)) if (k != null) foreach (string s in k.GetSubKeyNames()) using (RegistryKey x = k.OpenSubKey(s)) { string p = x == null ? null : x.GetValue(val) as string; if (!string.IsNullOrEmpty(p)) r.Add(p); } return r;
        }
        static List<string> GogGames() { return SubValues(@"SOFTWARE\GOG.com\Games", "path"); }
        static List<string> UbiGames() { return SubValues(@"SOFTWARE\Ubisoft\Launcher\Installs", "InstallDir"); }

        // ---- folders in Program Files that no installed app, service, shortcut or task mentions. Never more than "check first".
        static void Programs(DiskScan scan, List<Ghost> r)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), mine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"); string refs = null;
            foreach (string root in new[] { pf, pf86, mine })
            {
                Node n = string.IsNullOrEmpty(root) ? null : scan.Find(root); if (n == null) continue;
                foreach (Node g in DiskScan.Children(n))
                {
                    if (!g.Dir || g.Link || g.Size < 5 << 20 || Regex.IsMatch(g.Name, @"^(microsoft|windows|internet explorer|common|reference assemblies|msbuild|dotnet|uninstall information|modifiablewindowsapps|installshield|package cache|hyper-v|void$)", RegexOptions.IgnoreCase)) continue;
                    if (refs == null) refs = References(); string p = g.Path.ToLowerInvariant(); bool used = false; int at = -1;
                    while (!used && (at = refs.IndexOf(p, at + 1, StringComparison.Ordinal)) >= 0) { char c = at + p.Length < refs.Length ? refs[at + p.Length] : '\n'; used = c == '\\' || c == '"' || c == '\n' || c == '\0' || c == '<' || c == ';' || c == ','; }
                    if (!used) r.Add(new Ghost(g, "Check first", "No installed app, shortcut or service points to it"));
                }
            }
        }
        static string References()
        {
            var sb = new StringBuilder(1 << 20); Action<string> add = s => { if (!string.IsNullOrEmpty(s)) sb.Append(Environment.ExpandEnvironmentVariables(s).Replace('/', '\\').ToLowerInvariant()).Append('\n'); };
            foreach (RegistryHive h in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser }) foreach (RegistryView v in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    foreach (string key in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\Folders", @"SYSTEM\CurrentControlSet\Services", @"SOFTWARE\Clients", @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", @"Environment" })
                        try { using (RegistryKey b = RegistryKey.OpenBaseKey(h, v)) using (RegistryKey k = b.OpenSubKey(key)) Values(k, add, key.EndsWith("Clients") ? 6 : 1); } catch { }
            // Shortcuts and tasks: the paths inside them are plain text, in one of two encodings.
            foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }) Texts(Environment.GetFolderPath(f), "*.lnk", add);
            Texts(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch"), "*.lnk", add); Texts(Path.Combine(Environment.SystemDirectory, "Tasks"), "*", add);
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses()) using (p) { IntPtr h = Native.OpenProcess(Native.QUERY_LTD, false, p.Id); if (h == IntPtr.Zero) continue; var s = new StringBuilder(2048); int n = s.Capacity; if (Native.QueryFullProcessImageNameW(h, 0, s, ref n)) add(s.ToString()); Native.CloseHandle(h); }
            return sb.ToString();
        }
        static void Values(RegistryKey k, Action<string> add, int deep)
        {
            if (k == null) return; foreach (string n in k.GetValueNames()) { add(n); object o = k.GetValue(n); var many = o as string[]; if (many != null) foreach (string s in many) add(s); else add(o as string); }
            if (deep > 0) foreach (string s in k.GetSubKeyNames()) try { using (RegistryKey x = k.OpenSubKey(s)) Values(x, add, deep - 1); } catch { }
        }
        static void Texts(string dir, string what, Action<string> add)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return; string[] fs; try { fs = Directory.GetFiles(dir, what); } catch { return; }
            foreach (string f in fs) try { byte[] b = File.ReadAllBytes(f); if (b.Length > 1 << 20) continue; add(Encoding.Default.GetString(b)); add(Encoding.Unicode.GetString(b)); if (b.Length > 1) add(Encoding.Unicode.GetString(b, 1, b.Length - 1)); } catch { }
            string[] ds; try { ds = Directory.GetDirectories(dir); } catch { return; } foreach (string d in ds) Texts(d, what, add);
        }
    }
}
