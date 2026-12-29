using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace VoidApp
{
    static class Ui
    {
        public static float K = 1; public static int S(double v) { return (int)Math.Round(v * K); }
        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        public static readonly Color Deep = C(0x080414), Panel = C(0x130B2B), Raised = C(0x20143F), Line = C(0x33235C), Text = C(0xF3EEFF), Dim = C(0xA99CD2),
            Hot = C(0xFF4585), Cpu = C(0xFFA245), Ram = C(0xFF5C93), Gpu = C(0xB07CFF), Vram = C(0x6D96FF), Net = C(0x47E3E6), Disk = C(0xF2D06B);
        static string family;
        static string Family
        {
            get
            {
                if (family == null) { family = "Segoe UI"; using (var f = new InstalledFontCollection()) foreach (FontFamily x in f.Families) if (x.Name == "Bahnschrift") family = x.Name; }
                return family;
            }
        }
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font F(double px, bool bold)
        {
            string k = px + (bold ? "b" : ""); Font f;
            if (!fonts.TryGetValue(k, out f)) fonts[k] = f = new Font(Family, (float)(px * K), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            return f;
        }
        public static Font F(double px) { return F(px, false); }
        public static void Q(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; }
        static readonly Dictionary<int, StringFormat> formats = new Dictionary<int, StringFormat>();
        static StringFormat Fm(int align, bool wrap)
        {
            int k = align * 2 + (wrap ? 1 : 0); StringFormat f;
            if (!formats.TryGetValue(k, out f)) { f = new StringFormat(wrap ? 0 : StringFormatFlags.NoWrap); f.Trimming = StringTrimming.EllipsisCharacter; f.Alignment = (StringAlignment)align; f.LineAlignment = wrap ? StringAlignment.Near : StringAlignment.Center; formats[k] = f; }
            return f;
        }
        // align: 0 left, 1 centre, 2 right
        public static void T(Graphics g, string s, Font f, Color c, RectangleF r, int align, bool wrap) { using (var b = new SolidBrush(c)) g.DrawString(s, f, b, r, Fm(align, wrap)); }
        public static void T(Graphics g, string s, Font f, Color c, float x, float y, float w, float h, int align) { T(g, s, f, c, new RectangleF(x, y, w, h), align, false); }
        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath(); d = Math.Max(1, Math.Min(d * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, Color c, RectangleF r, float rad) { using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        public static void Stroke(Graphics g, Color c, RectangleF r, float rad, float w) { using (var p = Round(r, rad)) using (var b = new Pen(c, w)) g.DrawPath(b, p); }
        public static Color A(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c); }
        public static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        public static void DarkTitle(Form f)
        {
            try { int on = 1, cap = 0x140408, tx = 0xFFEEF3; Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4); Native.DwmSetWindowAttribute(f.Handle, 35, ref cap, 4); Native.DwmSetWindowAttribute(f.Handle, 36, ref tx, 4); } catch { }
        }
        public static void Chart(Graphics g, RectangleF r, List<double> h, double max, Color c, int cap)
        {
            if (h.Count < 2 || max <= 0) return;
            var pts = new PointF[h.Count]; float step = r.Width / (cap - 1), x0 = r.Right - step * (h.Count - 1);
            for (int i = 0; i < h.Count; i++) pts[i] = new PointF(x0 + i * step, r.Bottom - 1 - (float)(Math.Min(1, h[i] / max) * (r.Height - 3)));
            using (var p = new GraphicsPath())
            {
                p.AddLines(pts); p.AddLine(pts[pts.Length - 1].X, r.Bottom, pts[0].X, r.Bottom); p.CloseFigure();
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), A(c, 110), A(c, 8), 90f)) g.FillPath(b, p);
            }
            using (var pen = new Pen(c, 1.6f * K)) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, pts); }
        }
    }

    class Base : Control
    {
        protected bool Hover;
        public Base() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Ui.Deep; }
        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    }
    class Selectable : Base
    {
        public Selectable() { SetStyle(ControlStyles.Selectable, true); TabStop = true; Cursor = Cursors.Hand; }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    }

    class Btn : Selectable
    {
        public Color Accent = Ui.Raised; public bool Solid;
        public Btn(string t) { Text = t; AccessibleRole = AccessibleRole.PushButton; Height = Ui.S(34); }
        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); } base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Parent.BackColor); Ui.Q(g); var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color bg = Solid ? Accent : Ui.Raised; if (Hover && Enabled) bg = Ui.Mix(bg, Color.White, 0.13); if (!Enabled) bg = Ui.Mix(Parent.BackColor, Ui.Raised, 0.5);
            Ui.Fill(g, bg, r, Ui.S(5)); if (Focused) Ui.Stroke(g, Ui.Text, r, Ui.S(5), 1.5f * Ui.K);
            Ui.T(g, Text, Ui.F(14, Solid), !Enabled ? Ui.A(Ui.Dim, 130) : Solid ? Ui.Deep : Ui.Text, r, 1, false);
        }
    }

    class Segments : Selectable
    {
        public string[] Items; int index; public Color Accent = Ui.Gpu; public event Action Changed;
        public int Index { get { return index; } set { if (index != value) { index = value; Invalidate(); } } }
        public Segments(params string[] items) { Items = items; Height = Ui.S(32); AccessibleRole = AccessibleRole.PageTabList; }
        void Pick(int i) { i = Math.Max(0, Math.Min(Items.Length - 1, i)); if (i == index) return; index = i; Invalidate(); if (Changed != null) Changed(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Enabled) Pick(e.X * Items.Length / Math.Max(1, Width)); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left) Pick(index - 1); if (e.KeyCode == Keys.Right) Pick(index + 1); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Parent.BackColor); Ui.Q(g); var r = new RectangleF(1, 1, Width - 3, Height - 3); Ui.Fill(g, Ui.Raised, r, Ui.S(5));
            float w = r.Width / Items.Length;
            for (int i = 0; i < Items.Length; i++)
            {
                var c = new RectangleF(r.X + i * w, r.Y, w, r.Height); bool on = i == index;
                if (on) Ui.Fill(g, Enabled ? Accent : Ui.Line, c, Ui.S(5));
                Ui.T(g, Items[i], Ui.F(13, on), !Enabled ? Ui.A(Ui.Dim, 130) : on ? Ui.Deep : Ui.Dim, c, 1, false);
            }
            if (Focused) Ui.Stroke(g, Ui.Text, r, Ui.S(5), 1.5f * Ui.K);
        }
    }

    // Label and value on the first line, track underneath. Steps are arbitrary values; index 0 usually means off.
    class Slider : Selectable
    {
        public string Label; public int[] Steps = { 0 }; public new Func<int, string> Show; public Color Accent = Ui.Ram; int index; public event Action Changed;
        public int Value { get { return Steps[Math.Min(index, Steps.Length - 1)]; } set { int b = 0; for (int i = 0; i < Steps.Length; i++) if (Math.Abs(Steps[i] - value) < Math.Abs(Steps[b] - value)) b = i; index = b; Invalidate(); } }
        public Slider(string label) { Label = label; AccessibleName = label; AccessibleRole = AccessibleRole.Slider; Height = Ui.S(38); }
        void Pick(int i) { i = Math.Max(0, Math.Min(Steps.Length - 1, i)); if (i != index) { index = i; Invalidate(); if (Changed != null) Changed(); } }
        int Pad { get { return Ui.S(8); } }
        void At(int x) { Pick((int)Math.Round((x - Pad) / (double)Math.Max(1, Width - 2 * Pad) * (Steps.Length - 1))); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Enabled) At(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Enabled) At(e.X); base.OnMouseMove(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left) Pick(index - 1); if (e.KeyCode == Keys.Right) Pick(index + 1); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Parent.BackColor); Ui.Q(g); int h = Ui.S(18); bool off = index == 0 && Steps[0] == 0;
            Color c = Enabled ? Accent : Ui.Line;
            Ui.T(g, Label, Ui.F(13), Ui.Dim, 0, 0, Width, h, 0); Ui.T(g, Show(Value), Ui.F(13, true), off || !Enabled ? Ui.Dim : Ui.Text, 0, 0, Width, h, 2);
            float y = h + Ui.S(10), x0 = Pad, x1 = Width - Pad, x = x0 + (x1 - x0) * index / Math.Max(1, Steps.Length - 1), t = Ui.S(4), k = Ui.S(7);
            Ui.Fill(g, Ui.Raised, new RectangleF(x0, y - t / 2, x1 - x0, t), t); if (x > x0) Ui.Fill(g, c, new RectangleF(x0, y - t / 2, x - x0, t), t);
            using (var b = new SolidBrush(off ? Ui.Dim : c)) g.FillEllipse(b, x - k, y - k, 2 * k, 2 * k);
            if (Focused) using (var p = new Pen(Ui.Text, 1.5f * Ui.K)) g.DrawEllipse(p, x - k, y - k, 2 * k, 2 * k);
        }
    }

    class Toggle : Selectable
    {
        public string Title, Note; public bool On; public Func<bool, bool> Change;
        public Toggle(string t, string n) { Title = t; Note = n; AccessibleName = t; AccessibleRole = AccessibleRole.CheckButton; }
        void Flip() { bool want = !On; if (Change == null || Change(want)) On = want; Invalidate(); }
        protected override void OnClick(EventArgs e) { Flip(); base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Flip(); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Parent.BackColor); Ui.Q(g); float w = Ui.S(42), h = Ui.S(22);
            var r = new RectangleF(1, Ui.S(4), w, h); Ui.Fill(g, On ? Ui.Gpu : Ui.Raised, r, h);
            float k = h - Ui.S(6); using (var b = new SolidBrush(On ? Ui.Deep : Ui.Dim)) g.FillEllipse(b, On ? r.Right - k - Ui.S(3) : r.X + Ui.S(3), r.Y + Ui.S(3), k, k);
            if (Focused) Ui.Stroke(g, Ui.Text, r, h, 1.5f * Ui.K);
            float x = w + Ui.S(16); Ui.T(g, Title, Ui.F(16, true), Ui.Text, x, Ui.S(2), Width - x, Ui.S(26), 0);
            if (Note != null) Ui.T(g, Note, Ui.F(13.5), Ui.Dim, new RectangleF(x, Ui.S(30), Math.Min(Width - x, Ui.S(620)), Height - Ui.S(30)), 0, true);
        }
    }

    // Click it, press the new keys, done.
    class HotkeyBox : Selectable
    {
        public int Value; public Func<int, bool> Change; public Action<bool> Listening; public Action<string> Complain; bool on;
        public HotkeyBox() { AccessibleName = "Shortcut that opens and closes Void"; AccessibleRole = AccessibleRole.HotkeyField; }
        public static string Keys2(int v)
        {
            Keys k = (Keys)(v & 0xFFFF); string s = ((v & (int)Keys.Control) != 0 ? "Ctrl + " : "") + ((v & (int)Keys.Alt) != 0 ? "Alt + " : "") + ((v & (int)Keys.Shift) != 0 ? "Shift + " : "");
            string n = k.ToString(); if (k >= Keys.D0 && k <= Keys.D9) n = n.Substring(1); if (k == Keys.Oemtilde) n = "`"; return s + n;
        }
        void Listen(bool v) { if (on == v) return; on = v; if (Listening != null) Listening(v); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Listen(!on); }
        protected override void OnLostFocus(EventArgs e) { Listen(false); base.OnLostFocus(e); }
        protected override bool ProcessCmdKey(ref Message m, Keys d)
        {
            Keys k = d & Keys.KeyCode; if (!on) { if (k == Keys.Enter || k == Keys.Space) { Listen(true); return true; } return base.ProcessCmdKey(ref m, d); }
            if (d == Keys.Escape) { Listen(false); return true; }
            if (k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin || k == Keys.None) return true;
            bool fn = k >= Keys.F1 && k <= Keys.F24; if (!fn && (d & (Keys.Control | Keys.Alt)) == 0) { Complain("Use an F key, or hold Ctrl or Alt with another key. Otherwise typing would open Void."); return true; }
            int was = Value; Value = (int)d; Listen(false); if (!Change((int)d)) Value = was; Invalidate(); return true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Parent.BackColor); Ui.Q(g); var r = new RectangleF(1, 1, Width - 3, Height - 3); Ui.Fill(g, on ? Ui.Gpu : Hover ? Ui.Mix(Ui.Raised, Color.White, 0.13) : Ui.Raised, r, Ui.S(5)); if (Focused) Ui.Stroke(g, Ui.Text, r, Ui.S(5), 1.5f * Ui.K);
            Ui.T(g, on ? "Press the new keys" : Keys2(Value), Ui.F(14, true), on ? Ui.Deep : Ui.Text, r, 1, false);
        }
    }

    abstract class ScrollView : Selectable
    {
        protected int Top0, Offset, Content; bool drag; int dragY, dragOff;
        public ScrollView() { Cursor = Cursors.Default; }
        protected int ViewH { get { return Math.Max(1, Height - Top0); } }
        protected void Clamp() { Offset = Math.Max(0, Math.Min(Offset, Content - ViewH)); }
        protected bool Bar { get { return Content > ViewH; } }
        RectangleF Thumb() { float h = Math.Max(Ui.S(30), ViewH * (float)ViewH / Content); return new RectangleF(Width - Ui.S(9), Top0 + (ViewH - h) * Offset / Math.Max(1, Content - ViewH), Ui.S(6), h); }
        protected void PaintBar(Graphics g) { if (Bar) Ui.Fill(g, drag ? Ui.Dim : Ui.Line, Thumb(), Ui.S(3)); }
        protected override void OnMouseWheel(MouseEventArgs e) { Offset -= e.Delta * Ui.S(96) / 120; Clamp(); Invalidate(); base.OnMouseWheel(e); }
        protected bool BarDown(MouseEventArgs e) { if (!Bar || e.X < Width - Ui.S(12) || e.Y < Top0) return false; drag = true; dragY = e.Y; dragOff = Offset; Invalidate(); return true; }
        protected bool BarMove(MouseEventArgs e) { if (!drag) return false; Offset = dragOff + (int)((e.Y - dragY) * (Content - ViewH) / Math.Max(1, ViewH - Thumb().Height)); Clamp(); Invalidate(); return true; }
        protected override void OnMouseUp(MouseEventArgs e) { if (drag) { drag = false; Invalidate(); } base.OnMouseUp(e); }
        protected override void OnResize(EventArgs e) { Clamp(); base.OnResize(e); }
    }

    class Col
    {
        public string Title; public double Width; public bool Right; public Func<object, string> Text; public Func<object, IComparable> Sort; public Func<object, double> Heat; public Color Color = Ui.Text;
        public Col(string t, double w, Func<object, string> x) { Title = t; Width = w; Text = x; Sort = o => x(o); }
    }
    class Grid : ScrollView
    {
        public List<Col> Cols = new List<Col>(); List<object> rows = new List<object>(); public Func<object, string> Key; public Func<object, Image> Icon; public Func<object, bool> Faded;
        public int SortCol; public bool SortDesc; public string SelectedKey, Empty = "Nothing here."; public event Action SelectionChanged, Activated; int hover = -1;
        int RowH { get { return Ui.S(36); } }
        public Grid() { Top0 = Ui.S(34); AccessibleRole = AccessibleRole.Table; }
        public void SetRows(IEnumerable<object> r) { rows = new List<object>(r); Sort(); }
        void Sort()
        {
            if (Cols.Count > 0)
            {
                var c = Cols[SortCol]; int m = SortDesc ? -1 : 1;
                rows.Sort((a, b) => { int v = c.Sort(a).CompareTo(c.Sort(b)) * m; return v != 0 ? v : string.CompareOrdinal(Key(a), Key(b)); });
            }
            Content = rows.Count * RowH; Clamp(); Invalidate();
        }
        public void ToTop() { Offset = 0; }
        public object Selected { get { return rows.Find(x => Key(x) == SelectedKey); } }
        void Select(int i) { if (i < 0 || i >= rows.Count) return; SelectedKey = Key(rows[i]); if (i * RowH < Offset) Offset = i * RowH; if ((i + 1) * RowH > Offset + ViewH) Offset = (i + 1) * RowH - ViewH; Clamp(); Invalidate(); if (SelectionChanged != null) SelectionChanged(); }
        float[] Edges()
        {
            var x = new float[Cols.Count + 1]; double sum = 0; foreach (Col c in Cols) sum += c.Width; float w = Width - Ui.S(14);
            for (int i = 0; i < Cols.Count; i++) x[i + 1] = x[i] + (float)(w * Cols[i].Width / sum); return x;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (BarDown(e)) return;
            if (e.Y < Top0) { var x = Edges(); for (int i = 0; i < Cols.Count; i++) if (e.X >= x[i] && e.X < x[i + 1]) { if (SortCol == i) SortDesc = !SortDesc; else { SortCol = i; SortDesc = Cols[i].Right; } Sort(); } }
            else Select((e.Y - Top0 + Offset) / RowH);
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (BarMove(e)) return; int h = e.Y < Top0 ? -1 : (e.Y - Top0 + Offset) / RowH; if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; base.OnMouseLeave(e); }
        protected override void OnDoubleClick(EventArgs e) { if (Activated != null && Selected != null) Activated(); base.OnDoubleClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int i = rows.FindIndex(x => Key(x) == SelectedKey), page = ViewH / RowH;
            switch (e.KeyCode) { case Keys.Down: Select(i + 1); break; case Keys.Up: Select(Math.Max(0, i - 1)); break; case Keys.Home: Select(0); break; case Keys.End: Select(rows.Count - 1); break; case Keys.PageDown: Select(Math.Min(rows.Count - 1, i + page)); break; case Keys.PageUp: Select(Math.Max(0, i - page)); break; }
            base.OnKeyDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Ui.Deep); Ui.Q(g); var x = Edges(); int pad = Ui.S(Width < Ui.S(640) ? 5 : 10);
            for (int i = Math.Max(0, Offset / RowH); i < rows.Count && i * RowH < Offset + ViewH; i++)
            {
                object o = rows[i]; float y = Top0 + i * RowH - Offset; bool sel = Key(o) == SelectedKey, dim = Faded != null && Faded(o);
                var rr = new RectangleF(0, y, Width - Ui.S(14), RowH - 1);
                if (sel) Ui.Fill(g, Ui.Raised, rr, Ui.S(4)); else if (i == hover) Ui.Fill(g, Ui.Panel, rr, Ui.S(4));
                for (int c = 0; c < Cols.Count; c++)
                {
                    float left = x[c] + pad, w = x[c + 1] - x[c] - 2 * pad; double heat = Cols[c].Heat == null ? 0 : Math.Min(1, Cols[c].Heat(o));
                    if (heat > 0.01) { float bw = (float)((x[c + 1] - x[c] - Ui.S(6)) * Math.Sqrt(heat)); Ui.Fill(g, Ui.A(Cols[c].Color, (int)(26 + 90 * heat)), new RectangleF(x[c + 1] - Ui.S(3) - bw, y + Ui.S(4), bw, RowH - Ui.S(9)), Ui.S(3)); }
                    if (c == 0 && Icon != null)
                    {
                        int s = Ui.S(20); Image im = Icon(o);
                        if (im != null) g.DrawImage(im, left, y + (RowH - s) / 2f, s, s); else using (var p = new Pen(Ui.Line, 1.5f * Ui.K)) g.DrawEllipse(p, left + 3, y + (RowH - s) / 2f + 3, s - 6, s - 6);
                        left += s + Ui.S(10); w -= s + Ui.S(10);
                    }
                    string t = Cols[c].Text(o); bool zero = t == "0" || t == "0%" || t == "0 MB";
                    Ui.T(g, t, Ui.F(14, sel && c == 0), dim ? Ui.A(Ui.Dim, 150) : zero ? Ui.A(Ui.Dim, 120) : c == 0 || heat > 0.25 ? Ui.Text : Ui.Mix(Ui.Text, Ui.Dim, 0.5), left, y, w, RowH, Cols[c].Right ? 2 : 0);
                }
            }
            using (var b = new SolidBrush(Ui.Deep)) g.FillRectangle(b, 0, 0, Width, Top0);
            for (int c = 0; c < Cols.Count; c++)
            {
                bool on = c == SortCol; float w = x[c + 1] - x[c] - 2 * pad; Ui.T(g, Cols[c].Title, Ui.F(13, on), on ? Ui.Text : Ui.Dim, x[c] + pad, 0, w, Top0 - 4, Cols[c].Right ? 2 : 0);
                if (on) { float tx = Cols[c].Right ? x[c + 1] - Ui.S(7) : x[c] + Ui.S(1), ty = Top0 / 2f - Ui.S(2), q = Ui.S(3); using (var b = new SolidBrush(Ui.Hot)) g.FillPolygon(b, SortDesc ? new[] { new PointF(tx, ty - q / 2f), new PointF(tx + 2 * q, ty - q / 2f), new PointF(tx + q, ty + q) } : new[] { new PointF(tx, ty + q), new PointF(tx + 2 * q, ty + q), new PointF(tx + q, ty - q / 2f) }); }
            }
            using (var p = new Pen(Ui.Line)) g.DrawLine(p, 0, Top0 - 2, Width, Top0 - 2);
            if (rows.Count == 0) Ui.T(g, Empty, Ui.F(15), Ui.Dim, new RectangleF(pad, Top0 + Ui.S(16), Width - 2 * pad, Ui.S(80)), 0, true);
            if (Focused && SelectedKey == null) using (var p = new Pen(Ui.Dim)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            PaintBar(g);
        }
    }

    class Ask : Form
    {
        readonly TextBox box;
        Ask(string title, string body, string ok, bool danger, bool input) : this(title, body, ok, danger, input, 440) { }
        Ask(string title, string body, string ok, bool danger, bool input, int wide)
        {
            Text = "Void"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Ui.Panel; AutoScaleMode = AutoScaleMode.None;
            int w = Ui.S(wide), m = Ui.S(24), bh; using (Graphics g = CreateGraphics()) bh = Math.Max((int)g.MeasureString(body, Ui.F(15), w - 2 * m - Ui.S(12)).Height, TextRenderer.MeasureText(body, Ui.F(15), new Size(w - 2 * m - Ui.S(6), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height) + Ui.S(10);
            var h = new Label(); h.Text = title; h.Font = Ui.F(20, true); h.ForeColor = Ui.Text; h.SetBounds(m, m, w - 2 * m, Ui.S(30)); h.AutoEllipsis = true; h.UseMnemonic = false; Controls.Add(h);
            var b = new Label(); b.Text = body; b.Font = Ui.F(15); b.ForeColor = Ui.Dim; b.SetBounds(m, m + Ui.S(38), w - 2 * m, bh); b.UseMnemonic = false; Controls.Add(b); int y = b.Bottom + Ui.S(10);
            if (input) { box = new TextBox(); box.Font = Ui.F(16); box.BackColor = Ui.Raised; box.ForeColor = Ui.Text; box.BorderStyle = BorderStyle.FixedSingle; box.SetBounds(m, y, w - 2 * m, Ui.S(30)); box.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DialogResult = DialogResult.OK; } }; Controls.Add(box); y = box.Bottom + Ui.S(16); }
            var yes = new Btn(ok); yes.Solid = true; yes.Accent = danger ? Ui.Hot : Ui.Gpu; yes.SetBounds(w - m - Ui.S(150), y, Ui.S(150), Ui.S(36)); yes.Click += (o, e) => DialogResult = DialogResult.OK;
            var no = new Btn("Cancel"); no.SetBounds(yes.Left - Ui.S(110), y, Ui.S(100), Ui.S(36)); no.Click += (o, e) => DialogResult = DialogResult.Cancel; Controls.Add(yes); Controls.Add(no);
            ClientSize = new Size(w, yes.Bottom + m); KeyPreview = true; KeyDown += (o, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
            Shown += (o, e) => { if (input) box.Focus(); else no.Focus(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitle(this); }
        // 0 cancel, 1 the safe choice, 2 the permanent one.
        public static int Choose(IWin32Window o, string title, string body, string safe, string danger)
        {
            using (var a = new Ask(title, body, danger, true, false, 520))
            {
                Btn yes = null, no = null; foreach (Control c in a.Controls) { var b = c as Btn; if (b == null) continue; if (b.Text == "Cancel") no = b; else yes = b; }
                var mid = new Btn(safe); mid.SetBounds(yes.Left - Ui.S(180), yes.Top, Ui.S(172), yes.Height); no.SetBounds(mid.Left - Ui.S(108), yes.Top, Ui.S(100), yes.Height); int r = 0;
                mid.Click += (x, y) => { r = 1; a.DialogResult = DialogResult.Yes; }; a.Controls.Add(mid); a.AcceptButton = null; a.Shown += (x, y) => mid.Focus();
                DialogResult d = a.ShowDialog(o); return d == DialogResult.OK ? 2 : d == DialogResult.Yes ? r : 0;
            }
        }
        public static void Tell(IWin32Window o, string title, string body) { using (var a = new Ask(title, body, "OK", false, false)) { foreach (Control c in a.Controls) if (c is Btn && c.Text == "Cancel") c.Visible = false; a.ShowDialog(o); } }
        public static bool Confirm(IWin32Window o, string title, string body, string ok) { using (var a = new Ask(title, body, ok, true, false)) return a.ShowDialog(o) == DialogResult.OK; }
        public static string Input(IWin32Window o, string title, string body, string ok) { using (var a = new Ask(title, body, ok, false, true)) return a.ShowDialog(o) == DialogResult.OK ? a.box.Text.Trim() : null; }
    }
}
