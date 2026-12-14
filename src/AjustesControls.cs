using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class Ajustes
    {
        int activeMotions;

        sealed class SettingsMotion : IDisposable
        {
            readonly Ajustes owner;
            Timer timer;
            internal SettingsMotion(Ajustes owner) { this.owner = owner; }
            internal void Start(Action<float> update)
            {
                Dispose();
                if (!owner.Visible || owner.highContrast || !Ui.ClientAreaAnimation) { update(1); return; }
                var clock = Stopwatch.StartNew();
                timer = new Timer { Interval = 16 };
                owner.activeMotions++;
                timer.Tick += (o, e) =>
                {
                    float t = Math.Min(1f, clock.ElapsedMilliseconds / 140f);
                    if (t == 1) Dispose();
                    update(AnimationShape.EaseOut(t));
                };
                timer.Start();
            }
            public void Dispose()
            {
                if (timer == null) return;
                timer.Dispose();
                timer = null;
                owner.activeMotions--;
            }
        }

        static Color MixSettings(Color from, Color to, float t)
        {
            return Color.FromArgb((int)(from.R + (to.R-from.R)*t),
                (int)(from.G + (to.G-from.G)*t), (int)(from.B + (to.B-from.B)*t));
        }

        sealed class SettingsSearch : TextBox
        {
            internal Color HintColor;

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0xF && m.Msg != 0x317 && m.Msg != 0x318) return;
                if (Focused || TextLength != 0 || IsDisposed) return;
                if (m.Msg == 0xF)
                    using (var g = Graphics.FromHwnd(Handle)) PaintHint(g);
                else if ((m.Msg == 0x317 || m.Msg == 0x318) && m.WParam != IntPtr.Zero)
                    using (var g = Graphics.FromHdc(m.WParam)) PaintHint(g);
            }
            void PaintHint(Graphics g)
            {
                TextRenderer.DrawText(g, AccessibleName, Font, ClientRectangle, HintColor,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        void EndCategoryFade()
        {
            var fade = categoryFade;
            categoryFade = null;
            if (fade != null) fade.Dispose();
        }

        sealed class CategoryFade : Control
        {
            readonly Ajustes owner;
            readonly SettingsMotion motion;
            readonly RenderSurface previous = new RenderSurface(true), next = new RenderSurface(true);
            readonly ImageAttributes opacity = new ImageAttributes();
            readonly ColorMatrix blend = new ColorMatrix();
            Bitmap oldPage, newPage;
            float progress;

            internal CategoryFade(Ajustes owner)
            {
                this.owner = owner;
                motion = new SettingsMotion(owner);
                TabStop = false;
                AccessibleRole = AccessibleRole.None;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            internal bool Snapshot(Control viewport, bool before)
            {
                Bitmap frame;
                var surface = before ? previous : next;
                if (surface.PrepareCapture(viewport.Size, out frame, 32) == IntPtr.Zero) return false;
                viewport.DrawToBitmap(frame, new Rectangle(Point.Empty, frame.Size));
                if (before) oldPage = frame;
                else newPage = frame;
                return true;
            }
            internal void Begin(Control viewport)
            {
                Bounds = new Rectangle(owner.PointToClient(viewport.PointToScreen(Point.Empty)), viewport.Size);
                owner.Controls.Add(this);
                BringToFront();
                motion.Start(t =>
                {
                    if (t >= 1) owner.EndCategoryFade();
                    else { progress = t; Invalidate(); }
                });
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x84) m.Result = new IntPtr(-1);
                else base.WndProc(ref m);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (oldPage == null || newPage == null) return;
                e.Graphics.DrawImageUnscaled(newPage, 0, 0);
                blend.Matrix33 = 1 - progress;
                opacity.SetColorMatrix(blend);
                e.Graphics.DrawImage(oldPage, ClientRectangle, 0, 0, oldPage.Width, oldPage.Height, GraphicsUnit.Pixel, opacity);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) { motion.Dispose(); previous.Dispose(); next.Dispose(); opacity.Dispose(); }
                base.Dispose(disposing);
            }
        }

        sealed class SettingsSlider : Control
        {
            readonly Ajustes owner;
            readonly DockSetting option;
            int value;
            bool hot;
            internal event EventHandler ValueChanged;

            internal SettingsSlider(Ajustes owner, DockSetting option)
            {
                this.owner = owner;
                this.option = option;
                value = option.Read();
                SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                TabStop = true;
                AccessibleRole = AccessibleRole.Slider;
            }

            internal int Value
            {
                get { return value; }
                set
                {
                    int next = Math.Max(option.SliderMin, Math.Min(option.SliderMax, value));
                    if (this.value == next) return;
                    this.value = next;
                    Invalidate();
                    if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }

            protected override AccessibleObject CreateAccessibilityInstance() { return new SliderAccessible(this); }
            sealed class SliderAccessible : ControlAccessibleObject
            {
                readonly SettingsSlider slider;
                internal SliderAccessible(SettingsSlider slider) : base(slider) { this.slider = slider; }
                public override string Value
                {
                    get { return slider.Value + (slider.option.SliderSuffix ?? " %"); }
                    set
                    {
                        int number;
                        if (slider.Enabled && int.TryParse(value, out number)) slider.Value = number;
                    }
                }
            }

            int Start { get { return owner.ScalePx(9); } }
            int Length { get { return Math.Max(1, Width - Start - owner.ScalePx(57)); } }
            int Step { get { return Math.Max(1, option.SliderStep); } }
            void MoveThumb(int x)
            {
                double fraction = (x - Start) / (double)Length;
                int steps = (int)Math.Round(Math.Max(0, Math.Min(1, fraction)) * (option.SliderMax - option.SliderMin) / Step);
                Value = x >= Start + Length ? option.SliderMax : option.SliderMin + steps * Step;
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || e.X > Start + Length + Start) return;
                Focus();
                Capture = true;
                MoveThumb(e.X);
            }
            protected override void OnMouseMove(MouseEventArgs e) { if (Capture) MoveThumb(e.X); }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && Capture) { MoveThumb(e.X); Capture = false; }
                base.OnMouseUp(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); Invalidate(); }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
            protected override bool IsInputKey(Keys data)
            {
                switch (data)
                {
                    case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                    case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: return true;
                    default: return base.IsInputKey(data);
                }
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                switch (e.KeyCode)
                {
                    case Keys.Left: case Keys.Down: Value -= Step; break;
                    case Keys.Right: case Keys.Up: Value += Step; break;
                    case Keys.PageDown: Value -= Step * 5; break;
                    case Keys.PageUp: Value += Step * 5; break;
                    case Keys.Home: Value = option.SliderMin; break;
                    case Keys.End: Value = option.SliderMax; break;
                    default: base.OnKeyDown(e); return;
                }
                e.SuppressKeyPress = true;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(owner.card);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int y = Height / 2;
                int x = Start + Length * (Value - option.SliderMin) / Math.Max(1, option.SliderMax - option.SliderMin);
                int radius = owner.ScalePx(Enabled && (hot || Capture) ? 7 : 6);
                using (var pen = new Pen(owner.rule.Color, owner.ScalePx(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var knob = new SolidBrush(Enabled ? owner.focusRing.Color : owner.secondary))
                {
                    g.DrawLine(pen, Start, y, Start + Length, y);
                    pen.Color = knob.Color;
                    if (x > Start) g.DrawLine(pen, Start, y, x, y);
                    g.FillEllipse(knob, x - radius, y - radius, 2 * radius, 2 * radius);
                }
                if (Focused)
                    using (var path = Ui.RoundPath(new RectangleF(1, 1, Width - 2, Height - 2), owner.ScalePx(7)))
                        g.DrawPath(owner.focusRing, path);
                int textX = Start + Length + owner.ScalePx(10);
                TextRenderer.DrawText(g, Value + (option.SliderSuffix ?? " %"), owner.body,
                    new Rectangle(textX, 0, Math.Max(1, Width - textX), Height), Enabled ? owner.ink : owner.secondary,
                    TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }

        enum RadioStyle { List, Segmented, Theme }

        sealed class SettingsRadios : TableLayoutPanel
        {
            readonly RadioButton[] buttons;
            bool syncing;
            internal SettingsRadios(Ajustes owner, string name, string[] labels, int index, Action<int> change,
                RadioStyle style = RadioStyle.List)
            {
                AccessibleName = name;
                AccessibleRole = AccessibleRole.Grouping;
                bool horizontal = style != RadioStyle.List;
                ColumnCount = horizontal ? labels.Length : 1;
                RowCount = horizontal ? 1 : labels.Length;
                buttons = new RadioButton[labels.Length];
                for (int i = 0; i < labels.Length; i++)
                {
                    int item = i;
                    if (horizontal) ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / labels.Length));
                    else RowStyles.Add(new RowStyle(SizeType.Percent, 100f / labels.Length));
                    var button = new SettingsRadio(owner, style) { Text = labels[i], AccessibleName = labels[i],
                        Dock = DockStyle.Fill, Margin = horizontal ? new Padding(owner.ScalePx(style == RadioStyle.Theme ? 4 : 1)) : Padding.Empty };
                    buttons[i] = button;
                    Controls.Add(button, horizontal ? i : 0, horizontal ? 0 : i);
                    button.CheckedChanged += (o, e) => { if (!syncing && button.Checked) change(item); };
                }
                SelectedIndex = index;
            }
            internal int SelectedIndex
            {
                set
                {
                    syncing = true;
                    try
                    {
                        for (int i = 0; i < buttons.Length; i++) buttons[i].Checked = i == value;
                        for (int i = 0; i < buttons.Length; i++) buttons[i].TabStop = i == value || value < 0 && i == 0;
                    }
                    finally { syncing = false; }
                }
            }
        }

        sealed class SettingsRadio : RadioButton
        {
            readonly Ajustes owner;
            readonly RadioStyle style;
            internal SettingsRadio(Ajustes owner, RadioStyle style)
            {
                this.owner = owner;
                this.style = style;
                AccessibleRole = AccessibleRole.RadioButton;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
            protected override bool ProcessDialogKey(Keys keyData)
            {
                if (keyData == Keys.Enter && Focused) { OnClick(EventArgs.Empty); return true; }
                return base.ProcessDialogKey(keyData);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(owner.card);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (Width < 8 || Height < 8) return;
                if (style != RadioStyle.List)
                {
                    PaintTile(g);
                    return;
                }
                int x = owner.ScalePx(4), d = owner.ScalePx(14), y = (Height - d) / 2;
                g.DrawEllipse(Checked ? owner.focusRing : owner.rule, x, y, d, d);
                if (Checked)
                    using (var center = new SolidBrush(owner.focusRing.Color))
                        g.FillEllipse(center, x + d / 4, y + d / 4, d / 2, d / 2);
                int left = owner.ScalePx(24);
                TextRenderer.DrawText(g, Text, owner.body, new Rectangle(left, 0, Math.Max(1, Width - left), Height),
                    Enabled ? owner.ink : owner.secondary, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (Focused && Width > 4 && Height > 4)
                    using (var path = Ui.RoundPath(new RectangleF(1, 1, Width - 2, Height - 2), owner.ScalePx(5)))
                        g.DrawPath(owner.focusRing, path);
            }

            void PaintTile(Graphics g)
            {
                bool theme = style == RadioStyle.Theme;
                bool selected = Checked && Enabled;
                bool hot = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
                int labelHeight = theme ? owner.ScalePx(25) : 0, previewHeight = Height - labelHeight;
                using (var path = Ui.RoundPath(new RectangleF(2, 2, Width - 4, previewHeight - 4), owner.ScalePx(7)))
                {
                    g.FillPath(hot ? owner.unmarked : owner.choiceFill, path);
                    if (theme && previewHeight > owner.ScalePx(28)) PaintPreview(g, path);
                    g.DrawPath(selected ? owner.focusRing : owner.rule, path);
                    if (Focused)
                        using (var ring = Ui.RoundPath(new RectangleF(0, 0, Width - 1, previewHeight - 1), owner.ScalePx(8)))
                            g.DrawPath(owner.focusRing, ring);
                }
                TextRenderer.DrawText(g, Text, selected ? owner.strongBody : owner.body,
                    new Rectangle(0, theme ? previewHeight : 0, Width, theme ? labelHeight : Height),
                    Enabled ? owner.ink : owner.secondary, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }

            void PaintPreview(Graphics g, GraphicsPath frame)
            {
                if (owner.highContrast) return;
                var area = Rectangle.Round(frame.GetBounds());
                var state = g.Save();
                g.SetClip(frame, CombineMode.Intersect);
                if (Text != "Oscuro") PaintScheme(g, area, true);
                if (Text != "Claro")
                {
                    if (Text != "Oscuro") g.SetClip(new Rectangle(area.X + area.Width / 2, area.Y, area.Width, area.Height), CombineMode.Intersect);
                    PaintScheme(g, area, false);
                }
                g.Restore(state);
            }

            static void PaintScheme(Graphics g, Rectangle area, bool light)
            {
                int side = area.Width / 4, line = area.Height / 6, x = area.X + side + line;
                using (var window = new SolidBrush(light ? Color.FromArgb(247,247,249) : Color.FromArgb(40,40,43)))
                using (var sidebar = new SolidBrush(light ? Color.FromArgb(220,222,228) : Color.FromArgb(28,28,30)))
                using (var tile = new SolidBrush(light ? Color.White : Color.FromArgb(75,75,81)))
                using (var accent = new SolidBrush(Color.FromArgb(0,103,209)))
                {
                    g.FillRectangle(window, area);
                    g.FillRectangle(sidebar, area.X, area.Y, side, area.Height);
                    g.FillRectangle(accent, area.X + line / 2, area.Y + line * 2, Math.Max(1, side - line), line / 2);
                    for (int i = 0; i < 2; i++)
                        using (var card = Ui.RoundPath(new RectangleF(x, area.Y + line * (i * 2 + 1),
                            Math.Max(1, area.Right - x - line), line * 1.5f), Math.Max(1, line / 3f)))
                            g.FillPath(tile, card);
                }
            }
        }

        sealed class SettingsPalette : FlowLayoutPanel
        {
            readonly PaletteRadio[] dots;
            bool syncing;

            internal SettingsPalette(Ajustes owner, string name, Color[] colors, string[] labels, int index, Action<int> change)
            {
                AccessibleName = name;
                AccessibleRole = AccessibleRole.Grouping;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                WrapContents = true;
                Margin = Padding.Empty;
                BackColor = owner.card;
                dots = new PaletteRadio[colors.Length];
                for (int i = 0; i < colors.Length; i++)
                {
                    int item = i;
                    var dot = new PaletteRadio(owner, colors[i], labels[i]) { Margin = new Padding(owner.ScalePx(1)) };
                    dots[i] = dot;
                    Controls.Add(dot);
                    dot.CheckedChanged += (o, e) => { if (!syncing && dot.Checked) change(item); };
                }
                SelectedIndex = index;
            }

            internal int SelectedIndex
            {
                set
                {
                    syncing = true;
                    try
                    {
                        for (int i = 0; i < dots.Length; i++)
                        {
                            dots[i].Checked = i == value;
                            dots[i].TabStop = i == value;
                        }
                        if (value < 0 || value >= dots.Length) dots[0].TabStop = true;
                    }
                    finally { syncing = false; }
                }
            }

            internal void Shift(int delta)
            {
                int index = -1;
                for (int i = 0; i < dots.Length; i++) if (dots[i].Checked) { index = i; break; }
                if (index < 0) index = 0;
                index = (index + delta + dots.Length) % dots.Length;
                dots[index].Checked = true;
                dots[index].Focus();
            }
        }

        sealed class PaletteRadio : RadioButton
        {
            readonly Ajustes owner;
            readonly Color color;

            internal PaletteRadio(Ajustes owner, Color color, string name)
            {
                this.owner = owner;
                this.color = color;
                Text = name;
                AccessibleName = name;
                AccessibleRole = AccessibleRole.RadioButton;
                AutoSize = false;
                Size = new Size(owner.ScalePx(24), owner.ScalePx(24));
                TabStop = false;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                if (keyData == Keys.Left || keyData == Keys.Up)
                {
                    var palette = Parent as SettingsPalette;
                    if (palette != null) { palette.Shift(-1); return true; }
                }
                if (keyData == Keys.Right || keyData == Keys.Down)
                {
                    var palette = Parent as SettingsPalette;
                    if (palette != null) { palette.Shift(1); return true; }
                }
                return base.ProcessDialogKey(keyData);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(owner.card);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int d = Math.Max(4, Math.Min(Width, Height) - owner.ScalePx(7));
                int x = (Width - d) / 2, y = (Height - d) / 2;
                bool hot = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
                if (color.IsEmpty)
                {
                    float width = Math.Max(2f, d * 0.22f);
                    var arc = new RectangleF(x + width / 2f, y + width / 2f, d - width, d - width);
                    using (var green = new Pen(Color.FromArgb(28, 132, 76), width))
                    using (var amber = new Pen(Color.FromArgb(176, 105, 0), width))
                    using (var red = new Pen(Color.FromArgb(214, 54, 48), width))
                    {
                        green.StartCap = green.EndCap = LineCap.Round;
                        amber.StartCap = amber.EndCap = LineCap.Round;
                        red.StartCap = red.EndCap = LineCap.Round;
                        g.DrawArc(green, arc, -60, 100);
                        g.DrawArc(amber, arc, 55, 60);
                        g.DrawArc(red, arc, 125, 70);
                    }
                }
                else
                {
                    using (var fill = new SolidBrush(color))
                        g.FillEllipse(fill, x, y, d, d);
                }
                using (var edge = new Pen(Checked || hot ? owner.focusRing.Color : owner.rule.Color,
                    Checked ? Math.Max(1.6f, owner.ScalePx(2)) : Math.Max(1f, owner.ScalePx(1))))
                    g.DrawEllipse(edge, x, y, d, d);
                if (Focused)
                    using (var ring = new Pen(owner.focusRing.Color, 1f))
                        g.DrawEllipse(ring, 1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
            }
        }

        sealed class SettingsNumber : Panel
        {
            readonly Ajustes owner;
            readonly uint maximum;
            readonly TextBox edit;
            readonly ChoiceButton minus, plus;
            uint previous;

            internal SettingsNumber(Ajustes owner, string name, uint maximum, uint value)
            {
                this.owner = owner;
                this.maximum = maximum;
                Height = owner.ScalePx(32);
                AccessibleRole = AccessibleRole.Grouping;
                AccessibleName = name;
                DoubleBuffered = true;
                edit = new TextBox { AccessibleName = name, AccessibleRole = AccessibleRole.Text, BorderStyle = BorderStyle.None,
                    BackColor = owner.choiceFill.Color, ForeColor = owner.ink, TextAlign = HorizontalAlignment.Right, TabIndex = 0 };
                minus = new ChoiceButton(owner, false) { Text = "−", Stepper = -1, AccessibleName = "Reducir " + name, TabIndex = 1 };
                plus = new ChoiceButton(owner, false) { Text = "+", Stepper = 1, AccessibleName = "Aumentar " + name, TabIndex = 2 };
                Controls.AddRange(new Control[] { edit, minus, plus });
                Set(value);
                minus.Click += (o, e) => Step(-1);
                plus.Click += (o, e) => Step(1);
                edit.KeyDown += (o, e) =>
                {
                    if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) Step(e.KeyCode == Keys.Up ? 1 : -1);
                    else if (e.KeyCode == Keys.Enter) Set(Value);
                    else return;
                    e.SuppressKeyPress = true;
                };
                edit.LostFocus += (o, e) => { Set(Value); Invalidate(); };
                edit.GotFocus += (o, e) => Invalidate();
            }

            internal uint Value
            {
                get
                {
                    long number;
                    return long.TryParse(edit.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out number)
                        ? (uint)Math.Max(0, Math.Min(maximum, number)) : previous;
                }
            }
            void Set(uint value) { previous = Math.Min(maximum, value); edit.Text = previous.ToString(CultureInfo.CurrentCulture); }
            void Step(int direction) { Set((uint)Math.Max(0, Math.Min(maximum, (long)Value + direction))); }

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                if (plus == null) return;
                int width = owner.ScalePx(29), gap = owner.ScalePx(6);
                plus.SetBounds(Width - width, 0, width, Height);
                minus.SetBounds(Width - 2 * width, 0, width, Height);
                edit.SetBounds(gap, (Height - edit.PreferredHeight) / 2, Math.Max(1, Width - 2 * width - 2 * gap), edit.PreferredHeight);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(owner.card);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Ui.RoundPath(new RectangleF(1, 1, Math.Max(1, Width - 2), Math.Max(1, Height - 2)), owner.ScalePx(7)))
                {
                    g.FillPath(owner.choiceFill, path);
                    g.DrawPath(edit.Focused ? owner.focusRing : owner.rule, path);
                }
            }
            internal void RefreshPalette()
            {
                edit.BackColor = owner.choiceFill.Color;
                edit.ForeColor = Enabled ? owner.ink : owner.secondary;
                Invalidate();
            }
            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                if (edit != null) RefreshPalette();
            }
        }
    }
}
