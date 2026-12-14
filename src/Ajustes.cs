using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
#if L1_TEST
    // Contadores del banco AJ1: solo existen en la compilación de prueba.
    static class Aj1Stats
    {
        internal static int FormPaint, FormErase, ViewPaint, ViewErase, RowPaint, SidePaint, SideErase, Builds;
        internal static int FormBg, ViewBg, SideBg, FormEraseBg, ViewEraseBg, SideEraseBg;

        internal static void Reset()
        {
            FormPaint = FormErase = ViewPaint = ViewErase = RowPaint = SidePaint = SideErase = Builds = 0;
            FormBg = ViewBg = SideBg = FormEraseBg = ViewEraseBg = SideEraseBg = 0;
        }

        internal static int Area(string name)
        {
            return name == "form" ? 0 : name == "view" ? 1 : name == "side" ? 3 : 2;
        }

        internal static void Count(int area, int message)
        {
            if (message == 0x0014)
            {
                if (area == 0) FormErase++;
                else if (area == 1) ViewErase++;
                else if (area == 3) SideErase++;
                return;
            }
            if (message != 0x000F) return;
            if (area == 0) FormPaint++;
            else if (area == 1) ViewPaint++;
            else if (area == 3) SidePaint++;
        }

        internal static string Report()
        {
            return string.Format("form {0}/{1} (fondo en borrado {2}/{3}), vista {4}/{5} (fondo {6}/{7}), filas {8}, barra {9}/{10} (fondo {11}/{12}), páginas {13}",
                FormPaint, FormErase, FormEraseBg, FormBg, ViewPaint, ViewErase, ViewEraseBg, ViewBg, RowPaint,
                SidePaint, SideErase, SideEraseBg, SideBg, Builds);
        }
    }
#endif

    sealed class DockSetting
    {
        internal string Key, Title, Section;
        internal string[] Choices;
        internal Func<int> Read;
        internal Action<int> Apply;
        internal string ButtonText, Note;
        internal Func<string> NoteText;
        internal Func<bool> Available;
        internal bool OrderButtons, Slider, Status, Palette;
        internal int SliderMin, SliderMax = 100, SliderStep = 1;
        internal string SliderSuffix;
        internal Func<string> ReadText;
        internal Action<string> TextApply;
    }

    sealed partial class Ajustes : Form
    {
        readonly IList<DockSetting> options;
        readonly string configPath;
        Font body = new Font(UiFont.Reg, 13, GraphicsUnit.Pixel);
        Font strongBody = new Font(UiFont.Semi, 13, GraphicsUnit.Pixel);
        Font heading = new Font(UiFont.Semi, 17, GraphicsUnit.Pixel);
        Font small = new Font(UiFont.Reg, 11.5f, GraphicsUnit.Pixel);
        int fontDpi = 96;
        static readonly string[] sectionNames = { "General", "Dock", "Barra superior", "Isla dinámica", "Animaciones", "Apariencia",
            "Spotlight y Finder", "Almacenamiento", WindowsSection, "Avanzado", "Centro de Control", "Sistema", "Lanzador" };
        readonly SectionList sections;
        readonly SidebarTrack sectionTrack;
        string activeSection = "General";
        bool filteringSections;
        readonly TableLayoutPanel rows;
        readonly Label title;
        readonly Panel header;
        readonly ChoiceButton backButton, forwardButton;
        readonly List<string> history = new List<string>();
        int historyPosition = -1;
        Color ink, surface, secondary, card, accent, frameBorder;
        readonly SolidBrush sectionBackground = new SolidBrush(Color.Black), sectionSelection = new SolidBrush(Color.Black),
            sectionHover = new SolidBrush(Color.Black);
        readonly Bitmap[] sectionIcons;
        readonly GraphicsPath selectionPath = new GraphicsPath();
        readonly GraphicsPath selectionFocus = new GraphicsPath();
        readonly GraphicsPath groupSelection = new GraphicsPath(), groupFocus = new GraphicsPath();
        readonly Pen sectionRing = new Pen(Color.FromArgb(205,231,255), 1.4f);
        readonly SolidBrush choiceFill = new SolidBrush(Color.Black);
        ChoiceMenu choiceMenu;
        Button choiceSource;
        Size selectionSize;
        int iconSize, hoveredSection = -1;
        readonly Panel sidebar;
        readonly TableLayoutPanel layout;
        readonly Panel content;
        readonly SettingsViewport viewport;
        CategoryFade categoryFade;
        readonly SettingsSearch search;
        readonly Panel searchBox;
        readonly GraphicsPath searchPath = new GraphicsPath(), magnifier = new GraphicsPath();
        readonly SolidBrush searchFill = new SolidBrush(Color.Black);
        readonly Pen searchInk = new Pen(Color.White, 1.25f), focusRing = new Pen(Color.White, 1.5f);
        readonly SolidBrush cardFill = new SolidBrush(Color.Black), unmarked = new SolidBrush(Color.Black), marked = new SolidBrush(Color.Black);
        readonly Pen rule = new Pen(Color.Gray), tick = new Pen(Color.White, 1.6f);
        readonly GraphicsPath optionCard = new GraphicsPath();
        readonly Pen cardBorder = new Pen(Color.Gray);
        readonly List<int> cardGaps = new List<int>(), separators = new List<int>();
        readonly List<int> shownRows = new List<int>();
        int optionEnd;
        readonly List<DockSetting> shownOptions = new List<DockSetting>();
        readonly CaptionButton closeButton, minimizeButton, fixedButton;
        readonly Panel caption;
        bool lightTheme;
        bool captionActive, captionHover;
        readonly Screen initialScreen;
        int windowDpi = 96;
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref FrameMargin margin);
        [StructLayout(LayoutKind.Sequential)] struct FrameMargin { public int Left, Right, Top, Bottom; }
        bool highContrast;
        bool updating;
        CancellationTokenSource sectionJob;
        bool storageWrite;
        static long lastCleanupUtc;
        PictureBox centerPreview;

        internal Ajustes(IList<DockSetting> options, bool light, string configPath)
        {
            this.options = options;
            this.configPath = configPath;
            lightTheme = light;
            initialScreen = Screen.FromPoint(Cursor.Position);
            highContrast = SystemInformation.HighContrast;
            ReadPalette(light);
            Text = "Ajustes de MacDock";
            AccessibleName = Text;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowIcon = false;
            ControlBox = false;
            ClientSize = new Size(820, 580);
            Location = initialScreen.WorkingArea.Location;
            ShowInTaskbar = false;
            BackColor = frameBorder;
            Padding = new Padding(1);
            DoubleBuffered = true;
            ForeColor = ink;
            Font = body;

            sections = new SectionList {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                BackColor = sectionBackground.Color,
                ForeColor = ink, IntegralHeight = false, AccessibleName = "Secciones",
                DrawMode = DrawMode.OwnerDrawFixed, TabIndex = 0
            };
            sections.Items.AddRange(sectionNames);
            sectionIcons = new Bitmap[sectionNames.Length];
            sections.ItemHeight = 32;
            sections.TabIndex = 1;
            sections.MouseMove += (o, e) =>
            {
                int next = sections.IndexFromPoint(e.Location);
                SetSectionHover(next);
            };
            sections.MouseLeave += (o, e) => SetSectionHover(-1);
            sections.MouseClick += (o, e) =>
            {
                if (search.TextLength > 0 && sections.IndexFromPoint(e.Location) >= 0) search.Clear();
            };
            sections.SizeChanged += (o, e) => PrepareSidebar();
            sections.DrawItem += DrawSection;
            sections.SelectedIndexChanged += (o, e) =>
            {
                if (filteringSections || sections.SelectedItem == null) return;
                activeSection = (string)sections.SelectedItem;
                if (search != null && search.TextLength > 0) search.Clear();
                else SelectSection();
            };
            sidebar = new Panel { Dock = DockStyle.Fill, BackColor = sections.BackColor, Padding = new Padding(12, 3, 10, 12) };
            var categoryPane = new Panel { Dock = DockStyle.Fill, TabIndex = 2 };
            sectionTrack = new SidebarTrack(this) { Dock = DockStyle.Right, Width = 8, TabStop = false };
            sections.Scrolled = () => sectionTrack.Invalidate();
            categoryPane.Controls.Add(sections);
            categoryPane.Controls.Add(sectionTrack);
            sidebar.Controls.Add(categoryPane);
            search = new SettingsSearch { BorderStyle = BorderStyle.None, AccessibleName = "Buscar", TabIndex = 0 };
            search.TextChanged += (o, e) => FilterSections();
            search.GotFocus += (o, e) => searchBox.Invalidate();
            search.LostFocus += (o, e) => searchBox.Invalidate();
            searchBox = new Panel { Dock = DockStyle.Top, Height = 42, TabIndex = 1 };
            searchBox.Controls.Add(search);
            searchBox.Paint += (o, e) =>
            {
                if (searchPath.PointCount == 0) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(searchFill, searchPath);
                e.Graphics.DrawPath(searchInk, magnifier);
                if (search.Focused) e.Graphics.DrawPath(focusRing, searchPath);
            };
            searchBox.SizeChanged += (o, e) => LayoutSearch();
            sidebar.Controls.Add(searchBox);
            RefreshThemeControls();

            content = new Panel { Dock = DockStyle.Fill, BackColor = surface, Padding = new Padding(23, 0, 14, 16), TabIndex = 1 };
            header = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(0, 7, 8, 8) };
            title = new Label { Dock = DockStyle.Fill, Font = heading, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0), UseMnemonic = false };
            backButton = new ChoiceButton(this, false, -1) { Dock = DockStyle.Left, Width = 32, AccessibleName = "Atrás", TabIndex = 0 };
            forwardButton = new ChoiceButton(this, false, 1) { Dock = DockStyle.Left, Width = 32, AccessibleName = "Adelante", TabIndex = 1 };
            backButton.Click += (o, e) => Navigate(-1);
            forwardButton.Click += (o, e) => Navigate(1);
            header.MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) Borderless.BeginDrag(this); };
            title.MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) Borderless.BeginDrag(this); };
            header.Paint += (o, e) => e.Graphics.DrawLine(cardBorder, 0, header.Height - 3, header.Width - ScalePx(9), header.Height - 3);
            header.Controls.Add(title);
            header.Controls.Add(forwardButton);
            header.Controls.Add(backButton);
            viewport = new SettingsViewport(this) { Dock = DockStyle.Fill };
            rows = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            rows.Paint += PaintRows;
            rows.Layout += (o, e) => PrepareCard();
            viewport.Attach(rows);
            content.Controls.Add(viewport);
            content.Controls.Add(header);

            layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.TabIndex = 1;
            sidebar.TabIndex = 0;
            sidebar.Margin = content.Margin = Padding.Empty;
            layout.Controls.Add(sidebar, 0, 0);
            layout.Controls.Add(content, 1, 0);
            Controls.Add(layout);
            caption = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = sections.BackColor, TabIndex = 0 };
            closeButton = new CaptionButton(this, 0, "Cerrar", Color.FromArgb(255, 95, 87));
            minimizeButton = new CaptionButton(this, 1, "Minimizar", Color.FromArgb(254, 188, 46));
            fixedButton = new CaptionButton(this, 2, "Tamaño fijo", Color.FromArgb(40, 200, 64)) { Enabled = false };
            caption.Controls.AddRange(new Control[] {closeButton, minimizeButton, fixedButton});
            caption.MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) Borderless.BeginDrag(this); };
            closeButton.Click += (o, e) => Close();
            minimizeButton.Click += (o, e) => WindowState = FormWindowState.Minimized;
            sidebar.Controls.Add(caption);
            sections.SelectedIndex = 0;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { uint dpi = N.GetDpiForWindow(Handle); if (dpi != 0) windowDpi = (int)dpi; }
            catch (EntryPointNotFoundException) { }
            var area = initialScreen.WorkingArea;
            LayoutForDpi(area);
            Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2), area.Top + Math.Max(0, (area.Height - Height) / 2));
            sections.Focus();
        }

        void LayoutForDpi(Rectangle area)
        {
            Font oldBody = null, oldStrong = null, oldHeading = null, oldSmall = null;
            if (fontDpi != windowDpi)
            {
                oldBody = body; oldStrong = strongBody; oldHeading = heading; oldSmall = small;
                fontDpi = windowDpi;
                float scale = windowDpi / 96f;
                Font = body = new Font(UiFont.Reg, 13 * scale, GraphicsUnit.Pixel);
                strongBody = new Font(UiFont.Semi, 13 * scale, GraphicsUnit.Pixel);
                title.Font = heading = new Font(UiFont.Semi, 17 * scale, GraphicsUnit.Pixel);
                small = new Font(UiFont.Reg, 11.5f * scale, GraphicsUnit.Pixel);
            }
            SuspendLayout();
            ClientSize = new Size(Math.Min(area.Width, ScalePx(820)), Math.Min(area.Height, ScalePx(580)));
            layout.ColumnStyles[0].Width = Math.Min(ScalePx(230), ClientSize.Width / 3);
            sidebar.Padding = new Padding(ScalePx(12), ScalePx(3), ScalePx(10), ScalePx(12));
            sectionTrack.Width = ScalePx(8);
            content.Padding = new Padding(ScalePx(23), 0, ScalePx(14), ScalePx(16));
            caption.Height = ScalePx(34);
            searchBox.Height = ScalePx(42);
            header.Height = ScalePx(48);
            header.Padding = new Padding(0, ScalePx(7), ScalePx(8), ScalePx(8));
            backButton.Width = forwardButton.Width = ScalePx(32);
            title.Padding = new Padding(ScalePx(12), 0, 0, 0);
            for (int i = 0; i < caption.Controls.Count; i++)
                caption.Controls[i].SetBounds(ScalePx(i * 20), ScalePx(5), ScalePx(20), ScalePx(20));
            ResumeLayout(true);
            PrepareSidebar();
            LayoutSearch();
            SelectSection();
            if (oldBody != null) { oldBody.Dispose(); oldStrong.Dispose(); oldHeading.Dispose(); oldSmall.Dispose(); }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int round = 3, dark = lightTheme ? 0 : 1;
                var margin = new FrameMargin { Bottom = 1 };
                DwmExtendFrameIntoClientArea(Handle, ref margin);
                DwmSetWindowAttribute(Handle, 33, ref round, 4);
                DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            }
            catch (DllNotFoundException) { }
        }

        protected override void WndProc(ref Message m)
        {
#if L1_TEST
            Aj1Stats.Count(0, m.Msg);
#endif
            if (m.Msg == 0x02E0 && caption != null && m.LParam != IntPtr.Zero)
            {
                windowDpi = m.WParam.ToInt32() & 65535;
                var proposed = (N.RECT)Marshal.PtrToStructure(m.LParam, typeof(N.RECT));
                var rect = Rectangle.FromLTRB(proposed.left, proposed.top, proposed.right, proposed.bottom);
                var area = Screen.FromRectangle(rect).WorkingArea;
                LayoutForDpi(area);
                Location = Ui.FitToArea(new Rectangle(rect.Location, Size), area).Location;
                return;
            }
            if (m.Msg == 0x0084 && caption != null)
            {
                int p = m.LParam.ToInt32();
                Point at = caption.PointToClient(new Point((short)p, (short)(p >> 16)));
                if (caption.ClientRectangle.Contains(at) && caption.GetChildAtPoint(at) == null)
                { m.Result = new IntPtr(2); return; }
            }
            if (m.Msg == 0x00A3) return;
#if L1_TEST
            int bgBefore = Aj1Stats.FormBg;
            base.WndProc(ref m);
            if (m.Msg == 0x0014 && Aj1Stats.FormBg != bgBefore) Aj1Stats.FormEraseBg++;
#else
            base.WndProc(ref m);
#endif
        }

