using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Void")]
[assembly: AssemblyProduct("Void")]
[assembly: AssemblyDescription("Void")]
[assembly: AssemblyVersion("1.3.0.0")]

namespace VoidApp
{
    static class Program
    {
        public static void Log(Exception e)
        {
            try { Directory.CreateDirectory(Config.Dir); string f = Path.Combine(Config.Dir, "log.txt"); if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f); File.AppendAllText(f, DateTime.Now + " " + e + "\r\n"); } catch { }
        }
        [STAThread]
        static void Main(string[] args)
        {
            bool updated = Updater.Finish(args);
            bool first; using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\VoidShow", out first))
            {
                if (!first) { show.Set(); return; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (o, e) => Log(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (o, e) => Log(e.ExceptionObject as Exception ?? new Exception("unknown"));
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Ui.K = g.DpiX / 96f;
                try { Native.EnablePrivileges(); } catch (Exception e) { Log(e); }
                MainForm f = null; Application.ThreadException += (o, e) => { if (f != null) f.Say("That didn't work: " + e.Exception.Message, true); };
                f = new MainForm(Array.IndexOf(args, "--tray") >= 0); if (updated) f.Say("Void is now version " + Updater.Current.ToString(3) + ".", false);
                var t = new Thread(() => { try { while (show.WaitOne()) f.BeginInvoke((Action)f.Reveal); } catch { } }); t.IsBackground = true; t.Start();
                Application.Run(f);
            }
        }
    }

    class History
    {
        public const int Cap = 90; readonly Dictionary<string, List<double>> h = new Dictionary<string, List<double>>();
        public List<double> this[string k] { get { List<double> l; if (!h.TryGetValue(k, out l)) h[k] = l = new List<double>(); return l; } }
        public void Add(string k, double v) { var l = this[k]; l.Add(v); if (l.Count > Cap) l.RemoveAt(0); }
        public double Max(string k, double floor) { double m = floor; foreach (double v in this[k]) m = Math.Max(m, v); return m; }
    }

    class Hud : Base
    {
        public Snapshot S; public History H; public Action<int> Picked;
        protected override void OnMouseDown(MouseEventArgs e) { if (Picked != null) Picked(e.X * 5 / Math.Max(1, Width)); base.OnMouseDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Ui.Deep); Ui.Q(g); if (S == null) return; float w = Width / 5f;
            for (int i = 0; i < 5; i++)
            {
                string n, big, sub, key; double max = 100; Color c;
                if (i == 0) { n = "CPU"; key = "cpu"; c = Ui.Cpu; big = Fmt.Pct(S.Cpu); sub = S.CpuMhz > 0 ? (S.CpuMhz / 1000).ToString("0.00") + " GHz" : ""; }
                else if (i == 1) { n = "RAM"; key = "ram"; c = Ui.Ram; big = Fmt.Bytes(S.RamUsed); sub = "of " + Fmt.Bytes(S.RamTotal); }
                else if (i == 2) { n = "GPU"; key = "gpu"; c = Ui.Gpu; big = S.GpuData ? Fmt.Pct(S.Gpu) : "No data"; sub = ""; }
                else if (i == 3) { n = "VRAM"; key = "vram"; c = Ui.Vram; big = S.GpuData ? Fmt.Bytes(S.VramUsed) : "No data"; sub = S.VramTotal > 0 ? "of " + Fmt.Bytes(S.VramTotal) : ""; }
                else { n = "Internet"; key = "net"; c = Ui.Net; big = Fmt.Rate(S.Down); if (big == "0") big = "Idle"; sub = "up " + Fmt.Rate(S.Up); max = H.Max("net", 125000); }
                var r = new RectangleF(i * w, 0, w - Ui.S(2), Height - Ui.S(2)); GraphicsState st = g.Save(); g.SetClip(r); using (var b = new SolidBrush(Ui.Panel)) g.FillRectangle(b, r);
                Ui.Chart(g, new RectangleF(r.X + r.Width * 0.56f, r.Y + r.Height * 0.36f, r.Width * 0.44f, r.Height * 0.64f), H[key], max, c, History.Cap); g.Restore(st);
                float p = Ui.S(14); Ui.T(g, n, Ui.F(14, true), c, r.X + p, Ui.S(8), r.Width - 2 * p, Ui.S(18), 0); Ui.T(g, sub, Ui.F(13), Ui.Dim, r.X + p, Ui.S(8), r.Width - 2 * p, Ui.S(18), 2);
                Ui.T(g, big, Ui.F(25, true), Ui.Text, r.X + p - 2, Ui.S(28), r.Width - 2 * p, Ui.S(32), 0);
            }
        }
    }

    class Nav : Selectable
    {
        public string[] Items; public int[] Order; public int Index; public event Action Changed; int hover = -1; int Top0 { get { return Ui.S(88); } } int Row { get { return Ui.S(42); } }
        public Nav() { AccessibleName = "Pages"; Cursor = Cursors.Default; }
        public void Go(int i) { if (i < 0 || i >= Items.Length) return; Index = i; Invalidate(); if (Changed != null) Changed(); }
        int At(int y) { int i = (y - Top0) / Row; return y < Top0 || i >= Order.Length ? -1 : Order[i]; }
        public void Spot(int n) { if (n >= 0 && n < Order.Length) Go(Order[n]); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Go(At(e.Y)); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.Y); if (h != hover) { hover = h; Cursor = h < 0 ? Cursors.Default : Cursors.Hand; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; base.OnMouseLeave(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Down) Spot(Array.IndexOf(Order, Index) + 1); if (e.KeyCode == Keys.Up) Spot(Array.IndexOf(Order, Index) - 1); base.OnKeyDown(e); }
        public static void Mark(Graphics g, float x, float y, float r)
        {
            using (var b = new LinearGradientBrush(new RectangleF(x - r * 1.7f, y - r, r * 3.4f, r * 2), Ui.Cpu, Ui.Hot, 0f)) using (var p = new Pen(b, r * 0.26f))
            {
                GraphicsState s = g.Save(); g.TranslateTransform(x, y); g.RotateTransform(-16); g.TranslateTransform(-x, -y); g.DrawArc(p, x - r * 1.6f, y - r * 0.5f, r * 3.2f, r, 180, 180);
                using (var k = new SolidBrush(Color.Black)) g.FillEllipse(k, x - r * 0.8f, y - r * 0.8f, r * 1.6f, r * 1.6f); g.DrawEllipse(p, x - r * 0.85f, y - r * 0.85f, r * 1.7f, r * 1.7f); g.DrawArc(p, x - r * 1.6f, y - r * 0.5f, r * 3.2f, r, 0, 180); g.Restore(s);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Ui.Deep); Ui.Q(g); Mark(g, Ui.S(38), Ui.S(39), Ui.S(13)); Ui.T(g, "Void", Ui.F(28, true), Ui.Text, Ui.S(66), Ui.S(20), Ui.S(110), Ui.S(38), 0);
            for (int n = 0; n < Order.Length; n++)
            {
                int i = Order[n]; float y = Top0 + n * Row; bool on = i == Index; if (on || i == hover) Ui.Fill(g, on ? Ui.Raised : Ui.Panel, new RectangleF(Ui.S(10), y, Width - Ui.S(22), Row - Ui.S(4)), Ui.S(5));
                if (on) using (var b = new SolidBrush(Ui.Hot)) g.FillEllipse(b, Ui.S(22), y + Row / 2f - Ui.S(5), Ui.S(6), Ui.S(6));
                Ui.T(g, Items[i], Ui.F(16, on), on ? Ui.Text : Ui.Dim, Ui.S(38), y, Width - Ui.S(50), Row - Ui.S(4), 0);
            }
            if (Focused) Ui.Stroke(g, Ui.Dim, new RectangleF(Ui.S(10), Top0 + Array.IndexOf(Order, Index) * Row, Width - Ui.S(22), Row - Ui.S(4)), Ui.S(5), 1.5f * Ui.K);
        }
    }

