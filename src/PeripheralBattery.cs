using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MacDock
{
    // Formas base de 20x20 para los iconos de dispositivo. DeviceDrawer y los anillos
    // comparten la misma silueta; se dibujan con GraphicsPath, sin imagenes.
    static class DeviceGlyphShapes
    {
        static readonly GraphicsPath[] cache = new GraphicsPath[7];

        internal static GraphicsPath Get(DeviceGlyph glyph)
        {
            int index = (int)glyph;
            if (index < 0 || index >= cache.Length) index = (int)DeviceGlyph.Device;
            if (cache[index] == null) cache[index] = Build((DeviceGlyph)index);
            return cache[index];
        }

        static GraphicsPath Build(DeviceGlyph glyph)
        {
            var p = new GraphicsPath();
            switch (glyph)
            {
                case DeviceGlyph.Speaker:
                    p.AddPolygon(new[] { new Point(1, 7), new Point(5, 7), new Point(10, 3), new Point(10, 15), new Point(5, 11), new Point(1, 11) });
                    p.AddArc(8, 4, 9, 11, -60, 120); break;
                case DeviceGlyph.Headset:
                    p.AddArc(2, 2, 14, 14, 180, 180); p.AddRectangle(new Rectangle(2, 9, 4, 6)); p.AddRectangle(new Rectangle(12, 9, 4, 6)); break;
                case DeviceGlyph.Wifi:
                    p.AddArc(-1, 2, 20, 16, 225, 90); p.StartFigure(); p.AddArc(3, 6, 12, 11, 225, 90);
                    p.AddEllipse(8, 13, 2, 2); break;
                case DeviceGlyph.Keyboard:
                    p.AddRectangle(new Rectangle(1, 5, 16, 9)); p.StartFigure(); p.AddLine(4, 9, 14, 9);
                    p.StartFigure(); p.AddLine(6, 12, 12, 12); break;
                case DeviceGlyph.Mouse:
                    p.AddEllipse(4, 1, 10, 15); p.StartFigure(); p.AddLine(9, 4, 9, 8); break;
                case DeviceGlyph.Gamepad:
                    p.AddEllipse(1, 5, 16, 9); p.StartFigure(); p.AddLine(4, 9, 8, 9);
                    p.StartFigure(); p.AddLine(6, 7, 6, 11); p.StartFigure(); p.AddEllipse(11, 8, 2, 2); break;
                default:
                    p.AddRectangle(new Rectangle(3, 3, 12, 12)); p.AddEllipse(7, 7, 4, 4); break;
            }
            return p;
        }
    }

    sealed class PeripheralEntry
    {
        static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);
        static readonly TimeSpan Expired = TimeSpan.FromMinutes(30);

        internal string Id, Name, Type;
        internal DeviceGlyph Glyph;
        internal int? Percent;
        internal bool? Charging;
        internal DateTime LastSeen;
        internal bool Connected;

        internal TimeSpan Age(DateTime now) { return now - LastSeen; }

        // Pasados 30 minutos sin lectura no se inventa un 0 %: el valor deja de mostrarse.
        internal int? DisplayPercent(DateTime now)
        {
            return Age(now) > Expired ? null : Percent;
        }

        internal int Bucket(DateTime now)
        {
            if (Age(now) > Expired) return 2;
            if (!Connected || Age(now) > Fresh) return 1;
            return 0;
        }

        internal bool Stale(DateTime now) { return Bucket(now) != 0; }

        internal string StatusText(DateTime now, bool includePercent)
        {
            int? pct = DisplayPercent(now);
            string level = pct.HasValue ? pct.Value + "%" : null;
            if (!Connected || Age(now) > Fresh)
            {
                if (Age(now) > Expired) return "Sin lectura";
                int minutes = (int)Math.Floor(Age(now).TotalMinutes);
                if (minutes < 1) minutes = 1;
                string prefix = includePercent && level != null ? level + " \u00b7 " : "";
                return prefix + "\u00daltima lectura hace " + minutes + " min";
            }
            if (Charging == true)
                return (includePercent && level != null ? level + " \u00b7 " : "") + "Cargando";
            if (!includePercent) return "Conectado";
            return level ?? "Sin lectura";
        }
    }

    sealed class PeripheralState
    {
        static readonly TimeSpan Keep = TimeSpan.FromHours(24);
        readonly List<PeripheralEntry> entries = new List<PeripheralEntry>();
        readonly Dictionary<string, PeripheralEntry> map = new Dictionary<string, PeripheralEntry>(StringComparer.OrdinalIgnoreCase);
        string signature;

        internal IList<PeripheralEntry> Entries { get { return entries; } }

        internal void Clear()
        {
            entries.Clear(); map.Clear(); signature = null;
        }

        internal void Apply(IEnumerable<DeviceBattery> readings, DateTime now)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (readings != null)
            {
                foreach (var d in readings)
                {
                    if (d == null || string.IsNullOrEmpty(d.Id) || MainDevice(d)) continue;
                    PeripheralEntry e;
                    if (!map.TryGetValue(d.Id, out e))
                    {
                        e = new PeripheralEntry { Id = d.Id };
                        map[d.Id] = e; entries.Add(e);
                    }
                    e.Name = DeviceDrawer.DisplayName(d.Nombre);
                    if (string.IsNullOrEmpty(e.Name)) e.Name = "Perif\u00e9rico";
                    e.Type = d.Tipo;
                    e.Glyph = GlyphFor(d.Tipo, e.Name);
                    e.Percent = d.Porcentaje;
                    e.Charging = d.EstaCargando;
                    e.LastSeen = now;
                    e.Connected = true;
                    seen.Add(d.Id);
                }
            }
            foreach (var e in entries) if (!seen.Contains(e.Id)) e.Connected = false;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var e = entries[i];
                if (!e.Connected && (now - e.LastSeen) > Keep) { map.Remove(e.Id); entries.RemoveAt(i); }
            }
            signature = Signature(now);
        }

        // Solo cambia cuando un anillo pasa de actual a obsoleto o caducado. El Dock
        // lo consulta desde su tick lento, sin crear otro temporizador.
        internal bool NeedsRepaint(DateTime now)
        {
            string next = Signature(now);
            if (next == signature) return false;
            signature = next;
            return true;
        }

        string Signature(DateTime now)
        {
            var text = new StringBuilder();
            foreach (var e in entries)
                text.Append(e.Id).Append(e.Connected ? '1' : '0').Append((char)('0' + e.Bucket(now))).Append('|');
            return text.ToString();
        }

        static bool MainDevice(DeviceBattery d)
        {
            if (d.Id == "isla-sistema" || d.Tipo == "Equipo") return true;
            return d.Nombre != null && d.Nombre.IndexOf("Bater\u00eda del equipo", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static internal DeviceGlyph GlyphFor(string type, string name)
        {
            string text = ((type ?? "") + " " + (name ?? "")).ToLowerInvariant();
            if (text.Contains("rat\u00f3n") || text.Contains("mouse")) return DeviceGlyph.Mouse;
            if (text.Contains("teclado") || text.Contains("keyboard")) return DeviceGlyph.Keyboard;
            if (text.Contains("auricular") || text.Contains("headset") || text.Contains("headphone") || text.Contains("earbud")) return DeviceGlyph.Headset;
            if (text.Contains("mando") || text.Contains("gamepad") || text.Contains("controller") || text.Contains("xbox") || text.Contains("dualsense")) return DeviceGlyph.Gamepad;
            if (text.Contains("altavoz") || text.Contains("speaker") || text.Contains("audio")) return DeviceGlyph.Speaker;
            return DeviceGlyph.Device;
        }
    }

    static class PeripheralRing
    {
        internal static readonly Color[] Palette = {
            Color.FromArgb(46, 158, 91), Color.FromArgb(31, 143, 143), Color.FromArgb(47, 127, 209),
            Color.FromArgb(110, 124, 212), Color.FromArgb(158, 116, 202), Color.FromArgb(212, 92, 146),
            Color.FromArgb(210, 105, 30), Color.FromArgb(169, 135, 0)
        };
        internal static readonly string[] PaletteNames = {
            "Autom\u00e1tico", "Verde", "Turquesa", "Azul", "\u00cdndigo", "Morado", "Rosa", "Naranja", "Oro"
        };
        internal static readonly Color[] PaletteChoices = {
            Color.Empty, Palette[0], Palette[1], Palette[2], Palette[3], Palette[4], Palette[5], Palette[6], Palette[7]
        };

        internal static Color AutoColor(int? percent, bool light)
        {
            if (!percent.HasValue) return light ? Color.FromArgb(120, 120, 128) : Color.FromArgb(170, 170, 180);
            if (percent.Value <= 10) return light ? Color.FromArgb(214, 54, 48) : Color.FromArgb(255, 99, 92);
            if (percent.Value <= 20) return light ? Color.FromArgb(176, 105, 0) : Color.FromArgb(255, 179, 64);
            return light ? Color.FromArgb(28, 132, 76) : Color.FromArgb(64, 200, 120);
        }

        internal static Color ColorFor(PeripheralEntry entry, int mode, bool light, DateTime now)
        {
            if (mode >= 1 && mode <= Palette.Length) return Palette[mode - 1];
            return AutoColor(entry.DisplayPercent(now), light);
        }

        internal static double Luminance(Color color)
        {
            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }

        static double Channel(int value)
        {
            double v = value / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        internal static double Contrast(Color first, Color second)
        {
            double a = Luminance(first), b = Luminance(second);
            if (a < b) { double t = a; a = b; b = t; }
            return (a + 0.05) / (b + 0.05);
        }

        // Los pinceles se reutilizan: los anillos se repintan en cada fotograma de la lupa.
        static readonly Pen trackLight = new Pen(Color.FromArgb(72, 0, 0, 0)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        static readonly Pen trackDark = new Pen(Color.FromArgb(82, 255, 255, 255)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        static readonly Pen boltEdgeLight = new Pen(Color.FromArgb(250, 250, 252));
        static readonly Pen boltEdgeDark = new Pen(Color.FromArgb(32, 32, 36));
        static readonly Dictionary<int, Pen> progressPens = new Dictionary<int, Pen>();
        static readonly Dictionary<int, Pen> glyphPens = new Dictionary<int, Pen>();
        static readonly Dictionary<int, SolidBrush> boltFills = new Dictionary<int, SolidBrush>();

        // Solo para pruebas: pinceles reutilizados y creaciones del rayo (cota de handles GDI).
        internal static int CachedPens { get { return progressPens.Count + glyphPens.Count + boltFills.Count; } }
        internal static int BoltAllocations;

        static Pen ProgressPen(Color color, int alpha)
        {
            int key = unchecked(color.ToArgb() * 257 + alpha);
            Pen pen;
            if (!progressPens.TryGetValue(key, out pen))
            {
                pen = new Pen(Color.FromArgb(alpha, color));
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                progressPens[key] = pen;
            }
            return pen;
        }

        internal static void Paint(Graphics g, RectangleF r, PeripheralEntry entry, DateTime now,
            bool light, int shape, int colorMode, bool dim)
        {
            if (r.Width < 4 || r.Height < 4) return;
            float stroke = Math.Max(2f, r.Width * 0.11f);
            var arc = new RectangleF(r.X + stroke / 2f, r.Y + stroke / 2f, r.Width - stroke, r.Height - stroke);
            float start = shape == 1 ? -90f : 135f;
            float sweep = shape == 1 ? 359.9f : 270f;
            int alpha = dim ? 120 : 255;
            Pen track = light ? trackLight : trackDark;
            track.Width = stroke;
            g.DrawArc(track, arc, start, sweep);
            int? pct = entry.DisplayPercent(now);
            if (pct.HasValue && pct.Value > 0)
            {
                float amount = Math.Min(sweep, sweep * Math.Max(0, Math.Min(100, pct.Value)) / 100f);
                Pen progress = ProgressPen(ColorFor(entry, colorMode, light, now), alpha);
                progress.Width = stroke;
                g.DrawArc(progress, arc, start, amount);
            }
            float icon = r.Width * 0.40f;
            var iconBox = new RectangleF(r.X + (r.Width - icon) / 2f, r.Y + (r.Height - icon) / 2f, icon, icon);
            PaintGlyph(g, iconBox, entry.Glyph, dim ? 140 : 255, light);
            if (entry.Charging == true && !entry.Stale(now))
                PaintBolt(g, r, ColorFor(entry, colorMode, light, now), light, shape);
        }

        static void PaintGlyph(Graphics g, RectangleF box, DeviceGlyph glyph, int alpha, bool light)
        {
            var path = DeviceGlyphShapes.Get(glyph);
            if (path == null || box.Width <= 1) return;
            float scale = box.Width / 20f;
            float width = Math.Max(0.9f, box.Width * 0.075f) / scale;
            int key = (light ? 1 : 0) * 256 + alpha;
            Pen pen;
            if (!glyphPens.TryGetValue(key, out pen))
            {
                pen = new Pen(light ? Color.FromArgb(alpha, 40, 40, 44) : Color.FromArgb(alpha, 240, 240, 244));
                pen.LineJoin = LineJoin.Round;
                glyphPens[key] = pen;
            }
            var state = g.Save();
            try
            {
                g.TranslateTransform(box.X, box.Y);
                g.ScaleTransform(scale, scale);
                pen.Width = width;
                g.DrawPath(pen, path);
            }
            finally { g.Restore(state); }
        }

        // Rayo en caja unitaria: se reutiliza y se transforma en cada dibujo.
        static readonly GraphicsPath boltUnit = BuildBolt();
        static GraphicsPath BuildBolt()
        {
            var p = new GraphicsPath();
            p.AddPolygon(new[] {
                new PointF(0.55f, 0f), new PointF(0.05f, 0.55f), new PointF(0.42f, 0.55f),
                new PointF(0.30f, 1f), new PointF(0.95f, 0.42f), new PointF(0.55f, 0.42f) });
            return p;
        }

        static void PaintBolt(Graphics g, RectangleF r, Color color, bool light, int shape)
        {
            float size = r.Width * 0.30f;
            if (size <= 1) return;
            float x = shape == 1 ? r.Right - size * 1.08f : r.X + (r.Width - size) / 2f;
            float y = r.Bottom - size * 1.02f;
            int key = color.ToArgb();
            SolidBrush fill;
            if (!boltFills.TryGetValue(key, out fill)) { boltFills[key] = fill = new SolidBrush(color); BoltAllocations++; }
            Pen edge = light ? boltEdgeLight : boltEdgeDark;
            edge.Width = Math.Max(1f, size * 0.10f) / size;
            var state = g.Save();
            try
            {
                g.TranslateTransform(x, y);
                g.ScaleTransform(size, size);
                g.FillPath(fill, boltUnit);
                g.DrawPath(edge, boltUnit);
            }
            finally { g.Restore(state); }
        }
    }

    sealed class PeripheralPopup : Form
    {
        readonly float s;
        readonly bool light;
        readonly Rectangle area;
        readonly Point anchor;
        readonly Font titleFont, nameFont, statusFont;
        readonly SolidBrush card, ink, dim, selected, thumb;
        readonly Pen border, focus;
        readonly StringFormat rowFormat;
        readonly GraphicsPath shapePath = new GraphicsPath();
        Bitmap contentCache;
        long contentKey;
        int revision;
        IList<PeripheralEntry> entries;
        int colorMode, arcShape, selectedIndex, hot = -1, top;
        bool showPercent;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        internal PeripheralPopup(float scale, bool light, Point anchorBottomCenter, Rectangle screen,
            IList<PeripheralEntry> entries, int shape, int colorMode, bool showPercent)
        {
            s = scale; this.light = light; area = screen; anchor = anchorBottomCenter;
            this.entries = entries ?? new PeripheralEntry[0];
            this.arcShape = shape; this.colorMode = colorMode; this.showPercent = showPercent;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = light ? Color.FromArgb(246, 246, 248) : Color.FromArgb(32, 32, 36);
            AccessibleName = "Perif\u00e9ricos";
            AccessibleRole = AccessibleRole.List;
            TabStop = true;
            titleFont = new Font(UiFont.Semi, 13 * s, FontStyle.Regular, GraphicsUnit.Pixel);
            nameFont = new Font(UiFont.Semi, 12 * s, FontStyle.Regular, GraphicsUnit.Pixel);
            statusFont = new Font(UiFont.Reg, 10.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            card = new SolidBrush(light ? Color.FromArgb(250, 250, 252) : Color.FromArgb(44, 44, 49));
            ink = new SolidBrush(light ? Color.FromArgb(25, 25, 29) : Color.FromArgb(246, 246, 248));
            dim = new SolidBrush(light ? Color.FromArgb(95, 95, 104) : Color.FromArgb(176, 176, 185));
            selected = new SolidBrush(light ? Color.FromArgb(228, 232, 238) : Color.FromArgb(64, 64, 70));
            thumb = new SolidBrush(light ? Color.FromArgb(110, 110, 118) : Color.FromArgb(150, 150, 160));
            border = new Pen(light ? Color.FromArgb(212, 214, 220) : Color.FromArgb(74, 74, 81));
            focus = new Pen(Ui.Focus(light), Math.Max(1.2f, s * 1.4f));
            rowFormat = new StringFormat(StringFormatFlags.NoWrap);
            rowFormat.Trimming = StringTrimming.EllipsisCharacter;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true);
            SetEntries(entries);
        }

        int Pad { get { return (int)Math.Round(12 * s); } }
        int HeaderH { get { return (int)Math.Round(36 * s); } }
        int RowH { get { return (int)Math.Round(52 * s); } }
        int RingSize { get { return (int)Math.Round(38 * s); } }
        int Px(float n) { return Math.Max(1, (int)Math.Round(n * s)); }
        // Sin tope fijo: se muestran las filas que caben en la pantalla y el resto se
        // alcanza con la rueda, las flechas, AvPag/RePag, Inicio y Fin.
        int RowsThatFit { get { return Math.Max(1, (area.Height - 16 - Pad * 2 - HeaderH) / RowH); } }
        internal int VisibleRows
        {
            get
            {
                int fit = RowsThatFit;
                return Math.Min(entries.Count, fit);
            }
        }
        int LastTop { get { return Math.Max(0, entries.Count - VisibleRows); } }

        internal string SelectedId
        {
            get { return selectedIndex >= 0 && selectedIndex < entries.Count ? entries[selectedIndex].Id : null; }
        }

        internal int ScrollTop { get { return top; } }

        internal void SetEntries(IList<PeripheralEntry> values)
        {
            revision++;
            // La seleccion sigue al dispositivo, no a la fila: el orden cambia al refrescar.
            string keep = SelectedId;
            entries = values ?? new PeripheralEntry[0];
            if (keep != null)
                for (int i = 0; i < entries.Count; i++)
                    if (string.Equals(entries[i].Id, keep, StringComparison.OrdinalIgnoreCase)) { selectedIndex = i; break; }
            if (selectedIndex >= entries.Count) selectedIndex = Math.Max(0, entries.Count - 1);
            top = Math.Min(top, LastTop);
            EnsureVisible();
            int rows = VisibleRows;
            int width = (int)Math.Round(336 * s);
            int height = Pad * 2 + HeaderH + Math.Max(1, rows) * RowH;
            int x = Math.Max(area.Left + 8, Math.Min(area.Right - width - 8, anchor.X - width / 2));
            int y = Math.Max(area.Top + 8, anchor.Y - height);
            Bounds = new Rectangle(x, y, width, height);
            BuildShape();
            UpdateAccessibility();
            Invalidate();
        }

        internal void Configure(int shape, int color, bool percent)
        {
            revision++;
            arcShape = shape; colorMode = color; showPercent = percent;
            UpdateAccessibility();
            Invalidate();
        }

        // Un clic sobre un anillo del Dock abre el cuadro con ese dispositivo elegido.
        internal void SelectEntry(string id)
        {
            if (id == null) return;
            for (int i = 0; i < entries.Count; i++)
                if (string.Equals(entries[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIndex = i;
                    EnsureVisible();
                    Invalidate();
                    return;
                }
        }

        void UpdateAccessibility()
        {
            var text = new StringBuilder("Bater\u00eda de perif\u00e9ricos. ");
            foreach (var e in entries) text.Append(e.Name).Append(": ").Append(e.StatusText(DateTime.Now, showPercent)).Append(". ");
            AccessibleDescription = text.ToString();
        }

        void BuildShape()
        {
            shapePath.Reset();
            if (Width < 4 || Height < 4) return;
            Ui.RoundPath(shapePath, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 12 * s);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int dark = light ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); BuildShape(); }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { PaintContent(e.Graphics, e.ClipRectangle); }

        // El contenido cambia poco (datos, seleccion, hover, minuto): se compone una vez y
        // se repinta tal cual. Componer seis filas con texto cuesta casi el presupuesto.
        long ContentKey(DateTime now)
        {
            long key = revision;
            key = key * 64 + selectedIndex;
            key = key * 64 + hot + 1;
            key = key * 2 + (Focused ? 1 : 0);
            key = key * 4096 + top;
            key = key * 4096 + Width;
            key = key * 4096 + Height;
            return key * 1048576 + (now.Ticks / TimeSpan.TicksPerMinute) % 1048576;
        }

        Bitmap EnsureContent(DateTime now)
        {
            long key = ContentKey(now);
            if (contentCache != null && contentCache.Width == Width && contentCache.Height == Height && key == contentKey)
                return contentCache;
            if (contentCache == null || contentCache.Width != Width || contentCache.Height != Height)
            {
                if (contentCache != null) contentCache.Dispose();
                contentCache = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
            }
            using (var g = Graphics.FromImage(contentCache))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.FillPath(card, shapePath);
                g.DrawPath(border, shapePath);
                Rectangle header = new Rectangle(Pad, Pad / 2, Math.Max(1, Width - Pad * 2), HeaderH);
                TextRenderer.DrawText(g, "Perif\u00e9ricos", titleFont, header, ink.Color,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                DrawRows(g, now);
            }
            contentKey = key;
            return contentCache;
        }

        void DrawRows(Graphics g, DateTime now)
        {
            int rows = Math.Min(VisibleRows, Math.Max(0, entries.Count - top));
            var saved = g.Save();
            try
            {
                g.SetClip(new Rectangle(Pad, Pad + HeaderH, Math.Max(1, Width - Pad * 2), Math.Max(1, rows * RowH)));
                for (int i = top; i < top + rows; i++)
                {
                    int y = Pad + HeaderH + (i - top) * RowH;
                    var row = new Rectangle(Pad, y, Math.Max(1, Width - Pad * 2), RowH);
                    if (i == selectedIndex || i == hot)
                        using (var path = Ui.RoundPath(new RectangleF(row.X + 2, row.Y + 2, row.Width - 4, row.Height - 4), 7 * s))
                            g.FillPath(selected, path);
                    var entry = entries[i];
                    var ring = new RectangleF(row.X + 5, row.Y + (RowH - RingSize) / 2f, RingSize, RingSize);
                    PeripheralRing.Paint(g, ring, entry, now, light, arcShape, colorMode, entry.Stale(now));
                    int textX = (int)ring.Right + (int)(10 * s);
                    int textWidth = Math.Max(1, row.Right - textX - 4);
                    g.DrawString(entry.Name, nameFont, ink, new RectangleF(textX, row.Y + 7 * s, textWidth, 20 * s), rowFormat);
                    g.DrawString(entry.StatusText(now, showPercent), statusFont, dim,
                        new RectangleF(textX, row.Y + 28 * s, textWidth, 18 * s), rowFormat);
                }
            }
            finally { g.Restore(saved); }
            if (entries.Count == 0)
                TextRenderer.DrawText(g, "Sin perif\u00e9ricos con bater\u00eda.", statusFont,
                    new Rectangle(Pad, Pad + HeaderH, Math.Max(1, Width - Pad * 2), RowH), dim.Color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            else if (LastTop > 0)
            {
                int trackY = Pad + HeaderH, trackH = Math.Max(1, rows * RowH);
                int gripH = Math.Max(Px(18), trackH * rows / Math.Max(1, entries.Count));
                int gripY = trackY + (trackH - gripH) * top / Math.Max(1, LastTop);
                g.FillRectangle(thumb, Width - Px(5), gripY, Px(3), gripH);
            }
            if (Focused)
                using (var path = Ui.RoundPath(new RectangleF(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5)), 11 * s))
                    g.DrawPath(focus, path);
        }

        internal void PaintContent(Graphics g, Rectangle clip)
        {
            g.DrawImageUnscaled(EnsureContent(DateTime.Now), 0, 0);
        }

        int RowAt(Point p)
        {
            if (p.Y < Pad + HeaderH) return -1;
            int index = top + (p.Y - Pad - HeaderH) / RowH;
            return index >= top && index < top + VisibleRows ? index : -1;
        }

        void EnsureVisible()
        {
            if (selectedIndex < 0 || VisibleRows <= 0) return;
            if (selectedIndex < top) top = selectedIndex;
            else if (selectedIndex >= top + VisibleRows) top = selectedIndex - VisibleRows + 1;
            top = Math.Max(0, Math.Min(LastTop, top));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = RowAt(e.Location);
            if (next == hot) return;
            hot = next; Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int index = RowAt(e.Location);
            if (index >= 0) { selectedIndex = index; Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            int next = Math.Max(0, Math.Min(LastTop, top - e.Delta / 120));
            if (next == top) return;
            top = next; Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); return; }
            if (e.KeyCode == Keys.Enter) { e.Handled = true; Close(); return; }
            if (e.KeyCode == Keys.Up && selectedIndex > 0) { selectedIndex--; EnsureVisible(); Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Down && selectedIndex + 1 < entries.Count) { selectedIndex++; EnsureVisible(); Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.PageUp) { selectedIndex = Math.Max(0, selectedIndex - VisibleRows); EnsureVisible(); Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.PageDown) { selectedIndex = Math.Min(entries.Count - 1, selectedIndex + VisibleRows); EnsureVisible(); Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Home) { selectedIndex = 0; EnsureVisible(); Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.End) { selectedIndex = Math.Max(0, entries.Count - 1); EnsureVisible(); Invalidate(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!IsDisposed && Visible) Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                titleFont.Dispose(); nameFont.Dispose(); statusFont.Dispose();
                if (contentCache != null) contentCache.Dispose();
                card.Dispose(); ink.Dispose(); dim.Dispose(); selected.Dispose(); thumb.Dispose();
                border.Dispose(); focus.Dispose(); rowFormat.Dispose(); shapePath.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