#if L1_TEST
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Aj1Stats.FormBg++;
            base.OnPaintBackground(e);
        }
#endif

        protected override void OnActivated(EventArgs e) { base.OnActivated(e); captionActive = true; RefreshCaption(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); CloseChoices(); captionActive = false; RefreshCaption(); }

        void RefreshCaption()
        {
            if (caption == null) return;
            foreach (Control control in caption.Controls) control.Invalidate();
        }

        sealed class CaptionButton : Button
        {
            readonly Ajustes owner;
            readonly int index;
            readonly SolidBrush color, inactive = new SolidBrush(Color.FromArgb(122, 122, 127));
            readonly Pen symbol = new Pen(Color.FromArgb(53, 38, 38), 1.15f);

            internal CaptionButton(Ajustes owner, int index, string name, Color tint)
            {
                this.owner = owner; this.index = index; color = new SolidBrush(tint);
                AccessibleName = name;
                Bounds = new Rectangle(15 + index * 20, 10, 20, 20);
                TabIndex = index;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); owner.captionHover = true; owner.RefreshCaption(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); owner.captionHover = false; owner.RefreshCaption(); }
            protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(owner.sectionBackground.Color); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(owner.sectionBackground.Color);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                float d = Width * 0.6f, x = Width / 2f, y = Height / 2f, r = d / 2;
                if (owner.highContrast) g.DrawEllipse(owner.rule, x-r, y-r, d, d);
                else g.FillEllipse(owner.captionActive && Enabled ? color : inactive, x - r, y - r, d, d);
                if (Enabled && (owner.highContrast || owner.captionActive && owner.captionHover || Focused))
                {
                    float size = owner.ScalePx(3);
                    using (var glyph = new GraphicsPath())
                    {
                        if (index == 0)
                        {
                            glyph.AddLine(x - size, y - size, x + size, y + size);
                            glyph.StartFigure();
                            glyph.AddLine(x - size, y + size, x + size, y - size);
                        }
                        else glyph.AddLine(x - size, y, x + size, y);
                        g.DrawPath(owner.highContrast ? owner.rule : symbol, glyph);
                    }
                }
                if (Focused) g.DrawEllipse(owner.focusRing, x-r-2,y-r-2,d+4,d+4);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) { color.Dispose(); inactive.Dispose(); symbol.Dispose(); }
                base.Dispose(disposing);
            }
        }

        void DrawSection(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= sections.Items.Count) return;
            string name = (string)sections.Items[e.Index];
            int index = Array.IndexOf(sectionNames, name);
            bool group = !filteringSections && search.TextLength == 0 && (index == 4 || index == 8 || index == 11);
            int inset = group ? ScalePx(5) : 0;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            g.FillRectangle(sectionBackground, e.Bounds);
            if ((selected || hoveredSection == e.Index) && selectionSize.Width > 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(e.Bounds.X, e.Bounds.Y);
                g.FillPath(selected ? sectionSelection : sectionHover, group ? groupSelection : selectionPath);
                if (selected && sections.Focused) g.DrawPath(sectionRing, group ? groupFocus : selectionFocus);
                g.TranslateTransform(-e.Bounds.X, -e.Bounds.Y);
            }
            Bitmap icon = index < 0 ? null : sectionIcons[index];
            if (icon != null) g.DrawImageUnscaled(icon, e.Bounds.X + ScalePx(8), e.Bounds.Y + inset + (e.Bounds.Height - inset - icon.Height) / 2);
            var r = new Rectangle(e.Bounds.X + ScalePx(38), e.Bounds.Y + inset, Math.Max(0, e.Bounds.Width - ScalePx(44)), e.Bounds.Height - inset);
            TextRenderer.DrawText(g, name, body, r,
                selected ? (highContrast ? SystemColors.HighlightText : Color.White) : ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        sealed class SectionList : ListBox
        {
            [DllImport("user32.dll")] static extern bool ShowScrollBar(IntPtr window, int bar, bool show);
            internal Action Scrolled;
            internal int VisibleCount { get { return Math.Max(1, ClientSize.Height / Math.Max(1, ItemHeight)); } }
            internal int Limit { get { return Math.Max(0, Items.Count - VisibleCount); } }
            internal void HideScrollbar() { if (IsHandleCreated) ShowScrollBar(Handle, 1, false); }
            internal void ScrollTo(int index)
            {
                if (Items.Count == 0) return;
                TopIndex = Math.Max(0, Math.Min(index, Limit));
                if (Scrolled != null) Scrolled();
            }
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); HideScrollbar(); }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (e.Delta == 0 || Limit == 0) return;
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
                ScrollTo(TopIndex - Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) / 120) * 3);
            }
            protected override void WndProc(ref Message m)
            {
#if L1_TEST
                Aj1Stats.Count(3, m.Msg);
                int bgBefore = Aj1Stats.SideBg;
                base.WndProc(ref m);
                if (m.Msg == 0x0014 && Aj1Stats.SideBg != bgBefore) Aj1Stats.SideEraseBg++;
#else
                base.WndProc(ref m);
#endif
                if ((m.Msg == 0x100 || m.Msg == 0x115 || m.Msg == 0x186) && Scrolled != null) Scrolled();
            }
        }

        sealed class SidebarTrack : Control
        {
            readonly Ajustes owner;
            int grab;
            internal SidebarTrack(Ajustes owner) { this.owner = owner; DoubleBuffered = true; }
            Rectangle Thumb()
            {
                var list = owner.sections;
                if (list.Limit == 0 || Height == 0) return Rectangle.Empty;
                int grip = Math.Min(Height, Math.Max(owner.ScalePx(24), Height * list.VisibleCount / list.Items.Count));
                return new Rectangle(Math.Max(0, Width - owner.ScalePx(4)), (Height - grip) * list.TopIndex / list.Limit,
                    owner.ScalePx(3), grip);
            }
            protected override void OnPaintBackground(PaintEventArgs e)
            {
#if L1_TEST
                Aj1Stats.SideBg++;
#endif
                e.Graphics.Clear(owner.sectionBackground.Color);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var thumb = Thumb();
                if (!thumb.IsEmpty)
                using (var fill = new SolidBrush(Color.FromArgb(120, owner.secondary))) e.Graphics.FillRectangle(fill, thumb);
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                var thumb = Thumb();
                if (e.Button != MouseButtons.Left || thumb.IsEmpty) return;
                grab = thumb.Contains(thumb.X, e.Y) ? e.Y - thumb.Top : thumb.Height / 2;
                Capture = true;
                OnMouseMove(e);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (Capture) owner.sections.ScrollTo((e.Y - grab) * owner.sections.Limit / Math.Max(1, Height - Thumb().Height));
            }
            protected override void OnMouseUp(MouseEventArgs e) { Capture = false; }
        }

        void FilterSections()
        {
            string query = search.Text.Trim();
            filteringSections = true;
            hoveredSection = -1;
            sections.BeginUpdate();
            try
            {
                sections.Items.Clear();
                foreach (string name in sectionNames)
                    if (query.Length == 0 || Matches(name, query) ||
                        options.Any(o => o.Section == name && Matches(o.Title, query))) sections.Items.Add(name);
                sections.SelectedItem = activeSection;
            }
            finally
            {
                sections.EndUpdate();
                sections.HideScrollbar();
                filteringSections = false;
            }
            sectionTrack.Invalidate();
            SelectSection();
        }

        int ScalePx(int px)
        {
            return Math.Max(1, (int)Math.Round(px * windowDpi / 96f));
        }

        void ReadPalette(bool light)
        {
            lightTheme = light;
            ink = highContrast ? SystemColors.WindowText : light ? Ui.LightInk : Color.FromArgb(245, 245, 247);
            surface = highContrast ? SystemColors.Window : light ? Color.FromArgb(247, 247, 249) : Color.FromArgb(40, 40, 43);
            secondary = highContrast ? SystemColors.WindowText : light ? Color.FromArgb(89, 89, 98) : Color.FromArgb(174, 174, 182);
            frameBorder = highContrast ? SystemColors.WindowText : light ? Color.FromArgb(188, 188, 195) : Color.FromArgb(76, 76, 82);
            card = highContrast ? SystemColors.Window : light ? Color.White : Color.FromArgb(49, 49, 53);
            accent = highContrast ? SystemColors.Highlight : Ui.Accent;
            sectionBackground.Color = highContrast ? SystemColors.Window : light ? Color.FromArgb(232, 232, 237) : Color.FromArgb(28, 28, 30);
            sectionSelection.Color = highContrast ? SystemColors.Highlight : Color.FromArgb(0, 103, 209);
            sectionHover.Color = highContrast ? SystemColors.Control : Ui.Hover(light);
            cardFill.Color = card;
            cardBorder.Color = highContrast ? SystemColors.WindowText : light ? Color.FromArgb(220, 222, 228) : Color.FromArgb(66, 66, 73);
            rule.Color = highContrast ? SystemColors.WindowText : light ? Color.FromArgb(121, 121, 130) : Color.FromArgb(139, 139, 148);
            unmarked.Color = highContrast ? SystemColors.Window : light ? Color.FromArgb(239, 239, 242) : Color.FromArgb(38, 38, 42);
            marked.Color = accent;
            choiceFill.Color = highContrast ? SystemColors.Window : light ? Color.FromArgb(239,239,244) : Color.FromArgb(58,58,63);
            sectionRing.Color = highContrast ? SystemColors.HighlightText : Color.FromArgb(205,231,255);
        }

        internal void SetTheme(bool light)
        {
            if (lightTheme == light) return;
            UpdateTheme(light);
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            if (content == null) return;
            highContrast = SystemInformation.HighContrast;
            iconSize = 0;
            PrepareSidebar();
            UpdateTheme(lightTheme);
        }

        void UpdateTheme(bool light)
        {
            Color previousCard = card, previousSurface = surface;
            ReadPalette(light);
            BackColor = frameBorder;
            content.BackColor = surface;
            ForeColor = ink;
            caption.BackColor = sidebar.BackColor = sections.BackColor = sectionBackground.Color;
            int dark = light ? 0 : 1;
            if (IsHandleCreated) DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            RefreshThemeControls();
            RecolorRows(rows, previousCard, previousSurface);
            RefreshCenterPreview();
            Invalidate(true);
        }

        void RefreshThemeControls()
        {
            search.BackColor = searchFill.Color = card;
            search.ForeColor = ink;
            search.HintColor = secondary;
            searchInk.Color = secondary;
            focusRing.Color = highContrast ? SystemColors.Highlight : Ui.Focus(lightTheme);
            searchBox.BackColor = sectionBackground.Color;
            searchBox.Invalidate();
        }

        void RecolorRows(Control parent, Color previousCard, Color previousSurface)
        {
            foreach (Control child in parent.Controls)
            {
                if (child is SettingsNumber) { ((SettingsNumber)child).RefreshPalette(); continue; }
                if (child.BackColor == previousCard) child.BackColor = card;
                else if (child.BackColor == previousSurface) child.BackColor = surface;
                if (child is TextBox) child.ForeColor = ink;
                else if (child is Label) child.ForeColor = child.Font == small ? secondary : ink;
                RecolorRows(child, previousCard, previousSurface);
            }
        }

        void LayoutSearch()
        {
            if (searchBox.ClientSize.Width < ScalePx(40)) return;
            search.SetBounds(ScalePx(29), ScalePx(7), searchBox.Width - ScalePx(38), search.PreferredHeight);
            Rounded(searchPath, new Rectangle(1, 1, searchBox.Width - 2, ScalePx(32)), ScalePx(8));
            magnifier.Reset();
            magnifier.AddEllipse(ScalePx(9), ScalePx(10), ScalePx(8), ScalePx(8));
            magnifier.StartFigure();
            magnifier.AddLine(ScalePx(16), ScalePx(17), ScalePx(20), ScalePx(21));
        }

        void PrepareSidebar()
        {
            if (sections == null || sections.IsDisposed) return;
            int size = ScalePx(22);
            if (iconSize != size)
            {
                iconSize = size;
                for (int i = 0; i < sectionIcons.Length; i++)
                {
                    if (sectionIcons[i] != null) sectionIcons[i].Dispose();
                    sectionIcons[i] = CreateSectionIcon(i, size);
                }
            }
            int height = ScalePx(32), width = sections.ClientSize.Width;
            sections.ItemHeight = height;
            sections.HideScrollbar();
            if (width < 4 || selectionSize == new Size(width, height)) return;
            selectionSize = new Size(width, height);
            int group = ScalePx(5);
            Rounded(selectionPath, new RectangleF(1, 2, width - 2, height - 4), ScalePx(8));
            Rounded(selectionFocus, new RectangleF(3, 4, width - 6, height - 8), ScalePx(7));
            Rounded(groupSelection, new RectangleF(1, 2 + group, width - 2, height - 4 - group), ScalePx(8));
            Rounded(groupFocus, new RectangleF(3, 4 + group, width - 6, height - 8 - group), ScalePx(7));
        }

        void SetSectionHover(int next)
        {
            if (hoveredSection == next) return;
            int previous = hoveredSection;
            hoveredSection = next;
            if (previous >= 0) sections.Invalidate(sections.GetItemRectangle(previous));
            if (next >= 0) sections.Invalidate(sections.GetItemRectangle(next));
        }

        static void Rounded(GraphicsPath path, RectangleF r, float radius)
        {
            if (r.Width <= 0 || r.Height <= 0) path.Reset();
            else Ui.RoundPath(path, r, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        }

        static readonly Color[] sectionTints = {
            Color.FromArgb(79,94,110), Color.FromArgb(31,111,160), Color.FromArgb(38,124,116), Color.FromArgb(96,75,153),
            Color.FromArgb(162,77,66), Color.FromArgb(108,72,147), Color.FromArgb(37,104,162), Color.FromArgb(138,87,32),
            Color.FromArgb(49,105,157), Color.FromArgb(90,88,118), Color.FromArgb(46,114,102), Color.FromArgb(84,96,106),
            Color.FromArgb(117,69,138)
        };

        Bitmap CreateSectionIcon(int index, int size)
        {
            var image = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            Color tint = highContrast ? SystemColors.WindowText : sectionTints[index];
            using (var g = Graphics.FromImage(image))
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(tint))
            using (var pen = new Pen(highContrast ? SystemColors.Window : Color.White, 1.15f))
            {
                g.ScaleTransform(size / 20f, size / 20f);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rounded(path, new RectangleF(0.5f, 0.5f, 19, 19), 4);
                g.FillPath(brush, path);
                path.Reset();
                switch (index)
                {
                    case 0:
                        path.AddLine(5, 7, 15, 7); path.StartFigure(); path.AddLine(5, 13, 15, 13);
                        path.StartFigure(); path.AddEllipse(7, 5, 3, 4); path.AddEllipse(11, 11, 3, 4); break;
                    case 1:
                        path.AddRectangle(new RectangleF(4, 10, 12, 5)); path.AddRectangle(new RectangleF(6, 7, 2, 3));
                        path.AddRectangle(new RectangleF(12, 7, 2, 3)); break;
                    case 2: path.AddRectangle(new RectangleF(4, 6, 12, 8)); path.StartFigure(); path.AddLine(4, 9, 16, 9); break;
                    case 3: path.AddRectangle(new RectangleF(3, 7, 14, 6)); path.StartFigure(); path.AddLine(8, 9.5f, 8, 10.5f);
                        path.StartFigure(); path.AddLine(12, 9.5f, 12, 10.5f); break;
                    case 4: path.AddLines(new[] {new Point(7, 5), new Point(15, 10), new Point(7, 15), new Point(7, 5)}); break;
                    case 5: path.AddEllipse(5, 5, 10, 10); path.StartFigure(); path.AddArc(8, 5, 4, 10, 270, 180); break;
                    case 6: path.AddEllipse(5, 5, 8, 8); path.StartFigure(); path.AddLine(12, 12, 16, 16); break;
                    case 7: path.AddRectangle(new RectangleF(4, 7, 12, 7)); path.StartFigure(); path.AddLine(6, 11, 9, 11); break;
                    case 8:
                        path.AddLines(new[] {new Point(11, 4), new Point(6, 11), new Point(10, 11), new Point(9, 16),
                            new Point(14, 9), new Point(10, 9), new Point(11, 4)}); break;
                    case 10: path.AddEllipse(4, 5, 12, 4); path.AddEllipse(4, 11, 12, 4); break;
                    case 11:
                        path.AddRectangle(new RectangleF(4, 5, 12, 8)); path.StartFigure(); path.AddLine(8, 16, 12, 16); break;
                    case 12:
                        for (int j = 0; j < 4; j++) path.AddRectangle(new RectangleF(5 + j % 2 * 6, 5 + j / 2 * 6, 4, 4));
                        break;
                    default: path.AddLines(new[] {new Point(7, 6), new Point(4, 10), new Point(7, 14)});
                        path.StartFigure(); path.AddLines(new[] {new Point(13, 6), new Point(16, 10), new Point(13, 14)}); break;
                }
                g.DrawPath(pen, path);
            }
            return image;
        }

        void SelectSection()
        {
#if L1_TEST
            Aj1Stats.Builds++;
#endif
            EndCategoryFade();
            CloseChoices();
            string section = activeSection;
            string query = search.Text.Trim();
            bool filtering = query.Length != 0;
            bool fade = !filtering && title.Text.Length != 0 && title.Text != "Resultados" && title.Text != section &&
                Visible && ContainsFocus && !highContrast && Ui.ClientAreaAnimation && viewport.Width > 0 && viewport.Height > 0;
            if (fade)
            {
                categoryFade = new CategoryFade(this);
                if (!categoryFade.Snapshot(viewport, true)) EndCategoryFade();
            }
            CancelSectionRead();
            title.Text = filtering ? "Resultados" : section;
            if (!filtering && (historyPosition < 0 || history[historyPosition] != section))
            {
                history.RemoveRange(historyPosition + 1, history.Count - historyPosition - 1);
                history.Add(section);
                if (history.Count > 32) history.RemoveAt(0);
                historyPosition = history.Count - 1;
            }
            backButton.Enabled = historyPosition > 0;
            forwardButton.Enabled = historyPosition + 1 < history.Count;
            rows.SuspendLayout();
            centerPreview = null;
            while (rows.Controls.Count > 0)
            {
                var child = rows.Controls[0];
                if (child is IslandPreview) child.Hide();
                child.Dispose();
            }
            rows.RowStyles.Clear();
            rows.RowCount = 0;
            optionEnd = 0;
            cardGaps.Clear();
            shownRows.Clear();
            shownOptions.Clear();
            int inCard = 0;
            string lastSection = null;
            foreach (var option in options)
            {
                if (filtering ? !Matches(option.Title, query) && !Matches(option.Section, query) : option.Section != section) continue;
                if (inCard == 5 || inCard > 0 && (lastSection != option.Section || CardBreak(option.Key)))
                {
                    cardGaps.Add(rows.RowCount++);
                    rows.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(16)));
                    inCard = 0;
                }
                inCard++;
                lastSection = option.Section;
                shownOptions.Add(option);
                int i = rows.RowCount++;
                shownRows.Add(i);
                if (option.Key == "IslaTema" && !filtering)
                {
                    rows.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(116)));
                    var holder = new Panel { Dock = DockStyle.Fill, BackColor = card, Margin = new Padding(ScalePx(14), 2, ScalePx(14), 2) };
                    var previews = new SettingsRadios(this, option.Title, new[] { option.Choices[1], option.Choices[0], option.Choices[2] },
                        ThemeTile(option.Read()), v => Apply(option, ThemeTile(v)), RadioStyle.Theme)
                        { Dock = DockStyle.Fill, Enabled = IsAvailable(option) };
                    holder.Controls.Add(previews);
                    holder.Controls.Add(new Label { Text = option.Title, Dock = DockStyle.Top, Height = ScalePx(27),
                        TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false });
                    rows.Controls.Add(holder, 0, i);
                    rows.SetColumnSpan(holder, 2);
                    continue;
                }
                int leftWidth = Math.Max(ScalePx(120), (int)(rows.Width * .64) - ScalePx(22));
                int textHeight = TextRenderer.MeasureText(option.Title, body, new Size(leftWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                string note = option.NoteText != null ? option.NoteText() : option.Note;
                if (filtering) note = note == null ? option.Section : option.Section + "\n" + note;
                int noteHeight = note == null ? 0 : TextRenderer.MeasureText(note, small, new Size(leftWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                int rowHeight = Math.Max(ScalePx(Ui.RowHeight), textHeight + noteHeight + ScalePx(note == null ? 14 : 17));
                bool radio = option.Choices != null && option.Choices.Length >= 2 && option.Choices.Length <= 4;
                if (radio) rowHeight = Math.Max(rowHeight, ScalePx(10 + 26 * option.Choices.Length));
                if (option.Palette) rowHeight = Math.Max(rowHeight, ScalePx(56));
                rows.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
                var label = new Label { Text = option.Title, TextAlign = ContentAlignment.MiddleLeft, BackColor = card,
                    Margin = new Padding(ScalePx(14), 2, ScalePx(4), 2), UseMnemonic = false, Dock = DockStyle.Fill };
                if (note != null)
                {
                    var grouped = new Panel { Dock = DockStyle.Fill, Margin = label.Margin, BackColor = card };
                    label.Margin = Padding.Empty;
                    label.Dock = DockStyle.Top;
                    label.Height = textHeight + ScalePx(7);
                    grouped.Controls.Add(label);
                    grouped.Controls.Add(new Label { Text = note, ForeColor = secondary, Font = small,
                        AccessibleRole = AccessibleRole.StaticText, UseMnemonic = false,
                        Dock = DockStyle.Bottom, Height = noteHeight + ScalePx(4) });
                    rows.Controls.Add(grouped, 0, i);
                }
                else rows.Controls.Add(label, 0, i);
                if (option.Status) continue;
                if (option.ButtonText != null)
                {
                    var button = new ChoiceButton(this, false) { Text = option.ButtonText, AccessibleName = option.Title,
                        Height = ScalePx(30), Margin = new Padding(0, 0, ScalePx(14), 0),
                        Anchor = AnchorStyles.Left | AnchorStyles.Right };
                    button.Enabled = IsAvailable(option);
                    button.Click += (o, e) => Apply(option, 0);
                    rows.Controls.Add(button, 1, i);
                }
                else if (option.OrderButtons)
                {
                    var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right,
                        Margin = new Padding(0, 0, ScalePx(10), 0) };
                    for (int index = 0; index < 2; ++index)
                    {
                        int priority = 1 - index;
                        string text = index == 0 ? "Subir" : "Bajar";
                        var button = new ChoiceButton(this, false) { Text = text, AccessibleName = text + " multimedia",
                            Size = new Size(ScalePx(72), ScalePx(30)), Margin = new Padding(0, 0, ScalePx(4), 0),
                            Enabled = IsAvailable(option) && option.Read() != priority };
                        button.Click += (o, e) => Apply(option, priority);
                        buttons.Controls.Add(button);
                    }
                    buttons.Enabled = IsAvailable(option);
                    rows.Controls.Add(buttons, 1, i);
                }
                else if (option.ReadText != null)
                {
                    var host = new Panel { Dock = DockStyle.Fill, BackColor = card, Tag = rowHeight, Margin = new Padding(0, 0, ScalePx(14), 0) };
                    var edit = new TextBox { Text = option.ReadText(), BorderStyle = BorderStyle.FixedSingle, BackColor = card,
                        ForeColor = ink, Font = body, AccessibleName = option.Title, MaxLength = 64 };
                    host.Controls.Add(edit);
                    host.Layout += (o, e) => edit.SetBounds(ScalePx(2), Math.Max(0, (host.Height - edit.Height) / 2),
                        Math.Max(1, host.Width - ScalePx(4)), edit.Height);
                    Action save = () =>
                    {
                        if (updating || !IsAvailable(option) || edit.Text == option.ReadText()) return;
                        option.TextApply(edit.Text);
                        edit.Text = option.ReadText();
                    };
                    edit.Leave += (o, e) => save();
                    edit.KeyDown += (o, e) =>
                    {
                        if (e.KeyCode != Keys.Enter) return;
                        e.SuppressKeyPress = true;
                        save();
                    };
                    rows.Controls.Add(host, 1, i);
                    SetTextRow(i, host, IsAvailable(option));
                }
                else if (option.Slider)
                {
                    var slider = new SettingsSlider(this, option) { Height = ScalePx(28),
                        Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, ScalePx(14), 0),
                        AccessibleName = option.Title, AccessibleDescription = "De " + option.SliderMin +
                            " a " + option.SliderMax + (option.SliderSuffix ?? " %") + "." };
                    Action save = () => { if (slider.Value != option.Read()) Apply(option, slider.Value); };
                    slider.ValueChanged += (o, e) =>
                    {
                        if (updating) return;
                        RefreshCenterPreview();
                        if (!slider.Capture) save();
                    };
                    slider.MouseCaptureChanged += (o, e) => { if (!slider.Capture) save(); };
                    slider.Leave += (o, e) => save();
                    slider.Enabled = IsAvailable(option);
                    rows.Controls.Add(slider, 1, i);
                }
                else if (option.Palette)
                {
                    var palette = new SettingsPalette(this, option.Title, PeripheralRing.PaletteChoices,
                        PeripheralRing.PaletteNames, option.Read(), v => Apply(option, v))
                        { Dock = DockStyle.Fill, Margin = new Padding(0, 0, ScalePx(14), 0),
                          Enabled = IsAvailable(option) };
                    rows.Controls.Add(palette, 1, i);
                }
                else if (option.Choices == null)
                {
                    var toggle = new SettingsToggle(this, option.Key == "DesktopIcons") { Checked = option.Read() != 0,
                        Size = new Size(ScalePx(44), ScalePx(34)), Margin = new Padding(0, 0, ScalePx(10), 0),
                        Anchor = AnchorStyles.Right, AccessibleName = option.Title };
                    toggle.Enabled = IsAvailable(option);
                    toggle.CheckedChanged += (o, e) => Apply(option, toggle.Checked ? 1 : 0);
                    rows.Controls.Add(toggle, 1, i);
                }
                else if (radio)
                {
                    var choices = new SettingsRadios(this, option.Title, option.Choices, option.Read(), v => Apply(option, v))
                        { Dock = DockStyle.Fill, Margin = new Padding(0, ScalePx(5), ScalePx(14), ScalePx(5)),
                          Enabled = IsAvailable(option) };
                    rows.Controls.Add(choices, 1, i);
                }
                else
                {
                    var select = Popup(option);
                    select.Height = ScalePx(30);
                    select.Margin = new Padding(0, 0, ScalePx(14), 0);
                    select.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                    select.Enabled = IsAvailable(option);
                    rows.Controls.Add(select, 1, i);
                }
            }
            optionEnd = rows.RowCount;
            if (!filtering && section == "Almacenamiento") ShowStorage();
            else if (!filtering && section == WindowsSection) ShowWindowsTuning();
            else if (!filtering && section == "Animaciones") ShowAnimationDemo();
            else if (!filtering && section == "Isla dinámica") ShowIslandDemo();
            else if (!filtering && section == "Centro de Control") ShowCenterDemo();
            else if (rows.RowCount == 0)
            {
                var empty = new Label { Text = filtering ? "Sin resultados" : "No hay opciones de MacDock en esta sección.", AutoSize = true };
                rows.Controls.Add(empty, 0, 0);
                rows.SetColumnSpan(empty, 2);
            }
            rows.ResumeLayout();
            viewport.ResetScroll();
            PrepareCard();
            if (categoryFade != null)
            {
                if (categoryFade.Snapshot(viewport, false)) categoryFade.Begin(viewport);
                else EndCategoryFade();
            }
        }

        static bool CardBreak(string key)
        {
            return key == "AutoHide" || key == "LanzadorEnDock" || key == "InicioEnDock" || key == "IslaMedia" ||
                key == "IslaTamano" || key == "LanzadorVidrio" || key == "VolumeHud" ||
                key == "DesktopMenu" || key == "BatteryHub" || key == "PerifericosDock";
        }

        static int ThemeTile(int value) { return value == 2 ? 2 : 1 - value; }

        void Navigate(int direction)
        {
            int next = historyPosition + direction;
            if (next < 0 || next >= history.Count) return;
            historyPosition = next;
            activeSection = history[next];
            if (search.TextLength != 0) search.Clear();
            else sections.SelectedItem = activeSection;
        }

        sealed class SettingsViewport : Panel
        {
            readonly Ajustes owner;
            TableLayoutPanel table;
            int offset, dragStart, dragOffset;
            bool dragging, arranging;

            internal SettingsViewport(Ajustes owner)
            {
                this.owner = owner;
                DoubleBuffered = true;
            }

            internal void Attach(TableLayoutPanel value)
            {
                table = value;
                Controls.Add(table);
                table.SizeChanged += (o, e) => Arrange(offset);
                table.ControlAdded += (o, e) => WatchFocus(e.Control);
                Arrange(0);
            }

            void WatchFocus(Control child)
            {
                if (child.TabStop) child.GotFocus += (o, e) =>
                {
                    int top = PointToClient(child.PointToScreen(Point.Empty)).Y;
                    if (top < 0) Arrange(offset + top);
                    else if (top + child.Height > ClientSize.Height)
                        Arrange(offset + top + child.Height - ClientSize.Height);
                };
                foreach (Control nested in child.Controls) WatchFocus(nested);
                child.ControlAdded += (o, e) => WatchFocus(e.Control);
            }

            int Maximum { get { return table == null ? 0 : Math.Max(0, table.Height - ClientSize.Height); } }

            Rectangle Thumb()
            {
                int height = ClientSize.Height;
                if (height <= 0 || Maximum == 0) return Rectangle.Empty;
                int grip = Math.Min(height, Math.Max(owner.ScalePx(28), (int)((long)height * height / table.Height)));
                return new Rectangle(ClientSize.Width - owner.ScalePx(5), (int)((long)(height - grip) * offset / Maximum),
                    owner.ScalePx(4), grip);
            }

            internal void ResetScroll() { Arrange(0); }

            void Arrange(int wanted)
            {
                if (table == null || arranging) return;
                arranging = true;
                try
                {
                    int width = Math.Max(1, ClientSize.Width - owner.ScalePx(9));
                    if (table.MaximumSize.Width != width)
                        table.MinimumSize = table.MaximumSize = new Size(width, 0);
                    if (table.Width != width) table.Width = width;
                    offset = Math.Max(0, Math.Min(wanted, Maximum));
                    table.Location = new Point(0, -offset);
                    Invalidate();
                }
                finally { arranging = false; }
            }

#if L1_TEST
            protected override void WndProc(ref Message m)
            {
                Aj1Stats.Count(1, m.Msg);
                int bgBefore = Aj1Stats.ViewBg;
                base.WndProc(ref m);
                if (m.Msg == 0x0014 && Aj1Stats.ViewBg != bgBefore) Aj1Stats.ViewEraseBg++;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                Aj1Stats.ViewBg++;
                base.OnPaintBackground(e);
            }
#endif

            protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(offset); }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (Maximum == 0) { base.OnMouseWheel(e); return; }
                owner.EndCategoryFade();
                owner.CloseChoices();
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
                Arrange(offset - e.Delta * owner.ScalePx(Ui.RowHeight) / 120);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var thumb = Thumb();
                if (!thumb.IsEmpty) e.Graphics.FillRectangle(owner.sectionHover, thumb);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || e.X < ClientSize.Width - owner.ScalePx(9) || Maximum == 0) return;
                var thumb = Thumb();
                if (e.Y < thumb.Top) Arrange(offset - ClientSize.Height);
                else if (e.Y >= thumb.Bottom) Arrange(offset + ClientSize.Height);
                else { dragging = true; dragStart = e.Y; dragOffset = offset; Capture = true; }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (dragging)
                    Arrange(dragOffset + (e.Y - dragStart) * Maximum / Math.Max(1, ClientSize.Height - Thumb().Height));
            }

            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (dragging) Capture = false; }

            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (!Capture) dragging = false;
            }
        }

        static bool Matches(string text, string query)
        {
            return CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        }

        static string ChoiceText(DockSetting option)
        {
            int index = option.Read();
            return index >= 0 && index < option.Choices.Length ? option.Choices[index] : "Seleccionar";
        }

        ChoiceButton Popup(DockSetting option)
        {
            var button = new ChoiceButton(this) { Text = ChoiceText(option), AccessibleName = option.Title };
            button.Click += (o, e) => OpenChoices(button, option);
            return button;
        }

        void OpenChoices(Button select, DockSetting option)
        {
            EndCategoryFade();
            CloseChoices();
            Point start = PointToClient(select.PointToScreen(Point.Empty));
            int height = option.Choices.Length * ScalePx(32) + ScalePx(8);
            int width = Math.Max(select.Width,ScalePx(196));
            choiceSource = select;
            choiceMenu = new ChoiceMenu(this, option) {
                Bounds = new Rectangle(Math.Max(0,Math.Min(start.X,ClientSize.Width-width-ScalePx(12))),
                    start.Y+select.Height+height+ScalePx(4)<=ClientSize.Height ? start.Y+select.Height+ScalePx(4) :
                    Math.Max(caption.Bottom,start.Y-height-ScalePx(4)),width,height)
            };
            choiceMenu.LostFocus += (o, e) => CloseChoices();
            Controls.Add(choiceMenu);
            choiceMenu.BringToFront();
            choiceMenu.Focus();
        }

        void CloseChoices()
        {
            var menu = choiceMenu;
            choiceMenu = null;
            choiceSource = null;
            if (menu != null) menu.Dispose();
        }

        void CompleteChoice(DockSetting option, int selection)
        {
            Button source = choiceSource;
            CloseChoices();
            if (source != null && !source.IsDisposed) source.Focus();
            Apply(option,selection);
        }

        sealed class ChoiceButton : Button
        {
            readonly Ajustes owner;
            readonly GraphicsPath outline = new GraphicsPath();
            readonly bool chevron;
            readonly int direction;
            internal bool Primary, Discreet;
            internal int Stepper;
            readonly SettingsMotion motion;
            float hoverAmount;
            bool hot, keyDown;
            internal ChoiceButton(Ajustes owner, bool chevron = true, int direction = 0)
            {
                this.owner=owner;
                this.chevron=chevron;
                this.direction = direction;
                motion = new SettingsMotion(owner);
                FlatStyle=FlatStyle.Flat;
                AccessibleRole = chevron ? AccessibleRole.ButtonDropDown : AccessibleRole.PushButton;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer,true);
            }
            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                if(outline!=null && Width>2 && Height>2)Rounded(outline,new Rectangle(1,1,Width-2,Height-2),owner.ScalePx(8));
            }
            void Hover(bool entered)
            {
                hot = entered;
                float from = hoverAmount, target = entered ? 1 : 0;
                motion.Start(t => { hoverAmount = from + (target - from) * t; Invalidate(); });
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Hover(true);}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Hover(false);}
            protected override bool ProcessDialogKey(Keys keyData)
            {
                if (Focused && (keyData == Keys.Enter || chevron && keyData == (Keys.Alt | Keys.Down)))
                { PerformClick(); return true; }
                return base.ProcessDialogKey(keyData);
            }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Invalidate(); }
            protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { keyDown = true; Invalidate(); } base.OnKeyDown(e); }
            protected override void OnKeyUp(KeyEventArgs e) { keyDown = false; Invalidate(); base.OnKeyUp(e); }
            protected override void OnLostFocus(EventArgs e) { keyDown = false; base.OnLostFocus(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;g.Clear(direction == 0 ? owner.card : owner.surface);
                if(outline.PointCount==0)return;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                bool pressed = Enabled && (keyDown || hot && Capture && (MouseButtons & MouseButtons.Left) != 0);
                if (direction != 0)
                {
                    if (hot && Enabled || pressed) g.FillPath(owner.sectionHover, outline);
                    if (Focused) g.DrawPath(owner.focusRing, outline);
                    int midX = Width / 2, midY = Height / 2, dX = owner.ScalePx(3) * direction, dY = owner.ScalePx(5);
                    using (var pen = new Pen(Enabled ? owner.ink : owner.rule.Color, owner.ScalePx(2)))
                    using (var mark = new GraphicsPath())
                    {
                        mark.AddLines(new[] { new Point(midX - dX, midY - dY), new Point(midX + dX, midY),
                            new Point(midX - dX, midY + dY) });
                        g.DrawPath(pen, mark);
                    }
                    return;
                }
                bool primary = Primary && Enabled;
                var fill = primary ? owner.sectionSelection.Color : pressed ? owner.sectionBackground.Color :
                    Discreet ? owner.card : owner.choiceFill.Color;
                if (Enabled && hoverAmount > 0 && !pressed && !owner.highContrast)
                    fill = MixSettings(fill, primary ? Color.FromArgb(0, 81, 174) : owner.unmarked.Color, hoverAmount);
                using (var paint = new SolidBrush(fill)) g.FillPath(paint, outline);
                if (Focused || pressed || !Discreet)
                    g.DrawPath(Focused || pressed ? owner.focusRing : owner.rule, outline);
                int y=Height/2,x=Width-owner.ScalePx(14),d=owner.ScalePx(4);
                if (Stepper != 0)
                {
                    x = Width / 2;
                    using (var pen = new Pen(Enabled ? owner.ink : owner.secondary, owner.ScalePx(1)))
                    using (var mark = new GraphicsPath())
                    {
                        mark.AddLine(x-d, y, x+d, y);
                        if (Stepper > 0) { mark.StartFigure(); mark.AddLine(x, y-d, x, y+d); }
                        g.DrawPath(pen, mark);
                    }
                    return;
                }
                if (chevron)
                {
                    int gap = owner.ScalePx(2);
                    using (var mark = new GraphicsPath())
                    {
                        mark.AddLines(new[] { new Point(x-d,y-gap), new Point(x,y-gap-d), new Point(x+d,y-gap) });
                        mark.StartFigure();
                        mark.AddLines(new[] { new Point(x-d,y+gap), new Point(x,y+gap+d), new Point(x+d,y+gap) });
                        g.DrawPath(owner.searchInk, mark);
                    }
                }
                TextRenderer.DrawText(g,Text,Font,new Rectangle(owner.ScalePx(10),0,
                    Math.Max(1,chevron?x-owner.ScalePx(18):Width-owner.ScalePx(20)),Height),
                    primary ? (owner.highContrast ? SystemColors.HighlightText : Color.White) : Enabled ? owner.ink : owner.secondary,
                     TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|
                    TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|(chevron?0:TextFormatFlags.HorizontalCenter));
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) { motion.Dispose(); outline.Dispose(); }
                base.Dispose(disposing);
            }
        }

        sealed class ChoiceMenu : Control
        {
            readonly Ajustes owner;
            readonly DockSetting option;
            readonly GraphicsPath border = new GraphicsPath(), highlight = new GraphicsPath();
            readonly SettingsMotion motion;
            readonly int current;
            float opening;
            int selection, line;
            internal ChoiceMenu(Ajustes owner,DockSetting option)
            {
                this.owner=owner;this.option=option;selection=current=option.Read();
                motion = new SettingsMotion(owner);
                line=owner.ScalePx(32);
                AccessibleName=option.Title;AccessibleRole=AccessibleRole.List;
                TabStop=true;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable,true);
            }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                motion.Start(t => { opening = t; Invalidate(); });
            }
            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                if(border==null||Width<10||Height<10)return;
                Rounded(border,new Rectangle(1,1,Width-2,Height-2),owner.ScalePx(8));
                Rounded(highlight,new Rectangle(owner.ScalePx(4),0,Width-owner.ScalePx(8),line),owner.ScalePx(6));
            }
            int Index(int y){int top=owner.ScalePx(4);return y<top?-1:(y-top)/line;}
            Rectangle RowBounds(int index) { return new Rectangle(0, owner.ScalePx(4) + index * line, Width, line); }
            void SelectRow(int index)
            {
                if (index < 0 || index >= option.Choices.Length || index == selection) return;
                int previous = selection;
                selection = index;
                Invalidate(RowBounds(previous));
                Invalidate(RowBounds(selection));
            }
            protected override void OnMouseMove(MouseEventArgs e) { SelectRow(Index(e.Y)); }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                int i=Index(e.Y);if(e.Button==MouseButtons.Left&&i>=0&&i<option.Choices.Length)owner.CompleteChoice(option,i);
            }
            protected override bool IsInputKey(Keys data){return data==Keys.Up||data==Keys.Down||base.IsInputKey(data);}
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down)
                    {if (option.Choices.Length > 0) SelectRow(selection < 0 ? (e.KeyCode == Keys.Down ? 0 : option.Choices.Length - 1) :
                        (selection+option.Choices.Length+(e.KeyCode==Keys.Down?1:-1))%option.Choices.Length);e.Handled=true;}
                 else if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Space){e.Handled=true;if(selection >= 0) owner.CompleteChoice(option,selection);}
                else base.OnKeyDown(e);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;g.FillRectangle(owner.cardFill,e.ClipRectangle);g.SmoothingMode=SmoothingMode.AntiAlias;
                using (var paper = new SolidBrush(MixSettings(owner.surface, owner.card, opening))) g.FillPath(paper,border);
                g.DrawPath(Focused ? owner.focusRing : owner.rule,border);
                for(int i=0;i<option.Choices.Length;i++)
                {
                    var row = RowBounds(i);
                    if (!row.IntersectsWith(e.ClipRectangle)) continue;
                    int y=row.Y;
                    if(i==selection)
                    {
                        g.TranslateTransform(0,y);
                        using (var brush = new SolidBrush(MixSettings(owner.sectionSelection.Color,
                            owner.highContrast ? SystemColors.Highlight : Color.FromArgb(0, 77, 163), .45f * (1 - opening))))
                            g.FillPath(brush,highlight);
                        g.TranslateTransform(0,-y);
                    }
                    Color color = i==selection?(owner.highContrast ? SystemColors.HighlightText : Color.White):owner.ink;
                    TextRenderer.DrawText(g,option.Choices[i],owner.body,new Rectangle(owner.ScalePx(12),y,Width-owner.ScalePx(44),line),
                        color,TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.PreserveGraphicsClipping);
                    if (i == current)
                        using (var mark = new GraphicsPath())
                        using (var pen = new Pen(color, owner.ScalePx(1)))
                        {
                            int x = Width - owner.ScalePx(21), cy = y + line / 2, d = owner.ScalePx(4);
                            mark.AddLines(new[] { new Point(x-d,cy), new Point(x-1,cy+d), new Point(x+d,cy-d) });
                            g.DrawPath(pen, mark);
                        }
                }
            }
            protected override void Dispose(bool disposing){if(disposing){motion.Dispose();highlight.Dispose();border.Dispose();}base.Dispose(disposing);}
        }
        void PrepareCard()
        {
            if (rows == null) return;
            optionCard.Reset();
            separators.Clear();
            if (optionEnd > 0 && rows.Width > 20)
            {
                var heights = rows.GetRowHeights();
                int end = Math.Min(optionEnd, heights.Length), y = 0, top = 0, gap = 0;
                using (var path = new GraphicsPath())
                {
                    for (int i = 0; i < end; i++)
                    {
                        if (gap < cardGaps.Count && i == cardGaps[gap])
                        {
                            AddCard(path, top, y);
                            top = y + heights[i];
                            gap++;
                        }
                        else if (heights[i] > 0 && i + 1 < end && (gap == cardGaps.Count || i + 1 != cardGaps[gap]))
                            separators.Add(y + heights[i]);
                        y += heights[i];
                    }
                    AddCard(path, top, y);
                }
            }
            rows.Invalidate();
        }

        void AddCard(GraphicsPath scratch, int top, int bottom)
        {
            if (bottom <= top + 2) return;
            Rounded(scratch, new Rectangle(0, top, rows.Width - 1, bottom - top - 1), ScalePx(11));
            optionCard.AddPath(scratch, false);
        }

        void PaintCard(Graphics g, GraphicsPath path)
        {
            if (path.PointCount == 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(cardFill, path);
            g.DrawPath(cardBorder, path);
        }

        void PaintRows(object sender, PaintEventArgs e)
        {
#if L1_TEST
            Aj1Stats.RowPaint++;
#endif
            PaintCard(e.Graphics, optionCard);
            foreach (int y in separators)
                if (y > e.ClipRectangle.Top && y < e.ClipRectangle.Bottom)
                    e.Graphics.DrawLine(cardBorder, ScalePx(13), y, rows.Width - ScalePx(13), y);
        }

        sealed class SettingsToggle : CheckBox
        {
            readonly Ajustes owner;
            readonly GraphicsPath square = new GraphicsPath();
            readonly bool checkbox;
            readonly SettingsMotion motion;
            float position;
            bool hover, keyDown;
            internal SettingsToggle(Ajustes owner, bool checkbox)
            {
                this.owner = owner;
                this.checkbox = checkbox;
                motion = new SettingsMotion(owner);
                AccessibleRole = AccessibleRole.CheckButton;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            }
            protected override void OnCheckedChanged(EventArgs e)
            {
                base.OnCheckedChanged(e);
                if (motion == null) return;
                float target = Checked ? 1 : 0, from = position;
                if (checkbox || !Visible || !IsHandleCreated) { position = target; Invalidate(); }
                else motion.Start(t => { position = from + (target - from) * t; Invalidate(); });
            }
            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                if (square == null) return;
                int d = owner.ScalePx(checkbox ? 18 : 20), w = owner.ScalePx(checkbox ? 18 : 36);
                Rounded(square, new Rectangle((Width - w) / 2, (Height - d) / 2, w, d), owner.ScalePx(checkbox ? 4 : 10));
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { keyDown = false; base.OnLostFocus(e); Invalidate(); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space) { keyDown = true; Invalidate(); e.Handled = true; return; }
                base.OnKeyDown(e);
            }
            protected override void OnKeyUp(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space && Enabled)
                {
                    keyDown = false;
                    Invalidate();
                    e.Handled = true;
                    Checked = !Checked;
                    return;
                }
                base.OnKeyUp(e);
            }
            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                if (e.KeyChar == ' ') { e.Handled = true; return; }
                base.OnKeyPress(e);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(owner.card);
                if (square.PointCount == 0) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool pressed = Enabled && (keyDown || hover && Capture && (MouseButtons & MouseButtons.Left) != 0);
                if (!checkbox && !owner.highContrast)
                    using (var paint = new SolidBrush(MixSettings(owner.rule.Color, owner.sectionSelection.Color, Enabled ? position : 0)))
                        g.FillPath(paint, square);
                else g.FillPath(Checked && Enabled ? owner.marked : owner.unmarked, square);
                if (pressed && !owner.highContrast) g.FillPath(owner.sectionHover, square);
                if (!Checked || hover || !Enabled) g.DrawPath(owner.rule, square);
                if (!checkbox)
                {
                    int r = owner.ScalePx(7), travel = owner.ScalePx(8);
                    int x = Width / 2 + (int)((2 * position - 1) * travel), y = Height / 2;
                    using (var knob = new SolidBrush(owner.highContrast ? (Checked && Enabled ? SystemColors.HighlightText : SystemColors.WindowText)
                        : Enabled ? Color.White : owner.secondary))
                        g.FillEllipse(knob, x-r, y-r, 2*r, 2*r);
                }
                else if (Checked)
                {
                    int x = Width / 2, y = Height / 2, d = owner.ScalePx(4);
                    g.DrawLine(owner.tick, x - d, y, x - 1, y + d - 1);
                    g.DrawLine(owner.tick, x - 1, y + d - 1, x + d, y - d / 2);
                }
                if (Focused || pressed || hover && Enabled) g.DrawPath(owner.focusRing, square);
            }
            protected override void Dispose(bool disposing) { if (disposing) { motion.Dispose(); square.Dispose(); } base.Dispose(disposing); }
        }

        void FullRow(Control control)
        {
            int index = rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.Controls.Add(control, 0, index);
            rows.SetColumnSpan(control, 2);
        }

        void ShowAnimationDemo()
        {
            int effect = 0;
            var kinds = new ChoiceButton(this) { Size = new Size(ScalePx(150),ScalePx(30)),
                AccessibleName = "Efecto de la muestra", Margin = new Padding(0,0,ScalePx(8),0) };
            string[] effects = { "Minimizar", "Abrir", "Cerrar" };
            var selection = new DockSetting { Title = kinds.AccessibleName, Choices = effects,
                Read = () => effect, Apply = v => { effect = v; kinds.Text = effects[v]; } };
            kinds.Text = ChoiceText(selection);
            kinds.Click += (o,e) => OpenChoices(kinds,selection);
            var play = new ChoiceButton(this,false) { Size = new Size(ScalePx(166),ScalePx(30)),
                Text = "Reproducir muestra", Margin = Padding.Empty };
            FullRow(new Label { Text = "Muestra", ForeColor = secondary, Font = small, AutoSize = true,
                Margin = new Padding(0,ScalePx(16),0,ScalePx(6)) });
            var tools = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill };
            tools.Controls.Add(kinds);
            tools.Controls.Add(play);
            FullRow(tools);
            var demo = new AnimationDemo { Size = new Size(300, 130), AccessibleName = "Muestra de animación" };
            FullRow(demo);
            play.Click += (o, e) =>
            {
                var duration = options.FirstOrDefault(x => x.Key == "AnimGenieVel");
                int speed = duration == null ? 0 : duration.Read();
                demo.Play(effect, speed);
            };
        }

        void ShowIslandDemo()
        {
            FullRow(new Label { Text = "Vista previa", ForeColor = secondary, Font = small, AutoSize = true,
                Margin = new Padding(0, ScalePx(16), 0, ScalePx(6)) });
            Func<IslandStyle> read = () =>
            {
                var size = options.FirstOrDefault(x => x.Key == "IslaTamano");
                var eyes = options.FirstOrDefault(x => x.Key == "IslaOjos");
                var blink = options.FirstOrDefault(x => x.Key == "IslaParpadeo");
                var rest = options.FirstOrDefault(x => x.Key == "IslaReposo");
                var shine = options.FirstOrDefault(x => x.Key == "IslaBrillo");
                var glass = options.FirstOrDefault(x => x.Key == "IslaVidrio");
                var theme = options.FirstOrDefault(x => x.Key == "IslaTema");
                var width = options.FirstOrDefault(x => x.Key == "IslaAncho");
                var animations = options.FirstOrDefault(x => x.Key == "IslaAnimaciones");
                int themeValue = theme == null ? 0 : theme.Read();
                return new IslandStyle { Size = size == null ? 1 : size.Read(), Eyes = eyes == null ? 0 : eyes.Read(),
                    Width = width == null ? 1 : width.Read(), Animations = animations == null ? 1 : animations.Read(),
                    Blink = blink != null && IsAvailable(blink) && blink.Read() != 0,
                    Clock = rest != null && rest.Read() == 1, NoShine = shine != null && shine.Read() == 0,
                    Glass = glass != null && glass.Read() != 0,
                    Light = themeValue == 1 || themeValue == 2 && lightTheme };
            };
            FullRow(new IslandPreview(read) { Size = new Size(300, 130), AccessibleName = "Vista previa de la isla" });
        }

        TableLayoutPanel StorageCard()
        {
            var group = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
                BackColor = surface, Padding = new Padding(ScalePx(12)),
                Margin = new Padding(0, 0, 0, ScalePx(16)) };
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            group.Paint += (o, e) =>
            {
                using (var path = new GraphicsPath())
                {
                    Rounded(path, new RectangleF(0, 0, group.Width - 1, group.Height - 1), ScalePx(11));
                    PaintCard(e.Graphics, path);
                }
                int y = group.Padding.Top;
                var heights = group.GetRowHeights();
                for (int i = 0; i + 1 < heights.Length; i++)
                {
                    y += heights[i];
                    if (group.GetControlFromPosition(1, i) != null)
                        e.Graphics.DrawLine(cardBorder, group.Padding.Left, y, group.Width - group.Padding.Right, y);
                }
            };
            FullRow(group);
            return group;
        }

        void StorageRow(TableLayoutPanel group, Control label, Control action = null)
        {
            int index = group.RowCount++;
            group.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            group.Controls.Add(label, 0, index);
            if (action == null) group.SetColumnSpan(label, 2);
            else group.Controls.Add(action, 1, index);
            EventHandler fit = (o, e) =>
            {
                if (label.IsDisposed) return;
                int width = group.ClientSize.Width - group.Padding.Horizontal;
                if (action != null && group.ColumnStyles.Count == 2)
                    width = (int)(width * group.ColumnStyles[0].Width / 100f);
                width = Math.Max(1, width - label.Margin.Horizontal);
                if (label.MaximumSize.Width != width) label.MaximumSize = new Size(width, 0);
            };
            group.SizeChanged += fit;
            label.Disposed += (o, e) => group.SizeChanged -= fit;
            fit(group, EventArgs.Empty);
            if (label is TableLayoutPanel) label.BackColor = card;
        }

        Label StorageLabel(string text, bool detail)
        {
            return new Label { Text = text, AutoSize = true, Dock = DockStyle.Fill,
                ForeColor = detail ? secondary : ink, Font = detail ? small : body, BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, ScalePx(5), ScalePx(8), ScalePx(5)) };
        }

        ChoiceButton StorageButton(string text)
        {
            return new ChoiceButton(this, false) { Text = text, AccessibleName = text,
                Dock = DockStyle.Fill, Height = ScalePx(32), Margin = new Padding(0, ScalePx(3), 0, ScalePx(3)) };
        }

        void ShowStorage()
        {
            var overview = StorageCard();
            var volume = StorageLabel("Volumen de MacDock", false);
            var summary = StorageLabel("Consultando el almacenamiento…", true);
            var usage = new ProgressBar { Height = ScalePx(16), Dock = DockStyle.Top, Visible = false,
                Margin = new Padding(0, ScalePx(4), 0, ScalePx(4)), AccessibleName = "Porcentaje de espacio usado" };
            var reload = StorageButton("Actualizar");
            var windows = StorageButton("Abrir Windows");
            StorageRow(overview, volume, reload);
            StorageRow(overview, usage);
            StorageRow(overview, summary);
            StorageRow(overview, StorageLabel("Configuración de almacenamiento", false), windows);

            var cleanup = StorageCard();
            var log = StorageLabel("Registros y caché de letras", false);
            var bin = StorageLabel("Papelera", false);
            var clean = StorageButton("Limpiar…");
            var trash = StorageButton("Vaciar…");
            clean.AccessibleName = "Limpiar registros y caché de letras";
            trash.AccessibleName = "Vaciar todas las papeleras";
            StorageRow(cleanup, StorageLabel("Limpieza manual", false));
            StorageRow(cleanup, log, clean);
            StorageRow(cleanup, bin, trash);
            StorageRow(cleanup, StorageLabel(lastCleanupUtc == 0 ? "Última limpieza: sin registro en esta sesión."
                : "Última limpieza de esta sesión: " + new DateTime(lastCleanupUtc, DateTimeKind.Utc).ToLocalTime().ToString("g"),
                true));
            windows.Click += (o, e) => OpenWindowsPage("ms-settings:storagesense", summary);
            reload.Click += (o, e) => SelectSection();
            clean.Click += (o, e) =>
            {
                if (MessageBox.Show(this, "¿Borrar el registro anterior y la caché de letras? El registro actual se conservará.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                RunStorageWrite(() =>
                {
                    var path = Path.GetDirectoryName(configPath);
                    StorageInfo.DeleteOldLog(path);
                    Lyrics.Clear(path);
                    return true;
                }, summary, reload, clean, trash);
            };
            trash.Click += (o, e) =>
            {
                if (MessageBox.Show(this, "¿Vaciar todas las papeleras? No podrás recuperar sus elementos.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                RunStorageWrite(() =>
                {
                    const int noConfirmation = 1;
                    int result = N.SHEmptyRecycleBin(IntPtr.Zero, null, noConfirmation);
                    if (result == unchecked((int)0x800704C7) || result == unchecked((int)0x80004004)) return false;
                    if (result != 0) Marshal.ThrowExceptionForHR(result);
                    return result == 0;
                }, summary, reload, clean, trash);
            };
            reload.Enabled = clean.Enabled = trash.Enabled = false;
            if (storageWrite) { summary.Text = "Esperando a que termine la operación…"; return; }

            var token = StartSectionRead();
            string directory = Path.GetDirectoryName(configPath);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (token.IsCancellationRequested) return;
                StorageInfo data = StorageInfo.Read(directory, token);
                if (token.IsCancellationRequested) return;
                PostToWindow(() =>
                {
                    if (token.IsCancellationRequested || summary.IsDisposed) return;
                    if (data.VolumeName != null) volume.Text = data.VolumeName;
                    summary.Text = data.VolumeText;
                    log.Text = data.LogText;
                    bin.Text = data.BinText;
                    if (data.UsedPercent.HasValue)
                    {
                        usage.Value = data.UsedPercent.Value;
                        usage.AccessibleDescription = data.UsedPercent.Value + " % usado";
                        usage.Visible = true;
                    }
                    reload.Enabled = true;
                    clean.Enabled = data.HasOldLog || data.HasLyrics;
                    trash.Enabled = data.HasTrash;
                });
            });
        }

        void ShowCenterDemo()
        {
            if (highContrast) return;
            var preview = new PictureBox { Size = new Size(ScalePx(220), ScalePx(230)),
                SizeMode = PictureBoxSizeMode.CenterImage, TabStop = false, AccessibleRole = AccessibleRole.Graphic,
                Margin = new Padding(0, ScalePx(12), 0, 0) };
            preview.Disposed += (o, e) =>
            {
                if (preview.Image != null) preview.Image.Dispose();
                if (centerRenderer != null) { centerRenderer.Dispose(); centerRenderer = null; }
            };
            centerPreview = preview;
            FullRow(preview);
            RefreshCenterPreview();
        }

        ControlCenter centerRenderer;
        Tuple<bool, bool, bool, int> centerRendererKey;

        int CenterPreviewValue(string key, int fallback)
        {
            int row = shownOptions.FindIndex(o => o.Key == key);
            if (row < 0) return fallback;
            var slider = SliderIn(rows.GetControlFromPosition(1, shownRows[row]));
            return slider == null ? shownOptions[row].Read() : slider.Value;
        }

        void RefreshCenterPreview()
        {
            if (centerPreview == null || centerPreview.IsDisposed) return;
            var style = options.FirstOrDefault(o => o.Key == "CentroEstilo");
            bool capsules = style != null && style.Read() == 1;
            var glassOption = options.FirstOrDefault(o => o.Key == "CentroVidrio");
            bool glass = capsules && (glassOption == null || glassOption.Read() != 0);
            int intensity = glass ? CenterPreviewValue("CentroVidrioIntensidad", 65) : 65;
            int blur = glass ? CenterPreviewValue("CentroVidrioDesenfoque", 35) : 35;
            var renderKey = Tuple.Create(capsules, lightTheme, glass, windowDpi);
            if (centerRenderer == null || !Equals(centerRendererKey, renderKey))
            {
                if (centerRenderer != null) centerRenderer.Dispose();
                centerRenderer = ControlCenter.CreateSettingsPreview(capsules, lightTheme, windowDpi / 96f, glass, intensity, blur);
                centerRendererKey = renderKey;
            }
            var key = Tuple.Create(renderKey, intensity, blur, centerPreview.Size);
            if (Equals(centerPreview.Tag, key)) return;
            var image = centerRenderer.RenderSettingsPreview(centerPreview.Size, intensity, blur);
            var previous = centerPreview.Image;
            centerPreview.Image = image;
            centerPreview.Tag = key;
            centerPreview.AccessibleName = capsules ? "Vista previa: Cápsulas" : "Vista previa: Clásico";
            if (previous != null) previous.Dispose();
        }

        void OpenWindowsPage(string page, Label status)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { using (Process.Start(page)) { } }
                catch { PostToWindow(() => { if (!status.IsDisposed) status.Text = "No se pudo abrir la configuración de Windows."; }); }
            });
        }

        void RunStorageWrite(Func<bool> action, Label summary, params Button[] buttons)
        {
            if (storageWrite) return;
            storageWrite = true;
            foreach (var button in buttons) button.Enabled = false;
            summary.Text = "Esperando a que termine la operación…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Exception error = null;
                bool completed = false;
                try { completed = action(); }
                catch (Exception ex) { error = ex; }
                PostToWindow(() =>
                {
                    storageWrite = false;
                    if (completed) lastCleanupUtc = DateTime.UtcNow.Ticks;
                    if ((string)sections.SelectedItem != "Almacenamiento") return;
                    if (error != null) MessageBox.Show(this, "No se pudo completar la operación.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    if (!IsDisposed) SelectSection();
                });
            });
        }

        void PostToWindow(Action action)
        {
            try { BeginInvoke(new Action(() => { if (!IsDisposed) action(); })); }
            catch (InvalidOperationException) { }
        }

        CancellationToken StartSectionRead()
        {
            sectionJob = new CancellationTokenSource();
            return sectionJob.Token;
        }

        void CancelSectionRead()
        {
            if (sectionJob == null) return;
            sectionJob.Cancel();
            sectionJob.Dispose();
            sectionJob = null;
        }

        static bool IsAvailable(DockSetting option) { return option.Available == null || option.Available(); }

        static SettingsSlider SliderIn(Control control) { return control as SettingsSlider; }

        void SetTextRow(int index, Control control, bool show)
        {
            rows.RowStyles[index].Height = show ? (int)control.Tag : 0;
            rows.GetControlFromPosition(0, index).Visible = show;
            control.Visible = show;
        }

        void Apply(DockSetting option, int value)
        {
            if (updating || !IsAvailable(option)) return;
            try { option.Apply(value); }
            catch (Exception ex)
            {
                System.Threading.ThreadPool.QueueUserWorkItem(_ => Program.Log(ex));
                MessageBox.Show(this, "No se pudo aplicar el ajuste. Archivo de configuración:\n" +
                    configPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (!IsDisposed) RefreshValues();
        }

        internal void RefreshValues()
        {
            updating = true;
            try
            {
                int i = 0;
                foreach (var option in shownOptions)
                {
                    int row = shownRows[i++];
                    if (option.Key == "IslaTema" && rows.GetControlFromPosition(0, row).Controls.OfType<SettingsRadios>().Any())
                    {
                        var tiles = rows.GetControlFromPosition(0, row).Controls.OfType<SettingsRadios>().Single();
                        tiles.Enabled = IsAvailable(option);
                        tiles.SelectedIndex = ThemeTile(option.Read());
                        continue;
                    }
                    Control control = rows.GetControlFromPosition(1, row);
                    if (control != null)
                    {
                        bool available = IsAvailable(option);
                        if (option.ReadText != null) SetTextRow(row, control, available);
                        else control.Enabled = available;
                    }
                    if (option.OrderButtons && control != null)
                    {
                        int priority = option.Read();
                        control.Controls[0].Enabled = priority != 1;
                        control.Controls[1].Enabled = priority != 0;
                    }
                    var check = control as CheckBox;
                    if (check != null) check.Checked = option.Read() != 0;
                    var slider = SliderIn(control);
                    if (slider != null) slider.Value = option.Read();
                    var radios = control as SettingsRadios;
                    if (radios != null) radios.SelectedIndex = option.Read();
                    var selector = control as Button;
                    if (selector != null && option.ButtonText == null) selector.Text = ChoiceText(option);
                }
                RefreshCenterPreview();
            }
            finally { updating = false; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Alt | Keys.Left) || keyData == (Keys.Alt | Keys.Right))
            {
                Navigate(keyData == (Keys.Alt | Keys.Left) ? -1 : 1);
                return true;
            }
            if (keyData == Keys.Escape && choiceMenu != null)
            {
                var source = choiceSource;
                CloseChoices();
                if (source != null && !source.IsDisposed) source.Focus();
                return true;
            }
            if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
            if (keyData == Keys.Escape)
            {
                if (search.TextLength > 0) { search.Clear(); search.Focus(); }
                else Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (storageWrite && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) EndCategoryFade();
            if (disposing) CloseChoices();
            if (disposing) CancelSectionRead();
            if (disposing && !IsDisposed) Font = null;
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (var icon in sectionIcons) if (icon != null) icon.Dispose();
                selectionPath.Dispose(); selectionFocus.Dispose(); sectionRing.Dispose(); choiceFill.Dispose();
                groupSelection.Dispose(); groupFocus.Dispose();
                sectionBackground.Dispose(); sectionSelection.Dispose(); sectionHover.Dispose();
                searchPath.Dispose(); magnifier.Dispose(); searchFill.Dispose(); searchInk.Dispose(); focusRing.Dispose();
                optionCard.Dispose(); cardFill.Dispose(); cardBorder.Dispose(); unmarked.Dispose(); marked.Dispose(); rule.Dispose(); tick.Dispose();
                body.Dispose(); strongBody.Dispose(); heading.Dispose(); small.Dispose();
            }
        }
    }

    sealed class AnimationDemo : Control
    {
        readonly Bitmap sample = new Bitmap(132, 68);
        readonly Stopwatch clock = new Stopwatch();
        readonly ImageAttributes opacity = new ImageAttributes();
        readonly ColorMatrix colors = new ColorMatrix();
        System.Windows.Forms.Timer timer;
        int kind, duration;

        internal AnimationDemo()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            using (var g = Graphics.FromImage(sample))
            using (var paper = new SolidBrush(SystemColors.Window))
            using (var edge = new Pen(SystemColors.WindowFrame))
            {
                g.FillRectangle(paper, 0, 0, 132, 68);
                g.DrawRectangle(edge, 0, 0, 131, 67);
                for (int y = 20; y <= 50; y += 10) g.DrawLine(edge, 13, y, y == 50 ? 75 : 118, y);
            }
        }

        internal void Play(int effect, int speed)
        {
            Stop();
            kind = effect;
            duration = kind == 0 ? WindowAnimationConfig.DurationForGenie(speed - 1) :
                kind == 1 ? AnimationShape.OpenDuration : AnimationShape.CloseDuration;
            timer = new System.Windows.Forms.Timer { Interval = 16 };
            timer.Tick += (o, e) =>
            {
                if (clock.ElapsedMilliseconds >= duration) Stop();
                Invalidate();
            };
            clock.Restart();
            timer.Start();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float t = timer == null ? 0 : Math.Min(1f, (float)clock.Elapsed.TotalMilliseconds / duration);
            var bounds = new Rectangle(Math.Max(0, (Math.Min(320, Width) - 132) / 2), 6, 132, 68);
            var target = new Point(bounds.X + 66, Math.Min(190, Height - 14));
            e.Graphics.FillRectangle(SystemBrushes.Highlight, target.X - 11, target.Y, 22, 8);
            if (timer == null) { e.Graphics.DrawImageUnscaled(sample, bounds.X, bounds.Y); return; }
            if (kind == 0)
            {
                WindowAnimationManager.RenderGenie(e.Graphics, sample, bounds, target, AnimationShape.EaseInOut(t), bounds.Location);
                return;
            }
            bool opening = kind == 1;
            var r = AnimationShape.Scale(bounds, AnimationShape.ScaleAt(opening, t));
            r.Offset(bounds.Location);
            colors.Matrix33 = AnimationShape.AlphaAt(opening, t) / 255f;
            opacity.SetColorMatrix(colors);
            e.Graphics.DrawImage(sample, r, 0, 0, sample.Width, sample.Height, GraphicsUnit.Pixel, opacity);
        }

        void Stop()
        {
            if (timer == null) return;
            timer.Dispose();
            timer = null;
            clock.Stop();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Stop(); sample.Dispose(); opacity.Dispose(); }
            base.Dispose(disposing);
        }
    }

    sealed class VolumeIndicator : Form
    {
        const int Side = 190, PaddingPx = 10, CanvasSide = Side + 2 * PaddingPx, FadeMs = 150;
        readonly RenderSurface surface = new RenderSurface(true);
        readonly GraphicsPath panel = new GraphicsPath(), border = new GraphicsPath(), speaker = new GraphicsPath(), track = new GraphicsPath();
        readonly GraphicsPath[] shadow = { new GraphicsPath(), new GraphicsPath(), new GraphicsPath() };
        readonly GraphicsPath[] waves = { new GraphicsPath(), new GraphicsPath(), new GraphicsPath() };
        readonly SolidBrush[] shade = { new SolidBrush(Color.FromArgb(12, 0, 0, 0)), new SolidBrush(Color.FromArgb(18, 0, 0, 0)),
            new SolidBrush(Color.FromArgb(26, 0, 0, 0)) };
        readonly SolidBrush tint = new SolidBrush(Color.FromArgb(224,32,32,34)),
            opaqueTint = new SolidBrush(Color.FromArgb(32,32,34));
        readonly SolidBrush icon = new SolidBrush(Color.FromArgb(216,216,230)),
            filled = new SolidBrush(Color.FromArgb(215,220,232)),
            empty = new SolidBrush(Color.FromArgb(86,119,135,164)),
            rail = new SolidBrush(Color.FromArgb(168,8,12,25));
        readonly Pen inner = new Pen(Color.FromArgb(20,255,255,255)),
            stroke = new Pen(Color.FromArgb(216,216,230),4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        readonly Stopwatch fade = new Stopwatch();
        System.Windows.Forms.Timer expiry;
        Rectangle monitor;
        int style, position, duration = 1500, dockEdge;
        float scale = 1f, level;
        bool silenced, translucent;

        internal VolumeIndicator()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Geometry(panel, new RectangleF(10,10,Side,Side), 34);
            Geometry(border, new RectangleF(11,11,Side-2,Side-2), 33);
            Geometry(track, new RectangleF(29,165,152,8), 4);
            for (int i=0;i<shadow.Length;i++)
            {
                int inset = i*3;
                Geometry(shadow[i], new RectangleF(inset,4+inset,210-2*inset,206-2*inset), 41-inset);
                int radius = 18+i*13;
                waves[i].AddArc(109-radius, 94-radius, radius*2, radius*2, -50, 100);
            }
            speaker.AddPolygon(new[] { new Point(68,84),new Point(82,84),new Point(101,69),new Point(104,71),
                new Point(104,116),new Point(101,119),new Point(82,104),new Point(68,104),new Point(65,101),new Point(65,87) });
        }

        static void Geometry(GraphicsPath path, RectangleF r, float radius)
        {
            float d = radius * 2;
            path.AddArc(r.X,r.Y,d,d,180,90); path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x80 | 0x80000 | 0x20;
                return parameters;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) { m.Result = new IntPtr(-1); return; }
            base.WndProc(ref m);
        }

        internal void ShowLevel(float value, bool muted, Rectangle area, int edge, float dpiScale, bool transparency)
        {
            level = Math.Max(0,Math.Min(1,value));
            silenced = muted;
            translucent = transparency;
            AccessibleName = muted ? "Silenciado" : "Volumen: " + (int)Math.Round(level*100) + "%";
            monitor = area;
            dockEdge = edge;
            scale = dpiScale > 0 ? dpiScale : 1;
            var location = Placement();
            int size = (int)Math.Round(CanvasSide*scale);
            Bounds = new Rectangle(location,new Size(size,size));
            if (!IsHandleCreated) CreateHandle();
            if (!DrawFrame(location)) { Dispose(); return; }
            if (!Visible) Show();
            ArmExpiry();
        }

        internal void Configure(int appearance, int placement, int milliseconds)
        {
            bool changed = style != appearance || position != placement || duration != milliseconds;
            style = appearance;
            position = placement;
            duration = milliseconds;
            if (changed && Visible && !monitor.IsEmpty)
            {
                if (DrawFrame(Placement())) ArmExpiry();
                else Dispose();
            }
        }

        Point Placement()
        {
            int size = (int)Math.Round(CanvasSide*scale);
            int x = monitor.Left + (monitor.Width-size)/2;
            int y = position == 1 ? monitor.Top+(monitor.Height-size)/2 :
                dockEdge-(int)Math.Round((Side+PaddingPx+16)*scale);
            return new Point(Math.Max(monitor.Left,x), Math.Max(monitor.Top,y));
        }

        bool DrawFrame(Point at)
        {
            int size = (int)Math.Round(CanvasSide*scale);
            var g = surface.Prepare(size,size);
            if (g == null) return false;
            g.Clear(Color.Transparent);
            g.ResetTransform();
            g.ScaleTransform(scale,scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i=0;i<shadow.Length;i++) g.FillPath(shade[i],shadow[i]);
            g.FillPath(translucent ? tint : opaqueTint,panel);
            g.DrawPath(inner,border);
            g.FillPath(icon,speaker);
            int count = silenced ? 0 : (int)Math.Ceiling(level*3);
            for(int i=0;i<count;i++) g.DrawPath(stroke,waves[i]);
            if (silenced) g.DrawLine(stroke,65,66,134,122);
            g.FillPath(rail,track);
            g.SetClip(track);
            if (style == 0)
            {
                int active = silenced ? 0 : Math.Min(16,(int)Math.Ceiling(level*16-0.0001f));
                for(int i=0;i<16;i++) g.FillRectangle(i<active?filled:empty,29+i*9.5f,165,8,8);
            }
            else if (!silenced) g.FillRectangle(filled,29,165,152*level,8);
            g.ResetClip();
            return surface.Present(this,at.X,at.Y,255);
        }

        void ArmExpiry()
        {
            if (expiry == null)
            {
                expiry = new System.Windows.Forms.Timer();
                expiry.Tick += Expire;
            }
            expiry.Stop();
            fade.Reset();
            expiry.Interval = duration;
            expiry.Start();
        }

        void Expire(object sender, EventArgs e)
        {
            if (!fade.IsRunning)
            {
                if (!Ui.ClientAreaAnimation) { Dispose(); return; }
                fade.Start(); expiry.Interval = 15; return;
            }
            double elapsed = fade.Elapsed.TotalMilliseconds;
            Point at = Placement();
            if (elapsed >= FadeMs || !surface.Present(this,at.X,at.Y,(byte)(255*(1-elapsed/FadeMs)))) Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && expiry != null) { expiry.Dispose(); expiry = null; }
            if (disposing)
            {
                surface.Dispose(); panel.Dispose(); border.Dispose(); speaker.Dispose(); track.Dispose();
                for(int i=0;i<shadow.Length;i++) { shadow[i].Dispose(); shade[i].Dispose(); waves[i].Dispose(); }
                tint.Dispose(); opaqueTint.Dispose(); icon.Dispose(); filled.Dispose(); empty.Dispose(); rail.Dispose(); inner.Dispose(); stroke.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    sealed class StorageInfo
    {
        internal string VolumeName, VolumeText, BinText, LogText;
        internal bool HasOldLog, HasTrash, HasLyrics;
        internal int? UsedPercent;

        internal static StorageInfo Read(string directory, CancellationToken token)
        {
            var info = new StorageInfo();
            string volume = "No se pudo consultar el volumen de MacDock.";
            string bin = "No se pudo consultar la Papelera.";
            string log = "Sin registro anterior de MacDock.";
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(directory));
                if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                {
                    long total = drive.TotalSize;
                    if (total > 0)
                    {
                        long free = Math.Max(0, Math.Min(total, drive.TotalFreeSpace));
                        long used = total - free;
                        info.VolumeName = "Unidad " + drive.Name.TrimEnd('\\');
                        volume = FileOps.HumanSize(used) + " usados de " + FileOps.HumanSize(total) + "\n" +
                            FileOps.HumanSize(free) + " libres";
                        info.UsedPercent = (int)Math.Round(100 * used / (double)total);
                    }
                }
            }
            catch { }
            if (token.IsCancellationRequested) return info;
            try
            {
                var data = new N.SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(N.SHQUERYRBINFO)) };
                if (N.SHQueryRecycleBin(null, ref data) == 0 && data.i64Size >= 0 && data.i64NumItems >= 0)
                {
                    info.HasTrash = data.i64NumItems > 0;
                    bin = "Papelera: " + data.i64NumItems + " elementos, " + FileOps.HumanSize(data.i64Size);
                }
            }
            catch { }
            if (token.IsCancellationRequested) return info;
            try
            {
                string path = OldLog(directory);
                if (path != null)
                {
                    info.HasOldLog = true;
                    log = "Registro anterior de MacDock: " + FileOps.HumanSize(new FileInfo(path).Length);
                }
            }
            catch { log = "No se pudo consultar el registro anterior."; }
            try { info.HasLyrics = Lyrics.HasCache(directory); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            info.VolumeText = volume;
            info.BinText = bin;
            info.LogText = log + (info.HasLyrics ? "\nHay letras guardadas en caché." : "");
            return info;
        }

        static string OldLog(string directory)
        {
            for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
                if ((File.GetAttributes(dir.FullName) & FileAttributes.ReparsePoint) != 0) return null;
            string path = Path.Combine(directory, "error.log.old");
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0 ? path : null;
            }
            catch (FileNotFoundException) { return null; }
        }

        internal static void DeleteOldLog(string directory)
        {
            string path = OldLog(directory);
            if (path != null) File.Delete(path);
        }
    }
}
