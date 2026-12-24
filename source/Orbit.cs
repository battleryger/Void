using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VoidApp
{
    // Light rays are bent around the hole once per window size, noting where each one crosses the glowing disk.
    // Every frame then only moves the gas along those crossings, which is cheap.
    class Hole
    {
        const int TR = 512, TA = 2048; const double In = 2.45, Out = 9.6, HalfW = 11.4, HalfH = 7.4; static byte[] tex; static int[] ramp; static readonly object gate = new object();
        public int W, H; int[] pix, r0, a0, w0; int hits; byte[] alphaBase, cover; int[] buf; public Bitmap Frame; readonly int[] shiftA = new int[TR], shiftB = new int[TR];

        static void Prepare()
        {
            lock (gate)
            {
                if (tex != null) return; var t = new float[TR * TA]; var rnd = new Random(11);
                // thin arcs of gas at many sizes, each wrapping cleanly round the disk
                for (int n = 0; n < 5200; n++)
                {
                    double rc = rnd.NextDouble() * TR, wd = 2.2 + 13 * Math.Pow(rnd.NextDouble(), 3), ac = rnd.NextDouble() * TA, len = TA * (0.03 + 0.30 * Math.Pow(rnd.NextDouble(), 1.6)), amp = (rnd.NextDouble() < 0.36 ? -0.8 : 1) * (0.25 + 0.5 * rnd.NextDouble()) / Math.Sqrt(wd / 1.8);
                    for (int r = Math.Max(0, (int)(rc - 3 * wd)); r < Math.Min(TR, rc + 3 * wd); r++)
                    {
                        double g = amp * Math.Exp(-(r - rc) * (r - rc) / (wd * wd)); int L = (int)len;
                        for (int k = -L; k <= L; k++) { double f = 0.5 + 0.5 * Math.Cos(Math.PI * k / len); t[r * TA + (((int)ac + k) % TA + TA) % TA] += (float)(g * f); }
                    }
                }
                var o = new byte[TR * TA]; for (int i = 0; i < o.Length; i++) o[i] = (byte)Math.Max(0, Math.Min(255, 96 + 92 * t[i]));
                double[][] c = { new[] { 0.02, 0.0, 0.05 }, new[] { 0.34, 0.06, 0.34 }, new[] { 0.93, 0.27, 0.20 }, new[] { 1.0, 0.66, 0.30 }, new[] { 1.0, 0.96, 0.86 } }; ramp = new int[4096];
                for (int i = 0; i < 4096; i++) { double x = 3.99 * (1 - Math.Exp(-i / 620.0)); int k = (int)x; x -= k; int v = 0; for (int q = 0; q < 3; q++) v = v << 8 | (int)(255 * (c[k][q] + (c[k + 1][q] - c[k][q]) * x)); ramp[i] = v; }
                // Softer copies for places where one pixel covers a lot of the disk, so thin arcs don't break into dashes.
                int[] soft = { 0, 3, 9, 26 }; var all = new byte[4 * TR * TA]; Buffer.BlockCopy(o, 0, all, 0, o.Length);
                for (int l = 1; l < 4; l++) for (int x = 0; x < TA; x++) { int q = soft[l], acc = 0, cnt = 0; for (int r = -q; r < TR; r++) { if (r + q < TR) { acc += o[(r + q) * TA + x]; cnt++; } if (r - q - 1 >= 0) { acc -= o[(r - q - 1) * TA + x]; cnt--; } if (r >= 0) all[(l * TR + r) * TA + x] = (byte)(acc / cnt); } }
                tex = all;
            }
        }
        public static Hole Trace(double unit, double lean)
        {
            Prepare(); var h = new Hole(); double cl = Math.Cos(lean), sl = Math.Sin(lean); unit = Math.Min(unit, 36);
            h.W = (int)(2 * unit * (HalfW * cl + HalfH * Math.Abs(sl))); h.H = (int)(2 * unit * (HalfH * cl + HalfW * Math.Abs(sl))); int W = h.W, H = h.H;
            var rows = new List<int[]>[H]; h.alphaBase = new byte[W * H]; const double D = 52, el = 0.155; double ce = Math.Cos(el), se = Math.Sin(el);
            Parallel.For(0, H, j =>
            {
                var row = rows[j] = new List<int[]>(); double[] sw = new double[4], sr = new double[4], sc = new double[4], ss = new double[4], lo = new double[4], hi = new double[4];
                for (int i = 0; i < W; i++)
                {
                    // Four rays per pixel, averaged once here, give smooth edges at no cost per frame.
                    int black = 0; for (int c = 0; c < 4; c++) { sw[c] = sr[c] = sc[c] = ss[c] = 0; lo[c] = 9; hi[c] = -9; }
                    for (int sub = 0; sub < 4; sub++)
                    {
                        double sx = (i + (sub & 1) * 0.5 + 0.25 - W / 2.0) / unit, sy = (j + (sub >> 1) * 0.5 + 0.25 - H / 2.0) / unit, u = sx * cl + sy * sl, v = -(-sx * sl + sy * cl); int cross = 0;
                        if (Math.Abs(u) > HalfW || Math.Abs(v) > HalfH) continue;
                        double x = u, y = D * se + v * ce, z = -D * ce + v * se, vx = 0, vy = -se, vz = ce, hx = y * vz - z * vy, hy = z * vx - x * vz, hz = x * vy - y * vx, h2 = hx * hx + hy * hy + hz * hz;
                        for (int s = 0; s < 700; s++)
                        {
                            double r2 = x * x + y * y + z * z, r = Math.Sqrt(r2); if (r < 1.0) { black++; break; } if (r > 32 && x * vx + y * vy + z * vz > 0) break;
                            double dt = Math.Max(0.025, 0.07 * (r - 0.8)), a = -1.5 * h2 / (r2 * r2 * r); vx += a * x * dt; vy += a * y * dt; vz += a * z * dt; double ox = x, oy = y, oz = z; x += vx * dt; y += vy * dt; z += vz * dt;
                            if (oy * y >= 0) continue; int at = cross++; double t = oy / (oy - y), qx = ox + (x - ox) * t, qz = oz + (z - oz) * t, q = Math.Sqrt(qx * qx + qz * qz); if (q <= In || q >= Out || at > 3) continue;
                            double f = (q - In) / (Out - In), dop = 1 + Math.Sqrt(0.5 / q) * 0.62 * (qx / q), edge = Math.Min(1, (q - In) / 0.3) * Math.Pow(1 - f, 1.15), fade = Math.Min(1, Math.Min(HalfW - Math.Abs(u), HalfH - Math.Abs(v)) / 1.2), w = edge * dop * dop * dop * fade * 0.80 + 1e-9;
                            lo[at] = Math.Min(lo[at], f); hi[at] = Math.Max(hi[at], f); sw[at] += w; sr[at] += f * w; sc[at] += qx / q * w; ss[at] += qz / q * w;
                        }
                    }
                    h.alphaBase[j * W + i] = (byte)(black * 255 / 4);
                    for (int c = 0; c < 4; c++) { int w = (int)(256 * sw[c]); if (w < 3) continue; double span = (hi[c] - lo[c]) * TR * 2; int lv = span < 3 ? 0 : span < 9 ? 1 : span < 26 ? 2 : 3; row.Add(new[] { j * W + i, lv * TR + Math.Min(TR - 1, (int)(sr[c] / sw[c] * TR)), (int)((Math.Atan2(ss[c], sc[c]) / (2 * Math.PI) + 1) * TA) & (TA - 1), w }); }
                }
            });
            foreach (var r in rows) h.hits += r.Count; h.pix = new int[h.hits]; h.r0 = new int[h.hits]; h.a0 = new int[h.hits]; h.w0 = new int[h.hits]; int n = 0;
            foreach (var r in rows) foreach (int[] e in r) { h.pix[n] = e[0]; h.r0[n] = e[1] * TA; h.a0[n] = e[2]; h.w0[n++] = e[3]; }
            h.buf = new int[W * H]; h.cover = new byte[W * H]; h.Frame = new Bitmap(W, H, PixelFormat.Format32bppPArgb); h.Draw(0); h.MakeGlow(); return h;
        }
        // Soft light spilling off the disk. Made once and painted into the backdrop, so it is free per frame.
        public Bitmap Glow; public const int GlowScale = 8;
        void MakeGlow()
        {
            int w = W / GlowScale + 40, h = H / GlowScale + 40; var a = new float[3][]; for (int c = 0; c < 3; c++) a[c] = new float[w * h];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int p = buf[y * W + x], o = (y / GlowScale + 20) * w + x / GlowScale + 20; if (o >= w * h) continue; a[0][o] += p & 255; a[1][o] += (p >> 8) & 255; a[2][o] += (p >> 16) & 255; }
            var sum = new float[3][]; for (int c = 0; c < 3; c++) { sum[c] = new float[w * h]; foreach (int rad in new[] { 2, 7 }) { float[] t = a[c]; for (int k = 0; k < 3; k++) t = Blur(Blur(t, w, h, rad, 1), w, h, rad, w); for (int i = 0; i < t.Length; i++) sum[c][i] += t[i] * (rad == 2 ? 0.30f : 0.42f) / (GlowScale * GlowScale); } }
            var px = new int[w * h]; for (int i = 0; i < px.Length; i++) { int r = (int)Math.Min(255, sum[2][i]), g = (int)Math.Min(255, sum[1][i] * 0.8f), b = (int)Math.Min(255, sum[0][i] * 0.9f + sum[2][i] * 0.12f), m = Math.Max(r, Math.Max(g, b)); px[i] = m << 24 | r << 16 | g << 8 | b; }
            Glow = new Bitmap(w, h, PixelFormat.Format32bppPArgb); BitmapData d = Glow.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb); Marshal.Copy(px, 0, d.Scan0, px.Length); Glow.UnlockBits(d);
        }
        static float[] Blur(float[] s, int w, int h, int r, int step)
        {
            var o = new float[s.Length]; int lines = step == 1 ? h : w, len = step == 1 ? w : h, jump = step == 1 ? w : 1; float n = 1f / (2 * r + 1);
            for (int l = 0; l < lines; l++) { float acc = 0; for (int i = -r; i < len; i++) { if (i + r < len) acc += s[l * jump + (i + r) * step]; if (i - r - 1 >= 0) acc -= s[l * jump + (i - r - 1) * step]; if (i >= 0) o[l * jump + i * step] = acc * n; } }
            return o;
        }
        // Inner gas circles faster than outer gas. Two copies of the pattern take turns so the swirls never wind up into mush.
        public void Draw(double time)
        {
            const double T = 18; double pa = time / T % 1, pb = (time / T + 0.5) % 1; int wb = (int)(256 * Math.Abs(2 * pa - 1)), wa = 256 - wb;
            for (int r = 0; r < TR; r++) { double q = In + (Out - In) * r / TR, w = 0.95 * Math.Pow(In / q, 1.5) / (2 * Math.PI) * TA; shiftA[r] = (int)(w * (pa - 0.5) * T) & (TA - 1); shiftB[r] = (int)(w * (pb - 0.5) * T) + 700 & (TA - 1); }
            Array.Clear(buf, 0, buf.Length); Array.Clear(cover, 0, cover.Length);
            byte[] tx = tex; int[] rp = ramp;
            for (int i = 0; i < hits; i++)
            {
                int p = pix[i], d = buf[p]; int R = r0[i], ri = (R >> 11) & (TR - 1), an = a0[i];
                int n = tx[R + ((an + shiftA[ri]) & (TA - 1))] * wa + tx[R + ((an + shiftB[ri]) & (TA - 1))] * wb >> 8; // 0..255
                int b = w0[i] * (n + 20) >> 7; if (b <= 0) continue; int c = rp[Math.Min(4095, b * 5 >> 3)], al = b > 720 ? 255 : b * b >> 11;
                int seen = cover[p]; if (seen > 250) continue; int k = al * (255 - seen) / 255; cover[p] = (byte)(seen + k);
                buf[p] = (d & 0xFFFFFF) + ((c >> 16) * k / 255 << 16 | ((c >> 8) & 255) * k / 255 << 8 | (c & 255) * k / 255);
            }
            for (int i = 0; i < buf.Length; i++) { int seen = cover[i]; buf[i] |= seen + alphaBase[i] * (255 - seen) / 255 << 24; }
            BitmapData bd = Frame.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb); Marshal.Copy(buf, 0, bd.Scan0, buf.Length); Frame.UnlockBits(bd);
        }
    }

    class OrbitView : Selectable
    {
        class Body { public AppGroup App; public int Slot; public double R, Phase, Size, Value, TR, TPhase, TSize, Fall = -1; public PointF At; }
        readonly List<Body> bodies = new List<Body>(); readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        Bitmap back, scene; long sceneKey; Hole hole; double holeUnit, clock; bool tracing; public bool Moving = true; double spin; readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); double lastT;
        const double Tilt = 0.46, Lean = -0.27; const int Max = 13; Body hoverBody;
        public int Metric; public string SelectedKey, Message; public event Action<string> Picked; Snapshot snap;
        static readonly double Golden = Math.PI * (3 - Math.Sqrt(5));

        public OrbitView()
        {
            Cursor = Cursors.Default; AccessibleName = "Heaviest apps in orbit. The Apps page shows the same apps as a list.";
            timer.Interval = 30; timer.Tick += (o, e) => Step();
        }
        public void Animate(bool on) { if (on && !timer.Enabled) { lastT = sw.Elapsed.TotalSeconds; timer.Start(); } if (!on && timer.Enabled) timer.Stop(); }
        void DropCache() { if (back != null) back.Dispose(); back = null; sceneKey = 0; }
        void NeedHole(double unit)
        {
            if (tracing || Math.Abs(unit - holeUnit) < 0.05 || !IsHandleCreated) return; tracing = true;
            ThreadPool.QueueUserWorkItem(_ => { Hole h = null; try { h = Hole.Trace(unit, Lean); } catch (Exception e) { Program.Log(e); } try { BeginInvoke((Action)(() => { tracing = false; holeUnit = unit; if (h != null) { if (hole != null) hole.Frame.Dispose(); hole = h; hole.Draw(clock); DropCache(); } Invalidate(); })); } catch { } });
        }
        protected override void OnResize(EventArgs e) { DropCache(); base.OnResize(e); }

        public static double Val(AppGroup g, int m) { switch (m) { case 0: return g.Ram; case 1: return g.Vram; case 2: return g.Cpu; case 3: return g.Gpu; default: return g.Net; } }
        public static string Show(AppGroup g, int m) { switch (m) { case 0: return Fmt.Bytes(g.Ram); case 1: return Fmt.Bytes(g.Vram); case 2: return Fmt.Pct(g.Cpu); case 3: return Fmt.Pct(g.Gpu); default: return Fmt.Rate(g.Net); } }
        static readonly Color[] Colors = { Ui.Ram, Ui.Vram, Ui.Cpu, Ui.Gpu, Ui.Net };
        // Smallest amount worth showing, how fast the average follows, and how long (seconds) an app stays after going quiet.
        static readonly double[] MinShown = { 1 << 20, 1 << 20, 0.15, 0.15, 400 }, Follow = { 1, 1, 0.18, 0.18, 0.07 }, Linger = { 4, 4, 20, 20, 60 };
        class Avg { public double[] V = new double[5]; public DateTime[] Seen = new DateTime[5]; }
        readonly Dictionary<string, Avg> avg = new Dictionary<string, Avg>(); List<string> ranks = new List<string>(); int rankMetric = -1; DateTime ranked;
        double Level(AppGroup g) { Avg a; return avg.TryGetValue(g.Name, out a) ? a.V[Metric] : Val(g, Metric); }
        string Label(AppGroup g) { double v = Level(g); switch (Metric) { case 2: case 3: return Fmt.Pct(v); case 4: return v < 125 ? "Quiet" : Fmt.Rate(v); default: return Show(g, Metric); } }

        // Runs on every reading, even when another page is open, so the averages are always ready.
        public void Track(Snapshot s)
        {
            DateTime now = DateTime.UtcNow; var live = new HashSet<string>();
            foreach (AppGroup g in s.Apps)
            {
                live.Add(g.Name); Avg a; if (!avg.TryGetValue(g.Name, out a)) avg[g.Name] = a = new Avg();
                for (int m = 0; m < 5; m++) { double v = Val(g, m); a.V[m] = m < 2 ? v : a.V[m] + (v - a.V[m]) * Follow[m]; if (v >= MinShown[m] || a.V[m] >= MinShown[m]) a.Seen[m] = now; }
            }
            var gone = new List<string>(); foreach (string k in avg.Keys) if (!live.Contains(k)) gone.Add(k); foreach (string k in gone) avg.Remove(k);
        }
        // Keeps the order apps already have. Two neighbours trade places only when one is clearly heavier, and only every few seconds.
        List<AppGroup> Ranked(Snapshot s)
        {
            DateTime now = DateTime.UtcNow; var ok = s.Apps.FindAll(g => { Avg a; return !g.IsProtected && g.Name != "explorer.exe" && avg.TryGetValue(g.Name, out a) && a.Seen[Metric] != new DateTime() && (now - a.Seen[Metric]).TotalSeconds <= Linger[Metric]; });
            ok.Sort((a, b) => Level(b).CompareTo(Level(a))); bool calm = Metric >= 2; double lead = calm ? 1.5 : 1.08;
            if (rankMetric != Metric) { rankMetric = Metric; ranks.Clear(); ranked = now; }
            ranks.RemoveAll(n => !ok.Exists(g => g.Name == n)); var map = new Dictionary<string, AppGroup>(); foreach (AppGroup g in ok) map[g.Name] = g;
            foreach (AppGroup g in ok)
            {
                if (ranks.Contains(g.Name)) continue; if (ranks.Count < Max) { ranks.Add(g.Name); continue; }
                string last = ranks[ranks.Count - 1]; if ((now - ranked).TotalSeconds >= 5 && Level(g) > Level(map[last]) * 1.5) ranks[ranks.Count - 1] = g.Name; break;
            }
            if (!calm || (now - ranked).TotalSeconds >= 5) { ranked = now; for (int i = ranks.Count - 1; i > 0; i--) if (Level(map[ranks[i]]) > Level(map[ranks[i - 1]]) * lead) { string t = ranks[i]; ranks[i] = ranks[i - 1]; ranks[i - 1] = t; } }
            return ranks.ConvertAll(n => map[n]);
        }

        public void Update(Snapshot s)
        {
            snap = s; List<AppGroup> list = Ranked(s); double top = 1e-9; foreach (AppGroup g in list) top = Math.Max(top, Level(g));
            foreach (Body b in bodies) if (b.Fall < 0 && !list.Exists(g => g.Name == b.App.Name)) { b.TSize = 0; if (!s.Apps.Exists(g => g.Name == b.App.Name)) b.Fall = 0; }
            for (int i = 0; i < list.Count; i++)
            {
                AppGroup g = list[i]; Body b = bodies.Find(x => x.App.Name == g.Name && x.Fall < 0); bool fresh = b == null;
                if (fresh) { b = new Body(); while (bodies.Exists(x => x.Slot == b.Slot && x.Fall < 0)) b.Slot++; b.Phase = b.TPhase = b.Slot * Golden + 0.55; bodies.Add(b); }
                b.App = g; b.Value = Level(g); b.TSize = 11 + 23 * Math.Sqrt(Math.Min(1, b.Value / top)); b.TR = 0.55 + 0.45 * i / Math.Max(7.0, list.Count - 1); if (fresh) { b.R = b.TR; b.Size = timer.Enabled ? 0 : b.TSize; }
            }
            if (!timer.Enabled) { foreach (Body b in bodies) { b.R = b.TR; b.Size = b.TSize; } bodies.RemoveAll(x => x.Fall >= 0 || x.TSize == 0); }
            Invalidate();
        }
        public void Drop(string name) { foreach (Body b in bodies) if (b.App.Name == name && b.Fall < 0) b.Fall = 0; }

        void Step()
        {
            double t = sw.Elapsed.TotalSeconds, dt = Math.Min(0.1, t - lastT); lastT = t; bool moving = Moving; if (moving) { clock += dt; if (hole != null) hole.Draw(clock); }
            if (moving) spin += dt * 0.045;
            double k = 1 - Math.Exp(-dt * 1.6);
            foreach (Body b in bodies)
            {
                if (b.Fall >= 0) { moving = true; b.Fall += dt / 1.3; double f = Math.Min(1, b.Fall); b.Phase += dt * (1 + 9 * f); b.R *= 1 - dt * (0.5 + 4 * f); b.Size *= 1 - dt * (0.4 + 2.2 * f); continue; }
                moving |= Math.Abs(b.TR - b.R) + Math.Abs(b.TPhase - b.Phase) > 0.002 || Math.Abs(b.TSize - b.Size) > 0.1; b.R += (b.TR - b.R) * k; b.Phase += (b.TPhase - b.Phase) * k; b.Size += (b.TSize - b.Size) * k;
            }
            bodies.RemoveAll(b => b.Fall >= 1 || (b.TSize == 0 && b.Fall < 0 && b.Size < 1)); if (moving) Invalidate();
        }

        double Radius { get { return Math.Max(120, Math.Min((Width - Ui.S(130)) / 1.95, (Height - Ui.S(120)) / 0.96)); } }
        PointF Pos(double r, double ph, double R)
        {
            double x = r * R * Math.Cos(ph), y = r * R * Tilt * Math.Sin(ph), c = Math.Cos(Lean), s = Math.Sin(Lean);
            return new PointF((float)(Width / 2.0 + x * c - y * s), (float)(Height / 2.0 + Ui.S(12) + x * s + y * c));
        }
        Body Hit(Point p) { Body best = null; double bd = 1e9; foreach (Body b in bodies) { if (b.Fall >= 0) continue; double d = Math.Sqrt(Math.Pow(p.X - b.At.X, 2) + Math.Pow(p.Y - b.At.Y, 2)) - Ui.S(b.Size); if (d < Ui.S(8) && d < bd) { bd = d; best = b; } } return best; }
        protected override void OnMouseMove(MouseEventArgs e) { Body h = Hit(e.Location); if (h != hoverBody) { hoverBody = h; Cursor = h == null ? Cursors.Default : Cursors.Hand; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Body h = Hit(e.Location); if (h != null) { SelectedKey = h.App.Name; if (Picked != null) Picked(h.App.Name); Invalidate(); } }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int d = e.KeyCode == Keys.Right || e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Left || e.KeyCode == Keys.Up ? -1 : 0;
            if (d != 0 && bodies.Count > 0) { var l = new List<Body>(bodies); l.Sort((a, b) => a.TR.CompareTo(b.TR)); int i = l.FindIndex(b => b.App.Name == SelectedKey); i = i < 0 ? 0 : (i + d + l.Count) % l.Count; SelectedKey = l[i].App.Name; if (Picked != null) Picked(SelectedKey); Invalidate(); }
            base.OnKeyDown(e);
        }

        void Build(double R)
        {
            back = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(back))
            {
                g.Clear(Ui.Deep); Ui.Q(g); PointF c = Pos(0, 0, R);
                using (var p = new GraphicsPath()) { float q = (float)(R * 1.15); p.AddEllipse(c.X - q, c.Y - q * 0.75f, 2 * q, 1.5f * q); using (var b = new PathGradientBrush(p)) { b.CenterColor = Color.FromArgb(120, 76, 22, 140); b.SurroundColors = new[] { Color.FromArgb(0, 8, 4, 20) }; g.FillPath(b, p); } }
                if (hole != null) { float q = (float)(R / 19.0 / Math.Min(holeUnit, 36)) * Hole.GlowScale; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(hole.Glow, c.X - hole.Glow.Width * q / 2, c.Y - hole.Glow.Height * q / 2, hole.Glow.Width * q, hole.Glow.Height * q); }
                var rnd = new Random(7);
                for (int i = 0; i < Width * Height / 3600; i++) { float x = (float)rnd.NextDouble() * Width, y = (float)rnd.NextDouble() * Height, s = (float)(0.5 + rnd.NextDouble() * rnd.NextDouble() * 1.7) * Ui.K; using (var b = new SolidBrush(Color.FromArgb(40 + rnd.Next(150), 225, 215, 255))) g.FillEllipse(b, x, y, s, s); }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            double R = Radius; if (back == null) Build(R); Graphics g = e.Graphics; Color c = Colors[Metric]; PointF o = Pos(0, 0, R);
            // Backdrop and orbit lines are drawn into one picture and redrawn only when a line actually moves.
            long key = 17 + Metric; foreach (Body b in bodies) if (b.Fall < 0 && b.TSize > 0) key = key * 1000003 + (long)(b.R * R * 2) * 4 + (b.App.Name == SelectedKey ? 2 : 0) + (b == hoverBody ? 1 : 0);
            if (scene == null || scene.Width != back.Width || scene.Height != back.Height) { if (scene != null) scene.Dispose(); scene = new Bitmap(back.Width, back.Height, PixelFormat.Format32bppPArgb); sceneKey = 0; }
            if (key != sceneKey)
            {
                sceneKey = key;
                using (Graphics s = Graphics.FromImage(scene))
                {
                    s.CompositingMode = CompositingMode.SourceCopy; s.DrawImageUnscaled(back, 0, 0); s.CompositingMode = CompositingMode.SourceOver; Ui.Q(s); s.TranslateTransform(o.X, o.Y); s.RotateTransform((float)(Lean * 180 / Math.PI));
                    foreach (Body b in bodies)
                    {
                        if (b.Fall >= 0 || b.TSize == 0) continue; bool hot = b.App.Name == SelectedKey; float w = (float)(b.R * R), h = (float)(w * Tilt);
                        using (var p = new Pen(hot ? Ui.A(c, 200) : Ui.A(Ui.Gpu, b == hoverBody ? 130 : 46), hot ? 1.6f * Ui.K : 1f)) s.DrawEllipse(p, -w, -h, 2 * w, 2 * h);
                    }
                }
            }
            g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(scene, 0, 0); g.CompositingMode = CompositingMode.SourceOver; Ui.Q(g);
            foreach (Body b in bodies) b.At = Pos(b.R, b.Phase + spin, R);
            foreach (Body b in bodies) if (Math.Sin(b.Phase + spin) < 0) Draw(g, b, c);
            double unit = R / 19.0; NeedHole(unit);
            if (hole != null) { float zw = (float)(hole.W * unit / Math.Min(holeUnit, 36)), zh = (float)(hole.H * unit / Math.Min(holeUnit, 36)); if (Math.Abs(zw - hole.W) < 2) g.DrawImageUnscaled(hole.Frame, (int)(o.X - hole.W / 2f), (int)(o.Y - hole.H / 2f)); else { g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(hole.Frame, o.X - zw / 2, o.Y - zh / 2, zw, zh); } }
            foreach (Body b in bodies) if (Math.Sin(b.Phase + spin) >= 0) Draw(g, b, c);
            Labels(g, c);
            if (bodies.Count == 0 && snap != null) Ui.T(g, Message ?? "No app is using this right now.", Ui.F(15), Ui.Text, new RectangleF(Width / 2f - Ui.S(230), Height - Ui.S(80), Ui.S(460), Ui.S(50)), 1, true);
        }
        // Ready-made pictures of apps and labels, so a frame is mostly copying.
        readonly Dictionary<string, Bitmap> art = new Dictionary<string, Bitmap>();
        Bitmap Art(string key, int w, int h, Action<Graphics> draw)
        {
            Bitmap m; if (art.TryGetValue(key, out m)) return m; if (art.Count > 300) { foreach (Bitmap x in art.Values) x.Dispose(); art.Clear(); }
            m = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppPArgb); using (Graphics g = Graphics.FromImage(m)) { Ui.Q(g); draw(g); } art[key] = m; return m;
        }
        void Draw(Graphics g, Body b, Color c)
        {
            if (b.Fall >= 0 || b.Size < 2) { DrawCore(g, b, c); return; }
            double size = Math.Round(b.Size); int half = (int)(size * Ui.K * 1.95) + 3; bool sel = b.App.Name == SelectedKey;
            Bitmap m = Art("b" + b.App.Name + "|" + size + "|" + Metric + (sel ? "s" : "") + (b == hoverBody ? "h" : "") + (b.App.Icon == null ? "n" : ""), half * 2, half * 2, q => { PointF at = b.At; double was = b.Size; b.At = new PointF(half, half); b.Size = size; DrawCore(q, b, c); b.At = at; b.Size = was; });
            g.DrawImageUnscaled(m, (int)Math.Round(b.At.X) - half, (int)Math.Round(b.At.Y) - half);
        }
        void DrawCore(Graphics g, Body b, Color c)
        {
            float r = (float)(b.Size * Ui.K); if (r < 1) return; float x = b.At.X, y = b.At.Y; bool sel = b.App.Name == SelectedKey, hov = b == hoverBody, fall = b.Fall >= 0;
            GraphicsState st = g.Save();
            if (fall) { g.TranslateTransform(x, y); double a = Math.Atan2(y - Pos(0, 0, 1).Y, x - Pos(0, 0, 1).X); g.RotateTransform((float)(a * 180 / Math.PI)); g.ScaleTransform(1 + (float)b.Fall * 2.2f, 1 / (1 + (float)b.Fall)); g.TranslateTransform(-x, -y); }
            using (var p = new GraphicsPath()) { float q = r * 1.9f; p.AddEllipse(x - q, y - q, 2 * q, 2 * q); using (var br = new PathGradientBrush(p)) { br.CenterColor = Ui.A(c, sel ? 170 : 85); br.SurroundColors = new[] { Ui.A(c, 0) }; g.FillPath(br, p); } }
            using (var br = new LinearGradientBrush(new RectangleF(x - r - 1, y - r - 1, 2 * r + 2, 2 * r + 2), Ui.Mix(Ui.Raised, c, 0.45), Ui.Panel, 55f)) g.FillEllipse(br, x - r, y - r, 2 * r, 2 * r);
            using (var p = new Pen(sel ? Ui.Text : c, (sel || hov ? 2.4f : 1.4f) * Ui.K)) g.DrawEllipse(p, x - r, y - r, 2 * r, 2 * r);
            float s = Math.Min(r * 1.15f, 32 * Ui.K); if (b.App.Icon != null) g.DrawImage(b.App.Icon, x - s / 2, y - s / 2, s, s); else Ui.T(g, b.App.Title.Substring(0, 1).ToUpper(), Ui.F(Math.Max(9, Math.Round(b.Size * 0.9)), true), Ui.Text, x - r, y - r, 2 * r, 2 * r, 1);
            g.Restore(st);
        }
        // Names go on last, heaviest first. One that would cover another app is left off until you point at it.
        void Labels(Graphics g, Color c)
        {
            var order = new List<Body>(bodies); order.Sort((a, b) => { int p = Rank(b).CompareTo(Rank(a)); return p != 0 ? p : a.TR.CompareTo(b.TR); }); var taken = new List<RectangleF>();
            foreach (Body b in order)
            {
                if (b.Fall >= 0 || b.Size < 9) continue; string v = Label(b.App); bool force = Rank(b) > 0; Font f = Ui.F(13, true); float w = Wide(g, b.App.Title, v, f, force ? 250 : 150), r = (float)(b.Size * Ui.K), h = Ui.S(34);
                bool placed = false; var box = new RectangleF();
                foreach (float y in new[] { b.At.Y + r + Ui.S(3), b.At.Y - r - h - Ui.S(2) })
                {
                    box = new RectangleF(b.At.X - w / 2, y, w, h); bool hit = false; foreach (RectangleF t in taken) hit |= t.IntersectsWith(box);
                    foreach (Body o in bodies) { if (o == b || o.Fall >= 0) continue; float q = (float)(o.Size * Ui.K); hit |= new RectangleF(o.At.X - q, o.At.Y - q, 2 * q, 2 * q).IntersectsWith(box); }
                    if (!hit) { placed = true; break; }
                }
                if (!placed) { if (!force) continue; box = new RectangleF(b.At.X - w / 2, b.At.Y + r + Ui.S(3), w, h); }
                taken.Add(box); float l = h / 2; string title = b.App.Title;
                Bitmap m = Art("l" + title + "|" + v + "|" + Metric + (int)w, (int)w + 1, (int)h + 1, q => { Ui.Fill(q, Ui.A(Ui.Deep, 150), new RectangleF(0, 0, w, h), Ui.S(4)); Ui.T(q, title, f, Ui.Text, 0, 0, w, l, 1); Ui.T(q, v, Ui.F(13), Ui.Mix(c, Color.White, 0.25), 0, l - 1, w, l, 1); });
                g.DrawImageUnscaled(m, (int)Math.Round(box.X), (int)Math.Round(box.Y));
            }
        }
        readonly Dictionary<string, float> widths = new Dictionary<string, float>();
        float Wide(Graphics g, string a, string b, Font f, int cap)
        {
            float w; string k = a + "|" + b + cap; if (widths.TryGetValue(k, out w)) return w; if (widths.Count > 2000) widths.Clear();
            return widths[k] = Math.Min(Ui.S(cap), Math.Max(g.MeasureString(a, f).Width, g.MeasureString(b, f).Width) + Ui.S(12));
        }
        int Rank(Body b) { return b == hoverBody ? 2 : b.App.Name == SelectedKey ? 1 : 0; }
    }
}
