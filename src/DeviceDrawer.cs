using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    enum DeviceGlyph { Speaker, Headset, Wifi, Keyboard, Mouse, Device, Gamepad }

    sealed class DeviceRow
    {
        internal string Name, Detail;
        internal bool Active;
        internal DeviceGlyph Glyph;
        internal Action Activate;
    }

    sealed class DeviceDrawer : Control
    {
        readonly float scale;
        readonly string title, prefs;
        readonly Action openPreferences, close;
        readonly Font body, secondary;
        readonly SolidBrush background, ink, dim, hover, button, thumb;
        readonly Pen accent, focus, glyphPen, halo, ringSel;
        readonly GraphicsPath card = new GraphicsPath(), pill = new GraphicsPath();
        readonly ControlCenter glass;
        readonly bool light;
        readonly GraphicsPath rowPath;
        readonly GraphicsPath[] glyphs = new GraphicsPath[7];
        readonly List<DeviceRow> entries = new List<DeviceRow>();
        IList<PeripheralEntry> peripherals;
        int ringShape, ringColor;
        bool ringPercent;
        internal Func<string, string> RingName;
        internal Action<string, string, Point> RingMenu;
        Rectangle list, footer, headerButton;
        string notice = "Consultando Windows…";
        int offset, selected = -1, hot = -2;
        int pressed = -2, busy = -1;
        bool dragging;
        int dragStart, dragOffset;

        internal DeviceDrawer(float scale, bool light, string title, string prefs, Action openPreferences, Action close,
            ControlCenter capsules = null)
        {
            this.scale = scale; this.title = title; this.prefs = prefs; this.openPreferences = openPreferences; this.close = close;
            bool high = SystemInformation.HighContrast;
            glass = high ? null : capsules;
            this.light = light;
            if (glass != null) rowPath = new GraphicsPath();
            background = new SolidBrush(high ? SystemColors.Window : light ? Color.FromArgb(250,250,253) : Color.FromArgb(49,49,55));
            ink = new SolidBrush(high ? SystemColors.WindowText : light ? Color.FromArgb(25,25,29) : Color.FromArgb(246,246,248));
            dim = new SolidBrush(high ? SystemColors.WindowText : glass != null ?
                (light ? Color.FromArgb(92, 92, 100) : Color.FromArgb(178, 178, 186)) :
                light ? Color.FromArgb(85,85,94) : Color.FromArgb(180,180,187));
            hover = new SolidBrush(high ? SystemColors.Control : light ? Color.FromArgb(19,0,0,0) : Color.FromArgb(26,255,255,255));
            button = new SolidBrush(high ? SystemColors.Control : light ? Color.FromArgb(230,230,236) : Color.FromArgb(66,66,73));
            thumb = new SolidBrush(dim.Color);
            accent = new Pen(high ? SystemColors.Highlight : Ui.Accent, Px(2));
            focus = new Pen(ink.Color, Px(1));
            glyphPen = new Pen(ink.Color, Px(1));
            halo = new Pen(Color.FromArgb(60, ink.Color), Px(2));
            ringSel = new Pen(ink.Color, Px(1));
            body = new Font(UiFont.Semi, 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            secondary = new Font(UiFont.Reg, 11 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            AccessibleName = title;
            AccessibleRole = AccessibleRole.List;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true);
            for (int i = 0; i < (int)DeviceGlyph.Gamepad; i++) glyphs[i] = MakeGlyph((DeviceGlyph)i);
        }

        internal static string DisplayName(string name)
        {
            if (string.IsNullOrEmpty(name) || name[name.Length - 1] != ')') return name;
            int depth = 0;
            for (int i = name.Length - 1; i > 0; i--)
            {
                if (name[i] == ')') depth++;
                else if (name[i] == '(' && --depth == 0)
                {
                    if (name[i - 1] != ' ') break;
                    string tail = name.Substring(i + 1, name.Length - i - 2).ToLowerInvariant();
                    if (tail.Contains("realtek") || tail.Contains("intel(") || tail.Contains("nvidia") ||
                        tail.Contains("usb audio") || tail.Contains("high definition audio") || tail.Contains("audio device") ||
                        tail.Contains("virtual audio") || tail.Contains("virtual cable") || tail.Contains("audio codec"))
                        return name.Substring(0, i).TrimEnd();
                    break;
                }
            }
            return name;
        }

        internal void SetRows(IEnumerable<DeviceRow> values, string empty)
        {
            peripherals = null;
            entries.Clear();
            if (values != null) entries.AddRange(values);
            if (glyphs[(int)DeviceGlyph.Gamepad] == null)
                foreach (var row in entries)
                    if (row.Glyph == DeviceGlyph.Gamepad)
                    {
                        glyphs[(int)DeviceGlyph.Gamepad] = MakeGlyph(DeviceGlyph.Gamepad);
                        break;
                    }
            notice = empty; offset = 0; busy = -1;
            selected = entries.Count == 0 ? -1 : 0;
            Invalidate();
            if (ContentChanged != null) ContentChanged();
        }

        // Los perifericos comparten los anillos de BH1 en vez de las filas de texto.
        internal void SetPeripherals(IList<PeripheralEntry> values, int shape, int color, bool percent)
        {
            entries.Clear();
            ringShape = shape; ringColor = color; ringPercent = percent;
            peripherals = values == null || values.Count == 0 ? null : values;
            notice = "No hay periféricos.";
            offset = 0; busy = -1; hot = -2;
            selected = peripherals == null ? -1 : 0;
            Invalidate();
            if (ContentChanged != null) ContentChanged();
        }

        internal void Report(DeviceRow row, bool working, string detail)
        {
            busy = working ? entries.IndexOf(row) : -1;
            row.Detail = detail;
            Invalidate();
        }

        int Px(float n) { return Math.Max(1, (int)Math.Round(n * scale)); }
        int RowHeight { get { return Px(40); } }
        int GridCellHeight { get { return Px(78); } }
        int GridColumns
        {
            get
            {
                int width = list.Width > 0 ? list.Width : Width > Px(20) ? Width - Px(12) : Px(280);
                return Math.Max(1, Math.Min(4, width / Math.Max(1, Px(70))));
            }
        }
        int GridRows { get { return peripherals == null ? 1 : Math.Max(1, (peripherals.Count + GridColumns - 1) / GridColumns); } }
        internal int ContentHeight
        {
            get
            {
                if (peripherals != null) return Px(32) + GridRows * GridCellHeight + Px(33);
                return Px(32) + Math.Max(1, entries.Count) * RowHeight + Px(33);
            }
        }
        internal event Action ContentChanged;
        int Limit
        {
            get
            {
                int total = peripherals != null ? GridRows * GridCellHeight : entries.Count * RowHeight;
                return Math.Max(0, total - list.Height);
            }
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (card == null || Width < 2 || Height < 2) return;
            Round(card, new Rectangle(0,0,Width-1,Height-1), Px(glass == null ? 11 : 16));
            headerButton = new Rectangle(Width-Px(29),Px(3),Px(24),Px(22));
            footer = new Rectangle(Px(8), Height-Px(33), Width-Px(16), Px(28));
            if (footer.Width > 0) Round(pill, footer, Px(14));
            list = new Rectangle(Px(6), Px(28), Math.Max(1,Width-Px(12)), Math.Max(1,footer.Top-Px(32)));
            offset = Math.Min(offset, Limit);
        }

        static void Round(GraphicsPath path, Rectangle r, int radius)
        {
            path.Reset();
            int d = Math.Min(radius * 2, Math.Min(r.Width,r.Height));
            path.AddArc(r.Left,r.Top,d,d,180,90); path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); path.AddArc(r.Left,r.Bottom-d,d,d,90,90); path.CloseFigure();
        }

        GraphicsPath MakeGlyph(DeviceGlyph glyph)
        {
            var source = DeviceGlyphShapes.Get(glyph);
            var points = source.PathPoints;
            for (int i=0;i<points.Length;i++) points[i] = new PointF(points[i].X * scale, points[i].Y * scale);
            return new GraphicsPath(points, source.PathTypes);
        }

        void TextAt(Graphics g, string text, Font font, Rectangle r, Color color, bool centered = false)
        {
            TextRenderer.DrawText(g, text, font, r, color, TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | (centered ? TextFormatFlags.HorizontalCenter : 0) |
                (glass == null ? 0 : TextFormatFlags.PreserveGraphicsClipping));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintDrawer(e.Graphics, e.ClipRectangle);
        }

        internal void PaintDrawer(Graphics g) { PaintDrawer(g, ClientRectangle); }

        void PaintDrawer(Graphics g, Rectangle clip)
        {
            if (glass != null && (Width < 2 || Height < 2)) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (glass == null) g.FillPath(background,card);
            else glass.DrawDeviceGlass(g, this, card, clip);
            TextAt(g,title,glass == null ? secondary : body,new Rectangle(Px(11),0,Width-Px(43),Px(27)),
                glass == null ? dim.Color : ink.Color);
            if (glass != null) glass.DrawGlassIconDisc(g, headerButton, false, pressed == -3, hot == -3, light);
            else if (hot == -3) g.FillEllipse(hover,headerButton);
            int cx = headerButton.X + headerButton.Width/2, cy = headerButton.Y + headerButton.Height/2;
            g.DrawLine(focus,cx-Px(4),cy+Px(2),cx,cy-Px(2)); g.DrawLine(focus,cx,cy-Px(2),cx+Px(4),cy+Px(2));
            if (peripherals != null) DrawPeripheralGrid(g, clip);
            else if (entries.Count == 0) TextAt(g,notice,secondary,list,dim.Color,true);
            else
            {
                var saved = glass == null ? null : g.Save();
                if (glass == null) g.SetClip(list);
                else g.SetClip(list, CombineMode.Intersect);
                int first = offset / RowHeight;
                for (int i=first;i<entries.Count;i++)
                {
                    int y = list.Y + i*RowHeight - offset;
                    if (y >= list.Bottom) break;
                    var row = entries[i];
                    var box = new Rectangle(list.X+1,y,list.Width-Px(8),RowHeight);
                    if (glass == null)
                    {
                        if (hot == i || pressed == i) g.FillRectangle(pressed == i ? button : hover,box);
                        if (Focused && selected == i) g.DrawRectangle(focus,Rectangle.Inflate(box,-2,-2));
                    }
                    else
                    {
                        if (!box.IntersectsWith(clip) || box.Width < Px(12)) continue;
                        var chip = Rectangle.Inflate(box, pressed == i ? -Px(2) : -Px(1), pressed == i ? -Px(3) : -Px(2));
                        Round(rowPath, chip, Px(12));
                        glass.DrawDeviceChip(g, rowPath, chip, row.Active, hot == i);
                        if (Focused && selected == i) g.DrawPath(focus, rowPath);
                    }
                    int ox = box.X+Px(7), oy = y+Px(10);
                    if (glass != null)
                    {
                        glass.DrawGlassIconDisc(g, new RectangleF(ox - Px(4), oy - Px(4), Px(26), Px(26)),
                            row.Active, pressed == i, hot == i, light);
                    }
                    g.TranslateTransform(ox,oy);
                    g.DrawPath(glass != null && row.Active && pressed != i ? Pens.White : glyphPen,glyphs[(int)row.Glyph]);
                    g.TranslateTransform(-ox,-oy);
                    int textX = box.X+Px(glass == null ? 33 : 34), width = Math.Max(1,box.Right-Px(26)-textX);
                    TextAt(g,row.Name,body,new Rectangle(textX,y+Px(2),width,Px(20)),ink.Color);
                    TextAt(g,row.Detail,secondary,new Rectangle(textX,y+Px(21),width,Px(16)),dim.Color);
                    if(row.Active && busy != i)
                    {
                        int x = box.Right-Px(12), mid = y+RowHeight/2;
                        var mark = glass == null ? accent : glyphPen;
                        g.DrawLine(mark,x-Px(5),mid,x-Px(2),mid+Px(3));
                        g.DrawLine(mark,x-Px(2),mid+Px(3),x+Px(5),mid-Px(4));
                    }
                    else if (busy == i)
                        g.FillEllipse(thumb,box.Right-Px(15),y+Px(17),Px(5),Px(5));
                }
                if (saved == null) g.ResetClip(); else g.Restore(saved);
                var grip = Grip();
                if (!grip.IsEmpty) g.FillRectangle(thumb,grip);
            }
            if (glass == null) g.FillPath(hot == -1 || pressed == -1 ? hover : button,pill);
            else if (footer.Width > 0) glass.DrawDeviceChip(g, pill, footer, false, hot == -1 || pressed == -1);
            if (Focused && selected == -1) g.DrawPath(focus,pill);
            TextAt(g,prefs,body,footer,ink.Color,true);
        }

        void DrawPeripheralGrid(Graphics g, Rectangle clip)
        {
            var now = DateTime.Now;
            int columns = GridColumns, cellW = Math.Max(1, list.Width / columns), cellH = GridCellHeight;
            var saved = glass == null ? null : g.Save();
            g.SetClip(list);
            int first = offset / cellH;
            for (int i = first; i < peripherals.Count; i++)
            {
                int row = i / columns, col = i % columns;
                int y = list.Y + row * cellH - offset;
                if (y >= list.Bottom) break;
                if (y + cellH <= list.Top) continue;
                var cell = new Rectangle(list.X + col * cellW, y, cellW, cellH);
                if (glass != null && !cell.IntersectsWith(clip)) continue;
                int ring = Math.Min(cellW, cellH - Px(18)) - Px(8);
                if (ring < Px(18)) ring = Px(18);
                var r = new RectangleF(cell.X + (cellW - ring) / 2f, y + Px(5), ring, ring);
                var entry = peripherals[i];
                bool stale = entry.Stale(now);
                PeripheralRing.Paint(g, r, entry, now, light, ringShape, ringColor, stale);
                if (hot == i)
                {
                    g.DrawEllipse(halo, r);
                }
                if (Focused && selected == i)
                {
                    g.DrawEllipse(ringSel, RectangleF.Inflate(r, Px(1), Px(1)));
                }
                if (ringPercent)
                {
                    int? pct = entry.DisplayPercent(now);
                    TextAt(g, pct.HasValue ? pct.Value + "%" : "\u2014", secondary,
                        new Rectangle(cell.X, y + Px(5) + ring + Px(1), cellW, Px(15)),
                        stale ? dim.Color : ink.Color, true);
                }
            }
            if (saved == null) g.ResetClip(); else g.Restore(saved);
            var grip = Grip();
            if (!grip.IsEmpty) g.FillRectangle(thumb,grip);
        }

        Rectangle Grip()
        {
            if (Limit == 0) return Rectangle.Empty;
            int total = peripherals != null ? GridRows * GridCellHeight : entries.Count * RowHeight;
            int grip = Math.Min(list.Height,Math.Max(Px(16),list.Height*list.Height/total));
            return new Rectangle(list.Right-Px(3),list.Top+(list.Height-grip)*offset/Limit,Px(3),grip);
        }

        int Hit(Point p)
        {
            if (headerButton.Contains(p)) return -3;
            if (footer.Contains(p)) return -1;
            if (!list.Contains(p)) return -2;
            if (peripherals != null)
            {
                int columns = GridColumns, cellW = Math.Max(1, list.Width / columns);
                int col = (p.X - list.X) / cellW;
                int row = (p.Y - list.Y + offset) / GridCellHeight;
                int i = row * columns + col;
                return i >= 0 && i < peripherals.Count ? i : -2;
            }
            int rowIndex = (p.Y-list.Y+offset)/RowHeight;
            return rowIndex < entries.Count ? rowIndex : -2;
        }
        void Scroll(int n) { offset=Math.Min(Limit,Math.Max(0,n)); Invalidate(); }
        void ActivateRow(int i)
        {
            if(i == -3) close();
            if(i == -1) openPreferences();
            if(peripherals == null && i >= 0 && i < entries.Count && busy < 0 && entries[i].Activate != null) entries[i].Activate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) { Scroll(dragOffset + (e.Y-dragStart)*Limit/Math.Max(1,list.Height-Grip().Height)); return; }
            SetHot(Hit(e.Location));
            Cursor=hot==-2 || hot>=0 && (peripherals != null || entries[hot].Activate==null) ? Cursors.Default : Cursors.Hand;
        }
        protected override void OnMouseLeave(EventArgs e) { SetHot(-2); base.OnMouseLeave(e); }

        void SetHot(int next)
        {
            if (next == hot) return;
            int previous = hot;
            hot = next;
            InvalidateHot(previous);
            InvalidateHot(next);
        }

        void InvalidateHot(int index)
        {
            if (index == -3) Invalidate(headerButton);
            else if (index == -1) Invalidate(footer);
            else if (index >= 0 && peripherals != null && index < peripherals.Count)
            {
                int columns = GridColumns, cellW = Math.Max(1, list.Width / columns);
                int row = index / columns, col = index % columns;
                var cell = Rectangle.Intersect(list, new Rectangle(list.X + col * cellW,
                    list.Y + row * GridCellHeight - offset, cellW, GridCellHeight));
                if (cell.Width > 0 && cell.Height > 0) Invalidate(cell);
            }
            else if (index >= 0)
            {
                var row = Rectangle.Intersect(list, new Rectangle(list.X + 1, list.Y + index * RowHeight - offset, list.Width - Px(8), RowHeight));
                if (row.Width > 0 && row.Height > 0) Invalidate(row);
            }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var h=e as HandledMouseEventArgs;
            if(h!=null) h.Handled=true;
            Scroll(offset-e.Delta*(peripherals != null ? GridCellHeight : RowHeight)/120);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            Focus();
            var grip=Grip();
            if(!grip.IsEmpty && Rectangle.Inflate(grip,Px(4),0).Contains(e.Location))
            { dragging=true; dragStart=e.Y; dragOffset=offset; Capture=true; return; }
            pressed=Hit(e.Location);
            if(pressed>=-1)selected=pressed;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { OpenRowMenu(Hit(e.Location), PointToScreen(e.Location)); return; }
            if(e.Button!=MouseButtons.Left)return;
            if(dragging){dragging=false;Capture=false;return;}
            int previous=pressed;pressed=-2;Invalidate();
            if(previous==Hit(e.Location))ActivateRow(previous);
        }

        void OpenRowMenu(int index, Point at)
        {
            if (peripherals != null)
            {
                if (index < 0 || index >= peripherals.Count || RingMenu == null) return;
                var entry = peripherals[index];
                string name = RingName == null ? null : RingName(entry.Id);
                RingMenu(entry.Id, name ?? entry.Name, at);
                return;
            }
        }
        protected override void OnMouseCaptureChanged(EventArgs e) { if(!Capture)dragging=false; base.OnMouseCaptureChanged(e); }
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData==Keys.Up || keyData==Keys.Down || peripherals != null && (keyData==Keys.Left || keyData==Keys.Right) ||
                base.IsInputKey(keyData);
        }
        int ItemCount { get { return peripherals != null ? peripherals.Count : entries.Count; } }
        void EnsureSelectedVisible()
        {
            if (selected < 0) return;
            int y = peripherals != null ? selected / GridColumns * GridCellHeight : selected * RowHeight;
            int h = peripherals != null ? GridCellHeight : RowHeight;
            if (y < offset) Scroll(y); else if (y+h > offset+list.Height) Scroll(y+h-list.Height);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down || peripherals != null && (e.KeyCode==Keys.Left || e.KeyCode==Keys.Right))
            {
                int step = e.KeyCode==Keys.Left || e.KeyCode==Keys.Right ? 1 : peripherals != null ? GridColumns : 1;
                if(e.KeyCode==Keys.Down || e.KeyCode==Keys.Right)selected=selected+step>=ItemCount?-1:selected+step;
                else selected=selected<0?ItemCount-1:Math.Max(0,selected-step);
                EnsureSelectedVisible();
                Invalidate();e.Handled=true;
            }
            else if(e.KeyCode==Keys.Enter || e.KeyCode==Keys.Space){ActivateRow(selected);e.Handled=true;}
            else if (e.KeyCode == Keys.Apps || e.Shift && e.KeyCode == Keys.F10)
            {
                int y = peripherals != null ? selected / GridColumns * GridCellHeight : selected * RowHeight;
                OpenRowMenu(selected, PointToScreen(new Point(list.Left, list.Top + y - offset)));
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e);Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e);Invalidate(); }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                body.Dispose();secondary.Dispose();background.Dispose();ink.Dispose();dim.Dispose();hover.Dispose();button.Dispose();thumb.Dispose();
                accent.Dispose();focus.Dispose();glyphPen.Dispose();halo.Dispose();ringSel.Dispose();card.Dispose();pill.Dispose();
                if (rowPath != null) rowPath.Dispose();
                foreach(var p in glyphs)if(p!=null)p.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
