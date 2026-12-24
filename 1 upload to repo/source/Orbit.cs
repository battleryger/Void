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
    // Renders the black hole once by bending light rays around it, then keeps it as a picture.
    static class Hole
    {
        public const double HalfW = 11, HalfH = 7.6; const int W = 748, H = 516;
        static double[] Ramp(double t)
        {
            double[][] s = { new[] { 0.05, 0.0, 0.16 }, new[] { 0.36, 0.08, 0.80 }, new[] { 1.0, 0.18, 0.50 }, new[] { 1.0, 0.60, 0.22 }, new[] { 1.0, 0.95, 0.84 } };
            t = Math.Max(0, Math.Min(0.9999, t)) * 4; int i = (int)t; t -= i; return new[] { s[i][0] + (s[i + 1][0] - s[i][0]) * t, s[i][1] + (s[i + 1][1] - s[i][1]) * t, s[i][2] + (s[i + 1][2] - s[i][2]) * t };
        }
        public static Bitmap Render()
        {
            var px = new byte[W * H * 4]; const double D = 26, el = 0.27; double ce = Math.Cos(el), se = Math.Sin(el);
            Parallel.For(0, H, j =>
            {
                for (int i = 0; i < W; i++)
                {
                    double u = (i + 0.5) / W * 2 * HalfW - HalfW, v = HalfH - (j + 0.5) / H * 2 * HalfH;
                    // camera basis: forward f, right (1,0,0), up
                    double x = u, y = D * se + v * ce, z = -D * ce + v * se, vx = 0, vy = -se, vz = ce; // parallel rays
                    double hx = y * vz - z * vy, hy = z * vx - x * vz, hz = x * vy - y * vx, h2 = hx * hx + hy * hy + hz * hz;
                    double cr = 0, cg = 0, cb = 0, al = 0; bool eaten = false;
                    for (int s = 0; s < 600; s++)
                    {
                        double r2 = x * x + y * y + z * z, r = Math.Sqrt(r2); if (r < 1.0) { eaten = true; break; }
                        if (r > 32 && x * vx + y * vy + z * vz > 0) break;
                        double dt = Math.Max(0.03, 0.075 * (r - 0.75)), a = -1.5 * h2 / (r2 * r2 * r);
                        vx += a * x * dt; vy += a * y * dt; vz += a * z * dt; double ox = x, oy = y, oz = z; x += vx * dt; y += vy * dt; z += vz * dt;
                        if (oy * y < 0)
                        {
                            double t = oy / (oy - y), qx = ox + (x - ox) * t, qz = oz + (z - oz) * t, q = Math.Sqrt(qx * qx + qz * qz);
                            if (q > 2.5 && q < 9.2)
                            {
                                double f = (q - 2.5) / 6.7, ang = Math.Atan2(qz, qx), sp = Math.Sqrt(0.5 / q), dop = 1 + sp * 1.25 * (qx / q); dop = dop * dop * dop;
                                double streak = 0.72 + 0.16 * Math.Sin(q * 9 + 1.3 * Math.Sin(ang * 2)) + 0.12 * Math.Sin(q * 23 + ang * 3) + 0.10 * Math.Sin(q * 4.1 - ang * 5);
                                double edge = Math.Min(1, (q - 2.5) / 0.35) * Math.Pow(1 - f, 1.35), b = edge * streak * dop * 1.15;
                                double[] c = Ramp(Math.Min(1, b * 0.62 + 0.24 * (1 - f))); double k = Math.Min(1, b * 1.5) * (1 - al);
                                cr += c[0] * k; cg += c[1] * k; cb += c[2] * k; al += k; if (al > 0.985) break;
                            }
                        }
                    }
                    if (eaten) al = 1; // black, not see-through
                    int o = (j * W + i) * 4; px[o] = (byte)(255 * Math.Min(al, cb)); px[o + 1] = (byte)(255 * Math.Min(al, cg)); px[o + 2] = (byte)(255 * Math.Min(al, cr)); px[o + 3] = (byte)(255 * al);
                }
            });
            var bmp = new Bitmap(W, H, PixelFormat.Format32bppPArgb); BitmapData d = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            Marshal.Copy(px, 0, d.Scan0, px.Length); bmp.UnlockBits(d); return bmp;
        }
    }

    class OrbitView : Selectable
    {
        class Body { public AppGroup App; public double R, Phase, Size, Value, TR, TPhase, TSize, Fall = -1; public PointF At; }
        readonly List<Body> bodies = new List<Body>(); readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        Bitmap hole, back, scaled; double spin; readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); double lastT;
        const double Tilt = 0.46, Lean = -0.27; const int Max = 13; Body hoverBody;
        public int Metric; public string SelectedKey, Message; public event Action<string> Picked; Snapshot snap;
        static readonly double Golden = Math.PI * (3 - Math.Sqrt(5));

        public OrbitView()
        {
            Cursor = Cursors.Default; AccessibleName = "Heaviest apps in orbit. The Apps page shows the same apps as a list.";
            timer.Interval = 45; timer.Tick += (o, e) => Step();
            ThreadPool.QueueUserWorkItem(_ => { Bitmap b = Hole.Render(); try { BeginInvoke((Action)(() => { hole = b; DropCache(); Invalidate(); })); } catch { hole = b; } });
        }
        public void Animate(bool on) { if (on && !timer.Enabled) { lastT = sw.Elapsed.TotalSeconds; timer.Start(); } if (!on && timer.Enabled) timer.Stop(); }
        void DropCache() { if (back != null) back.Dispose(); if (scaled != null) scaled.Dispose(); back = scaled = null; }
        protected override void OnResize(EventArgs e) { DropCache(); base.OnResize(e); }

        public static double Val(AppGroup g, int m) { switch (m) { case 0: return g.Ram; case 1: return g.Vram; case 2: return g.Cpu; case 3: return g.Gpu; default: return g.Net; } }
        public static string Show(AppGroup g, int m) { switch (m) { case 0: return Fmt.Bytes(g.Ram); case 1: return Fmt.Bytes(g.Vram); case 2: return Fmt.Pct(g.Cpu); case 3: return Fmt.Pct(g.Gpu); default: return Fmt.Rate(g.Net); } }
        static readonly Color[] Colors = { Ui.Ram, Ui.Vram, Ui.Cpu, Ui.Gpu, Ui.Net };
        static readonly double[] MinShown = { 1 << 20, 1 << 20, 0.1, 0.1, 500 };

        public void Update(Snapshot s)
        {
            snap = s; var list = s.Apps.FindAll(g => !g.IsProtected && g.Name != "explorer.exe" && Val(g, Metric) >= MinShown[Metric]);
            list.Sort((a, b) => Val(b, Metric).CompareTo(Val(a, Metric))); if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
            double top = list.Count > 0 ? Val(list[0], Metric) : 1;
            foreach (Body b in bodies) if (b.Fall < 0 && !list.Exists(g => g.Name == b.App.Name)) { b.TSize = 0; if (!s.Apps.Exists(g => g.Name == b.App.Name)) b.Fall = 0; }
            for (int i = 0; i < list.Count; i++)
            {
                AppGroup g = list[i]; Body b = bodies.Find(x => x.App.Name == g.Name && x.Fall < 0); bool fresh = b == null;
                if (fresh) { b = new Body(); bodies.Add(b); }
                b.App = g; b.Value = Val(g, Metric); b.TSize = 11 + 23 * Math.Sqrt(b.Value / top); b.TR = 0.55 + 0.45 * i / Math.Max(7.0, list.Count - 1);
                double tp = i * Golden + 0.55; if (fresh) { b.Phase = tp; b.R = b.TR + 0.15; b.Size = timer.Enabled ? 0 : b.TSize; } else while (tp - b.Phase > Math.PI) tp -= 2 * Math.PI; while (tp - b.Phase < -Math.PI) tp += 2 * Math.PI; b.TPhase = tp;
            }
            if (!timer.Enabled) { foreach (Body b in bodies) { b.R = b.TR; b.Phase = b.TPhase; b.Size = b.TSize; } bodies.RemoveAll(x => x.Fall >= 0 || x.TSize == 0); }
            Invalidate();
        }
        public void Drop(string name) { foreach (Body b in bodies) if (b.App.Name == name && b.Fall < 0) b.Fall = 0; }

        void Step()
        {
            double t = sw.Elapsed.TotalSeconds, dt = Math.Min(0.1, t - lastT); lastT = t; bool moving = SystemInformation.IsMenuAnimationEnabled;
            if (moving) spin += dt * 0.045;
            double k = 1 - Math.Exp(-dt * 3);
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
                var rnd = new Random(7);
                for (int i = 0; i < Width * Height / 3600; i++) { float x = (float)rnd.NextDouble() * Width, y = (float)rnd.NextDouble() * Height, s = (float)(0.5 + rnd.NextDouble() * rnd.NextDouble() * 1.7) * Ui.K; using (var b = new SolidBrush(Color.FromArgb(40 + rnd.Next(150), 225, 215, 255))) g.FillEllipse(b, x, y, s, s); }
            }
            if (hole != null)
            {
                double unit = R / 19.0; int w = (int)(Hole.HalfW * 2 * unit), h = (int)(Hole.HalfH * 2 * unit), side = (int)Math.Sqrt(w * (double)w + h * (double)h) + 4;
                scaled = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(scaled)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.TranslateTransform(side / 2f, side / 2f); g.RotateTransform((float)(Lean * 180 / Math.PI)); g.DrawImage(hole, -w / 2f, -h / 2f, w, h); }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            double R = Radius; if (back == null) Build(R); Graphics g = e.Graphics; g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(back, 0, 0); g.CompositingMode = CompositingMode.SourceOver; Ui.Q(g);
            Color c = Colors[Metric]; PointF o = Pos(0, 0, R);
            GraphicsState st = g.Save(); g.TranslateTransform(o.X, o.Y); g.RotateTransform((float)(Lean * 180 / Math.PI));
            foreach (Body b in bodies)
            {
                if (b.Fall >= 0 || b.TSize == 0) continue; bool hot = b.App.Name == SelectedKey; float a = (float)(b.R * R), bb = (float)(a * Tilt);
                using (var p = new Pen(hot ? Ui.A(c, 200) : Ui.A(Ui.Gpu, b == hoverBody ? 130 : 46), hot ? 1.6f * Ui.K : 1f)) g.DrawEllipse(p, -a, -bb, 2 * a, 2 * bb);
            }
            g.Restore(st);
            foreach (Body b in bodies) b.At = Pos(b.R, b.Phase + spin, R);
            foreach (Body b in bodies) if (Math.Sin(b.Phase + spin) < 0) Draw(g, b, c);
            if (scaled != null) g.DrawImageUnscaled(scaled, (int)(o.X - scaled.Width / 2f), (int)(o.Y - scaled.Height / 2f));
            foreach (Body b in bodies) if (Math.Sin(b.Phase + spin) >= 0) Draw(g, b, c);
            Labels(g, c);
            if (bodies.Count == 0 && snap != null) Ui.T(g, Message ?? "No app is using this right now.", Ui.F(15), Ui.Text, new RectangleF(Width / 2f - Ui.S(230), Height - Ui.S(80), Ui.S(460), Ui.S(50)), 1, true);
        }
        void Draw(Graphics g, Body b, Color c)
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
                if (b.Fall >= 0 || b.Size < 9) continue; string v = Show(b.App, Metric); bool force = Rank(b) > 0; Font f = Ui.F(13, true); float w = Math.Min(Ui.S(force ? 250 : 150), Math.Max(g.MeasureString(b.App.Title, f).Width, g.MeasureString(v, f).Width) + Ui.S(12)), r = (float)(b.Size * Ui.K), h = Ui.S(34);
                bool placed = false; var box = new RectangleF();
                foreach (float y in new[] { b.At.Y + r + Ui.S(3), b.At.Y - r - h - Ui.S(2) })
                {
                    box = new RectangleF(b.At.X - w / 2, y, w, h); bool hit = false; foreach (RectangleF t in taken) hit |= t.IntersectsWith(box);
                    foreach (Body o in bodies) { if (o == b || o.Fall >= 0) continue; float q = (float)(o.Size * Ui.K); hit |= new RectangleF(o.At.X - q, o.At.Y - q, 2 * q, 2 * q).IntersectsWith(box); }
                    if (!hit) { placed = true; break; }
                }
                if (!placed) { if (!force) continue; box = new RectangleF(b.At.X - w / 2, b.At.Y + r + Ui.S(3), w, h); }
                taken.Add(box); float l = h / 2; if (force || Math.Abs(b.At.X - Width / 2f) < Ui.S(230)) Ui.Fill(g, Ui.A(Ui.Deep, 150), box, Ui.S(4));
                Ui.T(g, b.App.Title, f, Ui.Text, box.X, box.Y, w, l, 1); Ui.T(g, v, Ui.F(13), Ui.Mix(c, Color.White, 0.25), box.X, box.Y + l - 1, w, l, 1);
            }
        }
        int Rank(Body b) { return b == hoverBody ? 2 : b.App.Name == SelectedKey ? 1 : 0; }
    }
}
