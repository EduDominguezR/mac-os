using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MacDock
{
    // "Finder": explorador de archivos propio con estilo Mac. Solo gasta memoria mientras esta abierto.
    class Finder : Form
    {
        public static Finder Current;
        static int defaultView;
        static bool defaultHidden;

        internal static void SetDefaultView(int view)
        {
            defaultView = view;
            if (Current != null && !Current.IsDisposed) Current.ApplyDefaultView();
        }

        internal static void SetDefaultHidden(bool hidden)
        {
            defaultHidden = hidden;
            if (Current == null || Current.IsDisposed || Current.showDot == hidden) return;
            Current.showDot = hidden;
            if (Current.searchMode && Current.tagFilter < 0) Current.StartSearch();
            else Current.Reload();
        }

        void ApplyDefaultView()
        {
            if (defaultView == 2) SetColumns();
            else if (defaultView == 3) SetGallery();
            else SetView(defaultView == 1 ? View.Details : View.LargeIcon);
        }

        public static void OpenOrFocus(bool light, float s, string path = null)
        {
            if (Current != null && !Current.IsDisposed)
            {
                if (Current.WindowState == FormWindowState.Minimized) Current.WindowState = FormWindowState.Normal;
                Ui.KeepOnScreen(Current);
                Current.Activate(); N.SetForegroundWindow(Current.Handle);
                if (path != null) Current.Navigate(path, true);
                return;
            }
            Current = new Finder(light, s);
            Current.FormClosed += (o, e) => { Current = null; GC.Collect(); };
            Current.Show();
            Current.Navigate(path ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), true);
            if (defaultView != 0) Current.ApplyDefaultView();
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] static extern IntPtr SendMessageStr(IntPtr h, int msg, IntPtr w, string l);

        class SideItem
        {
            public string Title, Path, Glyph;
            public bool Favorite, Missing;
            public override string ToString() { return Title; }
        }

        float s; bool light;
        Color bg, side, fg, sub, line;
        Panel topBar, pathBar;
        ListBox sideBar;
        ListView list;
        FlowLayoutPanel columns;
        Panel gallery;
        PictureBox galleryImage;
        Label galleryInfo;
        string galleryPath, cachedGalleryPath;
        Image cachedGalleryImage;
        int galleryRequest;
        bool galleryWorking, gallerySelectionQueued;
        volatile int columnRequest;
        bool settingColumnSelection;
        TextBox search;
        ImageList bigImgs, smallImgs;
        string current = "";
        bool searchMode, suppressFilter, showDot = defaultHidden, renaming;
        Panel filterBar;
        bool filtersShown, searching;
        int typeIndex, dateIndex, scopeIndex;
        volatile int searchRequest;
        readonly object searchWalkLock = new object();
        RectangleF rTypePill, rDatePill, rScopePill, rRunPill, rCancelPill;
        static readonly string[] TypeLabels = { "Todo tipo", "Carpetas", "Imágenes", "Documentos", "Audio", "Vídeo", "Código" };
        static readonly string[] DateLabels = { "Cualquier fecha", "Últimas 24 horas", "Últimos 7 días", "Últimos 30 días", "Este año" };
        static readonly string[] ScopeLabels = { "Carpeta y subcarpetas", "Solo esta carpeta" };
        List<string> back = new List<string>(), fwd = new List<string>();
        List<SideItem> sideItems = new List<SideItem>();
        const int FavoriteLimit = 30;
        static Task favoriteWrite;
        bool favoritesReady, savingFavorites;
        SideItem draggedFavorite, activeFavoriteDrag;
        Rectangle dragStart;
        long nextDragScroll;
        Font sideGlyph, sideHeader;
        StringFormat sideText;
        SolidBrush sideInk, sideMuted, sideAccent, sideHoverBrush, sideSurface;
        GraphicsPath sideHighlight;
        RectangleF rBack, rFwd, rIcons, rList, rSort;
        List<KeyValuePair<RectangleF, string>> crumbs = new List<KeyValuePair<RectangleF, string>>();
        int loadSeq;
        static readonly string[] TagNames = { "Roja", "Naranja", "Verde", "Azul", "Violeta" };
        static readonly Color[] TagLight = { Color.Maroon, Color.SaddleBrown, Color.DarkGreen, Color.Navy, Color.Purple };
        static readonly Color[] TagDark = { Color.LightCoral, Color.PeachPuff, Color.LightGreen, Color.LightSkyBlue, Color.Plum };
        Dictionary<string, int> tags;
        static Task tagWrite;
        static readonly object TagStorageLock = new object();
        bool tagBusy;
        int tagFilter = -1, tagQuery;
        string statusText = "";
        Font fUi, fUiSemi, fSmall;
        Icon appIcon;

        Finder(bool lightTheme, float scale)
        {
            var anchor = Cursor.Position;
            light = lightTheme; s = Ui.ScaleAt(anchor, scale);
            bg = light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(30, 30, 34);
            side = light ? Color.FromArgb(240, 240, 244) : Color.FromArgb(38, 38, 43);
            fg = Ui.Text(light);
            sub = Ui.Secondary(light);
            line = light ? Color.FromArgb(222, 222, 226) : Color.FromArgb(52, 52, 58);
            fUi = new Font(UiFont.Reg, 9.75f); fUiSemi = new Font(UiFont.Semi, 11f); fSmall = new Font(UiFont.Reg, 8.75f);

            Text = "Finder"; BackColor = side; ForeColor = fg; Font = fUi; KeyPreview = true; FormBorderStyle = FormBorderStyle.None; Padding = new Padding(3);
            appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Icon = appIcon;
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.FromPoint(anchor).WorkingArea;
            int w = Math.Min(Math.Max(1, wa.Width - 80), (int)(1060 * s)), h = Math.Min(Math.Max(1, wa.Height - 80), (int)(660 * s));
            Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
            MinimumSize = new Size(Math.Min(wa.Width, (int)(560 * s)), Math.Min(wa.Height, (int)(360 * s)));

            // --- barra superior ---
            topBar = new DoubleBufferedPanel { Dock = DockStyle.Top, Height = (int)(50 * s), BackColor = side };
            topBar.Paint += PaintTop; topBar.MouseUp += TopClick;
            topBar.MouseDown += (o, e) =>
            {
                if (e.Button != MouseButtons.Left || e.Clicks > 1) return;
                var lp = LightsPos;
                if (TrafficLights.Hit(e.Location, lp.X, lp.Y, s) >= 0 || rBack.Contains(e.Location) || rFwd.Contains(e.Location) || rIcons.Contains(e.Location) || rList.Contains(e.Location) || rSort.Contains(e.Location) || e.X > search.Left - 30 * s) return;
                Borderless.BeginDrag(this);
            };
            topBar.MouseDoubleClick += (o, e) => { var lp = LightsPos; if (TrafficLights.Hit(e.Location, lp.X, lp.Y, s) < 0 && e.X < search.Left - 90 * s) Borderless.ToggleMax(this); };
            topBar.MouseMove += (o, e) => { var lp = LightsPos; int hh = new RectangleF(lp.X - 4 * s, lp.Y - 4 * s, TrafficLights.Width(s) + 8 * s, TrafficLights.D(s) + 8 * s).Contains(e.Location) ? 1 : -1; if (hh != lightsHover) { lightsHover = hh; topBar.Invalidate(); } };
            topBar.MouseLeave += (o, e) => { if (lightsHover != -1) { lightsHover = -1; topBar.Invalidate(); } };
            search = new TextBox { BorderStyle = BorderStyle.None, BackColor = light ? Color.FromArgb(226, 226, 232) : Color.FromArgb(56, 56, 62), ForeColor = fg, Font = fUi };
            search.Width = (int)(200 * s);
            search.TextChanged += (o, e) => { if (!searchMode && !suppressFilter) ApplyFilter(); topBar.Invalidate(); };
            search.KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; StartSearch(); }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    if (searching) { CancelSearch(); return; }
                    search.Text = ""; if (searchMode) Navigate(current, false); list.Focus();
                }
                else if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; list.Focus(); if (list.Items.Count > 0 && list.SelectedIndices.Count == 0) list.Items[0].Selected = true; }
            };
            topBar.Controls.Add(search);
            search.HandleCreated += (o, e) => SendMessageStr(search.Handle, 0x1501, new IntPtr(1), "Buscar  (Enter: en subcarpetas)");
            topBar.Resize += (o, e) => PlaceSearch();

            // --- barra lateral ---
            sideBar = new ListBox { Dock = DockStyle.Left, Width = (int)(196 * s), BackColor = side,
                ForeColor = fg, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = (int)(32 * s), IntegralHeight = false, AccessibleName = "Favoritos y ubicaciones" };
            sideGlyph = new Font("Segoe MDL2 Assets", 13 * s, FontStyle.Regular, GraphicsUnit.Pixel);
            sideHeader = new Font(UiFont.Semi, 8.5f);
            sideText = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center };
            sideInk = new SolidBrush(fg);
            sideMuted = new SolidBrush(light ? Color.FromArgb(96, 96, 104) : sub);
            sideAccent = new SolidBrush(Ui.Accent);
            sideHoverBrush = new SolidBrush(Ui.Hover(light));
            sideSurface = new SolidBrush(side);
            sideBar.ClientSizeChanged += (o, e) => ResizeSideHighlight();
            ResizeSideHighlight();
            sideBar.DrawItem += PaintSide;
            sideBar.MouseUp += SideClick;
            sideBar.MouseDown += (o, e) =>
            {
                draggedFavorite = e.Button == MouseButtons.Left && favoritesReady && !savingFavorites ? SideAt(e.Location) : null;
                if (draggedFavorite != null && !draggedFavorite.Favorite) draggedFavorite = null;
                Size size = SystemInformation.DragSize;
                dragStart = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
            };
            sideBar.MouseMove += (o, e) =>
            {
                SideMove(sideBar.IndexFromPoint(e.Location));
                if (draggedFavorite == null || e.Button != MouseButtons.Left || dragStart.Contains(e.Location)) return;
                var item = draggedFavorite;
                draggedFavorite = null;
                activeFavoriteDrag = item;
                nextDragScroll = 0;
                try { sideBar.DoDragDrop(new DataObject("MacDock.Finder.Favorite", ""), DragDropEffects.Move); }
                finally { activeFavoriteDrag = null; }
            };
            sideBar.MouseLeave += (o, e) => SideMove(-1);
            sideBar.KeyDown += (o, e) =>
            {
                var it = sideBar.SelectedItem as SideItem;
                if (it == null || it.Path == null) return;
                if (e.KeyCode == Keys.Enter) OpenSide(it);
                else if (e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10))
                    SideMenu(it, sideBar.GetItemRectangle(sideBar.SelectedIndex).Location);
                else return;
                e.SuppressKeyPress = true;
            };
            sideBar.AllowDrop = true;
            sideBar.DragOver += (o, e) => SideDrop(e, false);
            sideBar.DragDrop += (o, e) => SideDrop(e, true);

            // --- barra de ruta (abajo) ---
            pathBar = new DoubleBufferedPanel { Dock = DockStyle.Bottom, Height = (int)(28 * s), BackColor = side };
            pathBar.Paint += PaintPath; pathBar.MouseUp += PathClick;
            pathBar.MouseMove += PathMove;

            // --- lista de archivos ---
            bigImgs = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size((int)(64 * s), (int)(64 * s)) };
            smallImgs = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size((int)(20 * s), (int)(20 * s)) };
            list = new ListView
            {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = bg, ForeColor = fg, Font = fUi,
                LargeImageList = bigImgs, SmallImageList = smallImgs, View = View.LargeIcon, LabelEdit = true,
                AllowDrop = true, FullRowSelect = true, HideSelection = false, MultiSelect = true, ShowItemToolTips = true
            };
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(list, true, null);
            list.Columns.Add("Nombre", (int)(340 * s)); list.Columns.Add("Fecha de modificación", (int)(160 * s));
            list.Columns.Add("Tipo", (int)(140 * s)); list.Columns.Add("Tamaño", (int)(90 * s), HorizontalAlignment.Right);
            list.Columns.Add("Etiquetas", (int)(132 * s));
            list.ItemActivate += (o, e) => OpenSelected();
            list.KeyDown += ListKeyDown;
            list.BeforeLabelEdit += (o, e) => renaming = true;
            list.AfterLabelEdit += AfterRename;
            list.ItemDrag += (o, e) => { var paths = SelectedPaths(); if (paths.Count > 0) { var d = new DataObject(); var sc = new System.Collections.Specialized.StringCollection(); sc.AddRange(paths.ToArray()); d.SetFileDropList(sc); list.DoDragDrop(d, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); } };
            list.DragOver += (o, e) => { e.Effect = DropEffect(e, DropTarget(e)); };
            list.DragDrop += (o, e) => DoDrop(e, DropTarget(e));
            list.MouseUp += (o, e) => { if (e.Button == MouseButtons.Right) ShowContext(list.HitTest(e.Location).Item, e.Location); };
            list.ColumnClick += (o, e) => SortBy(e.Column);
            list.SelectedIndexChanged += (o, e) =>
            {
                UpdateStatus();
                if (gallery == null || gallerySelectionQueued) return;
                gallerySelectionQueued = true;
                BeginInvoke(new Action(() => { gallerySelectionQueued = false; UpdateGallery(); }));
            };
            list.HandleCreated += (o, e) => ThemeList();

            var sep = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = line };
            filterBar = new DoubleBufferedPanel { Dock = DockStyle.Top, Height = (int)(36 * s), BackColor = side, Visible = false };
            filterBar.Paint += PaintFilters; filterBar.MouseUp += FilterClick;
            Controls.Add(list); Controls.Add(sep); Controls.Add(sideBar); Controls.Add(filterBar); Controls.Add(pathBar); Controls.Add(topBar);
            Shown += (o, e) => { BuildSidebar(); LoadTags(); };
            PlaceSearch();
        }

        class DoubleBufferedPanel : Panel { public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; } }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.Style |= 0x20000 | 0x10000 | 0x80000; cp.ClassStyle |= 0x20000; return cp; }   // minimizar/maximizar/menu + sombra
        }

        protected override void WndProc(ref Message m)
        {
            if (Borderless.HitTest(this, ref m, (int)(6 * s))) return;
            base.WndProc(ref m);
        }

        // botones de Mac (arriba a la izquierda)
        int lightsHover = -1; bool lightsActive = true; int sideHover = -1;
        PointF LightsPos { get { return new PointF(18 * s, topBar.Height / 2f - TrafficLights.D(s) / 2); } }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); lightsActive = true; if (topBar != null) topBar.Invalidate(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); lightsActive = false; if (topBar != null) topBar.Invalidate(); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = light ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
        }

        void ThemeList()
        {
            SetWindowTheme(list.Handle, light ? "Explorer" : "DarkMode_Explorer", null);
            IntPtr header = SendMessage(list.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);   // LVM_GETHEADER
            if (header != IntPtr.Zero) SetWindowTheme(header, light ? "Explorer" : "DarkMode_ItemsView", null);
        }

        void PlaceSearch()
        {
            int h = search.PreferredHeight;
            search.Location = new Point(topBar.Width - search.Width - (int)(22 * s), (topBar.Height - h) / 2);
        }

        // ---------------- navegacion ----------------
        public void Navigate(string path, bool addHistory)
        {
            if (columns != null) { NavigateColumns(path, addHistory, false); return; }
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            SetFolder(path, addHistory);
            LoadFolder();
        }

        void SetFolder(string path, bool addHistory)
        {
            if (addHistory && current != "" && !string.Equals(current, path, StringComparison.OrdinalIgnoreCase)) { back.Add(current); fwd.Clear(); }
            if (searching) CancelSearch();
            current = path; searchMode = false;
            if (search.Text != "") { suppressFilter = true; search.Text = ""; suppressFilter = false; }
        }

        void GoBack() { if (back.Count == 0) return; fwd.Add(current); string p = back[back.Count - 1]; back.RemoveAt(back.Count - 1); Navigate(p, false); }
        void GoFwd() { if (fwd.Count == 0) return; back.Add(current); string p = fwd[fwd.Count - 1]; fwd.RemoveAt(fwd.Count - 1); Navigate(p, false); }
        void GoUp() { var p = Directory.GetParent(current.TrimEnd('\\') + "\\"); var up = p != null ? p.Parent : null; if (up != null) Navigate(up.FullName, true); }

        List<string> allEntries = new List<string>();

        static IEnumerable<FileSystemInfo> FolderEntries(string path, bool hidden)
        {
            return new DirectoryInfo(path).EnumerateFileSystemInfos()
                .Where(x => (x.Attributes & FileAttributes.System) == 0 &&
                    (hidden || ((x.Attributes & FileAttributes.Hidden) == 0 && !x.Name.StartsWith("."))) &&
                    (x is DirectoryInfo || !x.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)));
        }

        void LoadFolder()
        {
            if (columns != null) { NavigateColumns(current, false, true); return; }
            tagFilter = -1;
            tagQuery++;
            var entries = new List<string>();
            try
            {
                entries.AddRange(FolderEntries(current, showDot).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => x.FullName));
            }
            catch (Exception ex) { MessageBox.Show(this, "No se puede abrir esta carpeta:\n" + ex.Message, "Finder"); }
            allEntries = Ordered(entries);
            if (search.Text.Trim() != "" && !searchMode) ApplyFilter(); else Fill(allEntries);
            Watch(current);
            Text = FolderTitle(current) + " — Finder";
            topBar.Invalidate(); pathBar.Invalidate(); sideBar.Invalidate();
        }

        // se actualiza solo cuando algo cambia en la carpeta (como el Finder de Mac)
        FileSystemWatcher watcher; System.Windows.Forms.Timer watchTimer;
        void Watch(string folder)
        {
            try
            {
                if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; }
                if (watchTimer == null) { watchTimer = new System.Windows.Forms.Timer { Interval = 500 }; watchTimer.Tick += (o, e) => { watchTimer.Stop(); if (!searchMode && !renaming) Reload(); }; }
                watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                FileSystemEventHandler h = (o, e) => { try { BeginInvoke(new Action(() => { watchTimer.Stop(); watchTimer.Start(); })); } catch { } };
                watcher.Created += h; watcher.Deleted += h; watcher.Renamed += (o, e) => h(o, null);
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static string FolderTitle(string p)
        {
            string n = Path.GetFileName(p.TrimEnd('\\'));
            if (string.IsNullOrEmpty(n)) n = p;
            if (string.Equals(p, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase)) return "Escritorio";
            if (string.Equals(p, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), StringComparison.OrdinalIgnoreCase)) return "Descargas";
            return n;
        }

        void ApplyFilter()
        {
            if (columns != null) { NavigateColumns(current, false, true); return; }
            string q = search.Text.Trim();
            Fill(q == "" ? allEntries : allEntries.Where(p => Path.GetFileName(p).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList());
        }

        static string Results(int count)
        {
            return count == 1 ? "1 resultado" : count + " resultados";
        }

        void StartSearch()
        {
            if (current == "") return;
            string name = search.Text.Trim();
            bool scoped = scopeIndex == 1;
            int type = typeIndex, date = dateIndex;
            if (name.Length == 0 && type == 0 && date == 0) return;
            if (columns != null) LeaveColumns();
            tagFilter = -1;
            tagQuery++;
            int request = ++searchRequest;
            loadSeq++;
            searchMode = true;
            searching = true;
            list.Items.Clear();
            bigImgs.Images.Clear(); smallImgs.Images.Clear();
            DropGalleryCache();
            AddPlaceholder("~dir", true); AddPlaceholder("~file", false);
            statusText = "Buscando…";
            filterBar.Invalidate(); pathBar.Invalidate(); topBar.Invalidate();
            string root = current;
            bool hidden = showDot;
            Text = "Buscar" + (name.Length > 0 ? ": " + name : "") + " — Finder";
            var worker = new Thread(() =>
            {
                lock (searchWalkLock) WalkSearch(request, root, name, type, date, scoped, hidden);
            });
            worker.IsBackground = true; worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        void WalkSearch(int request, string root, string name, int type, int date, bool scoped, bool hidden)
        {
            if (request != searchRequest) return;
            var pending = new List<ListViewItem>(64);
            var stack = new Stack<string>();
            stack.Push(root);
            int skipped = 0, folders = 0;
            try
            {
                while (stack.Count > 0 && request == searchRequest)
                {
                    string dir = stack.Pop();
                    FileSystemInfo[] entries;
                    try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); }
                    catch (UnauthorizedAccessException) { skipped++; continue; }
                    catch (IOException) { skipped++; continue; }
                    folders++;
                    foreach (var f in entries)
                    {
                        if (request != searchRequest) break;
                        if ((f.Attributes & FileAttributes.System) != 0) continue;
                        if (!hidden && ((f.Attributes & FileAttributes.Hidden) != 0 || f.Name.StartsWith("."))) continue;
                        bool isDir = f is DirectoryInfo;
                        if (isDir && !scoped && f.Name != "node_modules" &&
                            (f.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(f.FullName);
                        if (!SearchMatch(f, isDir, name, type, date)) continue;
                        pending.Add(ReadRow(f, isDir));
                        if (pending.Count < 64) continue;
                        PostRows(request, pending.ToArray());
                        pending.Clear();
                    }
                    if ((folders & 31) == 0) PostProgress(request);
                }
                if (request != searchRequest) return;
                if (pending.Count > 0) PostRows(request, pending.ToArray());
            }
            catch (Exception ex) { Program.Log(ex); }
            if (request != searchRequest) return;
            PostDone(request, skipped);
        }

        void PostRows(int request, ListViewItem[] rows)
        {
            if (rows.Length == 0) return;
            try { Invoke(new Action(() => AppendSearchRows(request, rows))); } catch (InvalidOperationException) { }
        }

        void PostProgress(int request)
        {
            try { BeginInvoke(new Action(() =>
            {
                if (request != searchRequest || IsDisposed) return;
                statusText = Results(list.Items.Count) + " · buscando…";
                pathBar.Invalidate();
            })); } catch (InvalidOperationException) { }
        }

        void PostDone(int request, int skipped)
        {
            try { BeginInvoke(new Action(() =>
            {
                if (request != searchRequest || IsDisposed) return;
                searching = false;
                statusText = Results(list.Items.Count) + " en " + FolderTitle(current) +
                    (scopeIndex == 0 ? " y subcarpetas" : "") + (skipped > 0 ? "   ·   " + (skipped == 1 ? "1 carpeta sin acceso" : skipped + " carpetas sin acceso") : "");
                filterBar.Invalidate(); pathBar.Invalidate();
                if (list.Items.Count > 0 && list.Items.Count <= IndividualImageLimit)
                    LoadListImages(list.Items.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(), loadSeq, false);
            })); } catch (InvalidOperationException) { }
        }

        void AppendSearchRows(int request, ListViewItem[] rows)
        {
            if (request != searchRequest || IsDisposed) return;
            list.BeginUpdate();
            foreach (var row in rows) PaintTags(row);
            list.Items.AddRange(rows);
            list.EndUpdate();
            statusText = Results(list.Items.Count) + " · buscando…";
            pathBar.Invalidate();
        }

        void CancelSearch()
        {
            searchRequest++;
            if (!searching) return;
            searching = false;
            int count = list.Items.Count;
            statusText = Results(count) + " (búsqueda cancelada)";
            filterBar.Invalidate(); pathBar.Invalidate();
        }

        static bool SearchMatch(FileSystemInfo f, bool dir, string name, int type, int date)
        {
            if (name.Length > 0 && f.Name.IndexOf(name, StringComparison.CurrentCultureIgnoreCase) < 0) return false;
            if (type != 0 && !TypeMatches(Path.GetExtension(f.Name), dir, type)) return false;
            if (date != 0)
            {
                var now = DateTime.Now;
                var from = date == 1 ? now.AddDays(-1) : date == 2 ? now.AddDays(-7) : date == 3 ? now.AddDays(-30) : new DateTime(now.Year, 1, 1);
                if (f.LastWriteTime < from) return false;
            }
            return true;
        }

        static bool TypeMatches(string ext, bool dir, int type)
        {
            if (type == 1) return dir;
            if (dir) return false;
            ext = ext.ToLowerInvariant();
            string list = type == 2 ? ".png .jpg .jpeg .gif .bmp .webp .heic .tif .tiff .svg" :
                          type == 3 ? ".txt .md .pdf .doc .docx .xls .xlsx .ppt .pptx .odt .rtf .csv .epub" :
                          type == 4 ? ".mp3 .wav .flac .m4a .aac .ogg .wma" :
                          type == 5 ? ".mp4 .mov .mkv .avi .wmv .webm .m4v" :
                                      ".cs .js .ts .py .java .c .h .cpp .hpp .json .xml .html .css .ps1 .sh .bat .ini .yml .yaml .sql";
            return (" " + list + " ").Contains(" " + ext + " ");
        }

        // ---------------- lista ----------------
        static readonly Dictionary<string, string> TypeNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, int size, uint flags);

        static string TypeName(string path, bool dir)
        {
            if (dir) return "Carpeta";
            string ext = Path.GetExtension(path);
            string t;
            lock (TypeNames) if (TypeNames.TryGetValue(ext, out t)) return t;
            var info = new SHFILEINFO();
            SHGetFileInfo(ext == "" ? "x" : ext, 0x80, ref info, Marshal.SizeOf(typeof(SHFILEINFO)), 0x400 | 0x10);   // SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES
            t = string.IsNullOrEmpty(info.type) ? ext.TrimStart('.').ToUpperInvariant() : info.type;
            lock (TypeNames) TypeNames[ext] = t;
            return t;
        }

        static ListViewItem[] ReadRows(List<string> paths)
        {
            var items = new ListViewItem[paths.Count];
            for (int i = 0; i < paths.Count; i++)
            {
                string p = paths[i];
                bool dir = Directory.Exists(p);
                items[i] = ReadRow(dir ? (FileSystemInfo)new DirectoryInfo(p) : new FileInfo(p), dir);
            }
            return items;
        }

        static ListViewItem ReadRow(FileSystemInfo info, bool dir)
        {
            string path = info.FullName;
            var row = new ListViewItem(info.Name) { Tag = path, ImageKey = dir ? "~dir" : "~file" };
            DateTime mt = DateTime.MinValue;
            long size = -1;
            try { mt = info.LastWriteTime; if (!dir) size = ((FileInfo)info).Length; } catch { }
            row.SubItems.Add(mt == DateTime.MinValue ? "" : mt.ToString("d MMM yyyy, HH:mm"));
            row.SubItems.Add(TypeName(path, dir));
            row.SubItems.Add(size < 0 ? "--" : FileOps.HumanSize(size));
            return row;
        }

        void Fill(List<string> paths, ListViewItem[] rows = null)
        {
            int seq = ++loadSeq;
            list.BeginUpdate();
            list.Items.Clear();
            DropGalleryCache();
            bigImgs.Images.Clear(); smallImgs.Images.Clear();
            if (gallery == null) { AddPlaceholder("~dir", true); AddPlaceholder("~file", false); }
            rows = rows ?? ReadRows(paths);
            foreach (var row in rows) PaintTags(row);
            list.Items.AddRange(rows);
            list.EndUpdate();
            UpdateStatus();
            if (gallery != null)
            {
                if (list.Items.Count != 0) { list.Items[0].Selected = true; list.Items[0].Focused = true; }
                UpdateGallery(); return;
            }
            LoadListImages(paths, seq);
        }

        const int IndividualImageLimit = 400;

        void LoadListImages(List<string> paths, int seq, bool thumbnails = true)
        {
            // shortcut: las carpetas grandes usan iconos compartidos hasta cargar imágenes solo para las filas visibles.
            if (paths.Count > IndividualImageLimit) return;
            // iconos y miniaturas en segundo plano
            var todo = paths.ToList();
            int px = (int)(64 * s) <= 64 ? 96 : 128;
            var th = new Thread(() =>
            {
                for (int i = 0; i < todo.Count; i++)
                {
                    if (seq != loadSeq || IsDisposed) return;
                    string p = todo[i];
                    var bmp = thumbnails ? FinderImage(p, px) : Shell.GetIcon(p, px, 4);
                    if (bmp == null) continue;
                    int idx = i;
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (seq != loadSeq || IsDisposed) { bmp.Dispose(); return; }
                            string key = "i" + idx;
                            bigImgs.Images.Add(key, Fit(bmp, bigImgs.ImageSize.Width));
                            smallImgs.Images.Add(key, Fit(bmp, smallImgs.ImageSize.Width));
                            bmp.Dispose();
                            if (idx < list.Items.Count && (string)list.Items[idx].Tag == p) list.Items[idx].ImageKey = key;
                        }));
                    }
                    catch { bmp.Dispose(); return; }
                }
            });
            th.IsBackground = true; th.SetApartmentState(ApartmentState.STA); th.Start();
        }

        static Bitmap FinderImage(string path, int size)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            const string thumbnails = ".png|.jpg|.jpeg|.gif|.bmp|.webp|.mp4|.mov|.mkv|.avi|.pdf|.heic|";
            if (ext.Length != 0 && thumbnails.Contains(ext + "|"))
            {
                var thumbnail = Shell.GetIcon(path, size, 8);
                if (thumbnail != null) return thumbnail;
            }
            return Shell.GetIcon(path, Math.Min(size, 128), 4);
        }

        static Bitmap phDir, phFile;
        void AddPlaceholder(string key, bool dir)
        {
            if (phDir == null) phDir = Shell.GetIcon(Path.GetTempPath().TrimEnd('\\'), 96, 4);
            if (phFile == null) phFile = Shell.GetIcon(Path.Combine(Environment.SystemDirectory, "drivers\\etc\\hosts"), 96, 4);
            var b = (dir ? phDir : phFile) ?? new Bitmap(16, 16);
            bigImgs.Images.Add(key, Fit(b, bigImgs.ImageSize.Width));
            smallImgs.Images.Add(key, Fit(b, smallImgs.ImageSize.Width));
        }
        // centra la imagen en un cuadrado sin deformarla (las fotos verticales u horizontales se ven bien)
        static Bitmap Fit(Bitmap src, int size)
        {
            var dst = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float k = Math.Min((float)size / src.Width, (float)size / src.Height);
                float w = src.Width * k, h = src.Height * k;
                g.DrawImage(src, (size - w) / 2, (size - h), w, h);
            }
            return dst;
        }

        int sortCol = 0; bool sortDesc;
        static readonly string[] SortNames = { "Nombre", "Fecha de modificación", "Tipo", "Tamaño" };

        List<string> Ordered(List<string> src)
        {
            return Ordered(src, sortCol, sortDesc);
        }

        static List<string> Ordered(List<string> src, int sortCol, bool sortDesc)
        {
            Func<string, IComparable> key;
            if (sortCol == 1) key = p => { try { return Directory.Exists(p) ? Directory.GetLastWriteTime(p) : File.GetLastWriteTime(p); } catch { return DateTime.MinValue; } };
            else if (sortCol == 2) key = p => TypeName(p, Directory.Exists(p));
            else if (sortCol == 3) key = p => { try { return Directory.Exists(p) ? -1L : new FileInfo(p).Length; } catch { return -1L; } };
            else key = p => Path.GetFileName(p).ToLowerInvariant();
            var dirsFirst = src.OrderByDescending(p => Directory.Exists(p));
            return (sortDesc ? dirsFirst.ThenByDescending(p => key(p)) : dirsFirst.ThenBy(p => key(p))).ToList();
        }

        void SortBy(int col)   // clic en la columna: misma columna invierte el orden
        {
            if (col >= SortNames.Length) return;
            if (col == sortCol) sortDesc = !sortDesc; else { sortCol = col; sortDesc = col == 1 || col == 3; }
            ApplySort();
        }

        void SetSort(int col, bool desc) { sortCol = col; sortDesc = desc; ApplySort(); }

        void ApplySort()
        {
            if (columns != null) { NavigateColumns(current, false, true); return; }
            if (tagFilter >= 0) { ShowTag(tagFilter); return; }
            allEntries = Ordered(allEntries);
            if (search.Text.Trim() != "" && !searchMode) ApplyFilter();
            else Fill(searchMode ? Ordered(list.Items.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList()) : allEntries);
            topBar.Invalidate();
        }

        void SortMenu(Control c, Point p)
        {
            var m = MenuStyle.New(light);
            for (int i = 0; i < SortNames.Length; i++)
            {
                int col = i;
                var mi = new ToolStripMenuItem(SortNames[i]) { Checked = sortCol == i };
                mi.Click += (o, e) => SetSort(col, col == 1 || col == 3);
                m.Items.Add(mi);
            }
            m.Items.Add(new ToolStripSeparator());
            var asc = new ToolStripMenuItem("Ascendente") { Checked = !sortDesc }; asc.Click += (o, e) => SetSort(sortCol, false); m.Items.Add(asc);
            var des = new ToolStripMenuItem("Descendente") { Checked = sortDesc }; des.Click += (o, e) => SetSort(sortCol, true); m.Items.Add(des);
            m.ShowCheckMargin = true;
            m.Items.Add(new ToolStripSeparator());
            var columnView = new ToolStripMenuItem("Vista de columnas") { Checked = columns != null, ShortcutKeyDisplayString = "Ctrl+3" };
            columnView.Click += (o, e) => { if (columns == null) SetColumns(); else SetView(list.View); };
            m.Items.Add(columnView);
            var galleryView = new ToolStripMenuItem("Vista Galería") { Checked = gallery != null, ShortcutKeyDisplayString = "Ctrl+4" };
            galleryView.Click += (o, e) => { if (gallery == null) SetGallery(); else SetView(View.Details); };
            m.Items.Add(galleryView);
            var advanced = new ToolStripMenuItem("Búsqueda avanzada") { Checked = filtersShown, ShortcutKeyDisplayString = "Ctrl+Mayús+F" };
            advanced.Click += (o, e) => ToggleFilters();
            m.Items.Add(advanced);
            m.Show(c, p);
        }
        List<string> SelectedPaths() { return list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(); }

        void OpenSelected()
        {
            var sel = SelectedPaths();
            if (sel.Count == 1 && Directory.Exists(sel[0])) { Navigate(sel[0], true); return; }
            foreach (var p in sel.Take(10)) FileOps.Open(p);
        }

        void UpdateStatus()
        {
            if (tagFilter >= 0)
            {
                statusText = list.Items.Count + " elementos con etiqueta " + TagNames[tagFilter].ToLowerInvariant();
                pathBar.Invalidate();
                return;
            }
            if (searchMode) return;
            int n = list.Items.Count, k = list.SelectedItems.Count;
            string free = "";
            if (gallery == null)
                try { var d = new DriveInfo(Path.GetPathRoot(current)); free = "   ·   " + FileOps.HumanSize(d.AvailableFreeSpace) + " disponibles"; } catch { }
            statusText = (k > 0 ? k + " de " : "") + n + " elementos" + free;
            pathBar.Invalidate();
        }

        void ListKeyDown(object o, KeyEventArgs e)
        {
            var sel = SelectedPaths();
            if (e.KeyCode == Keys.Space && sel.Count > 0) { e.SuppressKeyPress = true; QuickLook.Toggle(sel[0], light); }
            else if (e.KeyCode == Keys.Back || (e.Alt && e.KeyCode == Keys.Left)) { e.SuppressKeyPress = true; GoBack(); }
            else if (e.Alt && e.KeyCode == Keys.Right) { e.SuppressKeyPress = true; GoFwd(); }
            else if (e.Alt && e.KeyCode == Keys.Up) { e.SuppressKeyPress = true; GoUp(); }
            else if (e.KeyCode == Keys.Delete && sel.Count > 0) { e.SuppressKeyPress = true; if (FileOps.Recycle(Handle, sel)) Reload(); }
            else if (e.KeyCode == Keys.F2 && list.SelectedItems.Count == 1) { e.SuppressKeyPress = true; list.SelectedItems[0].BeginEdit(); }
            else if (e.KeyCode == Keys.F5) { e.SuppressKeyPress = true; Reload(); }
            else if (e.Control && e.KeyCode == Keys.C && sel.Count > 0) { e.SuppressKeyPress = true; FileOps.ToClipboard(sel, false); }
            else if (e.Control && e.KeyCode == Keys.X && sel.Count > 0) { e.SuppressKeyPress = true; FileOps.ToClipboard(sel, true); }
            else if (e.Control && e.KeyCode == Keys.V) { e.SuppressKeyPress = true; FileOps.Paste(Handle, current); Reload(); }
            else if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; list.BeginUpdate(); foreach (ListViewItem i in list.Items) i.Selected = true; list.EndUpdate(); }
            else if (e.Control && e.Shift && e.KeyCode == Keys.N) { e.SuppressKeyPress = true; NewFolder(); }
            else if (e.Control && e.KeyCode == Keys.F) { e.SuppressKeyPress = true; search.Focus(); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.D3)) { SetColumns(); return true; }
            if (keyData == (Keys.Control | Keys.D4)) { SetGallery(); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.T)) { ShowTagMenu(list, Point.Empty); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.F)) { ToggleFilters(); return true; }
            if (list.Focused && (keyData == Keys.Apps || keyData == (Keys.Shift | Keys.F10)))
            {
                var item = list.FocusedItem;
                ShowContext(item, item == null ? Point.Empty : item.Bounds.Location);
                return true;
            }
            if (keyData == Keys.Escape && tagFilter >= 0) { Navigate(current, false); return true; }
            if (keyData == (Keys.Control | Keys.D)) { AddFavorite(current); return true; }
            if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
            if (keyData == (Keys.Control | Keys.W)) { Close(); return true; }
            if (keyData == Keys.F5) { Reload(); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.OemPeriod)) { showDot = !showDot; Reload(); return true; }
            if (keyData == (Keys.Control | Keys.D1)) { SetView(View.LargeIcon); return true; }
            if (keyData == (Keys.Control | Keys.D2)) { SetView(View.Details); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void Reload()
        {
            if (columns != null) { LoadFolder(); return; }
            if (tagFilter >= 0) { ShowTag(tagFilter); return; }
            var keep = SelectedPaths();
            LoadFolder();
            foreach (ListViewItem i in list.Items) if (keep.Contains((string)i.Tag)) i.Selected = true;
        }

        void NewFolder()
        {
            try
            {
                string p = FileOps.NewFolder(current);
                LoadFolder();
                var it = list.Items.Cast<ListViewItem>().FirstOrDefault(i => (string)i.Tag == p);
                if (it != null) { it.Selected = true; it.EnsureVisible(); it.BeginEdit(); }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Finder"); }
        }

        void AfterRename(object o, LabelEditEventArgs e)
        { renaming = false;
            if (e.Label == null || e.Label.Trim() == "") { e.CancelEdit = true; return; }
            var row = ((ListView)o).Items[e.Item];
            string p = (string)row.Tag;
            if (!FileOps.Rename(Handle, p, e.Label.Trim())) { e.CancelEdit = true; return; }
            string np = Path.Combine(Path.GetDirectoryName(p.TrimEnd('\\')), e.Label.Trim());
            row.Tag = np;
            if (columns != null) { BeginInvoke(new Action(Reload)); return; }
            int idx = allEntries.IndexOf(p); if (idx >= 0) allEntries[idx] = np;
        }

        void SetView(View v)
        {
            bool wasColumns = columns != null;
            bool wasGallery = gallery != null;
            if (wasGallery) LeaveGallery();
            if (wasColumns) LeaveColumns();
            list.View = v;
            if (v == View.Details) ThemeList();
            if (wasColumns) LoadFolder();
            else if (wasGallery)
            {
                AddPlaceholder("~dir", true); AddPlaceholder("~file", false);
                LoadListImages(list.Items.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(), ++loadSeq);
            }
            topBar.Invalidate();
        }

        void SetGallery()
        {
            if (gallery != null || current == "") return;
            bool wasColumns = columns != null;
            if (wasColumns) LeaveColumns();
            loadSeq++;
            gallery = new Panel { Dock = DockStyle.Right, BackColor = side, Padding = new Padding((int)(12 * s)), AccessibleName = "Vista previa de Galería" };
            galleryInfo = new Label { Dock = DockStyle.Bottom, Height = (int)(74 * s), Font = fUi,
                ForeColor = fg, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
            galleryImage = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = bg };
            gallery.Controls.Add(galleryImage); gallery.Controls.Add(galleryInfo);
            Controls.Add(gallery);
            Controls.SetChildIndex(gallery, Controls.GetChildIndex(list) + 1);
            ClientSizeChanged += ResizeGallery;
            ResizeGallery(this, EventArgs.Empty);
            list.View = View.Details; ThemeList();
            bigImgs.Images.Clear(); smallImgs.Images.Clear();
            if (wasColumns) LoadFolder();
            else if (list.SelectedItems.Count == 0 && list.Items.Count != 0)
            {
                list.Items[0].Selected = true;
                list.Items[0].Focused = true;
            }
            UpdateGallery();
            list.Focus();
            topBar.Invalidate();
        }

        void ResizeGallery(object sender, EventArgs e)
        {
            gallery.Width = Math.Max((int)(130 * s), (ClientSize.Width - sideBar.Width) / 2);
        }

        void LeaveGallery()
        {
            galleryRequest++;
            galleryPath = null;
            ClientSizeChanged -= ResizeGallery;
            SetGalleryImage(null);
            DropGalleryCache();
            gallery.Dispose();
            gallery = null; galleryImage = null; galleryInfo = null;
        }

        void SetGalleryImage(Image image)
        {
            var previous = galleryImage.Image;
            galleryImage.Image = image;
            if (previous != null) previous.Dispose();
        }

        void DropGalleryCache()
        {
            if (cachedGalleryImage != null) cachedGalleryImage.Dispose();
            cachedGalleryImage = null;
            cachedGalleryPath = null;
        }

        void UpdateGallery()
        {
            if (gallery == null) return;
            var row = list.SelectedItems.Count == 1 ? list.SelectedItems[0] : null;
            string path = row == null ? null : (string)row.Tag;
            if (path == null)
            {
                galleryInfo.Text = list.Items.Count == 0 ? "No hay elementos para previsualizar" : "Selecciona un elemento";
            }
            if (string.Equals(path, galleryPath, StringComparison.OrdinalIgnoreCase)) return;
            var previousPath = galleryPath;
            galleryPath = path;
            galleryRequest++;
            var previousImage = galleryImage.Image;
            bool hit = path != null && string.Equals(path, cachedGalleryPath, StringComparison.OrdinalIgnoreCase);
            galleryImage.Image = hit ? cachedGalleryImage : null;
            if (hit) { cachedGalleryImage = null; cachedGalleryPath = null; }
            if (previousImage != null)
            {
                DropGalleryCache();
                cachedGalleryImage = previousImage;
                cachedGalleryPath = previousPath;
            }
            if (row != null)
            {
                galleryInfo.Text = row.Text + "\n" + row.SubItems[2].Text + " · " + row.SubItems[3].Text + "\n" + row.SubItems[1].Text;
                galleryImage.AccessibleName = "Vista previa de " + row.Text;
            }
            if (!hit) LoadGalleryImage();
        }

        void LoadGalleryImage()
        {
            if (galleryWorking || gallery == null || galleryPath == null || galleryImage.Image != null) return;
            galleryWorking = true;
            int request = galleryRequest;
            string path = galleryPath;
            int size = Math.Min(384, Math.Max(128, gallery.Width - gallery.Padding.Horizontal));
            var worker = new Thread(() =>
            {
                Bitmap image = null;
                try
                {
                    image = FinderImage(path, size);
                    Invoke(new Action(() =>
                    {
                        galleryWorking = false;
                        if (gallery == null || IsDisposed) return;
                        if (request != galleryRequest) { LoadGalleryImage(); return; }
                        if (image == null) galleryInfo.Text += "\nVista previa no disponible";
                        else { SetGalleryImage(image); image = null; }
                    }));
                }
                catch (InvalidOperationException) { }
                finally { if (image != null) image.Dispose(); }
            });
            worker.IsBackground = true; worker.SetApartmentState(ApartmentState.STA); worker.Start();
        }

        void SetColumns()
        {
            if (columns != null || current == "") return;
            if (gallery != null) LeaveGallery();
            tagFilter = -1; tagQuery++; loadSeq++;
            searchMode = false;
            list.Items.Clear(); bigImgs.Images.Clear(); smallImgs.Images.Clear();
            allEntries.Clear();
            list.Hide();
            columns = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true, BackColor = line };
            columns.ClientSizeChanged += (o, e) => SizeColumns();
            Controls.Add(columns);
            Controls.SetChildIndex(columns, Controls.GetChildIndex(list));
            NavigateColumns(current, false, false);
            topBar.Invalidate();
        }

        void LeaveColumns()
        {
            columnRequest++;
            columnWatcherRequest++;
            columnWatched = "";
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            var panel = columns;
            columns = null;
            panel.Dispose();
            list.Show();
        }

        void SizeColumns()
        {
            if (columns == null) return;
            int height = Math.Max(44, columns.ClientSize.Height - SystemInformation.HorizontalScrollBarHeight);
            foreach (Control control in columns.Controls) if (control.Height != height) control.Height = height;
        }

        void NavigateColumns(string path, bool history, bool refresh)
        {
            if (string.IsNullOrEmpty(path)) return;
            var request = ++columnRequest;
            var panel = columns;
            var existing = panel.Controls.Cast<ListView>().FirstOrDefault(v => SamePath((string)v.Tag, path));
            if (existing != null && !refresh)
            {
                ShowColumn(existing, path, history, true);
                return;
            }
            bool hidden = showDot;
            int sort = sortCol;
            bool descending = sortDesc;
            string filter = refresh ? search.Text.Trim() : "";
            statusText = "Abriendo carpeta…"; pathBar.Invalidate();
            Task.Factory.StartNew(() =>
            {
                if (request != columnRequest) return new ListViewItem[0];
                var entries = FolderEntries(path, hidden).TakeWhile(f => request == columnRequest).Where(f => filter.Length == 0 ||
                    f.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0).OrderByDescending(f => f is DirectoryInfo);
                Func<FileSystemInfo, IComparable> key;
                if (sort == 1) key = f => f.LastWriteTime;
                else if (sort == 2) key = f => TypeName(f.FullName, f is DirectoryInfo);
                else if (sort == 3) key = f => f is FileInfo ? ((FileInfo)f).Length : -1L;
                else key = f => f.Name.ToLowerInvariant();
                return (descending ? entries.ThenByDescending(key) : entries.ThenBy(key))
                    .Select(f =>
                    {
                        bool folder = f is DirectoryInfo;
                        var row = new ListViewItem(f.Name) { Tag = f.FullName, Name = folder ? "dir" : "", ToolTipText = f.Name };
                        if (folder) row.SubItems.Add("›");
                        return row;
                    }).ToArray();
            }).ContinueWith(task =>
            {
                var error = task.Exception;
                try { BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || panel != columns || request != columnRequest) return;
                    if (error != null) { statusText = "No se pudo abrir la carpeta: " + error.GetBaseException().Message; pathBar.Invalidate(); return; }
                    var column = existing ?? CreateColumn(path);
                    column.BeginUpdate();
                    settingColumnSelection = true;
                    try { column.Items.Clear(); column.Items.AddRange(task.Result); }
                    finally { settingColumnSelection = false; column.EndUpdate(); }
                    ShowColumn(column, path, history, existing == null);
                })); } catch (InvalidOperationException) { }
            });
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        ListView CreateColumn(string path)
        {
            int width = (int)(220 * s);
            var view = new ListView { Tag = path, AccessibleName = path, View = View.Details, HeaderStyle = ColumnHeaderStyle.None,
                MultiSelect = false, FullRowSelect = true, HideSelection = false, BackColor = bg, ForeColor = fg, Font = fUi,
                BorderStyle = BorderStyle.None, Width = width, Margin = new Padding(0, 0, 1, 0), ShowItemToolTips = true, LabelEdit = true };
            view.Columns.Add("", width - SystemInformation.VerticalScrollBarWidth - (int)(18 * s));
            view.Columns.Add("", (int)(18 * s), HorizontalAlignment.Center);
            view.HandleCreated += (o, e) => SetWindowTheme(view.Handle, light ? "Explorer" : "DarkMode_Explorer", null);
            view.SelectedIndexChanged += (o, e) =>
            {
                if (settingColumnSelection || view.SelectedItems.Count == 0) return;
                var row = view.SelectedItems[0];
                if (row.Name == "dir") NavigateColumns((string)row.Tag, true, false);
                else { columnRequest++; ShowColumn(view, (string)view.Tag, true, true); }
            };
            view.ItemActivate += (o, e) => { if (view.SelectedItems.Count != 0) OpenColumnItem(view.SelectedItems[0]); };
            view.MouseUp += (o, e) => { if (e.Button == MouseButtons.Right) ShowContext(view.GetItemAt(e.X, e.Y), e.Location, view); };
            view.KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Left && !renaming)
                {
                    int i = columns.Controls.IndexOf(view);
                    if (i > 0) columns.Controls[i - 1].Focus();
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Right && !renaming)
                {
                    int i = columns.Controls.IndexOf(view);
                    if (i + 1 < columns.Controls.Count) columns.Controls[i + 1].Focus();
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10))
                {
                    ShowContext(view.FocusedItem, Point.Empty, view);
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.F2 && view.SelectedItems.Count == 1)
                {
                    view.SelectedItems[0].BeginEdit();
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Space && view.SelectedItems.Count == 1)
                {
                    QuickLook.Toggle((string)view.SelectedItems[0].Tag, light);
                    e.SuppressKeyPress = true;
                }
                else if (e.Alt && e.KeyCode == Keys.Up) { GoUp(); e.SuppressKeyPress = true; }
            };
            view.BeforeLabelEdit += (o, e) => renaming = true;
            view.AfterLabelEdit += AfterRename;
            columns.Controls.Add(view);
            SizeColumns();
            return view;
        }

        void OpenColumnItem(ListViewItem row)
        {
            if (row.Name == "dir") Navigate((string)row.Tag, true);
            else FileOps.Open((string)row.Tag);
        }

        void ShowColumn(ListView view, string path, bool history, bool trim)
        {
            var panel = columns;
            if (trim)
            {
                int index = panel.Controls.IndexOf(view);
                int parent = index - 1;
                string parentPath = Path.GetDirectoryName(path.TrimEnd('\\')) ?? "";
                while (parent >= 0 && !SamePath((string)panel.Controls[parent].Tag, parentPath)) parent--;
                while (panel.Controls.Count > index + 1) panel.Controls[index + 1].Dispose();
                while (--index > parent) panel.Controls[index].Dispose();
            }
            if (!SamePath(current, path)) SetFolder(path, history);
            bool empty = view.Items.Count == 0;
            statusText = empty ? "Carpeta vacía" : view.Items.Count + " elementos";
            Text = FolderTitle(current) + " — Finder";
            WatchColumn(current);
            panel.ScrollControlIntoView(view);
            topBar.Invalidate(); pathBar.Invalidate(); sideBar.Invalidate();
        }

        string columnWatched = "";
        int columnWatcherRequest;

        void WatchColumn(string path)
        {
            if (SamePath(columnWatched, path)) return;
            columnWatched = path;
            int request = ++columnWatcherRequest;
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            if (watchTimer == null) { watchTimer = new System.Windows.Forms.Timer { Interval = 500 }; watchTimer.Tick += (o, e) => { watchTimer.Stop(); if (!searchMode && !renaming) Reload(); }; }
            Task.Factory.StartNew(() =>
            {
                FileSystemWatcher next = null;
                try
                {
                    next = new FileSystemWatcher(path) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                    FileSystemEventHandler changed = (o, e) =>
                    {
                        try { BeginInvoke(new Action(() =>
                        {
                            if (request != columnWatcherRequest || IsDisposed) return;
                            watchTimer.Stop(); watchTimer.Start();
                        })); } catch (InvalidOperationException) { }
                    };
                    next.Created += changed; next.Deleted += changed; next.Renamed += (o, e) => changed(o, e);
                    next.EnableRaisingEvents = true;
                    Invoke(new Action(() =>
                    {
                        if (IsDisposed || request != columnWatcherRequest) next.Dispose();
                        else watcher = next;
                    }));
                }
                catch (IOException) { if (next != null) next.Dispose(); }
                catch (UnauthorizedAccessException) { if (next != null) next.Dispose(); }
                catch (InvalidOperationException) { if (next != null) next.Dispose(); }
                catch (ArgumentException) { if (next != null) next.Dispose(); }
            });
        }

        // ---------------- arrastrar y soltar ----------------
        string DropTarget(DragEventArgs e)
        {
            var pt = list.PointToClient(new Point(e.X, e.Y));
            var hit = list.HitTest(pt).Item;
            if (hit != null) { string p = (string)hit.Tag; if (Directory.Exists(p)) return p; }
            return current;
        }

        static DragDropEffects DropEffect(DragEventArgs e, string dest)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) || string.IsNullOrEmpty(dest)) return DragDropEffects.None;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return DragDropEffects.None;
            if ((e.KeyState & 8) != 0) return DragDropEffects.Copy;   // Ctrl
            if ((e.KeyState & 4) != 0) return DragDropEffects.Move;   // Shift
            bool same = string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase);
            return same ? DragDropEffects.Move : DragDropEffects.Copy;
        }

        void DoDrop(DragEventArgs e, string dest)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            Keys mods = Keys.None;
            if ((e.KeyState & 8) != 0) mods |= Keys.Control;
            if ((e.KeyState & 4) != 0) mods |= Keys.Shift;
            BeginInvoke(new Action(() => { FileOps.Drop(Handle, files, dest, mods); Reload(); }));
        }

        // ---------------- menu contextual ----------------
        void ShowContext(ListViewItem item, Point pt, ListView owner = null)
        {
            var view = owner ?? list;
            var m = MenuStyle.New(light);
            Action<string, Action> add = (t, a) => { var mi = new ToolStripMenuItem(t); mi.Click += (o, e) => { try { a(); } catch (Exception ex) { Program.Log(ex); } }; m.Items.Add(mi); };
            if (item != null)
            {
                if (!item.Selected)
                {
                    settingColumnSelection = true;
                    try { view.SelectedItems.Clear(); item.Selected = true; }
                    finally { settingColumnSelection = false; }
                }
                var sel = view.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();
                string p = sel[0];
                add("Abrir", owner == null ? (Action)OpenSelected : () => OpenColumnItem(item));
                if (owner == null ? !Directory.Exists(p) : item.Name != "dir") add("Abrir con...", () => FileOps.OpenWith(p));
                add("Vista rápida (Espacio)", () => QuickLook.Toggle(p, light));
                if (tags != null && !tagBusy)
                {
                    var labels = new ToolStripMenuItem("Etiquetas");
                    int mask;
                    tags.TryGetValue(p, out mask);
                    for (int i = 0; i < TagNames.Length; i++)
                    {
                        int index = i;
                        var label = new ToolStripMenuItem(TagNames[i]) { Checked = (mask & (1 << i)) != 0 };
                        label.Click += (o, e) => ToggleTag(sel, index);
                        labels.DropDownItems.Add(label);
                    }
                    m.Items.Add(labels);
                }
                m.Items.Add(new ToolStripSeparator());
                add("Copiar", () => FileOps.ToClipboard(sel, false));
                add("Cortar", () => FileOps.ToClipboard(sel, true));
                add("Copiar ruta", () => Clipboard.SetText(string.Join("\r\n", sel.ToArray())));
                add("Renombrar", () => item.BeginEdit());
                m.Items.Add(new ToolStripSeparator());
                add("Mover a la papelera", () => { if (FileOps.Recycle(Handle, sel)) Reload(); });
                m.Items.Add(new ToolStripSeparator());
                add("Mostrar en el Explorador", () => FileOps.ShowInExplorer(p));
                add("Propiedades", () => FileOps.Properties(p));
            }
            else
            {
                add("Nueva carpeta", NewFolder);
                if (CanAddFavorite(current)) add("Añadir esta carpeta a Favoritos", () => AddFavorite(current));
                var sortItem = new ToolStripMenuItem("Ordenar por");
                for (int i = 0; i < SortNames.Length; i++) { int col = i; var si = new ToolStripMenuItem(SortNames[i]) { Checked = sortCol == i }; si.Click += (o, e) => SetSort(col, col == 1 || col == 3); sortItem.DropDownItems.Add(si); }
                sortItem.DropDownItems.Add(new ToolStripSeparator());
                var ascI = new ToolStripMenuItem("Ascendente") { Checked = !sortDesc }; ascI.Click += (o, e) => SetSort(sortCol, false); sortItem.DropDownItems.Add(ascI);
                var desI = new ToolStripMenuItem("Descendente") { Checked = sortDesc }; desI.Click += (o, e) => SetSort(sortCol, true); sortItem.DropDownItems.Add(desI);
                m.Items.Add(sortItem);
                if (Clipboard.ContainsFileDropList()) add("Pegar", () => { FileOps.Paste(Handle, current); Reload(); });
                m.Items.Add(new ToolStripSeparator());
                add(list.View == View.LargeIcon ? "Ver como lista" : "Ver como iconos", () => SetView(list.View == View.LargeIcon ? View.Details : View.LargeIcon));
                if (columns == null) add("Ver como columnas", SetColumns);
                else add("Salir de columnas", () => SetView(list.View));
                if (gallery == null) add("Ver como galería", SetGallery);
                else add("Salir de galería", () => SetView(View.Details));
                add("Actualizar", Reload);
                add("Abrir esta carpeta en el Explorador", () => Process.Start("explorer.exe", "\"" + current + "\""));
                add("Abrir símbolo del sistema aquí", () => Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d") { WorkingDirectory = current, UseShellExecute = true }));
                add("Propiedades de la carpeta", () => FileOps.Properties(current));
            }
            m.Items.Add(TagFilterMenu());
            var ui = SynchronizationContext.Current;
            // WinForms todavía usa la ventana del menú al cerrar un submenú.
            m.Closed += (o, e) => ui.Post(_ => m.Dispose(), null);
            m.Show(view, pt);
        }

        static string TagsFile { get { return Path.Combine(Program.DataDir, "tags.txt"); } }

        static Dictionary<string, int> ReadTags()
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool removed = false;
            try
            {
                foreach (string row in File.ReadLines(TagsFile))
                {
                    int tab = row.IndexOf('\t'), mask;
                    if (tab < 1 || !int.TryParse(row.Substring(0, tab), out mask) || mask <= 0 || mask >= 1 << TagNames.Length) continue;
                    string path = FavoritePath(row.Substring(tab + 1));
                    if (path == null) continue;
                    if (!TagPathExists(path)) { removed = true; continue; }
                    int previous;
                    result.TryGetValue(path, out previous);
                    result[path] = previous | mask;
                }
                if (removed) WriteTags(result);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            return result;
        }

        static bool TagPathExists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException)
            {
                // An offline drive or share is not evidence that its entries were deleted.
                return !Directory.Exists(Path.GetPathRoot(path));
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch (ArgumentException) { return true; }
            catch (NotSupportedException) { return true; }
        }

        static void WriteTags(Dictionary<string, int> values)
        {
            string file = TagsFile, temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Program.DataDir);
                File.WriteAllLines(temp, values.Select(pair => pair.Value + "\t" + pair.Key));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        void LoadTags()
        {
            var pending = tagWrite;
            Task.Factory.StartNew(() =>
            {
                if (pending != null) { try { pending.Wait(); } catch (AggregateException) { } }
                lock (TagStorageLock) return ReadTags();
            }).ContinueWith(task =>
            {
                var error = task.Exception;
                try { BeginInvoke(new Action(() =>
                {
                    if (error != null) { ShowTagError("No se pudieron leer las etiquetas", error); return; }
                    tags = task.Result;
                    foreach (ListViewItem row in list.Items) PaintTags(row);
                })); } catch (InvalidOperationException) { }
            });
        }

        void ShowTagError(string message, Exception error)
        {
            MessageBox.Show(this, message + ":\n" + error.GetBaseException().Message, "Finder");
        }

        void ToggleTag(List<string> paths, int index)
        {
            if (tagBusy || tags == null || paths.Count == 0) return;
            int bit = 1 << index;
            var next = new Dictionary<string, int>(tags, StringComparer.OrdinalIgnoreCase);
            int first;
            next.TryGetValue(paths[0], out first);
            bool remove = (first & bit) != 0;
            foreach (string raw in paths)
            {
                string path = FavoritePath(raw);
                if (path == null) continue;
                int old;
                next.TryGetValue(path, out old);
                int value = remove ? old & ~bit : old | bit;
                if (value == 0) next.Remove(path); else next[path] = value;
            }
            tagBusy = true;
            tagWrite = Task.Factory.StartNew(() => { lock (TagStorageLock) WriteTags(next); });
            tagWrite.ContinueWith(task =>
            {
                var error = task.Exception;
                try { BeginInvoke(new Action(() =>
                {
                    tagBusy = false;
                    if (error != null) { ShowTagError("No se pudieron guardar las etiquetas", error); return; }
                    tags = next;
                    if (tagFilter >= 0) ShowTag(tagFilter);
                    else foreach (ListViewItem row in list.Items) PaintTags(row);
                })); } catch (InvalidOperationException) { }
            });
        }

        void PaintTags(ListViewItem row)
        {
            int mask;
            if (tags == null || !tags.TryGetValue((string)row.Tag, out mask))
            {
                if (row.SubItems.Count > 4) row.SubItems.RemoveAt(4);
                row.ToolTipText = "";
                return;
            }
            var names = new List<string>(TagNames.Length);
            int first = -1;
            for (int i = 0; i < TagNames.Length; i++)
                if ((mask & (1 << i)) != 0) { if (first < 0) first = i; names.Add(TagNames[i]); }
            string text = string.Join(", ", names.ToArray());
            row.ToolTipText = "Etiquetas: " + text;
            row.UseItemStyleForSubItems = false;
            var cell = row.SubItems.Count > 4 ? row.SubItems[4] : row.SubItems.Add(text);
            cell.Text = text;
            cell.ForeColor = (light ? TagLight : TagDark)[first];
        }

        ToolStripMenuItem TagFilterMenu()
        {
            var filter = new ToolStripMenuItem("Filtrar por etiqueta") { Enabled = tags != null };
            if (tags == null) return filter;
            filter.DropDownItems.Add(new ToolStripMenuItem("Sin filtro", null, (o, e) => Navigate(current, false)) { Enabled = tagFilter >= 0 });
            for (int i = 0; i < TagNames.Length; i++)
            {
                int index = i;
                filter.DropDownItems.Add(new ToolStripMenuItem(TagNames[i], null, (o, e) => ShowTag(index)) { Checked = i == tagFilter });
            }
            return filter;
        }

        void ShowTagMenu(Control owner, Point point)
        {
            var menu = MenuStyle.New(light);
            menu.Items.Add(TagFilterMenu());
            menu.Closed += (o, e) => menu.Dispose();
            menu.Show(owner, point);
        }

        void ShowTag(int index)
        {
            if (tags == null) return;
            if (columns != null) LeaveColumns();
            int query = ++tagQuery;
            var snapshot = tags;
            int col = sortCol;
            bool descending = sortDesc;
            loadSeq++;
            tagFilter = index;
            searchMode = true;
            list.Items.Clear();
            statusText = "Buscando etiquetas…";
            Text = "Etiqueta " + TagNames[index] + " · Finder";
            topBar.Invalidate(); pathBar.Invalidate(); sideBar.Invalidate();
            Task.Factory.StartNew(() =>
            {
                var paths = Ordered(snapshot.Where(pair => (pair.Value & (1 << index)) != 0 && TagPathExists(pair.Key))
                                            .Select(pair => pair.Key).ToList(), col, descending);
                return Tuple.Create(paths, ReadRows(paths));
            }).ContinueWith(task =>
            {
                var error = task.Exception;
                try { BeginInvoke(new Action(() =>
                {
                    if (query != tagQuery) return;
                    if (error != null) { statusText = "No se pudo filtrar por etiqueta"; pathBar.Invalidate(); return; }
                    Fill(task.Result.Item1, task.Result.Item2);
                })); } catch (InvalidOperationException) { }
            });
        }

        // ---------------- barra lateral ----------------
        void BuildSidebar()
        {
            var pending = favoriteWrite;
            sideBar.Items.Add(new SideItem { Title = "Cargando favoritos…" });
            var th = new Thread(() =>
            {
                try
                {
                    if (pending != null) { try { pending.Wait(); } catch (AggregateException) { } }
                    var items = ReadSidebar();
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        sideItems = items;
                        favoritesReady = true;
                        RefreshSidebar(null);
                    }));
                }
                catch (Exception ex)
                {
                    try { BeginInvoke(new Action(() => {
                        sideBar.Items.Clear();
                        sideBar.Items.Add(new SideItem { Title = "No se pudieron leer los favoritos" });
                        MessageBox.Show(this, ex.GetBaseException().Message, "Finder");
                    })); } catch (InvalidOperationException) { }
                }
            });
            th.IsBackground = true; th.SetApartmentState(ApartmentState.STA); th.Start();
        }

        static string FavoritesFile { get { return Path.Combine(Program.DataDir, "favoritos.txt"); } }

        static List<SideItem> ReadSidebar()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var favs = new List<KeyValuePair<string, string>> {
                new KeyValuePair<string, string>("Inicio (" + Environment.UserName + ")", home),
                new KeyValuePair<string, string>("Escritorio", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                new KeyValuePair<string, string>("Descargas", Path.Combine(home, "Downloads")),
                new KeyValuePair<string, string>("Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                new KeyValuePair<string, string>("Imágenes", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                new KeyValuePair<string, string>("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
                new KeyValuePair<string, string>("Música", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)) };
            string[] saved;
            try { saved = File.ReadLines(FavoritesFile).Select(FavoritePath).Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).Take(FavoriteLimit).ToArray(); }
            catch (FileNotFoundException) { saved = null; }
            catch (DirectoryNotFoundException) { saved = null; }
            if (saved == null)
            {
                object shell = null, folder = null, entries = null;
                try
                {
                    shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    folder = ((dynamic)shell).Namespace("shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}");
                    entries = ((dynamic)folder).Items();
                    int count = ((dynamic)entries).Count;
                    for (int i = 0; i < count && favs.Count < 15; i++)
                    {
                        object entry = ((dynamic)entries).Item(i);
                        try
                        {
                            string p = FavoritePath((string)((dynamic)entry).Path);
                            if (p != null && Directory.Exists(p) && !favs.Any(f => StringComparer.OrdinalIgnoreCase.Equals(f.Value, p)))
                                favs.Add(new KeyValuePair<string, string>(FolderTitle(p), p));
                        }
                        finally { if (entry != null) Marshal.ReleaseComObject(entry); }
                    }
                }
                catch { }
                finally
                {
                    if (entries != null) Marshal.ReleaseComObject(entries);
                    if (folder != null) Marshal.ReleaseComObject(folder);
                    if (shell != null) Marshal.ReleaseComObject(shell);
                }
                saved = favs.Select(f => FavoritePath(f.Value)).Where(p => p != null && Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            var result = new List<SideItem> { new SideItem { Title = "Favoritos" } };
            string[] glyphs = { "\uE80F", "\uE7F4", "\uE896", "\uE8A5", "\uEB9F", "\uE714", "\uE8D6" };
            foreach (var p in saved)
            {
                int index = favs.FindIndex(f => StringComparer.OrdinalIgnoreCase.Equals(FavoritePath(f.Value), p));
                bool missing = !Directory.Exists(p);
                string title = index < 0 ? FolderTitle(p) : favs[index].Key;
                result.Add(new SideItem { Path = p, Title = missing ? title + " (no disponible)" : title, Favorite = true,
                    Missing = missing, Glyph = index >= 0 && index < glyphs.Length ? glyphs[index] : "\uE8B7" });
            }
            result.Add(new SideItem { Title = "Ubicaciones" });
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if ((d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable || d.DriveType == DriveType.Network) && d.IsReady)
                    {
                        string label = d.VolumeLabel;
                        result.Add(new SideItem { Title = (label == "" ? "Disco local" : label) + " (" + d.Name.TrimEnd('\\') + ")",
                            Path = d.RootDirectory.FullName, Glyph = "\uEDA2" });
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            result.Add(new SideItem { Title = "Papelera", Path = "shell:RecycleBinFolder", Glyph = "\uE74D" });
            return result;
        }

        static string FavoritePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            path = path.Replace('/', '\\');
            if (!(path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Length >= 3 && path[1] == ':' && path[2] == '\\'))) return null;
            if (path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return null;
            try
            {
                string root = Path.GetPathRoot(path);
                string trimmed = path.TrimEnd('\\');
                return trimmed.Length < root.Length ? root : trimmed;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        bool CanAddFavorite(string path)
        {
            path = FavoritePath(path);
            return favoritesReady && !savingFavorites && path != null && sideItems.Count(i => i.Favorite) < FavoriteLimit &&
                !sideItems.Any(i => i.Favorite && StringComparer.OrdinalIgnoreCase.Equals(i.Path, path));
        }

        void AddFavorite(string path)
        {
            if (!CanAddFavorite(path)) return;
            path = FavoritePath(path);
            string name = Path.GetFileName(path);
            var item = new SideItem { Path = path, Title = string.IsNullOrEmpty(name) ? path : name, Favorite = true, Glyph = "\uE8B7" };
            var next = new List<SideItem>(sideItems);
            next.Insert(1 + next.Count(i => i.Favorite), item);
            SaveFavorites(next, item);
        }

        void SaveFavorites(List<SideItem> next, SideItem selected)
        {
            string[] paths = next.Where(i => i.Favorite).Select(i => i.Path).ToArray();
            savingFavorites = true;
            favoriteWrite = Task.Factory.StartNew(() =>
            {
                string file = FavoritesFile, temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    Directory.CreateDirectory(Program.DataDir);
                    File.WriteAllLines(temp, paths);
                    if (File.Exists(file)) File.Replace(temp, file, null);
                    else File.Move(temp, file);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            });
            favoriteWrite.ContinueWith(task =>
            {
                var error = task.Exception;
                try { BeginInvoke(new Action(() =>
                {
                    savingFavorites = false;
                    if (error != null) MessageBox.Show(this, "No se pudieron guardar los favoritos:\n" + error.GetBaseException().Message, "Finder");
                    else { sideItems = next; RefreshSidebar(selected); }
                })); } catch (InvalidOperationException) { }
            });
        }

        void RefreshSidebar(SideItem selected)
        {
            int top = sideBar.TopIndex;
            sideHover = -1;
            sideBar.BeginUpdate();
            sideBar.Items.Clear();
            sideBar.Items.AddRange(sideItems.ToArray());
            if (selected != null) sideBar.SelectedItem = selected;
            if (top < sideBar.Items.Count) sideBar.TopIndex = top;
            sideBar.EndUpdate();
        }

        SideItem SideAt(Point p)
        {
            int index = sideBar.IndexFromPoint(p);
            return index < 0 ? null : (SideItem)sideBar.Items[index];
        }

        void MoveFavorite(SideItem item, int index)
        {
            int old = sideItems.IndexOf(item);
            if (savingFavorites || old <= 0 || old == index || index <= 0 || index >= sideItems.Count || !sideItems[index].Favorite) return;
            var next = new List<SideItem>(sideItems);
            next.RemoveAt(old);
            next.Insert(index, item);
            SaveFavorites(next, item);
        }

        void RemoveFavorite(SideItem item)
        {
            if (savingFavorites || !item.Favorite) return;
            var next = new List<SideItem>(sideItems);
            if (next.Remove(item)) SaveFavorites(next, null);
        }

        void SideDrop(DragEventArgs e, bool drop)
        {
            Point point = sideBar.PointToClient(new Point(e.X, e.Y));
            var source = activeFavoriteDrag;
            if (source != null && !drop && sideBar.ClientRectangle.Contains(point))
            {
                int edge = sideBar.ItemHeight / 2;
                int direction = point.Y < edge ? -1 : point.Y >= sideBar.ClientSize.Height - edge ? 1 : 0;
                long now = Stopwatch.GetTimestamp();
                if (direction != 0 && now >= nextDragScroll)
                {
                    sideBar.TopIndex = Math.Max(0, Math.Min(sideBar.Items.Count - 1, sideBar.TopIndex + direction));
                    nextDragScroll = now + Stopwatch.Frequency / 8;
                }
            }
            var target = SideAt(point);
            e.Effect = DragDropEffects.None;
            if (source != null)
            {
                if (!savingFavorites && target != null && target.Favorite && source != target && sideItems.Contains(source))
                {
                    e.Effect = DragDropEffects.Move;
                    if (drop) MoveFavorite(source, sideItems.IndexOf(target));
                }
            }
            else if (target != null && target.Path != null && !target.Missing && !target.Path.StartsWith("shell:"))
            {
                if (drop) DoDrop(e, target.Path);
                else e.Effect = DropEffect(e, target.Path);
            }
        }

        void SideMove(int index)
        {
            if (index == sideHover) return;
            int old = sideHover; sideHover = index;
            if (old >= 0 && old < sideBar.Items.Count) sideBar.Invalidate(sideBar.GetItemRectangle(old));
            if (index >= 0) sideBar.Invalidate(sideBar.GetItemRectangle(index));
        }

        void ResizeSideHighlight()
        {
            if (sideHighlight != null) sideHighlight.Dispose();
            sideHighlight = Ui.RoundPath(new RectangleF(8 * s, 2 * s, Math.Max(12 * s, sideBar.ClientSize.Width - 16 * s), 28 * s), 6 * s);
        }

        void PaintSide(object o, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var it = (SideItem)sideBar.Items[e.Index];
            var g = e.Graphics;
            g.FillRectangle(sideSurface, e.Bounds);
            if (it.Path == null)
            {
                g.DrawString(it.Title, sideHeader, sideMuted, new RectangleF(16 * s, e.Bounds.Y, e.Bounds.Width - 24 * s, e.Bounds.Height), sideText);
                return;
            }
            bool on = !searchMode && !it.Missing && (StringComparer.OrdinalIgnoreCase.Equals(it.Path, current) ||
                (current.Length == it.Path.Length + 1 && current[current.Length - 1] == '\\' &&
                 string.Compare(it.Path, 0, current, 0, it.Path.Length, StringComparison.OrdinalIgnoreCase) == 0));
            if (on || e.Index == sideHover)
            {
                g.TranslateTransform(0, e.Bounds.Y);
                g.FillPath(on ? sideAccent : sideHoverBrush, sideHighlight);
                g.TranslateTransform(0, -e.Bounds.Y);
            }
            Brush ink = on ? Brushes.Black : it.Missing ? sideMuted : sideInk;
            g.DrawString(it.Glyph, sideGlyph, ink, 18 * s, e.Bounds.Y + 8 * s);
            g.DrawString(it.ToString(), fUi, ink, new RectangleF(42 * s, e.Bounds.Y, e.Bounds.Width - 50 * s, e.Bounds.Height), sideText);
            if ((e.State & DrawItemState.Focus) != 0) ControlPaint.DrawFocusRectangle(g, e.Bounds, fg, side);
        }

        void SideClick(object o, MouseEventArgs e)
        {
            var it = SideAt(e.Location);
            draggedFavorite = null;
            if (it == null || it.Path == null) return;
            if (e.Button == MouseButtons.Right) SideMenu(it, e.Location);
            else if (e.Button == MouseButtons.Left) OpenSide(it);
        }

        void OpenSide(SideItem it)
        {
            if (it.Missing) return;
            if (it.Path.StartsWith("shell:")) Process.Start("explorer.exe", it.Path);
            else Navigate(it.Path, true);
        }

        void SideMenu(SideItem it, Point location)
        {
            var m = MenuStyle.New(light);
            if (!it.Missing)
            {
                m.Items.Add("Abrir en el Explorador", null, (o, e) => Process.Start("explorer.exe", "\"" + it.Path + "\""));
                if (CanAddFavorite(it.Path)) m.Items.Add("Añadir a Favoritos", null, (o, e) => AddFavorite(it.Path));
            }
            if (it.Favorite && !savingFavorites)
            {
                int index = sideItems.IndexOf(it);
                m.Items.Add("Quitar de Favoritos", null, (o, e) => RemoveFavorite(it));
                if (index > 1) m.Items.Add("Mover arriba", null, (o, e) => MoveFavorite(it, index - 1));
                if (sideItems[index + 1].Favorite) m.Items.Add("Mover abajo", null, (o, e) => MoveFavorite(it, index + 1));
            }
            if (m.Items.Count == 0) { m.Dispose(); return; }
            m.Closed += (o, e) =>
            {
                if (IsHandleCreated) BeginInvoke(new Action(m.Dispose));
                else m.Dispose();
            };
            m.Show(sideBar, location);
        }

        // ---------------- barra superior ----------------
        void PaintTop(object o, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float cy = topBar.Height / 2f;
            { var lp = LightsPos; TrafficLights.Draw(g, lp.X, lp.Y, s, lightsActive, lightsHover >= 0, light); }
            float x = sideBar.Width + 14 * s;
            rBack = new RectangleF(x, cy - 14 * s, 28 * s, 28 * s); rFwd = new RectangleF(x + 30 * s, cy - 14 * s, 28 * s, 28 * s);
            DrawChevron(g, rBack, true, back.Count > 0); DrawChevron(g, rFwd, false, fwd.Count > 0);
            // selector de vista: iconos | lista
            float vx = search.Left - 84 * s;
            rIcons = new RectangleF(vx, cy - 13 * s, 34 * s, 26 * s); rList = new RectangleF(vx + 36 * s, cy - 13 * s, 34 * s, 26 * s);
            rSort = new RectangleF(vx - 44 * s, cy - 13 * s, 34 * s, 26 * s);
            float titleX = x + 70 * s, titleWidth = rSort.Left - titleX - 8 * s;
            if (titleWidth > 0)
            {
                string title = searchMode ? "Resultados" : FolderTitle(current);
                using (var b = new SolidBrush(fg))
                    g.DrawString(title, fUiSemi, b, new RectangleF(titleX, 0, titleWidth, topBar.Height), sideText);
            }
            using (var p = Ui.RoundPath(rSort, 7 * s)) using (var b = new SolidBrush(light ? Color.FromArgb(226, 226, 232) : Color.FromArgb(52, 52, 58))) g.FillPath(b, p);
            using (var fi = new Font("Segoe MDL2 Assets", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel)) using (var b = new SolidBrush(fg))
            { var sf0 = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }; g.DrawString("\uE8CB", fi, b, rSort, sf0); }
            using (var p = Ui.RoundPath(new RectangleF(vx - 2 * s, cy - 15 * s, 74 * s, 30 * s), 7 * s)) using (var b = new SolidBrush(light ? Color.FromArgb(226, 226, 232) : Color.FromArgb(52, 52, 58))) g.FillPath(b, p);
            if (columns == null && gallery == null)
            {
                var onR = list.View == View.LargeIcon ? rIcons : rList;
                using (var p = Ui.RoundPath(onR, 6 * s)) using (var b = new SolidBrush(light ? Color.White : Color.FromArgb(84, 84, 92))) g.FillPath(b, p);
            }
            using (var b = new SolidBrush(fg))
            {
                float q = 4.2f * s, gap = 1.6f * s, ox = rIcons.X + rIcons.Width / 2 - q - gap / 2, oy = cy - q - gap / 2;
                g.FillRectangle(b, ox, oy, q, q); g.FillRectangle(b, ox + q + gap, oy, q, q); g.FillRectangle(b, ox, oy + q + gap, q, q); g.FillRectangle(b, ox + q + gap, oy + q + gap, q, q);
                float lx = rList.X + rList.Width / 2 - 7 * s;
                for (int i = -1; i <= 1; i++) g.FillRectangle(b, lx, cy + i * 4.5f * s - 0.8f * s, 14 * s, 1.7f * s);
            }
            // caja de busqueda
            var sr = new RectangleF(search.Left - 28 * s, search.Top - 6 * s, search.Width + 36 * s, search.Height + 12 * s);
            using (var p = Ui.RoundPath(sr, 7 * s)) using (var b = new SolidBrush(search.BackColor)) g.FillPath(b, p);
            using (var pen = new Pen(sub, 1.6f * s))
            {
                float mx = sr.X + 14 * s, my = cy - 1 * s, r = 5 * s;
                g.DrawEllipse(pen, mx - r, my - r, r * 2, r * 2); g.DrawLine(pen, mx + r * 0.7f, my + r * 0.7f, mx + r * 1.5f, my + r * 1.5f);
            }

            using (var pen = new Pen(line)) g.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        }

        void DrawChevron(Graphics g, RectangleF r, bool left, bool enabled)
        {
            using (var pen = new Pen(enabled ? fg : Color.FromArgb(90, sub), 2f * s))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, d = 5 * s;
                if (left) g.DrawLines(pen, new[] { new PointF(cx + d / 2, cy - d), new PointF(cx - d / 2, cy), new PointF(cx + d / 2, cy + d) });
                else g.DrawLines(pen, new[] { new PointF(cx - d / 2, cy - d), new PointF(cx + d / 2, cy), new PointF(cx - d / 2, cy + d) });
            }
        }

        void TopClick(object o, MouseEventArgs e)
        {
            var lpp = LightsPos; int li = TrafficLights.Hit(e.Location, lpp.X, lpp.Y, s);
            if (li == 0) { Close(); return; }
            if (li == 1) { WindowState = FormWindowState.Minimized; return; }
            if (li == 2) { Borderless.ToggleMax(this); return; }
            if (rBack.Contains(e.Location)) GoBack();
            else if (rFwd.Contains(e.Location)) GoFwd();
            else if (rSort.Contains(e.Location)) SortMenu(topBar, new Point((int)rSort.Left, (int)rSort.Bottom + 4));
            else if (rIcons.Contains(e.Location)) SetView(View.LargeIcon);
            else if (rList.Contains(e.Location)) SetView(View.Details);
            else if (e.X > search.Left - 30 * s) search.Focus();
        }

        // ---------------- búsqueda avanzada ----------------
        void ToggleFilters()
        {
            filtersShown = !filtersShown;
            if (!filtersShown) CancelSearch();
            filterBar.Visible = filtersShown;
            filterBar.Invalidate(); topBar.Invalidate();
            if (filtersShown) search.Focus();
        }

        void ApplyFilters()
        {
            filterBar.Invalidate();
            if (searchMode || searching) StartSearch();
        }

        void PaintFilters(object o, PaintEventArgs e)
        {
            var g = e.Graphics; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float cy = filterBar.Height / 2f, right = filterBar.Width - 14 * s;
            float reserved = ChipWidth(g, "Buscar") + (searching ? ChipWidth(g, "Cancelar") + 8 * s : 0) + 6 * s;
            float x = sideBar.Width + 14 * s, limit = right - reserved;
            rTypePill = Chip(g, ref x, TypeLabels[typeIndex], cy, typeIndex > 0, limit);
            rDatePill = Chip(g, ref x, DateLabels[dateIndex], cy, dateIndex > 0, limit);
            rScopePill = Chip(g, ref x, ScopeLabels[scopeIndex], cy, scopeIndex == 1, limit);
            rCancelPill = RectangleF.Empty;
            if (searching) rCancelPill = ChipRight(g, ref right, "Cancelar", cy, true);
            rRunPill = ChipRight(g, ref right, "Buscar", cy, false);
            using (var pen = new Pen(line)) g.DrawLine(pen, 0, filterBar.Height - 1, filterBar.Width, filterBar.Height - 1);
        }

        float ChipWidth(Graphics g, string text)
        {
            return g.MeasureString(text, fSmall).Width + 18 * s;
        }

        RectangleF Chip(Graphics g, ref float x, string text, float cy, bool active, float limit)
        {
            float width = ChipWidth(g, text);
            if (x + width > limit) return RectangleF.Empty;
            var size = g.MeasureString(text, fSmall);
            var r = new RectangleF(x, cy - size.Height / 2 - 4 * s, width, size.Height + 8 * s);
            PaintChip(g, r, text, active);
            x = r.Right + 8 * s;
            return r;
        }

        RectangleF ChipRight(Graphics g, ref float right, string text, float cy, bool active)
        {
            var size = g.MeasureString(text, fSmall);
            float width = ChipWidth(g, text);
            var r = new RectangleF(right - width, cy - size.Height / 2 - 4 * s, width, size.Height + 8 * s);
            PaintChip(g, r, text, active);
            right = r.Left - 8 * s;
            return r;
        }

        void PaintChip(Graphics g, RectangleF r, string text, bool active)
        {
            var background = active
                ? (light ? Color.FromArgb(210, 224, 246) : Color.FromArgb(58, 74, 104))
                : (light ? Color.FromArgb(232, 232, 236) : Color.FromArgb(48, 48, 54));
            using (var p = Ui.RoundPath(r, 6 * s)) using (var b = new SolidBrush(background)) g.FillPath(b, p);
            using (var b = new SolidBrush(fg)) g.DrawString(text, fSmall, b, r.X + 9 * s, r.Y + 4 * s);
        }

        void FilterClick(object o, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (rTypePill.Contains(e.Location)) { FilterMenu(TypeLabels, 0, e.Location); return; }
            if (rDatePill.Contains(e.Location)) { FilterMenu(DateLabels, 1, e.Location); return; }
            if (rScopePill.Contains(e.Location)) { FilterMenu(ScopeLabels, 2, e.Location); return; }
            if (!rCancelPill.IsEmpty && rCancelPill.Contains(e.Location)) { CancelSearch(); return; }
            if (rRunPill.Contains(e.Location)) { StartSearch(); return; }
        }

        void FilterMenu(string[] labels, int which, Point point)
        {
            var menu = MenuStyle.New(light);
            int current = which == 0 ? typeIndex : which == 1 ? dateIndex : scopeIndex;
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(labels[i]) { Checked = index == current };
                item.Click += (o, e) =>
                {
                    if (which == 0) typeIndex = index; else if (which == 1) dateIndex = index; else scopeIndex = index;
                    ApplyFilters();
                };
                menu.Items.Add(item);
            }
            menu.Closed += (o, e) => menu.Dispose();
            menu.Show(filterBar, point);
        }

        // ---------------- barra de ruta ----------------
        void PaintPath(object o, PaintEventArgs e)
        {
            var g = e.Graphics; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var pen = new Pen(line)) g.DrawLine(pen, 0, 0, pathBar.Width, 0);
            crumbs.Clear();
            var parts = new List<string>();
            var di = new DirectoryInfo(current.TrimEnd('\\') + "\\");
            for (var d = di; d != null; d = d.Parent) parts.Insert(0, d.FullName);
            float x = sideBar.Width + 12 * s, cy = pathBar.Height / 2f;
            using (var fb = new SolidBrush(fg)) using (var sb = new SolidBrush(sub))
            {
                var st = g.MeasureString(statusText, fSmall);
                float maxX = pathBar.Width - st.Width - 20 * s;
                var widths = new float[parts.Count]; float total = 0;
                for (int i = 0; i < parts.Count; i++)
                {
                    widths[i] = g.MeasureString(FolderTitle(parts[i]).TrimEnd('\\'), fSmall).Width;
                    total += widths[i] + (i > 0 ? 12 * s : 0);
                }
                var clip = g.Clip;
                g.SetClip(new RectangleF(0, 0, Math.Max(0, maxX), pathBar.Height));
                if (x + total <= maxX) for (int i = 0; i < parts.Count; i++) DrawCrumb(g, parts, i, ref x, cy, fb, sb);
                else
                {
                    DrawCrumb(g, parts, 0, ref x, cy, fb, sb);
                    if (parts.Count > 1)
                    {
                        var ew = g.MeasureString("…", fSmall);
                        g.DrawString("…", fSmall, sb, x, cy - ew.Height / 2); x += ew.Width + 6 * s;
                        DrawCrumb(g, parts, parts.Count - 1, ref x, cy, fb, sb);
                    }
                }
                g.Clip = clip;
                g.DrawString(statusText, fSmall, sb, pathBar.Width - st.Width - 14 * s, cy - st.Height / 2);
            }
        }

        void DrawCrumb(Graphics g, List<string> parts, int i, ref float x, float cy, Brush fb, Brush sb)
        {
            string name = FolderTitle(parts[i]).TrimEnd('\\');
            var sz = g.MeasureString(name, fSmall);
            var r = new RectangleF(x, cy - sz.Height / 2, sz.Width, sz.Height);
            g.DrawString(name, fSmall, i == parts.Count - 1 ? fb : sb, r.X, r.Y);
            crumbs.Add(new KeyValuePair<RectangleF, string>(r, parts[i]));
            x += sz.Width + 2 * s;
            if (i < parts.Count - 1) { g.DrawString("›", fSmall, sb, x, r.Y); x += 12 * s; }
        }

        void PathClick(object o, MouseEventArgs e)
        {
            foreach (var c in crumbs) if (c.Key.Contains(e.Location)) { Navigate(c.Value, true); return; }
        }

        void PathMove(object o, MouseEventArgs e)
        {
            foreach (var crumb in crumbs)
                if (crumb.Key.Contains(e.Location)) { pathBar.Cursor = Cursors.Hand; return; }
            pathBar.Cursor = Cursors.Default;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (gallery != null) LeaveGallery();
            searchRequest++;
            searching = false;
            columnRequest++;
            columnWatcherRequest++;
            loadSeq++;
            try { if (watcher != null) watcher.Dispose(); if (watchTimer != null) watchTimer.Dispose(); } catch { }
            if (appIcon != null) { Icon = null; appIcon.Dispose(); appIcon = null; }
            bigImgs.Dispose(); smallImgs.Dispose();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing || sideGlyph == null) return;
            sideGlyph.Dispose(); sideGlyph = null;
            sideHeader.Dispose(); sideText.Dispose();
            sideInk.Dispose(); sideMuted.Dispose(); sideAccent.Dispose(); sideHoverBrush.Dispose(); sideSurface.Dispose();
            if (sideHighlight != null) sideHighlight.Dispose();
            fUi.Dispose(); fUiSemi.Dispose(); fSmall.Dispose();
        }
    }
}
