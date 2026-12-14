using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // Spotlight estilo Mac (Alt + Espacio): apps, archivos (indice de Windows), carpetas, ajustes, recientes y calculadora.
    class Spotlight : Form
    {
        public static Spotlight Current;

        public static void Toggle(bool light, float s)
        {
            if (Current != null && !Current.IsDisposed) { Current.Close(); return; }
            Current = new Spotlight(light, s);
            Current.FormClosed += (o, e) => { Current = null; GC.Collect(); };
            Current.Show();
            Current.Activate();
            N.SetForegroundWindow(Current.Handle);
        }

        class Result { public string Title, Sub, Path; public Bitmap Icon; public int Kind; }   // Kind: 0 app, 1 archivo, 2 carpeta, 3 calculo, 4 ajuste

        static List<Result> appIndex;
        static DateTime appIndexAt;
        static readonly object Lock = new object();

        static readonly string[][] SettingsList = {
            new[] { "Configuración", "ms-settings:" }, new[] { "Wi-Fi", "ms-settings:network-wifi" }, new[] { "Bluetooth", "ms-settings:bluetooth" },
            new[] { "Pantalla y brillo", "ms-settings:display" }, new[] { "Sonido", "ms-settings:sound" }, new[] { "Batería y energía", "ms-settings:batterysaver" },
            new[] { "Notificaciones", "ms-settings:notifications" }, new[] { "Fondo de pantalla", "ms-settings:personalization-background" },
            new[] { "Aplicaciones instaladas", "ms-settings:appsfeatures" }, new[] { "Actualizaciones de Windows", "ms-settings:windowsupdate" },
            new[] { "Impresoras", "ms-settings:printers" }, new[] { "Almacenamiento", "ms-settings:storagesense" }, new[] { "Fecha y hora", "ms-settings:dateandtime" },
            new[] { "Administrador de tareas", "taskmgr.exe" }, new[] { "Panel de control", "control.exe" }, new[] { "Papelera de reciclaje", "shell:RecycleBinFolder" },
        };

        float s; bool light;
        TextBox box;
        List<Result> results = new List<Result>();
        List<Result> recent;
        int sel = 0, top = 0;
        System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 140 };
        volatile int searchSeq, iconVersion;
        readonly Font queryFont, titleFont, detailFont, calcFont;
        readonly SolidBrush textBrush, detailBrush, selectionBrush;
        readonly Pen searchPen, dividerPen;
        readonly StringFormat rowText;
        GraphicsPath selectedRow;
        int selectedRowWidth;

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        Spotlight(bool lightTheme, float scale)
        {
            var anchor = Cursor.Position;
            light = lightTheme; s = Ui.ScaleAt(anchor, scale);
            Color bg = Ui.Window(light), fg = Ui.Text(light);
            Color sub = light ? Color.FromArgb(93, 93, 103) : Ui.Secondary(false);
            queryFont = new Font(UiFont.Reg, 19f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            titleFont = new Font(UiFont.Reg, 14f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            detailFont = new Font(UiFont.Reg, 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            calcFont = new Font(UiFont.Semi, 18f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            textBrush = new SolidBrush(fg);
            detailBrush = new SolidBrush(sub);
            selectionBrush = new SolidBrush(Ui.Accent);
            searchPen = new Pen(sub, 2.2f * s);
            dividerPen = new Pen(Ui.Border(light));
            rowText = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            StartPosition = FormStartPosition.Manual; DoubleBuffered = true; BackColor = bg;
            var b = Screen.FromPoint(anchor).WorkingArea;
            int w = Math.Min(b.Width, (int)(680 * s));
            Bounds = Ui.FitToArea(new Rectangle(b.Left + (b.Width - w) / 2, b.Top + (int)(b.Height * 0.22), w, BoxH), b);

            box = new TextBox { BorderStyle = BorderStyle.None, BackColor = bg, ForeColor = fg, Font = queryFont,
                AccessibleName = "Búsqueda Spotlight" };
            UpdateSelectedRow();
            box.SetBounds((int)(52 * s), (int)((BoxH - box.PreferredHeight) / 2), w - (int)(70 * s), box.PreferredHeight);
            box.TextChanged += (o, e) => { debounce.Stop(); debounce.Start(); };
            box.KeyDown += BoxKeyDown;
            Controls.Add(box);
            debounce.Tick += (o, e) => { debounce.Stop(); Search(box.Text); };
            EnsureAppIndexAsync();
        }

        int BoxH { get { return (int)(58 * s); } }
        int RowH { get { return (int)(44 * s); } }
        const int MaxRows = 8;
        int RowsY { get { return BoxH + (int)(5 * s); } }

        void UpdateSelectedRow()
        {
            if (selectedRow != null) selectedRow.Dispose();
            selectedRowWidth = Width;
            selectedRow = Ui.RoundPath(new RectangleF(6 * s, 0, Width - 12 * s, RowH - 2 * s), 7 * s);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (selectedRow != null && Width > 12 * s && selectedRowWidth != Width)
                UpdateSelectedRow();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
            int dark = light ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); box.Focus(); LoadHistoryAsync(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Close(); }

        // ---------- indice de apps (menu Inicio + escritorio) ----------
        static void EnsureAppIndexAsync()
        {
            lock (Lock) { if (appIndex != null && (DateTime.Now - appIndexAt).TotalMinutes < 10) return; }
            var th = new Thread(() =>
            {
                var list = new List<Result>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var dirs = new[] {
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Path.Combine(Program.DataDir, "Apps") };
                foreach (var d in dirs)
                {
                    if (!Directory.Exists(d)) continue;
                    var files = new List<string>();
                    bool deep = d.IndexOf("Start Menu", StringComparison.OrdinalIgnoreCase) >= 0;   // del Escritorio y del dock solo el primer nivel
                    SafeFind(d, files, deep ? 0 : 99);
                    foreach (var f in files)
                    {
                        string name = Path.GetFileNameWithoutExtension(f);
                        string low = name.ToLowerInvariant();
                        if (low.Contains("uninstall") || low.Contains("desinstal") || low.Contains("readme") || low.Contains("léame") || low.Contains("help") || low.Contains("ayuda")) continue;
                        if (!seen.Add(name)) continue;
                        list.Add(new Result { Title = name, Sub = "Aplicación", Path = f, Kind = 0 });
                    }
                }
                lock (Lock) { appIndex = list; appIndexAt = DateTime.Now; }
                var cur = Current;
                if (cur != null && !cur.IsDisposed) try { cur.BeginInvoke(new Action(() => { if (!cur.IsDisposed && cur.box.Text.Trim() != "") cur.Search(cur.box.Text); })); } catch { }
            });
            th.IsBackground = true; th.Start();
        }

        // recorre carpetas saltando las protegidas y los enlaces antiguos (como "Programas")
        static void SafeFind(string dir, List<string> outList, int depth)
        {
            if (depth > 6 && depth < 99) return;
            try
            {
                foreach (var f in Directory.GetFiles(dir)) { string e = Path.GetExtension(f).ToLowerInvariant(); if (e == ".lnk" || e == ".url") outList.Add(f); }
                if (depth >= 99) return;
                foreach (var d in Directory.GetDirectories(dir))
                {
                    try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    SafeFind(d, outList, depth + 1);
                }
            }
            catch { }
        }

        // ---------- busqueda ----------
        void Search(string q)
        {
            q = q.Trim();
            int seq = ++searchSeq;
            if (q == "") { SetResults(recent ?? new List<Result>()); return; }
            var quick = new List<Result>();

            string calc = Calc.Try(q);
            if (calc != null) quick.Add(new Result { Title = "= " + calc, Sub = "Calculadora · Enter para copiar", Path = calc, Kind = 3 });

            List<Result> apps; lock (Lock) apps = appIndex ?? new List<Result>();
            quick.AddRange(Rank(apps, q).Take(5));
            var settings = new List<Result>();
            foreach (var st in SettingsList) settings.Add(new Result { Title = st[0], Sub = "Ajuste de Windows", Path = st[1], Kind = 4 });
            quick.AddRange(Rank(settings, q));
            SetResults(quick);

            if (q.Length < 2) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (seq != searchSeq || IsDisposed) return;
                var files = SortByRelevance(SearchIndex(q), q);
                try { BeginInvoke(new Action(() => { if (seq == searchSeq && !IsDisposed) SetResults(quick.Concat(files).ToList()); })); } catch { }
            });
        }

        // Similitud sin distinguir mayúsculas, acentos ni separadores. Todo y cada palabra deben coincidir.
        // Normaliza la consulta una vez y devuelve el puntuador reutilizable para muchos títulos.
        internal static Func<string, int> Scorer(string q)
        {
            string k = Norm(q);
            if (k == "") return title => 0;
            var terms = new List<string>();
            foreach (var part in k.Split(' ')) if (part.Length > 0) terms.Add(part);
            return title =>
            {
                if (string.IsNullOrEmpty(title)) return 0;
                string t = Norm(title);
                if (t == "") return 0;
                int total = 0;
                foreach (var term in terms)
                {
                    int part = TermScore(t, term);
                    if (part == 0) return 0;
                    total += part;
                }
                int score = total / terms.Count;
                if (t == k) score += 40;
                else if (t.StartsWith(k, StringComparison.Ordinal)) score += 15;
                return score;
            };
        }

        static int TermScore(string title, string term)
        {
            if (title == term) return 100;
            if (title.StartsWith(term, StringComparison.Ordinal)) return 85;
            var words = title.Split(' ');
            foreach (var word in words) if (word == term) return 75;
            foreach (var word in words) if (word.StartsWith(term, StringComparison.Ordinal)) return 60;
            if (title.IndexOf(term, StringComparison.Ordinal) >= 0) return 45;
            if (term.Length >= 2 && InitialsStartWith(title, term)) return 40;
            if (term.Length >= 2 && InitialsInOrder(title, term)) return 25;
            if (term.Length >= 4)
                foreach (var word in words)
                    if (word.Length >= 3 && Math.Abs(word.Length - term.Length) <= 1 && Near(word, term)) return 20;
            return 0;
        }

        static string Norm(string text)
        {
            bool plain = true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 128 || c == '_' || c == '-' || c == '.' || c == '·' || c == '/' || c == '\\') { plain = false; break; }
            }
            if (plain) return text.Trim().ToLowerInvariant();
            var sb = new StringBuilder(text.Length);
            bool space = false;
            foreach (char c in text.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                char l = char.ToLowerInvariant(c);
                if (l == ' ' || l == '_' || l == '-' || l == '.' || l == '·' || l == '/' || l == '\\')
                {
                    if (!space && sb.Length > 0) sb.Append(' ');
                    space = true;
                    continue;
                }
                sb.Append(l); space = false;
            }
            return sb.ToString().TrimEnd();
        }

        static bool InitialsStartWith(string title, string term)
        {
            int i = 0;
            bool wordStart = true;
            foreach (char c in title)
            {
                if (c == ' ') { wordStart = true; continue; }
                if (!wordStart) continue;
                if (i == term.Length) return true;
                if (c != term[i]) return false;
                i++; wordStart = false;
            }
            return i == term.Length;
        }

        // Iniciales de palabras en orden, permitiendo saltar palabras: "vgc" -> Visual Studio Game Code.
        static bool InitialsInOrder(string title, string term)
        {
            int j = 0;
            bool wordStart = true;
            foreach (char c in title)
            {
                if (c == ' ') { wordStart = true; continue; }
                if (!wordStart) continue;
                wordStart = false;
                if (j < term.Length && c == term[j]) j++;
                if (j == term.Length) return true;
            }
            return false;
        }

        // Distancia de edición corta (incluye letras intercambiadas) con un búfer propio de cada hilo.
        [ThreadStatic] static int[,] distanceBuffer;

        static bool Near(string a, string b)
        {
            int n = Math.Min(a.Length, 63), m = Math.Min(b.Length, 63);
            var d = distanceBuffer ?? (distanceBuffer = new int[64, 64]);
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int best = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1] &&
                        d[i - 2, j - 2] + 1 < best) best = d[i - 2, j - 2] + 1;
                    d[i, j] = best;
                }
            return d[n, m] <= 1;
        }

        static List<Result> SortByRelevance(List<Result> items, string q)
        {
            var score = Scorer(q);
            return items.Select((r, i) => new { r, i, score = score(r.Title) })
                .OrderByDescending(x => x.score)
                .ThenBy(x => x.i)
                .Select(x => x.r).ToList();
        }

        static IEnumerable<Result> Rank(List<Result> items, string q)
        {
            var score = Scorer(q);
            return items.Select((r, i) => new { r, i, score = score(r.Title) })
                .Where(x => x.score > 0)
                .OrderByDescending(x => x.score)
                .ThenBy(x => x.r.Title.Length)
                .ThenBy(x => x.i)
                .Select(x => x.r);
        }

        static List<Result> SearchIndex(string q)
        {
            var list = new List<Result>();
            try
            {
                string safe = q.Replace("'", "''").Replace("\"", "");
                string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/');
                using (var cn = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';"))
                {
                    cn.Open();
                    var cmd = cn.CreateCommand();
                    cmd.CommandText = "SELECT TOP 12 System.ItemUrl, System.ItemNameDisplay, System.ItemType FROM SYSTEMINDEX " +
                        "WHERE CONTAINS(System.FileName, '\"" + safe + "*\"') AND SCOPE='file:" + user + "' " +
                        "AND NOT System.ItemUrl LIKE '%/node_modules/%' AND NOT System.ItemUrl LIKE '%/.git/%' AND NOT System.ItemUrl LIKE '%/AppData/%' " +
                        "ORDER BY System.DateModified DESC";
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            string url = Convert.ToString(r[0]);
                            if (!url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
                            string path = Uri.UnescapeDataString(url.Substring(5)).Replace('/', '\\');
                            bool dir = Directory.Exists(path);
                            string folder = Path.GetDirectoryName(path) ?? "";
                            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                            if (folder.StartsWith(home, StringComparison.OrdinalIgnoreCase)) folder = "~" + folder.Substring(home.Length);
                            list.Add(new Result { Title = Path.GetFileName(path), Sub = (dir ? "Carpeta · " : "") + folder, Path = path, Kind = dir ? 2 : 1 });
                        }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            return list;
        }

        void SetResults(List<Result> list)
        {
            results = list; sel = 0; top = 0;
            int rows = Math.Min(MaxRows, results.Count);
            Height = BoxH + (rows > 0 ? rows * RowH + (int)(10 * s) : 0);
            Ui.KeepOnScreen(this);
            LoadIconsAsync(results.Take(MaxRows + 4).ToList());
            Invalidate();
        }

        void LoadIconsAsync(List<Result> list)
        {
            int version = ++iconVersion;
            if (!list.Any(r => r.Icon == null && r.Kind != 3)) return;
            ShellStaWorker.Enqueue(() =>
            {
                foreach (var r in list)
                {
                    if (IsDisposed || iconVersion != version) return;
                    if (r.Icon != null || r.Kind == 3) continue;
                    string p = r.Kind == 4 ? (r.Path.StartsWith("ms-settings", StringComparison.OrdinalIgnoreCase) ? Path.Combine(Environment.SystemDirectory, "control.exe") : r.Path) : r.Path;
                    if (r.Kind == 4 && !File.Exists(p)) p = Path.Combine(Environment.SystemDirectory, p);
                    var icon = Shell.GetIcon(p, 48, r.Kind == 1 ? 0 : 4);
                    if (IsDisposed || iconVersion != version) { if (icon != null) icon.Dispose(); return; }
                    r.Icon = icon;
                    try { BeginInvoke(new Action(() => { if (!IsDisposed && iconVersion == version) Invalidate(); })); }
                    catch (InvalidOperationException) { }
                }
            });
        }

        // ---------- teclado ----------
        void BoxKeyDown(object o, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; if (box.Text != "") box.Text = ""; else Close(); }
            else if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; MoveSel(1); }
            else if (e.KeyCode == Keys.Up) { e.SuppressKeyPress = true; MoveSel(-1); }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (results.Count == 0) { debounce.Stop(); Search(box.Text); if (results.Count == 0) return; }
                Run(results[sel], e.Control);
            }
            else if (e.KeyCode == Keys.Space && e.Shift && results.Count > 0 && (results[sel].Kind == 1 || results[sel].Kind == 2))
            {
                e.SuppressKeyPress = true; var p = results[sel].Path; Close(); QuickLook.Toggle(p, light);
            }
            else if (e.KeyCode == Keys.C && e.Control && box.SelectionLength == 0 && results.Count > 0)
            {
                e.SuppressKeyPress = true;
                try { Clipboard.SetText(results[sel].Path); }
                catch (Exception ex) { ThreadPool.QueueUserWorkItem(_ => Program.Log(ex)); }
            }
        }

        void MoveSel(int d)
        {
            if (results.Count == 0) return;
            int previous = sel, previousTop = top;
            sel = Math.Max(0, Math.Min(results.Count - 1, sel + d));
            if (sel < top) top = sel;
            if (sel >= top + MaxRows) top = sel - MaxRows + 1;
            if (previousTop != top) Invalidate(new Rectangle(0, RowsY, Width, Height - RowsY));
            else InvalidateSelection(previous);
        }

        void InvalidateSelection(int previous)
        {
            if (previous == sel) return;
            Invalidate(new Rectangle(0, RowsY + (previous - top) * RowH, Width, RowH));
            Invalidate(new Rectangle(0, RowsY + (sel - top) * RowH, Width, RowH));
        }

        int ResultAt(Point p)
        {
            if (p.X < 6 * s || p.X >= Width - 6 * s || p.Y < RowsY) return -1;
            int slot = (p.Y - RowsY) / RowH;
            return slot < MaxRows && slot + top < results.Count ? slot + top : -1;
        }

        void Run(Result r, bool reveal)
        {
            RememberHistory(r.Kind, r.Path);
            Close();
            if (r.Kind == 3)
            {
                try { Clipboard.SetText(r.Path); }
                catch (Exception ex) { ThreadPool.QueueUserWorkItem(_ => Program.Log(ex)); }
                return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (reveal && r.Kind <= 2) FileOps.ShowInExplorer(r.Path);
                    else if (r.Kind == 4 && r.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                        using (Process.Start("explorer.exe", r.Path)) { }
                    else if (r.Kind == 0 && LauncherData.AppPath(r.Path))
                    {
                        using (Process.Start(new ProcessStartInfo(r.Path) { UseShellExecute = true })) { }
                        LauncherData.Record(r.Path);
                    }
                    else FileOps.Open(r.Path);
                }
                catch (Exception ex) { Program.Log(ex); }
            });
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = ResultAt(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0) Run(results[i], false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = ResultAt(e.Location);
            if (i < 0) return;
            int previous = sel;
            sel = i;
            InvalidateSelection(previous);
        }

        protected override void OnMouseWheel(MouseEventArgs e) { MoveSel(e.Delta > 0 ? -1 : 1); }

        // ---------- recientes ----------
        static readonly object HistoryLock = new object();
        static System.Threading.Tasks.Task historyWork;
        static int historyVersion;
        static bool historyEnabled = true;
        const int HistoryMax = 50;
        static string HistoryFile { get { return Path.Combine(Program.DataDir, "recientes.txt"); } }

        static void QueueHistory(Action action)
        {
            lock (HistoryLock)
            {
                if (historyWork == null || historyWork.IsCompleted)
                    historyWork = System.Threading.Tasks.Task.Factory.StartNew(action, CancellationToken.None,
                        System.Threading.Tasks.TaskCreationOptions.None, System.Threading.Tasks.TaskScheduler.Default);
                else historyWork = historyWork.ContinueWith(_ => action(), System.Threading.Tasks.TaskScheduler.Default);
            }
        }

        internal static void SetHistoryEnabled(bool enabled)
        {
            if (historyEnabled == enabled) return;
            historyEnabled = enabled;
            RefreshHistory();
        }

        internal static void ClearHistory()
        {
            QueueHistory(() =>
            {
                try { File.Delete(HistoryFile); }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) { Program.Log(ex); }
            });
            RefreshHistory();
        }

        static void RefreshHistory()
        {
            historyVersion++;
            var window = Current;
            if (window == null || window.IsDisposed) return;
            window.recent = null;
            if (window.box.Text.Trim() == "") window.Search("");
            window.LoadHistoryAsync();
        }

        void LoadHistoryAsync()
        {
            if (!historyEnabled) return;
            int version = historyVersion;
            QueueHistory(() =>
            {
                var list = ReadHistory();
                if (list.Count == 0) return;
                try { BeginInvoke(new Action(() => { if (IsDisposed || version != historyVersion) return; recent = list; if (box.Text.Trim() == "" && results.Count == 0) SetResults(list); })); }
                catch (InvalidOperationException) { }
            });
        }

        static bool LocalHistoryPath(string path, int kind)
        {
            try
            {
                string root = Path.GetPathRoot(path);
                if (root == null || root.Length != 3 || root[1] != ':' || root[2] != '\\') return false;
                var drive = new DriveInfo(root).DriveType;
                if (drive != DriveType.Fixed && drive != DriveType.Removable && drive != DriveType.Ram && drive != DriveType.CDRom) return false;
                return kind == 2 ? Directory.Exists(path) : File.Exists(path);
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
        }

        static List<Result> ReadHistory()
        {
            var list = new List<Result>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(HistoryFile)) return list;
                foreach (var line in File.ReadAllLines(HistoryFile))
                {
                    int tab = line.IndexOf('\t');
                    int kind;
                    if (tab < 1 || !int.TryParse(line.Substring(0, tab), out kind)) continue;
                    if (kind < 0 || kind > 2) continue;
                    string path = line.Substring(tab + 1);
                    if (path == "" || !seen.Add(path)) continue;
                    if (!LocalHistoryPath(path, kind)) continue;
                    list.Add(new Result { Title = Path.GetFileName(path.TrimEnd('\\')), Sub = "Reciente", Path = path, Kind = kind });
                    if (list.Count == HistoryMax) break;
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            return list;
        }

        static void RememberHistory(int kind, string path)
        {
            if (!historyEnabled || kind < 0 || kind > 2 || string.IsNullOrEmpty(path)) return;
            QueueHistory(() =>
            {
                try
                {
                    if (!LocalHistoryPath(path, kind)) return;
                    var lines = new List<string> { kind + "\t" + path };
                    if (File.Exists(HistoryFile))
                        foreach (var line in File.ReadAllLines(HistoryFile))
                        {
                            int tab = line.IndexOf('\t');
                            int old;
                            if (tab < 1 || line.Length == tab + 1 || !int.TryParse(line.Substring(0, tab), out old)) continue;
                            if (old < 0 || old > 2) continue;
                            string p = line.Substring(tab + 1);
                            if (p.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!LocalHistoryPath(p, old)) continue;
                            lines.Add(line);
                            if (lines.Count == HistoryMax) break;
                        }
                    Directory.CreateDirectory(Program.DataDir);
                    string temp = HistoryFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllLines(temp, lines);
                        if (File.Exists(HistoryFile)) File.Replace(temp, HistoryFile, null);
                        else File.Move(temp, HistoryFile);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                catch (Exception ex) { Program.Log(ex); }
            });
        }

        // ---------- dibujo ----------
        protected override void OnPaint(PaintEventArgs pe)
        {
            var g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            // lupa
            if (pe.ClipRectangle.Top < BoxH)
            {
                float cx = 26 * s, cy = BoxH / 2f - 2 * s, r = 8 * s;
                g.DrawEllipse(searchPen, cx - r, cy - r, r * 2, r * 2);
                g.DrawLine(searchPen, cx + r * 0.7f, cy + r * 0.7f, cx + r * 1.6f, cy + r * 1.6f);
                if (box.Text == "") g.DrawString("Búsqueda Spotlight", queryFont, detailBrush, box.Left - 2, box.Top - 1);
            }
            if (results.Count == 0) return;
            g.DrawLine(dividerPen, 0, BoxH - 1, Width, BoxH - 1);

            for (int i = top; i < Math.Min(results.Count, top + MaxRows); i++)
            {
                int y = RowsY + (i - top) * RowH;
                if (y >= pe.ClipRectangle.Bottom || y + RowH <= pe.ClipRectangle.Top) continue;
                var r = results[i];
                bool on = i == sel;
                if (on)
                {
                    g.TranslateTransform(0, y);
                    g.FillPath(selectionBrush, selectedRow);
                    g.TranslateTransform(0, -y);
                }
                float ix = 16 * s, isz = 28 * s, tx = ix + isz + 12 * s;
                if (r.Kind == 3) g.DrawString("=", calcFont, on ? Brushes.Black : textBrush, ix + 6 * s, y + 6 * s);
                else if (r.Icon != null) g.DrawImage(r.Icon, ix, y + (RowH - isz) / 2 - s, isz, isz);
                g.DrawString(r.Title, titleFont, on ? Brushes.Black : textBrush, new RectangleF(tx, y + 4 * s, Width - tx - 16 * s, 20 * s), rowText);
                g.DrawString(r.Sub, detailFont, on ? Brushes.Black : detailBrush, new RectangleF(tx, y + 22 * s, Width - tx - 16 * s, 18 * s), rowText);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            debounce.Stop();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing || selectedRow == null) return;
            selectedRow.Dispose(); selectedRow = null;
            queryFont.Dispose(); titleFont.Dispose(); detailFont.Dispose(); calcFont.Dispose();
            textBrush.Dispose(); detailBrush.Dispose(); selectionBrush.Dispose();
            searchPen.Dispose(); dividerPen.Dispose(); rowText.Dispose();
            debounce.Dispose();
        }
    }
}