    class HardwareView : ScrollView
    {
        public Snapshot S; public History H; List<SpecGroup> groups = new List<SpecGroup>();
        public HardwareView() { AccessibleName = "Hardware details"; }
        public void Set(List<SpecGroup> g) { groups = g; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); BarDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { BarMove(e); base.OnMouseMove(e); }
        protected override void OnKeyDown(KeyEventArgs e) { int d = e.KeyCode == Keys.Down ? 60 : e.KeyCode == Keys.Up ? -60 : e.KeyCode == Keys.PageDown ? 400 : e.KeyCode == Keys.PageUp ? -400 : 0; if (d != 0) { Offset += Ui.S(d); Clamp(); Invalidate(); } base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Ui.Deep); Ui.Q(g); if (S == null) return;
            float W = Width - Ui.S(18), y = -Offset, gw = W * 0.36f; bool firstGpu = true;
            if (groups.Count == 0) { Ui.T(g, "Reading your hardware...", Ui.F(16), Ui.Dim, 0, Ui.S(20), W, Ui.S(30), 0); return; }
            foreach (SpecGroup s in groups)
            {
                var ch = new List<object[]>(); // key, label, max, colour
                if (s.Kind == "GPU" && firstGpu) { firstGpu = false; ch.Add(new object[] { "gpu", "Load " + Fmt.Pct(S.Gpu), 100.0, Ui.Gpu }); ch.Add(new object[] { "vram", "VRAM " + Fmt.Bytes(S.VramUsed), 100.0, Ui.Vram }); }
                if (s.Kind == "CPU") ch.Add(new object[] { "cpu", "Load " + Fmt.Pct(S.Cpu), 100.0, Ui.Cpu });
                if (s.Kind == "RAM") ch.Add(new object[] { "ram", "In use " + Fmt.Bytes(S.RamUsed), 100.0, Ui.Ram });
                if (s.Kind == "DISK") ch.Add(new object[] { "disk", "Activity " + Fmt.DiskRate(S.Disk), H.Max("disk", 1048576), Ui.Disk });
                if (s.Kind == "NET") ch.Add(new object[] { "net", "Down " + Fmt.Rate(S.Down), H.Max("net", 125000), Ui.Net });
                int one = Ui.S(94), head = Ui.S(44), row = Ui.S(42); float sx = gw + Ui.S(28), sw = W - sx; int cols = sw > Ui.S(520) ? 3 : 2; bool wide = s.Kind == "NET" || s.Kind == "DISK" || s.Kind == "RAM"; if (wide) cols = sw > Ui.S(520) ? 2 : 1;
                int rows = (s.Specs.Count + cols - 1) / cols; float body = Math.Max(ch.Count * one, rows * row), h = head + body + Ui.S(26);
                if (y + h > 0 && y < Height)
                {
                    Color tc = ch.Count > 0 ? (Color)ch[0][3] : s.Kind == "GPU" ? Ui.Gpu : Ui.Text; Ui.T(g, s.Title, Ui.F(s.Kind == "GPU" ? 23 : 20, true), tc, 0, y + Ui.S(6), W, Ui.S(32), 0);
                    for (int i = 0; i < ch.Count; i++)
                    {
                        var r = new RectangleF(0, y + head + i * one, gw, one - Ui.S(8)); Color c = (Color)ch[i][3]; Ui.Fill(g, Ui.Panel, r, Ui.S(4)); GraphicsState st = g.Save(); using (var clip = Ui.Round(r, Ui.S(4))) g.SetClip(clip);
                        Ui.Chart(g, new RectangleF(r.X, r.Y + Ui.S(24), r.Width, r.Height - Ui.S(24)), H[(string)ch[i][0]], (double)ch[i][2], c, History.Cap); g.Restore(st);
                        Ui.T(g, (string)ch[i][1], Ui.F(14, true), Ui.Text, r.X + Ui.S(10), r.Y + Ui.S(4), r.Width - Ui.S(20), Ui.S(20), 0);
                    }
                    if (ch.Count == 0) { Ui.T(g, s.Kind == "GPU" ? "Second graphics chip. Void's load graph follows whichever GPU is busiest." : s.Kind == "SCREEN" ? "What each screen is set to right now." : "Model, firmware and Windows version.", Ui.F(13.5), Ui.Dim, new RectangleF(0, y + head, gw, Ui.S(60)), 0, true); }
                    float cw = sw / cols;
                    for (int i = 0; i < s.Specs.Count; i++)
                    {
                        float x = sx + (i % cols) * cw, sy = y + head + (i / cols) * row; Ui.T(g, s.Specs[i].K, Ui.F(13), Ui.Dim, x, sy, cw - Ui.S(12), Ui.S(17), 0); Ui.T(g, s.Specs[i].V, Ui.F(15), Ui.Text, x, sy + Ui.S(16), cw - Ui.S(12), Ui.S(21), 0);
                    }
                    if (s.Specs.Count == 0) Ui.T(g, "Windows didn't report any details for this.", Ui.F(14), Ui.Dim, sx, y + head, sw, Ui.S(20), 0);
                    using (var p = new Pen(Ui.Line)) g.DrawLine(p, 0, y + h - Ui.S(8), W, y + h - Ui.S(8));
                }
                y += h;
            }
            int content = (int)(y + Offset); if (content != Content) { Content = content; Clamp(); } PaintBar(g);
        }
    }

    // Everything you can do to one app.
    class Inspector : Base
    {
        AppGroup app; public Rules Rules; public Action<string, bool> Say; public Action<string> Ended; public new Action Refresh; bool netBusy;
        readonly Btn end = new Btn("End app"), pause = new Btn("Freeze"), apply = new Btn("Save limits"), where = new Btn("Open folder"), resetRam = new Btn("Reset"), resetNet = new Btn("Reset");
        readonly Slider cap = new Slider("Limit RAM to"), keep = new Slider("Keep RAM for it"), up = new Slider("Upload limit");
        readonly Segments cpu = new Segments("Low", "Normal", "High"), net = new Segments("Normal", "High", "Limit", "Block"); static readonly string[] Modes = { "", "High", "Limit", "Block" }, Levels = { "Low", "Normal", "High" };
        public Inspector()
        {
            BackColor = Ui.Panel; end.Solid = true; end.Accent = Ui.Hot; apply.Solid = true; apply.Accent = Ui.Gpu; cpu.Accent = Ui.Cpu; net.Accent = Ui.Net; up.Accent = Ui.Net; cpu.AccessibleName = "CPU priority"; net.AccessibleName = "Internet";
            up.Steps = new[] { 100, 250, 500, 1000, 2000, 3000, 5000, 10000, 20000, 50000, 100000 }; up.Show = Fmt.Kbps; cap.Show = v => v == 0 ? "No limit" : Fmt.MB(v); keep.Show = v => v == 0 ? "Off" : Fmt.MB(v);
            foreach (Control c in new Control[] { end, pause, cap, keep, cpu, net, up, apply, where, resetRam, resetNet }) { Controls.Add(c); c.Visible = false; }
            cap.Changed += Dirty; keep.Changed += Dirty; cpu.Changed += Dirty; up.Changed += Dirty; net.Changed += () => { up.Visible = net.Index == 2; Dirty(); };
            end.Click += (o, e) => End(); pause.Click += (o, e) => { string r = app.Suspended ? Actions.Resume(app) : Actions.Suspend(app); Say(r ?? app.Title + (app.Suspended ? " is running again." : " is frozen. It keeps its RAM but uses no CPU."), r != null); Refresh(); };
            where.Click += (o, e) => { try { if (app.Path != null) Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + app.Path + "\"")); } catch (Exception x) { Say(x.Message, true); } };
            apply.Click += (o, e) => Apply(); resetRam.AccessibleName = "Reset RAM to default"; resetNet.AccessibleName = "Reset internet to default";
            resetRam.Click += (o, e) => { cap.Value = 0; keep.Value = 0; AppRule r = Saved(); r.CapMB = r.ReserveMB = 0; Store(r, app.Title + "'s RAM is back to default."); };
            resetNet.Click += (o, e) => { net.Index = 0; up.Value = 1000; up.Visible = false; AppRule r = Saved(); r.Net = ""; r.UpKbps = 1000; Store(r, app.Title + "'s internet is back to default."); };
        }
        public AppGroup App { get { return app; } }
        public string LastEnded; public DateTime EndedAt;
        AppRule Saved()
        {
            var n = new AppRule(); n.Exe = app.Name; n.Title = app.Title; n.Path = app.Path; AppRule r = Rules.Find(app.Name); if (r != null) { n.CapMB = r.CapMB; n.ReserveMB = r.ReserveMB; n.Cpu = r.Cpu; n.Net = r.Net; n.UpKbps = r.UpKbps; } return n;
        }
        void Store(AppRule r, string done) { Save(Rules, r, this, (t, bad) => Say(bad || t.StartsWith("Updating") ? t : done, bad), b => { netBusy = b; apply.Enabled = false; Resets(); Invalidate(); }); Refresh(); }
        void Resets() { AppRule r = app == null ? null : Rules.Find(app.Name); resetRam.Enabled = !netBusy && (cap.Value != 0 || keep.Value != 0 || (r != null && (r.CapMB != 0 || r.ReserveMB != 0))); resetNet.Enabled = !netBusy && (net.Index != 0 || (r != null && r.Net != "")); }
        // What is really happening right now, measured, not just what was asked for.
        string RamState(out Color c)
        {
            c = Ui.Dim; AppRule r = Rules.Find(app.Name); if (r == null || (r.CapMB == 0 && r.ReserveMB == 0)) return "Default";
            if (r.CapMB > 0) { bool ok = app.WorkingSet <= ((long)r.CapMB << 20) * 1.08; c = ok ? Ui.Net : Ui.Hot; return ok ? "Limit holding at " + Fmt.Bytes(app.WorkingSet) : "Over limit, " + Fmt.Bytes(app.WorkingSet); }
            c = Rules.Refused(app) ? Ui.Hot : Ui.Net; return Rules.Refused(app) ? "Windows refused this" : "Keeping " + Fmt.MB(r.ReserveMB);
        }
