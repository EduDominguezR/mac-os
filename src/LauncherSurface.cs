using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    sealed class LauncherSurface : Control
    {
        internal enum Style { Heading, Group, Caption, Index, Note, Command, Chip, Tile, Row, Result, Pill, Profile, Lock, Power }

        internal sealed class Cell
        {
            internal Rectangle Box;
            internal Style Style;
            internal string Text;
            internal string Initials;
            internal LauncherEntry Entry;
            internal Action Run;
            internal bool Fixed, Active, Pin;
            internal bool Selectable { get { return Entry != null || Run != null; } }
        }

        readonly Font regular, small, strong;
        readonly SolidBrush ink, muted, accent, card, hover, active, pane, thumb, tileTint;
        readonly LinearGradientBrush tileFill;
        readonly Color hoverColor;
        readonly Pen ring;
        readonly GraphicsPath shape = new GraphicsPath();
        readonly StringFormat start = new StringFormat { Trimming = StringTrimming.EllipsisCharacter,
            Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        readonly StringFormat centered = new StringFormat { Trimming = StringTrimming.EllipsisCharacter,
            Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        readonly StringFormat wrapped = new StringFormat { Trimming = StringTrimming.EllipsisCharacter,
            Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, FormatFlags = StringFormatFlags.LineLimit };
        readonly bool motion;
        readonly List<Cell> entries = new List<Cell>(), menu = new List<Cell>();
        Rectangle viewport, menuBox;
        int offset, extent, target;
        long thumbUntil, hoverAt;
        long tileTick;
        float tileScale = 100, tileVelocity;
        long menuAt;
        int menuVisibleHeight;
        float opening = 1;
        Bitmap glass;
        internal bool HasGlass { get { return glass != null && glass.Size == ClientSize; } }

        internal void CaptureGlass(Rectangle bounds, int intensity, int blur)
        {
            if (glass != null || bounds.Width < 2 || bounds.Height < 2) return;
            // Nunca capturar fuera del escritorio virtual: BitBlt dejaria pixeles sin inicializar.
            if (!SystemInformation.VirtualScreen.Contains(bounds)) return;
            Bitmap result = null;
            try
            {
                using (var sharp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(sharp))
                    {
                        g.Clear(BackColor);
                        g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                    }
                    result = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
                    ControlCenter.BlurGlassInto(sharp, result, blur);
                    var area = new Rectangle(Point.Empty, result.Size);
                    int tone = ControlCenter.GlassTone(result, area);
                    int light = ControlCenter.GlassVeil(tone, ControlCenter.ClampGlassIntensity(intensity));
                    int alpha = 249 - light / 2;
                    using (var g = Graphics.FromImage(result))
                    using (var detail = new ImageAttributes())
                    using (var veil = new LinearGradientBrush(area, Color.FromArgb(alpha, BackColor),
                        Color.FromArgb(Math.Min(255, alpha + 4), BackColor), LinearGradientMode.Vertical))
                    using (var rim = new Pen(Color.FromArgb(tone == 0 ? 56 : 35, Color.White)))
                    {
                        detail.SetColorMatrix(new ColorMatrix { Matrix33 = .12f });
                        g.DrawImage(sharp, area, 0, 0, area.Width, area.Height, GraphicsUnit.Pixel, detail);
                        g.FillRectangle(veil, area);
                        g.DrawLine(rim, 0, 0, area.Width - 1, 0);
                    }
                }
                glass = result; result = null;
            }
            catch (ExternalException) { }
            catch (ArgumentException) { }
            catch (OutOfMemoryException) { }
            finally { if (result != null) result.Dispose(); }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (!HasGlass) { base.OnPaintBackground(e); return; }
            var clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
            if (clip.IsEmpty) return;
            var g = e.Graphics;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.CompositingQuality = CompositingQuality.Default;
            g.DrawImage(glass, clip, clip, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
        }
        Timer ticker;
        Cell hot, pressed, selected, menuSelected;
        Cell settling;
        Point pressAt, pointer;
        float settleX, settleY, speedX, speedY;
        bool reordering;
        readonly float scale;
        internal int MenuTop;
        internal Action LayoutContent, ViewportChanged;
        internal Action<LauncherEntry> Launch;
        internal Action<LauncherEntry, Point> Context;
        internal Action<LauncherEntry, LauncherEntry> Reorder;
        internal Func<string, Bitmap> Icon;

        internal LauncherSurface(bool light, float scale, bool motion)
        {
            this.scale = scale;
            this.motion = motion;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            AccessibleName = "Contenido del lanzador";
            BackColor = Ui.Window(light);
            regular = new Font(UiFont.Reg, 14 * scale, GraphicsUnit.Pixel);
            small = new Font(UiFont.Reg, 11.5f * scale, GraphicsUnit.Pixel);
            strong = new Font(UiFont.Semi, 16 * scale, GraphicsUnit.Pixel);
            ink = new SolidBrush(Ui.Text(light));
            muted = new SolidBrush(light ? Color.FromArgb(75, 79, 90) : Color.FromArgb(188, 194, 204));
            card = new SolidBrush(light ? Color.FromArgb(232, 236, 243) : Color.FromArgb(52, 56, 65));
            hoverColor = light ? Color.FromArgb(218, 225, 236) : Color.FromArgb(68, 75, 87);
            hover = new SolidBrush(hoverColor);
            active = new SolidBrush(light ? Color.FromArgb(210, 225, 247) : Color.FromArgb(59, 76, 103));
            pane = new SolidBrush(light ? Color.FromArgb(247, 249, 253) : Color.FromArgb(48, 52, 61));
            thumb = new SolidBrush(muted.Color);
            tileTint = new SolidBrush(light ? Color.FromArgb(47, 36, 107, 205) : Color.FromArgb(50, 95, 162, 246));
            ring = new Pen(light ? Color.FromArgb(22, 79, 151) : Color.FromArgb(151, 197, 255), Px(2));
            accent = new SolidBrush(ring.Color);
            tileFill = new LinearGradientBrush(new Rectangle(0, 0, Px(64), Px(64)),
                light ? Color.FromArgb(228, 234, 244) : Color.FromArgb(66, 74, 88),
                light ? Color.FromArgb(207, 217, 232) : Color.FromArgb(48, 52, 63), LinearGradientMode.Vertical);
        }

        internal int Px(float value) { return (int)Math.Round(value * scale); }
        internal int Measure(string text) { return TextRenderer.MeasureText(text, regular).Width; }
        internal void OpeningScale(float value)
        {
            if (opening == value) return;
            opening = value;
            Invalidate();
        }
        internal List<Cell> Cells { get { return entries; } }
        internal LauncherEntry Selection { get { return selected == null ? null : selected.Entry; } }
        internal int MenuCount { get { return menu.Count; } }
        internal string MenuText(int i) { return menu[i].Text; }
        internal bool TimerRunning { get { return ticker != null; } }

        internal void RevealRow(int y) { Scroll(y); target = offset; ShowThumb(); }

        internal void Begin()
        {
            entries.Clear();
            selected = hot = pressed = null;
            settling = null;
            hoverAt = 0;
            tileTick = 0;
            if (Capture) Capture = false;
            reordering = false;
        }

        internal void End(Rectangle area, int height, bool reset)
        {
            viewport = area;
            entries.Sort((a, b) =>
            {
                int y = (a.Box.Y + (a.Fixed ? 0 : viewport.Y)).CompareTo(b.Box.Y + (b.Fixed ? 0 : viewport.Y));
                if (a.Fixed != b.Fixed && (a.Fixed ? a.Box.Top : b.Box.Top) >= viewport.Bottom) return a.Fixed ? 1 : -1;
                return y == 0 ? a.Box.X.CompareTo(b.Box.X) : y;
            });
            extent = Math.Max(0, height - viewport.Height);
            offset = reset ? 0 : Math.Min(offset, extent);
            target = offset;
            Invalidate();
            if (ViewportChanged != null) ViewportChanged();
        }

        internal Cell Add(Rectangle box, Style style, string text, bool fixedPart = false, Action run = null,
            LauncherEntry entry = null, bool pin = false, bool activeState = false)
        {
            var cell = new Cell { Box = box, Style = style, Text = text, Fixed = fixedPart, Run = run, Entry = entry,
                Pin = pin, Active = activeState };
            entries.Add(cell);
            return cell;
        }

        Rectangle Position(Cell cell)
        {
            var box = cell.Box;
            if (!cell.Fixed) box.Offset(viewport.X, viewport.Y - offset);
            return box;
        }

        internal bool IsVisible(Cell cell)
        {
            return cell.Fixed || viewport.IntersectsWith(Position(cell));
        }

        internal void SelectEntry(LauncherEntry entry, bool first)
        {
            foreach (var cell in entries)
                if (cell.Entry != null && ((entry == null && first) || cell.Entry == entry)) { Select(cell); return; }
            if (entry != null && first) SelectEntry(null, true);
        }

        void PaintCell(Graphics g, Cell cell, Rectangle box, bool keyboard, bool inMenu)
        {
            var style = cell.Style;
            if (cell == pressed)
            {
                int x = (int)(box.Width * .015), y = (int)(box.Height * .015);
                box.Inflate(-x, -y);
            }
            int radius = style == Style.Pill || style == Style.Chip ? 16 : 9;
            if (cell.Active)
                Round(g, active, box, radius);
            else if (style == Style.Row || style == Style.Pill || style == Style.Note || style == Style.Chip)
                Round(g, card, box, radius);
            if (cell == hot || cell == pressed || (inMenu && keyboard))
                Round(g, cell == hot ? hover : active, box, radius);
            if (keyboard)
            {
                var outline = Rectangle.Inflate(box, -Px(2), -Px(2));
                Ui.RoundPath(shape, outline, Px(8));
                g.DrawPath(ring, shape);
            }
            if (cell.Entry == null)
            {
                bool header = style == Style.Heading || style == Style.Group;
                if (!header && style != Style.Index) box.Inflate(-Px(8), 0);
                if (style == Style.Profile)
                {
                    int side = Px(30);
                    var avatar = new Rectangle(box.Left, box.Top + (box.Height - side) / 2, side, side);
                    g.FillEllipse(active, avatar);
                    g.DrawString(cell.Initials, small, ink, avatar, centered);
                    box.Width = Math.Max(0, box.Width - side - Px(7)); box.X += side + Px(7);
                }
                if (style == Style.Lock || style == Style.Power)
                {
                    int side = Px(17), x = box.Left + Px(2), y = box.Top + (box.Height - side) / 2;
                    shape.Reset();
                    if (style == Style.Lock)
                    {
                        shape.AddRectangle(new Rectangle(x, y + side / 2, side, side / 2));
                        shape.StartFigure();
                        shape.AddArc(x + side / 4, y + 1, side / 2, side * 2 / 3, 180, 180);
                    }
                    else
                    {
                        shape.AddArc(x, y, side, side, -52, 284);
                        shape.StartFigure();
                        shape.AddLine(x + side / 2, y - 1, x + side / 2, y + side / 2);
                    }
                    g.DrawPath(ring, shape);
                    box.Width = Math.Max(0, box.Width - side - Px(8)); box.X += side + Px(8);
                }
                g.DrawString(cell.Text, style == Style.Heading ? strong : style == Style.Index || style == Style.Caption ? small : regular,
                    style == Style.Group || style == Style.Index ? accent : style == Style.Caption ? muted : ink, box,
                    (style == Style.Command && !inMenu) || style == Style.Chip || style == Style.Index ? centered : start);
                return;
            }

            bool tile = style == Style.Tile, result = style == Style.Result;
            float zoom = tile && cell == pressed ? .97f : tile && cell == hot ? tileScale / 100 : 1;
            int edge = Px(tile ? 44 * zoom : 24);
            var imageBox = new Rectangle(tile ? box.Left + (box.Width - edge) / 2 : box.Left + Px(8),
                tile ? box.Top + Px(11) : box.Top + (box.Height - edge) / 2, edge, edge);
            if (tile)
            {
                var tileBox = Rectangle.Inflate(imageBox, Px(9 * zoom), Px(9 * zoom));
                tileFill.ResetTransform();
                tileFill.TranslateTransform(tileBox.X, tileBox.Y);
                Round(g, tileFill, tileBox, 14);
                if (cell == selected || cell == hot) Round(g, tileTint, tileBox, 14);
            }
            var bitmap = Icon == null ? null : Icon(cell.Entry.Path);
            if (bitmap != null) g.DrawImage(bitmap, imageBox);
            else
            {
                var mark = Rectangle.Inflate(imageBox, -Px(5), -Px(5));
                if (mark.Width > 0) g.DrawRectangle(ring, mark);
            }
            if (tile)
            {
                int top = imageBox.Bottom + Px(12);
                var title = new Rectangle(box.Left + Px(3), top, Math.Max(0, box.Width - Px(6)), Math.Max(0, box.Bottom - top));
                g.DrawString(cell.Text, regular, ink, title, wrapped);
            }
            else
            {
                int left = imageBox.Right + Px(9), width = Math.Max(0, box.Right - left - Px(8));
                var title = new Rectangle(left, box.Y, width, result ? box.Height / 2 + Px(2) : box.Height);
                g.DrawString(cell.Text, regular, ink, title, start);
                if (result) g.DrawString(cell.Entry.Path + (cell.Entry.SystemTool ? "  ·  Sistema" : ""), small, muted,
                    new Rectangle(left, title.Bottom - Px(2), width, box.Bottom - title.Bottom), start);
            }
        }

        void Round(Graphics g, Brush brush, Rectangle box, int radius)
        {
            if (box.Width <= 0 || box.Height <= 0) return;
            Ui.RoundPath(shape, box, Math.Min(Px(radius), Math.Min(box.Width, box.Height) / 2f));
            g.FillPath(brush, shape);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (opening != 1)
            {
                g.TranslateTransform(Width * (1 - opening) / 2, Height * (1 - opening) / 2);
                g.ScaleTransform(opening, opening);
            }
            var clip = Rectangle.Intersect(e.ClipRectangle, viewport);
            g.SetClip(clip);
            foreach (var cell in entries)
            {
                if (cell.Fixed) continue;
                var box = Position(cell);
                if (cell != settling && (!reordering || cell != pressed) && clip.IntersectsWith(box))
                    PaintCell(g, cell, box, cell == selected, false);
            }
            var moving = reordering ? pressed : settling;
            if (moving != null)
            {
                var box = Position(moving);
                if (reordering) box.Offset(pointer.X - pressAt.X, pointer.Y - pressAt.Y);
                else box.Offset((int)settleX, (int)settleY);
                if (clip.IntersectsWith(box)) PaintCell(g, moving, box, false, false);
            }
            if (extent > 0 && thumbUntil != 0)
            {
                int h = Math.Max(Px(22), (int)((long)viewport.Height * viewport.Height / (extent + viewport.Height)));
                int y = viewport.Top + (int)((long)(viewport.Height - h) * offset / extent);
                Round(g, thumb, new Rectangle(viewport.Right - Px(6), y, Px(6), h), 3);
            }
            g.SetClip(e.ClipRectangle);
            foreach (var cell in entries)
                if (cell.Fixed && cell.Box.IntersectsWith(e.ClipRectangle))
                    PaintCell(g, cell, cell.Box, cell == selected, false);
            if (menu.Count != 0 && menuBox.IntersectsWith(e.ClipRectangle))
            {
                var reveal = menuBox;
                reveal.Height = menuVisibleHeight;
                g.SetClip(Rectangle.Intersect(e.ClipRectangle, reveal));
                Round(g, pane, menuBox, 12);
                foreach (var cell in menu)
                    if (cell.Box.IntersectsWith(reveal)) PaintCell(g, cell, cell.Box, cell == menuSelected, true);
            }
            if (opening != 1) g.ResetTransform();
        }

        internal void ShowMenu(Point anchor, params Cell[] items)
        {
            DismissMenu();
            int width = Math.Min(Width, Px(280)), row = Px(32), pad = Px(6);
            int height = items.Length * row + 2 * pad;
            if (Width < 2 * pad || Height - MenuTop < height) return;
            int x = Math.Max(0, Math.Min(Width - width, anchor.X));
            int y = Math.Max(MenuTop, Math.Min(Height - height, anchor.Y));
            menuBox = new Rectangle(x, y, width, height);
            foreach (var item in items)
            {
                item.Box = new Rectangle(x + pad, y + pad, width - 2 * pad, row);
                item.Fixed = true;
                menu.Add(item);
                y += row;
            }
            menuSelected = null;
            menuAt = motion ? Stopwatch.GetTimestamp() : 0;
            menuVisibleHeight = motion ? 0 : menuBox.Height;
            if (menuAt != 0) WakeTimer();
            Focus();
            Invalidate(menuBox);
        }

        internal static Cell Command(string title, Action action)
        {
            return new Cell { Text = title, Run = action, Style = Style.Command };
        }

        internal bool DismissMenu()
        {
            if (menu.Count == 0) return false;
            menu.Clear();
            menuAt = 0;
            menuSelected = hot = pressed = null;
            Invalidate(menuBox);
            return true;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (LayoutContent != null) { DismissMenu(); LayoutContent(); }
        }

        Cell Hit(Point point)
        {
            if (menu.Count != 0)
            {
                if (point.Y >= menuBox.Top + menuVisibleHeight) return null;
                foreach (var item in menu) if (item.Box.Contains(point)) return item;
                return null;
            }
            foreach (var cell in entries)
                if (cell.Selectable && (cell.Fixed || viewport.Contains(point)) && Position(cell).Contains(point)) return cell;
            return null;
        }

        void Repaint(Cell cell)
        {
            if (cell == null) return;
            var clip = cell.Fixed ? cell.Box : Rectangle.Intersect(viewport, Position(cell));
            if (!clip.IsEmpty) Invalidate(clip);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            pointer = e.Location;
            var hit = Hit(e.Location);
            if (hit != hot)
            {
                Repaint(hot); hot = hit;
                hoverAt = hit != null && motion ? Stopwatch.GetTimestamp() : 0;
                tileTick = hoverAt != 0 && hit.Style == Style.Tile ? hoverAt : 0;
                tileScale = 100; tileVelocity = 0;
                hover.Color = Color.FromArgb(hoverAt == 0 ? 255 : 32, hoverColor);
                Repaint(hot);
                if (hoverAt != 0) WakeTimer();
            }
            if (extent > 0 && viewport.Contains(e.Location)) ShowThumb();
            if (pressed != null && pressed.Pin && (Math.Abs(e.X - pressAt.X) >= Px(5) ||
                Math.Abs(e.Y - pressAt.Y) >= Px(5))) reordering = true;
            if (reordering) Invalidate(viewport);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Repaint(hot); hot = null;
            hoverAt = 0;
            tileTick = 0;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var hit = Hit(e.Location);
            if (hit == null) { DismissMenu(); return; }
            Focus();
            if (e.Button == MouseButtons.Right && hit.Entry != null && Context != null)
            {
                Select(hit);
                Context(hit.Entry, e.Location);
            }
            else if (e.Button == MouseButtons.Left)
            {
                pressed = hit;
                pressAt = e.Location;
                Capture = true;
                Repaint(hit);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            var hit = Hit(e.Location);
            var from = pressed;
            bool drag = reordering;
            var release = from == null ? Rectangle.Empty : Position(from);
            if (drag) release.Offset(e.X - pressAt.X, e.Y - pressAt.Y);
            ResetPress();
            Capture = false;
            if (from == null) return;
            if (!drag)
            {
                if (from == hit) Activate(hit);
                return;
            }
            if (hit != null && hit.Pin && hit != from && Reorder != null) Reorder(from.Entry, hit.Entry);
            if (motion)
            {
                foreach (var cell in entries)
                    if (cell.Pin && cell.Entry == from.Entry) { settling = cell; break; }
                if (settling != null)
                {
                    var end = Position(settling);
                    settleX = release.X - end.X; settleY = release.Y - end.Y;
                    speedX = speedY = 0;
                    WakeTimer();
                }
            }
            Invalidate(viewport);
        }

        void ResetPress()
        {
            Repaint(pressed);
            pressed = null;
            if (reordering) Invalidate(viewport);
            reordering = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) ResetPress();
        }

        void Select(Cell cell)
        {
            if (cell == selected) return;
            Repaint(selected);
            selected = cell;
            if (cell != null && !cell.Fixed)
            {
                if (cell.Box.Top < offset) { Scroll(cell.Box.Top); target = offset; }
                else if (cell.Box.Bottom > offset + viewport.Height) { Scroll(cell.Box.Bottom - viewport.Height); target = offset; }
            }
            Repaint(cell);
        }

        void Activate(Cell cell)
        {
            if (menu.Count != 0) DismissMenu();
            else Select(cell);
            if (cell.Run != null) cell.Run();
            else if (cell.Entry != null && Launch != null) Launch(cell.Entry);
        }

        internal bool Navigate(Keys keys, bool fromSearch)
        {
            if (menu.Count != 0)
            {
                if (keys == Keys.Escape) return DismissMenu();
                int index = menu.IndexOf(menuSelected);
                if (keys == Keys.Up || keys == Keys.Down || keys == Keys.Tab || keys == (Keys.Shift | Keys.Tab))
                {
                    int step = keys == Keys.Up || keys == (Keys.Shift | Keys.Tab) ? -1 : 1;
                    menuSelected = menu[index < 0 && step < 0 ? menu.Count - 1 : (index + step + menu.Count) % menu.Count];
                    Invalidate(menuBox);
                    return true;
                }
                if (keys == Keys.Enter || keys == Keys.Space)
                {
                    if (menuSelected != null) Activate(menuSelected);
                    return true;
                }
                return false;
            }
            if (keys == Keys.Enter || (keys == Keys.Space && !fromSearch))
            {
                if (selected == null || (fromSearch && selected.Entry == null)) SelectEntry(null, true);
                if (selected != null && (!fromSearch || selected.Entry != null)) Activate(selected);
                return true;
            }
            if (keys == Keys.Apps || keys == (Keys.Shift | Keys.F10))
            {
                if (selected != null && selected.Entry != null && Context != null)
                {
                    var box = Position(selected);
                    Context(selected.Entry, new Point(box.Left, box.Bottom));
                }
                return true;
            }
            if (!fromSearch && (keys == (Keys.Control | Keys.Left) || keys == (Keys.Control | Keys.Right)) &&
                selected != null && selected.Pin && Reorder != null)
            {
                int neighbor = entries.IndexOf(selected) + (keys == (Keys.Control | Keys.Left) ? -1 : 1);
                if (neighbor >= 0 && neighbor < entries.Count && entries[neighbor].Pin)
                {
                    var entry = selected.Entry;
                    Reorder(entry, entries[neighbor].Entry);
                    SelectEntry(entry, false);
                }
                return true;
            }
            bool back = keys == Keys.Up || keys == Keys.Left || keys == (Keys.Shift | Keys.Tab);
            if (!back && keys != Keys.Down && keys != Keys.Right && keys != Keys.Tab) return false;
            int at = entries.IndexOf(selected), delta = back ? -1 : 1;
            if (at < 0 && back) at = entries.Count;
            for (int i = at + delta; i >= 0 && i < entries.Count; i += delta)
                if (entries[i].Selectable && (!fromSearch || entries[i].Entry != null)) { Select(entries[i]); return true; }
            return keys != Keys.Tab && keys != (Keys.Shift | Keys.Tab);
        }

        internal void EnterSurface(bool backwards)
        {
            Focus();
            if (selected == null && !backwards) Navigate(Keys.Tab, false);
            else if (backwards) { Select(null); Navigate(Keys.Shift | Keys.Tab, false); }
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new SurfaceAccess(this); }

        sealed class SurfaceAccess : ControlAccessibleObject
        {
            readonly LauncherSurface surface;
            internal SurfaceAccess(LauncherSurface surface) : base(surface) { this.surface = surface; }
            List<Cell> Items { get { return surface.menu.Count == 0 ? surface.entries : surface.menu; } }
            int NativeCount { get { return surface.menu.Count == 0 ? surface.Controls.Count : 0; } }
            public override int GetChildCount() { return NativeCount + Items.Count; }
            public override AccessibleObject GetChild(int index)
            {
                if (index < 0 || index >= GetChildCount()) return null;
                if (index < NativeCount) return surface.Controls[index].AccessibilityObject;
                return new CellAccess(surface, this, Items[index - NativeCount]);
            }
            public override AccessibleObject GetFocused()
            {
                var item = surface.menu.Count == 0 ? surface.selected : surface.menuSelected;
                return surface.Focused && item != null ? new CellAccess(surface, this, item) : base.GetFocused();
            }
            public override AccessibleObject HitTest(int x, int y)
            {
                var hit = surface.Hit(surface.PointToClient(new Point(x, y)));
                return hit == null ? base.HitTest(x, y) : new CellAccess(surface, this, hit);
            }
        }

        sealed class CellAccess : AccessibleObject
        {
            readonly LauncherSurface surface;
            readonly AccessibleObject parent;
            readonly Cell cell;
            internal CellAccess(LauncherSurface surface, AccessibleObject parent, Cell cell)
            { this.surface = surface; this.parent = parent; this.cell = cell; }
            public override AccessibleObject Parent { get { return parent; } }
            public override string Name
            {
                get { return cell.Text == "…" ? "Opciones del lanzador" : cell.Text; }
                set { }
            }
            public override AccessibleRole Role { get { return cell.Selectable ? AccessibleRole.PushButton : AccessibleRole.StaticText; } }
            public override Rectangle Bounds
            {
                get
                {
                    var box = surface.Position(cell);
                    return surface.RectangleToScreen(cell.Fixed ? box : Rectangle.Intersect(surface.viewport, box));
                }
            }
            public override AccessibleStates State
            {
                get
                {
                    var state = cell.Selectable ? AccessibleStates.Focusable : AccessibleStates.ReadOnly;
                    if (!surface.IsVisible(cell)) state |= AccessibleStates.Offscreen;
                    if (cell == surface.selected || cell == surface.menuSelected)
                        state |= AccessibleStates.Selected | (surface.Focused ? AccessibleStates.Focused : 0);
                    return state;
                }
            }
            public override string DefaultAction { get { return cell.Selectable ? "Activar" : null; } }
            public override void DoDefaultAction()
            {
                if (!cell.Selectable || surface.IsDisposed || !surface.IsHandleCreated) return;
                surface.BeginInvoke(new Action(() =>
                {
                    if (surface.menu.Count != 0 ? surface.menu.Contains(cell) : surface.entries.Contains(cell)) surface.Activate(cell);
                }));
            }
        }

        void Scroll(int value)
        {
            int next = Math.Max(0, Math.Min(extent, value));
            if (next == offset) return;
            offset = next;
            Invalidate(viewport);
            if (ViewportChanged != null) ViewportChanged();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (menu.Count != 0 || extent == 0) return;
            target = Math.Max(0, Math.Min(extent, (ticker == null ? offset : target) - e.Delta * Px(72) / 120));
            if (!motion) Scroll(target);
            ShowThumb();
        }

        void ShowThumb()
        {
            long now = Stopwatch.GetTimestamp();
            if (thumbUntil == 0) Invalidate(new Rectangle(viewport.Right - Px(6), viewport.Top, Px(6), viewport.Height));
            thumbUntil = now + Stopwatch.Frequency * 7 / 10;
            thumb.Color = muted.Color;
            WakeTimer();
        }

        void WakeTimer()
        {
            if (ticker != null) return;
            ticker = new Timer { Interval = 16 };
            ticker.Tick += Tick;
            ticker.Start();
        }

        void Tick(object sender, EventArgs e)
        {
            if (offset != target)
            {
                int step = target - offset;
                Scroll(offset + Math.Sign(step) * Math.Max(1, Math.Abs(step) / 3));
            }
            long now = Stopwatch.GetTimestamp();
            if (menuAt != 0)
            {
                float progress = Math.Min(1, (now - menuAt) / (.095f * Stopwatch.Frequency));
                menuVisibleHeight = (int)(menuBox.Height * AnimationShape.EaseOut(progress));
                if (progress >= 1) { menuVisibleHeight = menuBox.Height; menuAt = 0; }
                Invalidate(menuBox);
            }
            if (hoverAt != 0)
            {
                int mix = Math.Min(255, 32 + (int)((now - hoverAt) * 1859 / Stopwatch.Frequency));
                hover.Color = Color.FromArgb(mix, hoverColor);
                Repaint(hot);
                if (mix == 255) hoverAt = 0;
            }
            if (tileTick != 0)
            {
                float dt = Math.Min(.02f, (float)(now - tileTick) / Stopwatch.Frequency);
                bool done = Island.Spring(ref tileScale, ref tileVelocity, 104, dt);
                tileScale = Math.Min(104, tileScale);
                tileTick = done ? 0 : now;
                Repaint(hot);
            }
            if (settling != null)
            {
                speedX = (speedX - settleX * .22f) * .67f;
                speedY = (speedY - settleY * .22f) * .67f;
                settleX += speedX; settleY += speedY;
                if (Math.Abs(settleX) + Math.Abs(settleY) + Math.Abs(speedX) + Math.Abs(speedY) < 1)
                    settling = null;
                Invalidate(viewport);
            }
            long remaining = thumbUntil - now;
            if (remaining > 0 && remaining < Stopwatch.Frequency / 5)
            {
                thumb.Color = Color.FromArgb(Math.Min(255, (int)(remaining * 1275 / Stopwatch.Frequency)), muted.Color);
                Invalidate(new Rectangle(viewport.Right - Px(6), viewport.Top, Px(6), viewport.Height));
            }
            if (remaining <= 0 && thumbUntil != 0)
            {
                thumbUntil = 0;
                thumb.Color = muted.Color;
                Invalidate(new Rectangle(viewport.Right - Px(6), viewport.Top, Px(6), viewport.Height));
            }
            if (offset != target || remaining > 0 || hoverAt != 0 || tileTick != 0 || settling != null || menuAt != 0) return;
            ticker.Dispose();
            ticker = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposing) { base.Dispose(false); return; }
            if (ticker != null) { ticker.Dispose(); ticker = null; }
            if (glass != null) { glass.Dispose(); glass = null; }
            entries.Clear(); menu.Clear();
            hot = pressed = selected = menuSelected = settling = null;
            start.Dispose(); centered.Dispose(); wrapped.Dispose();
            regular.Dispose(); small.Dispose(); strong.Dispose();
            ink.Dispose(); muted.Dispose(); accent.Dispose(); card.Dispose(); hover.Dispose(); active.Dispose(); pane.Dispose(); thumb.Dispose();
            tileTint.Dispose();
            ring.Dispose(); shape.Dispose(); tileFill.Dispose();
            base.Dispose(true);
        }
    }
}
