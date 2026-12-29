using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace VoidApp
{
    // Boxes sized by how much room each thing takes, coloured like the black hole's disk: hottest means biggest.
    class HeatMap : Selectable
    {
        class Box { public Node N; public RectangleF R; public Color C; }
        Node at; readonly List<Box> boxes = new List<Box>(); Bitmap art; Node hover; public string SelectedKey; public event Action<Node> Picked, Opened; public Func<Node, string> Key;
        public HeatMap() { AccessibleName = "Map of what takes up space. The list beside it shows the same items."; TabStop = false; Cursor = Cursors.Default; }
        public void Show(Node n) { at = n; Build(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Build(); }
        static readonly Color[] Ramp = { Color.FromArgb(46, 26, 92), Color.FromArgb(108, 44, 168), Color.FromArgb(214, 52, 128), Color.FromArgb(255, 140, 66), Color.FromArgb(255, 214, 150) };
        static Color Heat(double t) { t = Math.Max(0, Math.Min(0.999, t)) * 4; int i = (int)t; return Ui.Mix(Ramp[i], Ramp[i + 1], t - i); }

        // Squarified layout: keeps boxes close to square so sizes are easy to compare.
        static void Lay(List<Node> ns, RectangleF r, Action<Node, RectangleF> put)
        {
            double total = 0; foreach (Node n in ns) total += n.Size; if (total <= 0 || r.Width < 2 || r.Height < 2) return; double k = r.Width * (double)r.Height / total; int i = 0;
            while (i < ns.Count && r.Width > 1 && r.Height > 1)
            {
                double side = Math.Min(r.Width, r.Height), sum = 0, worst = double.MaxValue; int j = i;
                while (j < ns.Count) { double a = Math.Max(0.01, ns[j].Size * k), s2 = sum + a, big = Math.Max(0.01, ns[i].Size * k), w = Math.Max(side * side * big / (s2 * s2), s2 * s2 / (side * side * a)); if (w > worst && j > i) break; worst = w; sum = s2; j++; }
                float thick = (float)(sum / side), off = 0; bool tall = r.Width >= r.Height;
                for (int q = i; q < j; q++) { float len = (float)(ns[q].Size * k / thick); put(ns[q], tall ? new RectangleF(r.X, r.Y + off, thick, len) : new RectangleF(r.X + off, r.Y, len, thick)); off += len; }
                r = tall ? new RectangleF(r.X + thick, r.Y, r.Width - thick, r.Height) : new RectangleF(r.X, r.Y + thick, r.Width, r.Height - thick); i = j;
            }
        }
        void Build()
        {
            boxes.Clear(); if (art != null) art.Dispose(); art = null; if (at == null || Width < 20 || Height < 20) { Invalidate(); return; }
            var kids = DiskScan.Children(at).FindAll(n => n.Size > 0); if (kids.Count > 90) kids.RemoveRange(90, kids.Count - 90); double top = kids.Count > 0 ? kids[0].Size : 1;
            art = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(art))
            {
                g.Clear(Ui.Deep); Ui.Q(g);
                Lay(kids, new RectangleF(0, 0, Width, Height), (n, r) =>
                {
                    var b = new Box(); b.N = n; b.R = RectangleF.Inflate(r, -Ui.S(1), -Ui.S(1)); if (b.R.Width < 2 || b.R.Height < 2) return; b.C = Heat(0.08 + 0.80 * Math.Pow(n.Size / top, 0.55)); boxes.Add(b);
                    using (var br = new LinearGradientBrush(RectangleF.Inflate(b.R, 1, 1), Ui.Mix(b.C, Color.White, 0.10), Ui.Mix(b.C, Ui.Deep, 0.30), 60f)) g.FillRectangle(br, b.R);
                    float head = Ui.S(24); if (n.Dir && b.R.Width > Ui.S(70) && b.R.Height > Ui.S(70)) { var sub = DiskScan.Children(n).FindAll(x => x.Size > 0); if (sub.Count > 40) sub.RemoveRange(40, sub.Count - 40); var ir = new RectangleF(b.R.X + Ui.S(4), b.R.Y + head + Ui.S(18), b.R.Width - Ui.S(8), b.R.Height - head - Ui.S(22)); Lay(sub, ir, (x, q) => { q.Inflate(-0.8f * Ui.K, -0.8f * Ui.K); if (q.Width > 1.5f && q.Height > 1.5f) using (var br = new SolidBrush(Color.FromArgb(38, 8, 4, 20))) g.FillRectangle(br, q); }); }
                    if (b.R.Width > Ui.S(44) && b.R.Height > Ui.S(20))
                    {
                        double lum = (b.C.R * 0.3 + b.C.G * 0.59 + b.C.B * 0.11) / 255; Color ink = lum > 0.52 ? Ui.Deep : Color.White;
                        Ui.T(g, n.Name, Ui.F(13.5, true), ink, b.R.X + Ui.S(6), b.R.Y + Ui.S(3), b.R.Width - Ui.S(10), Ui.S(18), 0); if (b.R.Height > Ui.S(40)) Ui.T(g, Fmt.Bytes(n.Size), Ui.F(12.5), Ui.A(ink, 210), b.R.X + Ui.S(6), b.R.Y + Ui.S(20), b.R.Width - Ui.S(10), Ui.S(17), 0);
                    }
                });
            }
            Invalidate();
        }
        Node Hit(Point p) { foreach (Box b in boxes) if (b.R.Contains(p)) return b.N; return null; }
        protected override void OnMouseMove(MouseEventArgs e) { Node h = Hit(e.Location); if (h != hover) { hover = h; Cursor = h == null ? Cursors.Default : Cursors.Hand; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = null; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Node h = Hit(e.Location); if (h != null && Picked != null) Picked(h); base.OnMouseDown(e); }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { Node h = Hit(e.Location); if (h != null && Opened != null) Opened(h); base.OnMouseDoubleClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Ui.Q(g); if (art != null) g.DrawImageUnscaled(art, 0, 0); else g.Clear(Ui.Deep);
            foreach (Box b in boxes) { bool sel = Key(b.N) == SelectedKey; if (sel || b.N == hover) using (var p = new Pen(sel ? Color.White : Color.FromArgb(150, 255, 255, 255), sel ? 2.4f * Ui.K : 1.4f * Ui.K)) g.DrawRectangle(p, b.R.X + 1, b.R.Y + 1, b.R.Width - 2, b.R.Height - 2); }
        }
    }

    class FilesView : Base
    {
        public Action<string, bool> Say; DiskScan scan; Node at; bool busy; string warned; Bitmap folderIcon, fileIcon; List<DriveInfo> drives = new List<DriveInfo>();
        readonly Segments view = new Segments("Folders", "Biggest files", "Installed apps", "Ghost files"); readonly Grid list = new Grid(), big = new Grid(), apps = new Grid(), haunt = new Grid(); readonly HeatMap map = new HeatMap();
        readonly Btn go = new Btn("Scan my drives"), bin = new Btn("Empty Recycle Bin"), up = new Btn("Back"), del = new Btn("Delete"), open = new Btn("Show in Explorer"); readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer(); List<Node> biggest = new List<Node>(); List<Ghost> ghosts = new List<Ghost>();

        public FilesView()
        {
            go.Solid = true; go.Accent = Ui.Gpu; del.Solid = true; del.Accent = Ui.Hot; view.Accent = Ui.Hot; view.AccessibleName = "What to show"; tick.Interval = 350; tick.Tick += (o, e) => Tick(); map.Key = Key;
            Func<object, Node> N = o => (Node)o;
            foreach (Grid g in new[] { list, big })
            {
                g.Key = o => Key(N(o)); g.Icon = o => N(o).Dir ? folderIcon : fileIcon; g.Faded = o => N(o).Rest || N(o).Denied || Blocked(N(o)) != null; g.Cols.Add(new Col("Name", 2.6, o => N(o).Name + (N(o).Link ? " (link)" : "")));
                var s = new Col("Size", 1, o => Fmt.Bytes(N(o).Size)); s.Right = true; s.Sort = o => N(o).Size; s.Color = Ui.Cpu; s.Heat = o => { double t = g == list ? (at == null ? 0 : at.Size) : (biggest.Count > 0 ? biggest[0].Size : 0); return t <= 0 ? 0 : N(o).Size / t; };
                if (g == big) { var w = new Col("Folder", 3, o => N(o).Parent == null ? "" : N(o).Parent.Path); g.Cols.Add(w); } else { var c = new Col("Files", 0.8, o => N(o).Dir ? N(o).Count.ToString("N0") : ""); c.Right = true; c.Sort = o => N(o).Count; g.Cols.Add(c); }
                g.Cols.Add(s); g.SortCol = 2; g.SortDesc = true; g.SelectionChanged += Buttons;
            }
            list.AccessibleName = "Folders and files"; big.AccessibleName = "Biggest files"; list.Activated += () => { var n = list.Selected as Node; if (n != null) Into(n); }; list.SelectionChanged += () => { map.SelectedKey = list.SelectedKey; map.Invalidate(); };
            map.Picked += n => { list.SelectedKey = map.SelectedKey = Key(n); list.Invalidate(); map.Invalidate(); Buttons(); }; map.Opened += Into; big.Activated += Reveal;
            Func<object, InstalledApp> I = o => (InstalledApp)o; apps.Key = o => I(o).Key; apps.AccessibleName = "Installed apps"; apps.Cols.Add(new Col("App", 3, o => I(o).Name)); apps.Cols.Add(new Col("Made by", 2, o => I(o).Maker)); var z = new Col("Size", 1, o => I(o).Size > 0 ? Fmt.Bytes(I(o).Size) : "Unknown"); z.Right = true; z.Sort = o => I(o).Size; z.Color = Ui.Cpu; z.Heat = o => I(o).Size / 60e9; apps.Cols.Add(z); apps.SortCol = 2; apps.SortDesc = true; apps.SelectionChanged += Buttons; apps.Empty = "No installed apps found.";
            Func<object, Ghost> H = o => (Ghost)o; haunt.Key = o => Key(H(o).N); haunt.Icon = o => folderIcon; haunt.AccessibleName = "Ghost files"; haunt.Cols.Add(new Col("Name", 1.7, o => H(o).N.Name)); var q = new Col("Verdict", 0.9, o => H(o).Kind); haunt.Cols.Add(q); haunt.Cols.Add(new Col("Why", 2.7, o => H(o).Why)); haunt.Cols.Add(new Col("Where", 2.2, o => H(o).N.Parent.Path));
            var hs = new Col("Size", 0.9, o => Fmt.Bytes(H(o).N.Size)); hs.Right = true; hs.Sort = o => H(o).N.Size; hs.Color = Ui.Cpu; hs.Heat = o => ghosts.Count == 0 ? 0 : (double)H(o).N.Size / Math.Max(1, ghosts[0].N.Size); haunt.Cols.Add(hs); haunt.SortCol = 4; haunt.SortDesc = true; haunt.SelectionChanged += Buttons; haunt.Activated += Reveal;
            foreach (Control c in new Control[] { view, list, big, apps, haunt, map, go, bin, up, del, open }) Controls.Add(c);
            view.Changed += () => { Fill(); Lay(); }; go.Click += (o, e) => { if (scan != null && !scan.Done) scan.Stop = true; else Start(); }; bin.Click += (o, e) => EmptyBin(); up.Click += (o, e) => Into(at == null ? null : at.Parent); del.Click += (o, e) => DeleteSelected(); open.Click += (o, e) => Reveal();
            folderIcon = Draw(true); fileIcon = Draw(false);
        }
        static Bitmap Draw(bool dir)
        {
            int s = Ui.S(20); var b = new Bitmap(s, s); float k = s / 20f; using (Graphics g = Graphics.FromImage(b)) { Ui.Q(g); if (dir) { Ui.Fill(g, Ui.Mix(Ui.Cpu, Ui.Hot, 0.35), new RectangleF(1.5f * k, 4 * k, 8 * k, 6 * k), 1.5f * k); Ui.Fill(g, Ui.Cpu, new RectangleF(1.5f * k, 6 * k, 17 * k, 11 * k), 2 * k); } else { Ui.Fill(g, Ui.Dim, new RectangleF(4 * k, 2 * k, 12 * k, 16 * k), 2 * k); using (var p = new Pen(Ui.Panel, 1.4f * k)) for (int i = 0; i < 3; i++) g.DrawLine(p, 7 * k, (7 + i * 3) * k, 13 * k, (7 + i * 3) * k); } } return b;
        }
        static string Key(Node n) { return n == null ? null : (n.Rest ? "rest|" : "") + (n.Rest ? n.Parent.Path : n.Path); }
        static string Blocked(Node n) { return n.Rest ? "Those are lots of small files counted together. Use Show in Explorer to see them." : Remover.Guard(n.Path); }
        public void Rescan() { if (!busy && (scan == null || scan.Done)) Start(); }
        public void Halt() { if (scan != null) scan.Stop = true; }
        public void Open() { drives = DiskScan.Ready(); if (!busy) Fill(); Buttons(); Lay(); Invalidate(); }

        void Start()
        {
            drives = DiskScan.Ready(); long used = 0; var roots = new List<string>(); foreach (DriveInfo d in drives) { roots.Add(d.Name); try { used += d.TotalSize - d.TotalFreeSpace; } catch { } }
            if (roots.Count == 0) { Say("No drives are ready to scan.", true); return; }
            scan = new DiskScan(roots); scan.Target = used; at = null; biggest.Clear(); ghosts.Clear(); list.SelectedKey = big.SelectedKey = haunt.SelectedKey = null; DiskScan s = scan;
            var t = new Thread(() => { List<Node> b; var gs = new List<Ghost>(); try { s.Run(); b = s.Biggest(400); if (!s.Stop) gs = Ghosts.Find(s); } catch (Exception x) { Program.Log(x); s.Stop = s.Done = true; b = new List<Node>(); } try { BeginInvoke((Action)(() => { if (scan != s) return; biggest = b; ghosts = gs; long gb = 0; foreach (Ghost g in gs) gb += g.N.Size; tick.Stop(); Tick(); Say((s.Stop ? "Scan stopped early. " : "") + "Scanned " + s.Files.ToString("N0") + " files in " + Math.Max(1, (int)s.Time.Elapsed.TotalSeconds) + " seconds." + (s.Denied > 0 ? " Windows kept " + s.Denied.ToString("N0") + (s.Denied == 1 ? " folder" : " folders") + " private." : "") + (gs.Count > 0 ? " Found " + gs.Count + (gs.Count == 1 ? " ghost" : " ghosts") + " taking up " + Fmt.Bytes(gb) + ". See Ghost files." : ""), false); })); } catch { } }); t.IsBackground = true; t.Start(); tick.Start(); Tick();
        }
        void Tick() { if (scan == null) return; go.Text = scan.Done ? "Scan again" : "Stop scan"; if (Visible) { Fill(); Invalidate(); } Buttons(); }

        void Fill()
        {
            if (view.Index == 2) { if (!busy) apps.SetRows(Installed.List(scan).ToArray()); Buttons(); return; }
            if (scan == null) { haunt.Empty = "Press Scan my drives to look for ghosts: games and apps that are gone from their launcher but still take up space."; haunt.SetRows(new object[0]); list.Empty = big.Empty = "Press Scan my drives to see what's taking up space. Nothing gets deleted unless you pick it."; list.SetRows(new object[0]); big.SetRows(new object[0]); map.Show(null); return; }
            if (view.Index == 1) { big.Empty = scan.Done ? "No files over 1 MB." : "The biggest files show up when the scan finishes."; big.SetRows(biggest.ToArray()); Buttons(); return; }
            if (view.Index == 3) { haunt.Empty = !scan.Done ? "Ghosts show up when the scan finishes." : scan.Stop ? "The scan was stopped early. Run a full scan to look for ghosts." : "No ghosts found. Everything here belongs to something."; haunt.SetRows(ghosts.ToArray()); Buttons(); return; }
            var kids = at == null ? new List<Node>(scan.Drives) : DiskScan.Children(at); list.Empty = "This folder is empty."; list.SetRows(kids.ToArray());
            Node root = at; if (root == null) { root = new Node(); root.Dir = true; root.Kids = kids; } map.SelectedKey = list.SelectedKey; map.Show(root); Buttons();
        }
        void Into(Node n)
        {
            if (busy || (n != null && (!n.Dir || n.Link || n.Rest))) return; string from = at == null ? null : Key(at); bool upward = n == null || (at != null && at.Parent == n); at = n; list.SelectedKey = upward ? from : null; list.ToTop(); Fill(); Invalidate();
        }
        Ghost Haunt { get { return view.Index == 3 ? haunt.Selected as Ghost : null; } }
        Node Current { get { Ghost h = Haunt; return h != null ? h.N : (view.Index == 0 ? list.Selected : view.Index == 1 ? big.Selected : null) as Node; } }
        void Buttons()
        {
            Node n = Current; var a = view.Index == 2 ? apps.Selected as InstalledApp : null; up.Enabled = at != null && !busy; del.Text = view.Index == 2 ? "Close and uninstall" : "Delete"; del.Enabled = !busy && (a != null || (n != null && !n.Rest)); open.Enabled = n != null || (a != null && a.Folder.Length > 3); go.Enabled = !busy; bin.Enabled = !busy;
            // Say why something is off limits as soon as it's picked, instead of after pressing Delete.
            string k = n == null ? null : Key(n); if (k != warned) { warned = k; string b = n == null || n.Rest ? null : Remover.Guard(n.Path); if (b != null && n.Parent != null) Say(n.Name + ": " + b, false); }
        }
        void Reveal()
        {
            Node n = Current; var a = view.Index == 2 ? apps.Selected as InstalledApp : null; string p = n != null ? (n.Rest ? n.Parent.Path : n.Path) : a != null ? a.Folder : null; if (p == null) return;
            try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), (n != null && !n.Rest && n.Parent != null ? "/select," : "") + "\"" + p + "\"")); } catch (Exception x) { Say(x.Message, true); }
        }
        void EmptyBin()
        {
            if (!Ask.Confirm(FindForm(), "Empty the Recycle Bin?", "Everything in it, on every drive, will be deleted for good.", "Empty it")) return; IntPtr w = FindForm().Handle; Job("Emptying the Recycle Bin...", () => Remover.EmptyBin(w), e => { Say(e ?? "Recycle Bin emptied.", e != null); drives = DiskScan.Ready(); Forget("$Recycle.Bin"); });
        }
        // After a delete that only partly worked, measure that folder again so the numbers stay true.
        static void Remeasure(Node n)
        {
            var s = new DiskScan(new[] { n.Path }); s.Run(); Node f = s.Drives[0]; if (f.Kids != null) foreach (Node k in f.Kids) k.Parent = n; long ds = f.Size - n.Size, dc = f.Count - n.Count; lock (n) n.Kids = f.Kids; n.SmallSize = f.SmallSize; n.SmallCount = f.SmallCount; DiskScan.Add(n, ds, dc);
        }
        void Forget(string top) { if (scan != null) foreach (Node d in scan.Drives) { Node b = scan.Find(d.Name + top); if (b != null) DiskScan.Drop(b); } Fill(); Invalidate(); }
        // Runs off the UI thread, on a thread type the Windows shell needs.
        void Job(string doing, Func<string> work, Action<string> then)
        {
            busy = true; Buttons(); Say(doing, false); var t = new Thread(() => { string r; try { r = work(); } catch (Exception e) { Program.Log(e); r = "That didn't work: " + e.Message; } try { BeginInvoke((Action)(() => { busy = false; then(r); Buttons(); })); } catch { } }); t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        static string Names(List<string> c) { return c.Count == 0 ? "" : c.Count <= 3 ? string.Join(", ", c.ToArray()) : c[0] + ", " + c[1] + " and " + (c.Count - 2) + " more"; }

        public void DeleteSelected()
        {
            if (busy) return; if (view.Index == 2) { Uninstall(); return; } Node n = Current; if (n == null || n.Rest) return; string path = n.Path, no = Remover.Guard(path); if (no != null) { Say(n.Name + ": " + no, true); return; }
            bool early = scan != null && !scan.Done;
            string what = n.Dir ? (n.Link ? "This is only a link. What it points to stays." : (!early && n.Count <= 1 ? n.Count == 0 ? "The empty folder" : "The folder and the file in it" : "The folder and all " + (early ? "" : n.Count.ToString("N0") + " ") + "files in it") + (early ? ". It's still being measured." : ", " + Fmt.Bytes(n.Size) + ".")) : Fmt.Bytes(n.Size) + "."; what += "\n\nAnything using it gets closed first, and unsaved work in those apps is lost.";
            if (Remover.InCloud(path)) what += "\n\nIt's in OneDrive, so it also disappears from the cloud and your other devices."; if (n.Dir && Under(path, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86)) what += "\n\nIf this is an app, Installed apps can remove it more cleanly.";
            Ghost spook = Haunt; if (spook != null) what = (spook.Kind == "Old copy" ? spook.Why + ". This is the old copy, and the installed one isn't touched.\n\n" : spook.Kind == "Check first" ? "This looks unused, but Void can't be certain. If you're not sure, use the Recycle Bin so you can undo it.\n\n" : spook.Why + ".\n\n") + what + "\n\nA few games keep saves or mods in their folder. Open it first if you had any.";
            int pick = Ask.Choose(FindForm(), "Delete " + n.Name + "?", what, "Move to Recycle Bin", "Delete for good"); if (pick == 0) return; Removal r = null; IntPtr w = FindForm().Handle; bool dir = n.Dir;
            Job("Closing whatever uses " + n.Name + " and deleting it...", () => { r = Remover.Delete(path, dir, pick == 1, w); if (dir && scan.Done && Disk.Exists(path)) Remeasure(n); return r.Error; }, e =>
            {
                string closed = r != null && r.Closed.Count > 0 ? "Closed " + Names(r.Closed) + ". " : ""; bool gone = !Disk.Exists(path);
                if (gone) { DiskScan.Drop(n); biggest.RemoveAll(b => b == n || Remover.Under(b.Path, path)); ghosts.RemoveAll(b => b.N == n || Remover.Under(b.N.Path, path)); list.SelectedKey = big.SelectedKey = haunt.SelectedKey = null; }
                if (gone) Say(closed + n.Name + (pick == 1 ? " is in the Recycle Bin. Empty it to get " + (n.Size > 0 ? Fmt.Bytes(n.Size) : "the space") + " back." : n.Size > 0 ? " is gone. That frees " + Fmt.Bytes(n.Size) + "." : " is gone."), false);
                else if (r != null && r.AfterRestart && e == null) Say(closed + n.Name + " will be gone after your next restart. Windows is still holding part of it.", false); else Say(closed + (e ?? n.Name + " couldn't be deleted."), true);
                drives = DiskScan.Ready(); Fill(); Invalidate();
            });
        }
        static bool Under(string p, params Environment.SpecialFolder[] fs) { foreach (var f in fs) if (Remover.Under(p, Environment.GetFolderPath(f))) return true; return false; }
        void Uninstall()
        {
            var a = apps.Selected as InstalledApp; if (a == null) return; if (!Ask.Confirm(FindForm(), "Uninstall " + a.Name + "?", "Void closes it if it's open, then starts its own uninstaller. Follow the steps it shows. Unsaved work in it is lost.", "Uninstall")) return; var closed = new List<string>();
            Job("Closing " + a.Name + "...", () => Installed.Remove(a, closed), e => Say(e ?? (closed.Count > 0 ? "Closed " + Names(closed) + ". " : "") + a.Name + "'s uninstaller is open. The list updates when you come back to this page.", e != null));
        }

        // ---- layout
        int DriveH { get { return Ui.S(66); } }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Lay(); }
        void Lay()
        {
            int W = Width, H = Height, y = DriveH + Ui.S(14), bh = Ui.S(34); if (W < 100) return; view.SetBounds(0, y, Math.Min(Ui.S(470), W - Ui.S(314)), Ui.S(32)); go.SetBounds(W - Ui.S(140), y, Ui.S(140), bh); bin.SetBounds(W - Ui.S(302), y, Ui.S(154), bh); y += Ui.S(44);
            int v = view.Index; up.Visible = v == 0; up.SetBounds(0, y, Ui.S(66), bh); del.SetBounds(W - Ui.S(170), y, Ui.S(170), bh); open.SetBounds(W - Ui.S(322), y, Ui.S(144), bh); y += Ui.S(44); int split = v == 0 ? (int)(W * 0.52) : W;
            list.Visible = map.Visible = v == 0; big.Visible = v == 1; apps.Visible = v == 2; haunt.Visible = v == 3; haunt.SetBounds(0, y, W, H - y); list.SetBounds(0, y, split - Ui.S(14), H - y); map.SetBounds(split, y + Ui.S(2), W - split, H - y - Ui.S(4)); big.SetBounds(0, y, W, H - y); apps.SetBounds(0, y, W, H - y); Invalidate();
        }
        RectangleF Card(int i) { float g = Ui.S(10), w = Math.Min(Ui.S(300), (Width - g * (drives.Count - 1)) / Math.Max(1, drives.Count)); return new RectangleF(i * (w + g), 0, w, DriveH); }
        protected override void OnMouseMove(MouseEventArgs e) { bool on = false; if (scan != null) for (int i = 0; i < drives.Count; i++) on |= Card(i).Contains(e.Location); Cursor = on ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (scan == null) return; for (int i = 0; i < drives.Count; i++) if (Card(i).Contains(e.Location)) { Node d = scan.Drives.Find(x => x.Name == drives[i].Name); if (d == null) return; if (view.Index != 0) { view.Index = 0; Lay(); } Into(d); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Ui.Deep); Ui.Q(g);
            for (int i = 0; i < drives.Count; i++)
            {
                RectangleF r = Card(i); long total, free; string label; try { total = drives[i].TotalSize; free = drives[i].TotalFreeSpace; label = drives[i].VolumeLabel; } catch { continue; } double full = 1 - (double)free / total; bool here = at != null && at.Path.StartsWith(drives[i].Name, StringComparison.OrdinalIgnoreCase);
                Ui.Fill(g, here ? Ui.Raised : Ui.Panel, r, Ui.S(5)); float p = Ui.S(12), bw = r.Width - 2 * p; Ui.T(g, drives[i].Name.TrimEnd('\\') + (string.IsNullOrEmpty(label) || label.StartsWith(drives[i].Name.TrimEnd(new[] { '\\' })) ? "" : " " + label), Ui.F(15, true), Ui.Text, r.X + p, Ui.S(7), bw, Ui.S(20), 0); Ui.T(g, Fmt.Bytes(free) + " free of " + Fmt.Bytes(total), Ui.F(13), full > 0.9 ? Ui.Hot : Ui.Dim, r.X + p, Ui.S(26), bw, Ui.S(18), 0);
                var bar = new RectangleF(r.X + p, Ui.S(49), bw, Ui.S(6)); Ui.Fill(g, Ui.Line, bar, Ui.S(3)); if (full > 0.01) using (var gp = Ui.Round(new RectangleF(bar.X, bar.Y, (float)(bar.Width * full), bar.Height), Ui.S(3))) using (var b = new LinearGradientBrush(new RectangleF(bar.X - 1, bar.Y, bar.Width + 2, bar.Height), Ui.Gpu, full > 0.9 ? Ui.Hot : Ui.Cpu, 0f)) g.FillPath(b, gp);
            }
            float ly = up.Top, lx = view.Index == 0 ? up.Right + Ui.S(12) : 0, lw = open.Left - lx - Ui.S(10); string where;
            if (view.Index == 2) where = "Uses each app's own uninstaller, so nothing is left behind"; else if (scan == null) where = ""; else if (view.Index == 3 && scan.Done) { long t = 0; foreach (Ghost x in ghosts) t += x.N.Size; where = ghosts.Count == 0 ? "" : ghosts.Count + (ghosts.Count == 1 ? " ghost, " : " ghosts, ") + Fmt.Bytes(t); } else if (!scan.Done) where = "Scanning, " + scan.Files.ToString("N0") + " files, " + Fmt.Bytes(scan.Bytes) + (scan.Target > 0 ? " (" + Math.Min(99, 100 * scan.Bytes / scan.Target) + "%)" : ""); else if (view.Index == 1) where = "The " + biggest.Count + " biggest files on your drives"; else where = at == null ? "All drives" : at.Path + "  " + Fmt.Bytes(at.Size);
            Ui.T(g, where, Ui.F(14), scan != null && !scan.Done ? Ui.Net : Ui.Text, lx, ly, lw, up.Height, 0);
        }
    }
}