double upAvg; string upFor;
        string NetState(out Color c)
        {
            c = Ui.Dim; AppRule r = Rules.Find(app.Name); if (netBusy) return "Updating"; if (r == null || r.Net == "") return "Default"; c = Ui.Net; if (r.Net == "Block") return "Blocked";
            if (Rules.NetRefused(app)) { c = Ui.Cpu; return "Reopen app to apply"; } if (r.Net == "High") return "High priority on";
            if (upAvg * 8 / 1000 > r.UpKbps * 1.4) { c = Ui.Cpu; return "Reopen app to finish"; } return "Now " + (upAvg < 125 ? "idle" : Fmt.Rate(upAvg));
        }
        void Dirty() { Resets(); DirtyCore(); }
        void DirtyCore() { apply.Enabled = !netBusy; Invalidate(); }
        public void Init(long ramBytes)
        {
            int total = (int)(ramBytes >> 20); if (cap.Steps.Length > 1 || total == 0) return; var a = new List<int> { 0 }; foreach (int v in new[] { 256, 512, 768, 1024, 1536, 2048, 3072, 4096, 6144, 8192, 10240, 12288, 16384, 20480, 24576, 32768, 49152, 65536 }) if (v < total) a.Add(v);
            cap.Steps = a.ToArray(); keep.Steps = a.FindAll(v => v <= total * 6 / 10).ToArray();
        }
        public void Show(AppGroup g)
        {
            bool changed = g == null || app == null || app.Name != g.Name; app = g; if (g != null) { if (upFor != g.Name) { upFor = g.Name; upAvg = g.Up; } else upAvg += (g.Up - upAvg) * 0.3; }
            if (g != null) pause.Text = g.Suspended ? "Unfreeze" : "Freeze";
            if (changed)
            {
                bool v = g != null, can = v && !g.IsProtected; foreach (Control c in Controls) c.Visible = v && (can || c == where);
                if (v) { AppRule r = Rules.Find(g.Name) ?? new AppRule(); cap.Value = r.CapMB; keep.Value = r.ReserveMB; up.Value = r.UpKbps; cpu.Index = Array.IndexOf(Levels, r.Cpu); net.Index = Array.IndexOf(Modes, r.Net); up.Visible = can && net.Index == 2; apply.Enabled = false; Resets(); where.Enabled = g.Path != null; }
                OnLayout(new LayoutEventArgs(this, "Bounds"));
            }
            if (g != null) Resets();
            Invalidate();
        }
        public void End()
        {
            if (app == null) return; AppGroup g = app; if (g.IsProtected) { Say(g.Title + " is part of Windows and can't be ended here.", true); return; }
            if (!Ask.Confirm(FindForm(), "End " + g.Title + "?", (g.Procs.Count == 1 ? "This closes it right away." : "This closes all " + g.Procs.Count + " of its processes right away.") + " Anything you haven't saved in it will be lost." + (g.IsWindows ? "\n\nIt came with Windows, so part of your desktop may stop working until you restart." : ""), "End app")) return;
end.Enabled = false; Say("Ending " + g.Title + "...", false);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string r; try { r = Actions.End(g); } catch (Exception x) { Program.Log(x); r = "Couldn't end " + g.Title + ": " + x.Message; } if (r != null) Program.Log(new Exception(r));
                try { BeginInvoke((Action)(() => { end.Enabled = true; if (r == null) { LastEnded = g.Name; EndedAt = DateTime.Now; Ended(g.Name); Say(g.Title + " ended. That frees about " + Fmt.Bytes(g.Ram) + " of RAM" + (g.Vram > 1 << 20 ? " and " + Fmt.Bytes(g.Vram) + " of VRAM." : "."), false); } else { Say(r, true); Ask.Tell(FindForm(), g.Title + " didn't close", r); } Refresh(); })); } catch { }
            });
        }
        void Apply()
        {
            var r = new AppRule(); r.Exe = app.Name; r.Title = app.Title; r.Path = app.Path; r.CapMB = cap.Value; r.ReserveMB = keep.Value; r.Cpu = Levels[cpu.Index]; r.Net = Modes[net.Index]; r.UpKbps = up.Value;
            if (r.CapMB > 0 && r.ReserveMB > r.CapMB) { Say("The RAM you keep for an app can't be more than its limit.", true); return; }
            if (r.CapMB > 0 && r.CapMB < 1024 && app.WorkingSet > 2L * r.CapMB << 20 && !Ask.Confirm(FindForm(), "Limit " + app.Title + " that low?", "It's using " + Fmt.Bytes(app.WorkingSet) + " now. Holding it to " + Fmt.MB(r.CapMB) + " will make it slow and may cause stutter. You can undo this at any time.", "Set limit")) return;
            Save(Rules, r, this, Say, b => { netBusy = b; apply.Enabled = false; Invalidate(); }); Refresh();
        }
        // Shared with the Rules page. Internet settings go through Windows and take a couple of seconds.
        public static void Save(Rules rules, AppRule r, Control ui, Action<string, bool> say, Action<bool> busy)
        {
            AppRule old = rules.Find(r.Exe); string was = old == null ? "" : old.Net; bool netDue = was != r.Net || (r.Net == "Limit" && old != null && old.UpKbps != r.UpKbps); string wanted = r.Net;
            string done = r.IsEmpty ? "Limits cleared for " + r.Title + "." : r.Title + ": " + char.ToLower(r.Describe()[0]) + r.Describe().Substring(1) + ". Saved for next time too."; done = done.Replace(": rAM", ": RAM");
            if (!netDue) { rules.Set(r); say(done, false); busy(false); return; }
            r.Net = was; int kbps = r.UpKbps; if (old != null) r.UpKbps = old.UpKbps; rules.Set(r); busy(true); say("Updating internet settings for " + r.Title + "...", false);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = Actions.SetNet(r.Exe, r.Path, wanted, kbps);
                try
                {
                    ui.BeginInvoke((Action)(() =>
                    {
                        busy(false); if (err != null) { say("Windows didn't accept the internet setting: " + err, true); return; }
                        var n = new AppRule(); n.Exe = r.Exe; n.Title = r.Title; n.Path = r.Path; n.CapMB = r.CapMB; n.ReserveMB = r.ReserveMB; n.Cpu = r.Cpu; n.Net = wanted; n.UpKbps = kbps; rules.Set(n); say(wanted == "Limit" || wanted == "High" ? done + " If " + r.Title + " is open, close and reopen it so all its connections follow this." : done, false);
                    }));
                }
                catch { }
            });
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if (Rules == null) return; int m = Ui.S(18), w = Width - 2 * m, y = Ui.S(72 + 88), half = (w - Ui.S(8)) / 2;
            if (app != null && app.IsProtected) { where.SetBounds(m, y + Ui.S(84), w, Ui.S(34)); return; }
            end.SetBounds(m, y, half, Ui.S(36)); pause.SetBounds(m + half + Ui.S(8), y, half, Ui.S(36)); y += Ui.S(46); int rw = Ui.S(58), rh = Ui.S(24); resetRam.SetBounds(m + w - rw, y, rw, rh); y += Ui.S(28); cap.SetBounds(m, y, w, Ui.S(38)); y += Ui.S(41); keep.SetBounds(m, y, w, Ui.S(38)); y += Ui.S(62);
            cpu.SetBounds(m, y, w, Ui.S(32)); y += Ui.S(40); resetNet.SetBounds(m + w - rw, y, rw, rh); y += Ui.S(28); net.SetBounds(m, y, w, Ui.S(32)); y += Ui.S(38); up.SetBounds(m, y, w, Ui.S(38)); y += Ui.S(46); int by = Math.Max(y, Math.Min(Height - Ui.S(50), y + Ui.S(6))); apply.SetBounds(m, by, half, Ui.S(36)); where.SetBounds(m + half + Ui.S(8), by, half, Ui.S(36));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Ui.Panel); Ui.Q(g); int m = Ui.S(18), w = Width - 2 * m;
            if (app == null) { Ui.T(g, "Pick an app", Ui.F(20, true), Ui.Text, m, Ui.S(18), w, Ui.S(28), 0); Ui.T(g, "Click one to end it, freeze it, or set how much RAM, CPU and internet it gets.", Ui.F(14.5), Ui.Dim, new RectangleF(m, Ui.S(50), w, Ui.S(80)), 0, true); return; }
            int ic = Ui.S(36), tx = m + ic + Ui.S(12); if (app.Icon != null) g.DrawImage(app.Icon, m, Ui.S(18), ic, ic); else Nav.Mark(g, m + ic / 2f, Ui.S(36), Ui.S(10));
            Ui.T(g, app.Title, Ui.F(19, true), Ui.Text, tx, Ui.S(14), Width - tx - m, Ui.S(26), 0); Ui.T(g, app.Name + (app.Procs.Count > 1 ? ", " + app.Procs.Count + " processes" : ", PID " + app.Procs[0].Pid), Ui.F(13), Ui.Dim, tx, Ui.S(38), Width - tx - m, Ui.S(18), 0);
            var k = new[] { "CPU", "RAM", "Disk", "GPU", "VRAM", "Internet" }; var v = new[] { Fmt.Pct(app.Cpu), Fmt.Bytes(app.Ram), Fmt.DiskRate(app.Disk), Fmt.Pct(app.Gpu), Fmt.Bytes(app.Vram), Fmt.Rate(app.Net) }; var c = new[] { Ui.Cpu, Ui.Ram, Ui.Disk, Ui.Gpu, Ui.Vram, Ui.Net };
            for (int i = 0; i < 6; i++) { float x = m + (i % 3) * (w / 3f), y = Ui.S(68) + (i / 3) * Ui.S(43); Ui.T(g, k[i], Ui.F(12.5), c[i], x, y, w / 3f, Ui.S(17), 0); Ui.T(g, v[i], Ui.F(16, true), Ui.Text, x, y + Ui.S(16), w / 3f, Ui.S(22), 0); }
            if (app.IsProtected) { Ui.T(g, app.Name == "Void.exe" ? "This is the app you're using." : "Windows needs this to run. Ending or limiting it could crash your PC, so Void only shows it.", Ui.F(14), Ui.Dim, new RectangleF(m, Ui.S(162), w, Ui.S(70)), 0, true); return; }
            Color sc; string st = RamState(out sc); Ui.T(g, "RAM", Ui.F(14, true), Ui.Text, m, resetRam.Top, w, resetRam.Height, 0); Ui.T(g, st, Ui.F(13), sc, m + Ui.S(42), resetRam.Top, w - Ui.S(108), resetRam.Height, 0);
            Ui.T(g, "CPU priority", Ui.F(14, true), Ui.Text, m, cpu.Top - Ui.S(23), w, Ui.S(20), 0); st = NetState(out sc); Ui.T(g, "Internet", Ui.F(14, true), Ui.Text, m, resetNet.Top, w, resetNet.Height, 0); Ui.T(g, st, Ui.F(13), sc, m + Ui.S(66), resetNet.Top, w - Ui.S(132), resetNet.Height, 0);
            string note = net.Index == 2 ? null : net.Index == 1 ? "Marks its traffic as urgent. Your router has to support QoS for it to matter." : net.Index == 3 ? "Uses Windows Firewall. Blocks this app completely." : net.Index == 0 ? "Limits you save apply again whenever this app opens and Void is running." : null;
            if (note != null) Ui.T(g, note, Ui.F(13), Ui.Dim, new RectangleF(m, net.Bottom + Ui.S(6), w, Ui.S(40)), 0, true);
        }
    }

    class MainForm : Form
    {
        readonly Config cfg = Config.Load(); readonly Rules rules; readonly Sampler sampler; readonly History hist = new History(); readonly bool startHidden; bool quitting; Snapshot snap;
        readonly Nav nav = new Nav(); readonly Hud hud = new Hud(); readonly OrbitView orbit = new OrbitView(); readonly Inspector insp = new Inspector(); readonly HardwareView hw = new HardwareView(); readonly FilesView files = new FilesView();
        readonly Segments metric = new Segments("RAM", "VRAM", "CPU", "GPU", "Internet"), scope = new Segments("My apps", "Everything"); readonly Grid apps = new Grid(), start = new Grid(), serv = new Grid(), ruleGrid = new Grid();
        readonly TextBox find = new TextBox(), findServ = new TextBox(); readonly Btn run = new Btn("Run a command"); readonly NotifyIcon tray = new NotifyIcon();
        readonly Btn stOn = new Btn("Turn off"), stDel = new Btn("Remove"), svStart = new Btn("Start"), svStop = new Btn("Stop"), svRe = new Btn("Restart"), ruClear = new Btn("Clear limits"), upd = new Btn("Check for updates"); readonly List<Toggle> toggles = new List<Toggle>(); readonly HotkeyBox hot = new HotkeyBox(); string hotProblem;
        string status = ""; bool statusBad; DateTime statusAt; string selected; List<ServiceItem> services = new List<ServiceItem>(); bool polling, servBusy;
        static readonly string[] Pages = { "Orbit", "Apps", "Hardware", "Startup", "Services", "Rules", "Settings", "Files" };

        public MainForm(bool hidden)
        {
            startHidden = hidden; rules = new Rules(cfg); sampler = new Sampler(); sampler.Rules = rules; rules.Watch(); Text = "Void"; BackColor = Ui.Deep; ForeColor = Ui.Text; DoubleBuffered = true; ResizeRedraw = true; AutoScaleMode = AutoScaleMode.None; KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            Rectangle wa = Screen.PrimaryScreen.WorkingArea; Size = new Size(Math.Min(wa.Width, Ui.S(1360)), Math.Min(wa.Height, Ui.S(850))); MinimumSize = new Size(Math.Min(wa.Width, Ui.S(1060)), Math.Min(wa.Height, Ui.S(660))); StartPosition = FormStartPosition.CenterScreen;
            nav.Items = Pages; nav.Order = new[] { 0, 1, 7, 2, 3, 4, 5, 6 }; nav.Changed += () => Page(); hud.H = hist; hw.H = hist; hud.Picked = i => { if (nav.Index != 0) nav.Go(0); metric.Index = new[] { 2, 0, 3, 1, 4 }[i]; Metric(); };
            metric.Accent = Ui.Hot; metric.Changed += Metric; scope.Changed += FillApps; metric.AccessibleName = "Size by";
            insp.Rules = rules; insp.Say = Say; insp.Refresh = () => { sampler.Refresh(); FillRules(); }; insp.Ended = n => orbit.Drop(n); orbit.Picked += Pick;
            BuildGrids(); BuildSettings(); files.Say = Say;
            foreach (TextBox t in new[] { find, findServ }) { t.BackColor = Ui.Raised; t.ForeColor = Ui.Text; t.BorderStyle = BorderStyle.FixedSingle; t.Font = Ui.F(16); }
            Hint(find, "Search apps"); Hint(findServ, "Search services"); find.AccessibleName = "Search apps"; findServ.AccessibleName = "Search services"; find.TextChanged += (o, e) => FillApps(); findServ.TextChanged += (o, e) => FillServices();
            run.Click += (o, e) => RunCommand(); upd.Click += (o, e) => CheckUpdate(); stOn.Click += (o, e) => StartupToggle(); stDel.Click += (o, e) => StartupRemove(); svStart.Click += (o, e) => Service(false, true); svStop.Click += (o, e) => Service(true, false); svRe.Click += (o, e) => Service(true, true);
            ruClear.Click += (o, e) => { var r = ruleGrid.Selected as AppRule; if (r == null) return; var n = new AppRule(); n.Exe = r.Exe; n.Title = r.Title; n.Path = r.Path; ruClear.Enabled = false; Inspector.Save(rules, n, this, (s, b) => { Say(s, b); FillRules(); }, b => { }); insp.Show(null); sampler.Refresh(); };
            Controls.AddRange(new Control[] { nav, hud, metric, orbit, scope, find, apps, insp, hw, start, stOn, stDel, serv, findServ, svStart, svStop, svRe, ruleGrid, ruClear, run, upd, hot, files }); foreach (Toggle t in toggles) Controls.Add(t);
            tray.Icon = Icon; tray.Text = "Void"; var cm = new ContextMenuStrip(); cm.Items.Add("Open Void", null, (o, e) => Reveal()); cm.Items.Add("Quit", null, (o, e) => { quitting = true; Close(); }); tray.ContextMenuStrip = cm; tray.DoubleClick += (o, e) => Reveal(); tray.Visible = cfg.CloseToTray || hidden;
            sampler.Updated += s => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => OnSample(s))); } catch { } };
            var warm = new Thread(() => { Hardware.Load(); }); warm.IsBackground = true; warm.SetApartmentState(ApartmentState.STA); warm.Start();
            IntPtr make = Handle; sampler.Start(); Page();
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitle(this); if (!Bind(cfg.Hotkey)) hotProblem = HotkeyBox.Keys2(cfg.Hotkey) + " is already used by another app. Choose different keys in Settings."; }
        const int HotId = 1;
        bool Bind(int v)
        {
            Native.UnregisterHotKey(Handle, HotId); uint m = 0x4000; if ((v & (int)Keys.Alt) != 0) m |= 1; if ((v & (int)Keys.Control) != 0) m |= 2; if ((v & (int)Keys.Shift) != 0) m |= 4; // 0x4000: holding the keys counts once
            return Native.RegisterHotKey(Handle, HotId, m, (uint)(v & 0xFFFF));
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && m.WParam.ToInt64() == HotId) { Flip(); return; } base.WndProc(ref m); }
        // In front: hide. Hidden, minimised or behind something: bring it up.
        void Flip()
        {
            bool front = Visible && WindowState != FormWindowState.Minimized && ActiveForm != null; if (!front) { Reveal(); return; }
            if (ActiveForm != this) return; // a question is open
            tray.Visible = true; Hide(); Motion();
        }
        bool once; protected override void SetVisibleCore(bool v) { if (startHidden && !once) { once = true; sampler.Idle = true; base.SetVisibleCore(false); return; } base.SetVisibleCore(v); }
        public void Reveal() { Show(); tray.Visible = cfg.CloseToTray || startHidden; if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); Native.SetForegroundWindow(Handle); Motion(); }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); Motion(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Motion(); }
        // The orbit only moves while you're looking at it, so Void stays light when a game is in front.
        void Motion() { sampler.Idle = !Visible || WindowState == FormWindowState.Minimized; orbit.Animate(nav.Index == 0 && Visible && WindowState != FormWindowState.Minimized && ActiveForm != null); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (cfg.CloseToTray && !quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); tray.Visible = true; Motion(); return; } tray.Visible = false; files.Halt(); sampler.Stop(); rules.Release(); base.OnFormClosing(e); }

        public void Say(string s, bool bad) { status = s; statusBad = bad; statusAt = DateTime.Now; Invalidate(); }
        void Pick(string name) { selected = name; apps.SelectedKey = name; orbit.SelectedKey = name; insp.Show(snap == null ? null : snap.Apps.Find(g => g.Name == name)); apps.Invalidate(); orbit.Invalidate(); }
        void Metric() { orbit.Metric = metric.Index; orbit.Message = metric.Index == 1 && snap != null && !snap.GpuData ? "Windows isn't reporting VRAM use per app on this PC. That needs a current graphics driver." : metric.Index == 4 && snap != null && !snap.NetPerApp ? "Per-app internet use isn't available. Another tool may be using Windows' network tracing." : null; if (snap != null) orbit.Update(snap); }

        void OnSample(Snapshot s)
        {
            if (snap == null) Invalidate(); snap = s; orbit.Track(s); if (hotProblem != null) { Say(hotProblem, true); hotProblem = null; } hud.S = s; hw.S = s; hist.Add("cpu", s.Cpu); hist.Add("ram", 100.0 * s.RamUsed / Math.Max(1, s.RamTotal)); hist.Add("gpu", s.Gpu); hist.Add("vram", s.VramTotal > 0 ? 100.0 * s.VramUsed / s.VramTotal : 0); hist.Add("net", s.Down); hist.Add("disk", s.Disk);
            insp.Init(s.RamTotal); if (s.Enforcement != null) Say(s.Enforcement, true); if (status != "" && (DateTime.Now - statusAt).TotalSeconds > 9) { status = ""; Invalidate(); }
            if (!Visible || WindowState == FormWindowState.Minimized) return;
            if (insp.LastEnded != null)
            {
                double ago = (DateTime.Now - insp.EndedAt).TotalSeconds; AppGroup back = ago > 1.5 ? s.Apps.Find(g => g.Name == insp.LastEnded) : null;
                if (back != null) Say(back.Title + " closed, then something opened it again. End its launcher first, or stop its service on the Services page.", true); if (back != null || ago > 12) insp.LastEnded = null;
            }
            hud.Invalidate(); if (nav.Index == 0) Metric(); if (nav.Index == 1) FillApps();
            if (nav.Index < 2 && selected != null) { AppGroup g = s.Apps.Find(x => x.Name == selected); if (g == null) Pick(null); else insp.Show(g); }
            if (nav.Index == 2) PollHardware();
        }
        void PollHardware()
        {
            if (polling || !Hardware.Ready) { hw.Invalidate(); return; } polling = true;
            ThreadPool.QueueUserWorkItem(_ => { List<SpecGroup> g = null; try { Hardware.PollGpus(); g = Hardware.GpuGroups(); g.AddRange(Hardware.Groups); } catch (Exception e) { Program.Log(e); } polling = false; try { if (g != null) BeginInvoke((Action)(() => hw.Set(g))); } catch { } });
        }

        static void Hint(TextBox t, string s) { t.HandleCreated += (o, e) => Native.SendMessageW(t.Handle, 0x1501, (IntPtr)1, s); if (t.IsHandleCreated) Native.SendMessageW(t.Handle, 0x1501, (IntPtr)1, s); }
        void BuildGrids()
        {
            Func<object, AppGroup> A = o => (AppGroup)o; apps.Key = o => A(o).Name; apps.Icon = o => A(o).Icon; apps.Faded = o => A(o).Suspended; apps.Empty = "No apps match your search.";
            apps.Cols.Add(new Col("App", 2.6, o => A(o).Title + (A(o).Procs.Count > 1 ? " (" + A(o).Procs.Count + ")" : "") + (A(o).Suspended ? ", frozen" : "")));
            Action<string, double, Func<AppGroup, string>, Func<AppGroup, double>, Func<AppGroup, double>, Color> num = (t, w, x, v, h, c) => { var k = new Col(t, w, o => x(A(o))); k.Right = true; k.Sort = o => v(A(o)); k.Heat = o => h(A(o)); k.Color = c; apps.Cols.Add(k); };
            num("CPU", 1, g => Fmt.Pct(g.Cpu), g => g.Cpu, g => g.Cpu / 50, Ui.Cpu); num("RAM", 1.1, g => Fmt.Bytes(g.Ram), g => g.Ram, g => snap == null ? 0 : 4.0 * g.Ram / Math.Max(1, snap.RamTotal), Ui.Ram); num("GPU", 1, g => Fmt.Pct(g.Gpu), g => g.Gpu, g => g.Gpu / 80, Ui.Gpu);
            num("VRAM", 1.1, g => Fmt.Bytes(g.Vram), g => g.Vram, g => snap == null || snap.VramTotal == 0 ? 0 : 2.0 * g.Vram / snap.VramTotal, Ui.Vram); num("Disk", 1.1, g => Fmt.DiskRate(g.Disk), g => g.Disk, g => g.Disk / 2e8, Ui.Disk); num("Internet", 1.2, g => Fmt.Rate(g.Net), g => g.Net, g => g.Net / 6e6, Ui.Net);
            apps.SortCol = 2; apps.SortDesc = true; apps.SelectionChanged += () => Pick(apps.SelectedKey); apps.AccessibleName = "Apps";

            Func<object, StartupItem> U = o => (StartupItem)o; start.Key = o => U(o).Place + "|" + U(o).Name + "|" + (U(o).Removed != null ? "x" + cfg.Removed.IndexOf(U(o).Removed) : ""); start.Faded = o => U(o).State != "On"; start.Empty = "No apps start with Windows from the places Void checks."; start.AccessibleName = "Startup apps";
            start.Cols.Add(new Col("App", 2, o => U(o).Title)); start.Cols.Add(new Col("At startup", 0.8, o => U(o).State)); start.Cols.Add(new Col("For", 0.8, o => U(o).Who)); start.Cols.Add(new Col("What it runs", 4, o => U(o).Value)); start.SelectionChanged += StartupButtons;
            Func<object, ServiceItem> V = o => (ServiceItem)o; serv.Key = o => V(o).Name; serv.Faded = o => V(o).State != "Running"; serv.Empty = "No services match your search."; serv.AccessibleName = "Services";
            serv.Cols.Add(new Col("Service", 3, o => V(o).Title)); serv.Cols.Add(new Col("Status", 1, o => V(o).State)); serv.Cols.Add(new Col("Short name", 2, o => V(o).Name)); serv.SelectionChanged += ServiceButtons;
            Func<object, AppRule> R = o => (AppRule)o; ruleGrid.Key = o => R(o).Exe; ruleGrid.Empty = "No limits saved yet. Pick an app in Orbit or Apps, set its RAM, CPU or internet, then choose Save limits."; ruleGrid.AccessibleName = "Saved limits";
            ruleGrid.Cols.Add(new Col("App", 1.4, o => R(o).Title)); ruleGrid.Cols.Add(new Col("Limits", 4, o => R(o).Describe())); ruleGrid.SelectionChanged += () => ruClear.Enabled = ruleGrid.Selected != null; ruleGrid.Activated += () => { selected = R(ruleGrid.Selected).Exe; nav.Go(1); Pick(selected); };
        }
        void BuildSettings()
        {
            var a = new Toggle("Open Void instead of Task Manager", "Ctrl+Shift+Esc and the taskbar menu will open Void. Void copies itself to Program Files first, so moving this file later won't break the shortcut. Turn this off before you uninstall."); a.On = Integration.ReplacesTaskManager; a.Change = v => Did(Integration.ReplaceTaskManager(v), v ? "Ctrl+Shift+Esc now opens Void." : "Task Manager is back on Ctrl+Shift+Esc.");
            var b = new Toggle("Start with Windows", "Void starts hidden near the clock when you sign in, so your saved RAM and CPU limits always apply."); b.On = Integration.StartsWithWindows; b.Change = v => Did(Integration.StartWithWindows(v), v ? "Void will start when you sign in." : "Void won't start by itself any more.");
            var m = new Toggle("Moving black hole", "Turn this off for a still picture. The motion only runs while Orbit is open and in front."); m.On = orbit.Moving = cfg.Motion; m.Change = v => { cfg.Motion = orbit.Moving = v; lock (cfg) cfg.Save(); return true; };
            hot.Value = cfg.Hotkey; hot.Complain = t => Say(t, true); hot.Listening = v => { if (v) { Native.UnregisterHotKey(Handle, HotId); Say("Press the keys you want, or Esc to cancel.", false); } else Bind(cfg.Hotkey); };
            hot.Change = v => { if (!Bind(v)) { Bind(cfg.Hotkey); Say(HotkeyBox.Keys2(v) + " is already used by Windows or another app, so your shortcut is still " + HotkeyBox.Keys2(cfg.Hotkey) + ".", true); return false; } cfg.Hotkey = v; lock (cfg) cfg.Save(); Say(HotkeyBox.Keys2(v) + " now opens and closes Void.", false); return true; };
            var c = new Toggle("Keep running when closed", "Closing the window hides Void near the clock instead of quitting, so your shortcut can open it again."); c.On = cfg.CloseToTray; c.Change = v => { cfg.CloseToTray = v; lock (cfg) cfg.Save(); tray.Visible = v; return true; }; toggles.Add(a); toggles.Add(b); toggles.Add(c); toggles.Add(m);
        }
        bool Did(string err, string ok) { Say(err ?? ok, err != null); return err == null; }

        void FillApps() { if (snap == null) return; string q = find.Text.Trim().ToLower(); apps.Empty = q.Length > 0 ? "No apps match your search." : "None of your own apps are open. Choose Everything to see Windows' own processes."; apps.SetRows(snap.Apps.FindAll(g => (q.Length > 0 || scope.Index == 1 || !g.IsWindows) && (q.Length == 0 || g.Title.ToLower().Contains(q) || g.Name.ToLower().Contains(q))).ToArray()); }
        void FillRules() { lock (cfg) ruleGrid.SetRows(cfg.Rules.ToArray()); ruClear.Enabled = ruleGrid.Selected != null; }
        void FillStartup() { start.SetRows(Startup.List(cfg).ToArray()); StartupButtons(); }
        void StartupButtons() { var i = start.Selected as StartupItem; stOn.Enabled = i != null && i.Removed == null; stDel.Enabled = i != null; stOn.Text = i != null && !i.Enabled ? "Turn on" : "Turn off"; stDel.Text = i != null && i.Removed != null ? "Put back" : "Remove"; }
        void StartupToggle() { var i = start.Selected as StartupItem; if (i == null) return; try { Startup.SetEnabled(i, !i.Enabled); Say(i.Title + (i.Enabled ? " won't start with Windows." : " will start with Windows."), false); } catch (Exception e) { Say(e.Message, true); } FillStartup(); }
        void StartupRemove()
        {
            var i = start.Selected as StartupItem; if (i == null) return;
            try
            {
                if (i.Removed != null) { if (!Ask.Confirm(this, "Put " + i.Title + " back?", "It will run this when you sign in:\n" + i.Value, "Put back")) return; Startup.Restore(i, cfg); Say(i.Title + " is back in startup.", false); }
                else { if (!Ask.Confirm(this, "Remove " + i.Title + " from startup?", "The app stays installed. Void keeps a copy of the entry, so you can put it back from this list.", "Remove")) return; Startup.Remove(i, cfg); Say(i.Title + " removed from startup.", false); }
            }
            catch (Exception e) { Say(e.Message, true); }
            FillStartup();
        }
        void LoadServices() { ThreadPool.QueueUserWorkItem(_ => { List<ServiceItem> l; try { l = Services.List(); } catch (Exception e) { Program.Log(e); return; } try { BeginInvoke((Action)(() => { services = l; FillServices(); })); } catch { } }); }
        void FillServices() { string q = findServ.Text.Trim().ToLower(); serv.SetRows(services.FindAll(x => x.Title.ToLower().Contains(q) || x.Name.ToLower().Contains(q)).ToArray()); ServiceButtons(); }
        void ServiceButtons() { var i = serv.Selected as ServiceItem; svStart.Enabled = !servBusy && i != null && i.State == "Stopped"; svStop.Enabled = svRe.Enabled = !servBusy && i != null && i.CanStop; }
        void Service(bool stop, bool go)
        {
            var i = serv.Selected as ServiceItem; if (i == null) return; string verb = stop && go ? "Restart" : stop ? "Stop" : "Start";
            if (stop && !Ask.Confirm(this, verb + " " + i.Title + "?", "Services run parts of Windows and your apps in the background. If you're not sure what this one does, leave it running.", verb)) return;
            servBusy = true; ServiceButtons(); Say((stop ? go ? "Restarting " : "Stopping " : "Starting ") + i.Title + "...", false);
            ThreadPool.QueueUserWorkItem(_ => { string r = Services.Do(i.Name, stop, go); try { BeginInvoke((Action)(() => { servBusy = false; Say(r ?? i.Title + (stop ? go ? " restarted." : " stopped." : " started."), r != null); LoadServices(); })); } catch { } });
        }
        void CheckUpdate()
        {
            upd.Enabled = false; Say("Checking GitHub for a new version...", false);
            Work(() => Updater.Check(), rel =>
            {
                if (rel == null) { upd.Enabled = true; Say("You have the latest version.", false); return; }
                string v = rel.Version.ToString(3); if (!Ask.Confirm(this, "Update to version " + v + "?", "Void will download it, close and open again. Your limits and settings stay the same.", "Update")) { upd.Enabled = true; Say("Update skipped.", false); return; }
                Say("Downloading version " + v + "...", false);
                Work(() => { Updater.Install(rel); return rel; }, x => { try { Updater.Relaunch(); quitting = true; Close(); } catch (Exception e) { Program.Log(e); upd.Enabled = true; Say("Updated. Close Void and open it again to finish.", false); } });
            });
        }
        void Work(Func<Updater.Release> job, Action<Updater.Release> then)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Updater.Release r = null; string err = null; try { r = job(); } catch (Exception e) { err = e is WebException ? "The download didn't finish. Try again." : e.Message; if (!(e is WebException)) Program.Log(e); }
                try { BeginInvoke((Action)(() => { if (err != null) { upd.Enabled = true; Say(err, true); } else then(r); })); } catch { }
            });
        }
        void RunCommand()
        {
            string c = Ask.Input(this, "Run a command", "Type a program, folder or command. It runs with administrator rights.", "Run"); if (string.IsNullOrEmpty(c)) return;
            try { try { Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(c)) { UseShellExecute = true }); } catch { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/k " + c)); } Say("Started " + c, false); } catch (Exception e) { Say(e.Message, true); }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.F) { nav.Go(1); find.Focus(); e.Handled = true; } else if (e.KeyCode == Keys.F5 && nav.Index == 7) { files.Rescan(); e.Handled = true; } else if (e.KeyCode == Keys.Delete && nav.Index == 7) { files.DeleteSelected(); e.Handled = true; } else if (e.KeyCode == Keys.Delete && nav.Index < 2 && !(ActiveControl is TextBox)) { insp.End(); e.Handled = true; } else if (e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D8) { nav.Spot(e.KeyCode - Keys.D1); e.Handled = true; }
            base.OnKeyDown(e);
        }

        void Page()
        {
            int p = nav.Index; SuspendLayout(); Do(p == 0, orbit, metric); Do(p == 1, apps, scope, find); Do(p < 2, insp); Do(p == 2, hw); Do(p == 3, start, stOn, stDel); Do(p == 4, serv, findServ, svStart, svStop, svRe); Do(p == 5, ruleGrid, ruClear); Do(p == 6, upd, hot); Do(p == 7, files); foreach (Toggle t in toggles) t.Visible = p == 6; ResumeLayout(); Place(); Motion(); Invalidate();
            if (p == 1) FillApps(); if (p == 2) PollHardware(); if (p == 3) FillStartup(); if (p == 4) LoadServices(); if (p == 5) FillRules(); if (p == 7) files.Open(); if (snap != null && p == 0) Metric();
        }
        static void Do(bool v, params Control[] cs) { foreach (Control c in cs) c.Visible = v; }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Place(); Motion(); }
        int X0 { get { return Ui.S(184); } }
        void Place()
        {
            if (nav.Items == null || ClientSize.Height < 50) return; int W = ClientSize.Width, H = ClientSize.Height, x = X0, foot = Ui.S(30), hh = Ui.S(74), iw = Ui.S(316), y = hh + Ui.S(12), b = H - foot, r = W - Ui.S(20);
            nav.SetBounds(0, 0, x, H - Ui.S(62)); run.SetBounds(Ui.S(10), H - Ui.S(52), x - Ui.S(22), Ui.S(34)); hud.SetBounds(x, 0, W - x, hh); insp.SetBounds(W - iw, hh, iw, H - hh);
            int cw = W - iw - x; orbit.SetBounds(x, hh, cw, b - hh); metric.SetBounds(x + Ui.S(16), y + Ui.S(4), Ui.S(370), Ui.S(32)); metric.BringToFront();
            find.SetBounds(x + Ui.S(12), y + Ui.S(3), Ui.S(230), Ui.S(30)); scope.SetBounds(W - iw - Ui.S(222), y, Ui.S(206), Ui.S(32)); int t = y + Ui.S(42); apps.SetBounds(x + Ui.S(2), t, cw - Ui.S(10), b - t); files.SetBounds(x + Ui.S(16), hh + Ui.S(10), W - x - Ui.S(32), b - hh - Ui.S(10)); hw.SetBounds(x + Ui.S(16), hh + Ui.S(6), W - x - Ui.S(24), b - hh - Ui.S(6));
            int lt = y + Ui.S(66), bw = Ui.S(112); start.SetBounds(x + Ui.S(6), lt, W - x - Ui.S(14), b - lt); stDel.SetBounds(r - bw, y + Ui.S(8), bw, Ui.S(36)); stOn.SetBounds(r - 2 * bw - Ui.S(8), y + Ui.S(8), bw, Ui.S(36));
            serv.SetBounds(x + Ui.S(6), lt, W - x - Ui.S(14), b - lt); svRe.SetBounds(r - bw, y + Ui.S(8), bw, Ui.S(36)); svStop.SetBounds(r - 2 * bw - Ui.S(8), y + Ui.S(8), bw, Ui.S(36)); svStart.SetBounds(r - 3 * bw - Ui.S(16), y + Ui.S(8), bw, Ui.S(36)); findServ.SetBounds(r - 3 * bw - Ui.S(250), y + Ui.S(11), Ui.S(218), Ui.S(30));
            ruleGrid.SetBounds(x + Ui.S(6), lt, W - x - Ui.S(14), b - lt); ruClear.SetBounds(r - Ui.S(130), y + Ui.S(8), Ui.S(130), Ui.S(36)); int ty = y + Ui.S(48); hot.SetBounds(x + Ui.S(16), ty, Ui.S(190), Ui.S(36)); ty += Ui.S(58); foreach (Toggle g in toggles) { g.SetBounds(x + Ui.S(16), ty, W - x - Ui.S(40), Ui.S(70)); ty += Ui.S(80); } upd.SetBounds(x + Ui.S(16), ty + Ui.S(6), Ui.S(170), Ui.S(36));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Ui.Q(g); int p = nav.Index, x = X0 + Ui.S(16), y = Ui.S(74 + 12);
            string[] heads = { null, null, null, "Startup apps", "Services", "Saved limits", "Settings", null }, notes = { null, null, null, "What launches when you sign in.", "Background parts of Windows and apps.", "Applied each time the app opens. Double-click one to change it.", null, null };
            if (heads[p] != null) { Ui.T(g, heads[p], Ui.F(24, true), Ui.Text, x, y, Ui.S(420), Ui.S(32), 0); if (notes[p] != null) Ui.T(g, notes[p], Ui.F(14), Ui.Dim, x, y + Ui.S(32), Ui.S(p == 4 ? 330 : 520), Ui.S(20), 0); }
            if (p == 6) { Ui.T(g, "Shortcut", Ui.F(16, true), Ui.Text, hot.Right + Ui.S(16), hot.Top - Ui.S(2), Ui.S(300), Ui.S(20), 0); Ui.T(g, "Opens and closes Void, even from inside a game. Click the box to change it. Void has to be running.", Ui.F(13.5), Ui.Dim, hot.Right + Ui.S(16), hot.Top + Ui.S(18), ClientSize.Width - hot.Right - Ui.S(30), Ui.S(20), 0); }
            if (p == 6) Ui.T(g, "You have version " + Updater.Current.ToString(3) + ".", Ui.F(14), Ui.Dim, upd.Right + Ui.S(14), upd.Top, Ui.S(300), upd.Height, 0);
            string s = status != "" ? status : snap == null ? "Reading your apps..." : snap.Apps.Count + " apps, " + snap.ProcCount + " processes"; int right = ClientSize.Width - (p < 2 ? Ui.S(316) : 0) - Ui.S(12);
            Ui.T(g, s, Ui.F(13.5), status != "" ? statusBad ? Ui.Hot : Ui.Text : Ui.Dim, x, ClientSize.Height - Ui.S(29), right - x, Ui.S(26), 0);
        }
    }
}
