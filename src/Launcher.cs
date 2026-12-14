using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MacDock
{
    sealed class LauncherEntry
    {
        internal readonly string Path, Name, Folder;
        internal readonly bool Document, Destination, SystemTool;
        internal readonly LauncherPower? Power;
        internal readonly bool Calculation;
        internal bool App { get { return !Document && !Destination; } }
        internal bool Packaged { get { return App && LauncherPackaged.PathIsPackaged(Path); } }

        internal LauncherEntry(string path, bool document = false, string folder = null, bool systemTool = false)
        {
            Path = path;
            Name = System.IO.Path.GetFileNameWithoutExtension(path);
            Document = document;
            Folder = folder;
            SystemTool = systemTool;
        }

        internal LauncherEntry(string path, string name)
            : this(path, name, true)
        {
        }

        internal LauncherEntry(string path, string name, bool destination, bool calculation = false)
        {
            Path = path;
            Name = name;
            Destination = destination;
            Calculation = calculation;
        }

        internal LauncherEntry(string name, LauncherPower power) : this("", name) { Power = power; }
    }

    static class LauncherPackaged
    {
        const string Prefix = @"shell:AppsFolder\";
        static readonly Regex Id = new Regex(@"\A[A-Za-z0-9._-]+![A-Za-z0-9._-]+\z", RegexOptions.CultureInvariant);
        static LauncherEntry[] cached;
        static long lastScan;

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Item
        {
            [PreserveSig] int BindToHandler(IntPtr ctx, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out Items values);
            [PreserveSig] int GetParent(out IntPtr parent);
            [PreserveSig] int GetDisplayName(uint kind, out IntPtr name);
            [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        }

        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Items
        {
            [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out Item item, out uint fetched);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out Item item);

        internal static bool PathIsPackaged(string path)
        {
            return path != null && path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool ValidPath(string path)
        {
            return PathIsPackaged(path) && path.Length <= 259 && Id.IsMatch(path.Substring(Prefix.Length));
        }

        static string DisplayName(Item item, uint kind)
        {
            IntPtr value;
            int result = item.GetDisplayName(kind, out value);
            try { return result == 0 && value != IntPtr.Zero ? Marshal.PtrToStringUni(value) : null; }
            finally { if (value != IntPtr.Zero) Marshal.FreeCoTaskMem(value); }
        }

        static LauncherEntry[] Scan(Func<bool> cancelled)
        {
            var result = new List<LauncherEntry>();
            Item folder = null;
            Items apps = null;
            try
            {
                var iid = typeof(Item).GUID;
                if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iid, out folder) != 0 || folder == null)
                    return null;
                Guid handler = new Guid("94f60519-2850-4924-aa5a-d15e84868039"), enumeration = typeof(Items).GUID;
                if (folder.BindToHandler(IntPtr.Zero, ref handler, ref enumeration, out apps) != 0 || apps == null) return null;
                while (!cancelled())
                {
                    Item app;
                    uint fetched;
                    int status = apps.Next(1, out app, out fetched);
                    if (app == null) return status == 1 ? result.ToArray() : null;
                    try
                    {
                        if (status != 0 || fetched != 1) return status == 1 ? result.ToArray() : null;
                        const uint excluded = 0x00181000; // NONENUMERATED | HIDDEN | SYSTEM
                        uint attrs;
                        if (app.GetAttributes(excluded, out attrs) < 0 || (attrs & excluded) != 0) continue;
                        string id = DisplayName(app, 0x80018001);
                        if (string.IsNullOrEmpty(id) || id.Length > 240 || !Id.IsMatch(id)) continue;
                        string name = DisplayName(app, 0);
                        if (!string.IsNullOrWhiteSpace(name)) result.Add(new LauncherEntry(Prefix + id, name.Trim(), false));
                    }
                    finally { Marshal.ReleaseComObject(app); }
                }
            }
            catch (COMException) { return null; }
            finally
            {
                if (apps != null) Marshal.ReleaseComObject(apps);
                if (folder != null) Marshal.ReleaseComObject(folder);
            }
            return null;
        }

        // Solo el worker STA del Shell accede a la instantánea; no se retienen objetos COM.
        internal static int Append(List<LauncherEntry> catalog, Func<bool> cancelled)
        {
            if (cached == null || Stopwatch.GetTimestamp() - lastScan >= 300L * Stopwatch.Frequency)
            {
                var fresh = Scan(cancelled);
                if (fresh != null) { cached = fresh; lastScan = Stopwatch.GetTimestamp(); }
            }
            if (cached == null || cancelled()) return 0;
            var names = new HashSet<string>(catalog.Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int before = catalog.Count;
            foreach (var entry in cached)
                if (paths.Add(entry.Path) && names.Add(entry.Name)) catalog.Add(entry);
            if (catalog.Count != before)
                catalog.Sort((a, b) =>
                {
                    int byName = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    return byName != 0 ? byName : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
                });
            return catalog.Count - before;
        }
    }

    static class LauncherDestinations
    {
        internal const string ProfileUri = "ms-settings:yourinfo";
        static readonly LauncherEntry[] Pages = {
            Page("display", "Pantalla"), Page("network", "Red e Internet"),
            Page("bluetooth", "Bluetooth"), Page("sound", "Sonido"),
            Page("powersleep", "Energía y suspensión"), Page("appsfeatures", "Aplicaciones instaladas"),
            Page("windowsupdate", "Windows Update"), Page("privacy", "Privacidad"),
            new LauncherEntry(ProfileUri, "Configuración: Tu información"), Page("personalization", "Personalización"),
            Page("colors", "Colores"), Page("themes", "Temas"),
            Page("dateandtime", "Fecha y hora"), Page("regionlanguage", "Idioma y región"),
            Page("mousetouchpad", "Ratón"), Page("printers", "Impresoras y escáneres"),
            Page("defaultapps", "Aplicaciones predeterminadas"), Page("notifications", "Notificaciones"),
            Page("storagesense", "Almacenamiento"), Page("about", "Acerca de Windows")
        };

        static LauncherEntry Page(string uri, string name)
        {
            return new LauncherEntry("ms-settings:" + uri, "Configuración: " + name);
        }

        internal static List<LauncherEntry> Read()
        {
            var entries = new List<LauncherEntry>(Pages);
            Folder(entries, "Documentos", "FDD39AD0-238F-46AF-ADB4-6C85480369C7");
            Folder(entries, "Descargas", "374DE290-123F-4565-9164-39C4925E467B");
            Folder(entries, "Imágenes", "33E28130-4E1E-4676-835A-98395C3BC3BB");
            entries.Add(new LauncherEntry("shell:MyComputerFolder", "Explorador de archivos"));
            return entries;
        }

        static void Folder(List<LauncherEntry> entries, string name, string id)
        {
            var guid = new Guid(id);
            IntPtr path;
            int error = N.SHGetKnownFolderPath(ref guid, 0x4000, IntPtr.Zero, out path);
            try
            {
                if (error == 0 && path != IntPtr.Zero)
                    entries.Add(new LauncherEntry(Marshal.PtrToStringUni(path), name));
            }
            finally { if (path != IntPtr.Zero) N.CoTaskMemFree(path); }
        }
    }

    static class LauncherCatalog
    {
        static readonly HashSet<string> AppTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".exe", ".msc", ".cpl", ".appref-ms"
        };
        static readonly HashSet<string> HiddenTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".chm", ".txt", ".pdf", ".url", ".html", ".htm"
        };
        // Nombres de carpeta vistos en menús Inicio en inglés y localizados.
        static readonly HashSet<string> SystemFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Accessibility", "Accesibilidad", "Facilidad de acceso", "Ease of Access",
            "Accessories", "Accesorios", "Windows Accessories", "Accesorios de Windows",
            "Administrative Tools", "Herramientas administrativas", "Windows Administrative Tools",
            "System Tools", "Herramientas del sistema", "Windows System", "Sistema Windows",
            "Systemprogramme", "Zubehör", "Verwaltung", "Outils système", "Accessoires", "Outils d'administration"
        };

        internal static bool IsSystemTool(string folder, string target)
        {
            if (folder != null && SystemFolders.Contains(folder)) return true;
            if (string.IsNullOrEmpty(target)) return false;
            string extension = Path.GetExtension(target);
            if (extension.Equals(".msc", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".cpl", StringComparison.OrdinalIgnoreCase)) return true;
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            if (windows.Length == 0) return false;
            return target.StartsWith(windows + "\\System32\\", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith(windows + "\\SysWOW64\\", StringComparison.OrdinalIgnoreCase) ||
                target.Equals(windows + "\\regedit.exe", StringComparison.OrdinalIgnoreCase) ||
                target.Equals(windows + "\\explorer.exe", StringComparison.OrdinalIgnoreCase);
        }

        internal static string[] StartFolders()
        {
            return new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) };
        }

        internal static List<LauncherEntry> Read(string[] folders, Func<bool> cancelled, out int duplicates, out int hidden)
        {
            var paths = new List<string>();
            var stamps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders) Collect(folder, 0, cancelled, paths, stamps);
            if (!cancelled() && stamps.Any(pair => Stamp(pair.Key) != pair.Value))
            {
                paths.Clear();
                stamps.Clear();
                foreach (var folder in folders) Collect(folder, 0, cancelled, paths, stamps);
            }
            duplicates = hidden = 0;
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var apps = new List<LauncherEntry>();
            foreach (var path in paths)
            {
                if (cancelled()) break;
                if (!seen.Add(path)) continue;
                string extension = Path.GetExtension(path), target = path, args;
                if (HiddenTypes.Contains(extension) ||
                    (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                        !Shell.TryReadLnk(path, out target, out args)) ||
                    (!string.IsNullOrEmpty(target) && !AppTypes.Contains(Path.GetExtension(target))))
                {
                    hidden++;
                    continue;
                }
                string folder = FirstFolder(path, folders);
                var entry = new LauncherEntry(path, folder: folder, systemTool: IsSystemTool(folder, target));
                // Los accesos sin destino no tienen una identidad suficiente para fusionarlos.
                if (!string.IsNullOrEmpty(target) && !unique.Add(entry.Name + "\0" + target)) duplicates++;
                else apps.Add(entry);
            }
            return apps.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static string FirstFolder(string path, string[] roots)
        {
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                string prefix = root.TrimEnd('\\') + "\\";
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                int start = prefix.Length;
                if (path.Length >= start + 9 &&
                    string.Compare(path, start, "Programs\\", 0, 9, StringComparison.OrdinalIgnoreCase) == 0) start += 9;
                int end = path.IndexOf('\\', start);
                return end < 0 ? null : path.Substring(start, end - start);
            }
            return null;
        }

        static long Stamp(string folder)
        {
            try { return Directory.GetLastWriteTimeUtc(folder).Ticks; }
            catch (IOException) { return -1; }
            catch (UnauthorizedAccessException) { return -1; }
        }

        static void Collect(string folder, int depth, Func<bool> cancelled, List<string> paths, Dictionary<string, long> stamps)
        {
            if (string.IsNullOrEmpty(folder) || depth > 8 || cancelled()) return;
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
                stamps[folder] = Stamp(folder);
                foreach (var path in Directory.EnumerateFiles(folder))
                {
                    if (cancelled()) return;
                    string extension = Path.GetExtension(path);
                    if ((extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                        extension.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase) || HiddenTypes.Contains(extension)) &&
                        (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) paths.Add(path);
                }
                foreach (var sub in Directory.EnumerateDirectories(folder)) Collect(sub, depth + 1, cancelled, paths, stamps);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static readonly HashSet<string> DocumentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".txt", ".md", ".pdf", ".doc", ".docx", ".odt", ".xls", ".xlsx", ".ods", ".csv",
            ".ppt", ".pptx", ".odp", ".rtf", ".png", ".jpg", ".jpeg", ".webp"
        };

        internal static List<LauncherEntry> ReadDocuments(string folder, Func<bool> cancelled)
        {
            var result = new List<LauncherEntry>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder) || cancelled()) return result;
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var link in new DirectoryInfo(folder).EnumerateFiles("*.lnk")
                    .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0)
                    .OrderByDescending(file => file.LastWriteTimeUtc).Take(20))
                {
                    if (cancelled()) break;
                    string target, args;
                    Shell.ReadLnk(link.FullName, out target, out args);
                    if (!string.IsNullOrEmpty(args) || string.IsNullOrEmpty(target) || target.Length <= 3 ||
                        target[1] != ':' || target[2] != '\\' || !DocumentTypes.Contains(Path.GetExtension(target)) ||
                        new DriveInfo(Path.GetPathRoot(target)).DriveType != DriveType.Fixed || !File.Exists(target) ||
                        (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0 || !seen.Add(target)) continue;
                    result.Add(new LauncherEntry(target, true));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }
    }

    static class LauncherData
    {
        internal const int PinLimit = 96, RecentLimit = 24;
        internal const string Pins = "lanzador-anclados.txt", Recent = "lanzador-recientes.txt", Hidden = "lanzador-ocultar-recientes.txt";

        internal static bool AppPath(string path)
        {
            if (LauncherPackaged.PathIsPackaged(path)) return LauncherPackaged.ValidPath(path);
            if (string.IsNullOrEmpty(path) || path.Length > 259 || path.Length <= 3 || path[1] != ':' || path[2] != '\\' ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
            return path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase);
        }

        internal static List<string> Read(string name, int limit)
        {
            string path = Path.Combine(Program.DataDir, name);
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 128 * 1024) return new List<string>();
            var rows = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(fileStream))
            {
                string row;
                while (rows.Count < limit && (row = reader.ReadLine()) != null)
                    if (AppPath(row) && seen.Add(row)) rows.Add(row);
            }
            return rows;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int kind, string association, string extra,
            System.Text.StringBuilder output, ref uint length);

        internal static List<string> SeedPins(List<LauncherEntry> catalog)
        {
            var preferred = new[] { new[] { "Explorador de archivos", "File Explorer" },
                new[] { "Configuración", "Settings" }, new[] { "" },
                new[] { "Terminal", "Windows Terminal" }, new[] { "Calculadora", "Calculator" },
                new[] { "Bloc de notas", "Notepad" } };
            var browser = new System.Text.StringBuilder(260);
            uint length = 260;
            if (AssocQueryString(0x1000, 4, "https", null, browser, ref length) == 0) preferred[2][0] = browser.ToString();
            var pins = new List<string>();
            foreach (var names in preferred)
            {
                var entry = catalog.FirstOrDefault(app => names.Contains(app.Name, StringComparer.OrdinalIgnoreCase) && AppPath(app.Path));
                if (entry != null && !pins.Contains(entry.Path, StringComparer.OrdinalIgnoreCase)) pins.Add(entry.Path);
            }
            return pins;
        }

        internal static void Write(string name, IEnumerable<string> rows)
        {
            string path = Path.Combine(Program.DataDir, name), temp = path + ".tmp";
            try
            {
                File.WriteAllLines(temp, rows);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static void Record(string path)
        {
            if (!AppPath(path)) return;
            ShellStaWorker.Enqueue(() => RecordNow(path));
        }

        internal static void RecordNow(string path)
        {
            if (!AppPath(path)) return;
            var rows = Read(Recent, RecentLimit);
            rows.RemoveAll(item => string.Equals(path, item, StringComparison.OrdinalIgnoreCase));
            rows.Insert(0, path);
            Write(Recent, rows.Take(RecentLimit));
        }
    }

    enum LauncherPower { Lock, Logoff, Suspend, Restart, Shutdown }

    static class LauncherActions
    {
        internal static LauncherEntry Web(string query, int engine)
        {
            string root;
            switch (engine)
            {
                case 0: root = "https://www.bing.com/search?q="; break;
                case 1: root = "https://www.google.com/search?q="; break;
                case 2: root = "https://duckduckgo.com/?q="; break;
                default: return null;
            }
            try { return new LauncherEntry(root + Uri.EscapeDataString(query), "Buscar en la web: " + query); }
            catch (UriFormatException) { return null; }
        }

        internal static bool Open(string path, bool elevated, Action<ProcessStartInfo> execute)
        {
            if (LauncherPackaged.PathIsPackaged(path))
            {
                if (elevated || !LauncherPackaged.ValidPath(path)) return false;
                execute(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    path) { UseShellExecute = true });
                return true;
            }
            if (elevated && !LauncherData.AppPath(path)) return false;
            var info = new ProcessStartInfo(path) { UseShellExecute = true };
            if (elevated) info.Verb = "runas";
            try { execute(info); return true; }
            catch (Win32Exception ex) { if (elevated && ex.NativeErrorCode == 1223) return false; throw; }
        }

        internal static bool Power(LauncherPower action, Func<string, bool> confirm, Action<LauncherPower> execute)
        {
            string label;
            switch (action)
            {
                case LauncherPower.Lock: label = "bloquear"; break;
                case LauncherPower.Suspend: label = "suspender"; break;
                case LauncherPower.Logoff: label = "cerrar sesión"; break;
                case LauncherPower.Restart: label = "reiniciar"; break;
                case LauncherPower.Shutdown: label = "apagar"; break;
                default: return false;
            }
            if (label != null && !confirm(label)) return false;
            execute(action);
            return true;
        }

        internal static void ExecutePower(LauncherPower action)
        {
            switch (action)
            {
                case LauncherPower.Lock: PowerActions.Lock(); break;
                case LauncherPower.Suspend: PowerActions.Suspend(); break;
                case LauncherPower.Logoff: PowerActions.Logoff(); break;
                case LauncherPower.Restart: PowerActions.Restart(); break;
                case LauncherPower.Shutdown: PowerActions.Shutdown(); break;
            }
        }

        internal static void Execute(ProcessStartInfo info) { using (Process.Start(info)) { } }
    }

    sealed partial class Launcher : Form
    {
        readonly bool animate;
        readonly Point anchor;
        readonly float fallbackScale;
        readonly IntPtr previousWindow;
        Timer fadeTimer;
        long fadeAt;
        long openingTick;
        float openingScale, openingVelocity;
        byte alpha = 255, fadeFrom, fadeTo;
        bool closingFade, immediateClose, returnFocus = true;
        const int IconLimit = 64;
        readonly string[] folders;
        readonly bool includePackaged;
        static List<LauncherEntry> cachedCatalog;
        static string[] cachedCatalogFolders;
        static long catalogScannedAt;
        readonly int webEngine;
        readonly bool showCategories, seedPins, showSystemTools;
        readonly int glassIntensity, glassBlur;
        bool glassAttempted;
        bool pinsTouched;
        static readonly LauncherEntry[] SystemCommands = {
            new LauncherEntry("Bloquear", LauncherPower.Lock), new LauncherEntry("Suspender", LauncherPower.Suspend),
            new LauncherEntry("Reiniciar", LauncherPower.Restart), new LauncherEntry("Apagar", LauncherPower.Shutdown),
            new LauncherEntry("Cerrar sesión", LauncherPower.Logoff)
        };
        readonly string user = Environment.UserName;
        readonly string initials;
        LauncherEntry[] quickFolders = new LauncherEntry[0];
        readonly LauncherSurface surface;
        readonly SearchPill searchPill;
        string status;
        readonly TextBox search = new TextBox { AccessibleName = "Buscar aplicaciones o documentos", MaxLength = 128 };
        readonly string recentFolder;
        List<LauncherEntry> documents = new List<LauncherEntry>(), matches;
        Timer debounce;
        volatile int searchVersion;
        readonly Dictionary<string, LauncherEntry> byPath = new Dictionary<string, LauncherEntry>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly string[] slots = new string[IconLimit];
        readonly HashSet<string> requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly object imageGate = new object();
        readonly List<KeyValuePair<string, Bitmap>> ready = new List<KeyValuePair<string, Bitmap>>();
        List<LauncherEntry> catalog = new List<LauncherEntry>(), recent = new List<LauncherEntry>(),
            destinations = new List<LauncherEntry>();
        List<string> pins = new List<string>();
        volatile bool closed;
        bool loaded, hideRecent, listView, pendingIcons;
        int nextSlot;
        bool showAllPins, reverseOrder, otherFolders;
        bool jumpToRecent;
        int recentTop;
        string selectedFolder;
        string[] groups = new string[0];
        const int CategoryLimit = 5;
        float panelScale;
        GraphicsPath panelOutline;
        Pen panelEdge, panelShine;

        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, int key, byte opacity, int flags);

        internal Launcher(bool light, float fallback, string[] folders, string recentFolder = null,
            bool animate = false, IntPtr previousWindow = default(IntPtr), string shortcut = null, bool includePackaged = true,
            int webEngine = 0, bool showCategories = true, bool seedPins = false, int glassIntensity = -1, int glassBlur = 35,
            bool showSystemTools = false
#if L1_TEST
            , float simulatedScale = 0
#endif
            )
        {
            this.animate = animate;
            this.previousWindow = previousWindow;
            fallbackScale = fallback;
            this.folders = folders;
            this.includePackaged = includePackaged;
            this.webEngine = webEngine;
            this.showCategories = showCategories;
            this.seedPins = seedPins;
            this.showSystemTools = showSystemTools;
            this.glassIntensity = glassIntensity;
            this.glassBlur = glassBlur;
            var words = user.Split(new[] { ' ', '.', '_', '-', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            initials = string.Concat(words.Take(2).Select(word => char.ToUpperInvariant(word[0])));
            if (initials.Length == 0) initials = "?";
            this.recentFolder = recentFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            anchor = Cursor.Position;
            float scale;
            var monitors = Ui.Monitors(fallback, true);
#if L1_TEST
            if (simulatedScale > 0)
                for (int i = 0; i < monitors.Length; i++)
                    monitors[i] = new MonitorGeometry(monitors[i].Bounds, monitors[i].Work, simulatedScale, monitors[i].Primary);
#endif
            Bounds = LayoutBounds(monitors, anchor, fallback, out scale);
            panelScale = scale;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            Text = "Lanzador";
            KeyPreview = true;
            var background = Ui.Window(light);
            var foreground = Ui.Text(light);
            BackColor = background; ForeColor = foreground;
            panelOutline = new GraphicsPath();
            panelEdge = new Pen(light ? Color.FromArgb(188, 191, 198) : Color.FromArgb(110, 115, 126));
            panelShine = new Pen(Color.FromArgb(light ? 180 : 54, Color.White));
            UpdateOutline();
            AutoScaleMode = AutoScaleMode.None;
            Padding = new Padding(2);
            surface = new LauncherSurface(light, scale, animate && Ui.ClientAreaAnimation) { Dock = DockStyle.Fill };
            surface.Launch = entry => OpenEntry(entry, false);
            surface.Context = ShowItemMenu;
            surface.Reorder = (from, to) => MovePin(from.Path, to.Path);
            surface.Icon = path => { Bitmap image; return icons.TryGetValue(path, out image) ? image : null; };
            surface.ViewportChanged = RequestVisibleIcons;
            searchPill = new SearchPill(search, light, scale, shortcut);
            surface.Controls.Add(searchPill);
            search.TextChanged += (sender, e) => QueueSearch();
            search.KeyDown += SearchKey;
            surface.LayoutContent = () => RefreshList();
            Controls.Add(surface);
            RefreshList(true);
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && glassIntensity >= 0 && !glassAttempted && surface != null)
            {
                glassAttempted = true;
                if (Handle != IntPtr.Zero)
                {
                    PerformLayout();
                    surface.CaptureGlass(surface.RectangleToScreen(surface.ClientRectangle), glassIntensity, glassBlur);
                }
            }
            base.SetVisibleCore(value);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (CanAnimate)
            {
                if (!surface.HasGlass)
                {
                    openingScale = 97;
                    openingTick = Stopwatch.GetTimestamp();
                    surface.OpeningScale(.97f);
                }
                SetOpacity(190);
                StartFade(RestingOpacity);
            }
            else if (glassIntensity >= 0) SetOpacity(RestingOpacity);
            search.Focus();
            ShellStaWorker.Enqueue(() =>
            {
                try
                {
                    bool haveCache = includePackaged && cachedCatalog != null &&
                        folders.SequenceEqual(cachedCatalogFolders, StringComparer.OrdinalIgnoreCase);
                    if (haveCache)
                    {
                        PublishCatalog(cachedCatalog, true);
                        if (Stopwatch.GetTimestamp() - catalogScannedAt >= 300L * Stopwatch.Frequency)
                            RefreshCatalog(false);
                    }
                    else RefreshCatalog(true);
                    var docs = LauncherCatalog.ReadDocuments(recentFolder, () => closed);
                    Post(() => { documents = docs; if (search.TextLength != 0) QueueSearch(); });
                }
                catch (Exception ex) { Program.Log(ex); Post(() => SetStatus("No se pudo leer el catálogo.")); }
            });
        }

        // Las publicaciones no modifican la instantánea que ya usa otra búsqueda.
        void RefreshCatalog(bool initial)
        {
            if (closed) return;
            int duplicates, hiddenCount;
            var apps = LauncherCatalog.Read(folders, () => closed, out duplicates, out hiddenCount);
            if (closed) return;
            if (!includePackaged) { PublishCatalog(apps); return; }
            if (initial) PublishCatalog(apps);
            var full = new List<LauncherEntry>(apps);
            LauncherPackaged.Append(full, () => closed);
            if (closed) return;
            cachedCatalog = full;
            cachedCatalogFolders = folders;
            catalogScannedAt = Stopwatch.GetTimestamp();
            PublishCatalog(full, true);
        }

        void PublishCatalog(List<LauncherEntry> apps, bool complete = false)
        {
            if (closed) return;
            var foldersWithApps = apps.Where(entry => entry.Folder != null && (showSystemTools || !entry.SystemTool))
                .GroupBy(entry => entry.Folder, StringComparer.CurrentCultureIgnoreCase).Where(group => group.Count() >= 3)
                .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase).Select(group => group.Key).ToArray();
            var shortcuts = LauncherDestinations.Read();
            var quick = shortcuts.Where(entry => !entry.Path.StartsWith("ms-settings:", StringComparison.Ordinal)).ToArray();
            bool createdPins = complete && seedPins && !File.Exists(Path.Combine(Program.DataDir, LauncherData.Pins));
            var savedPins = createdPins ? LauncherData.SeedPins(apps) : LauncherData.Read(LauncherData.Pins, LauncherData.PinLimit);
            if (createdPins) LauncherData.Write(LauncherData.Pins, savedPins);
            var known = apps.ToDictionary(app => app.Path, StringComparer.OrdinalIgnoreCase);
            var history = new List<LauncherEntry>();
            foreach (string path in LauncherData.Read(LauncherData.Recent, LauncherData.RecentLimit))
            {
                LauncherEntry app;
                if (known.TryGetValue(path, out app)) history.Add(app);
                else if (!LauncherPackaged.PathIsPackaged(path) && File.Exists(path)) history.Add(new LauncherEntry(path));
            }
            bool hidden = File.Exists(Path.Combine(Program.DataDir, LauncherData.Hidden));
            Post(() =>
            {
                catalog = apps;
                if (!loaded) { pins = savedPins; hideRecent = hidden; }
                else if (createdPins && !pinsTouched) pins = savedPins;
                recent = history; destinations = shortcuts;
                groups = foldersWithApps;
                quickFolders = quick;
                byPath.Clear();
                foreach (var app in apps) byPath[app.Path] = app;
                foreach (var app in history) if (!byPath.ContainsKey(app.Path)) byPath.Add(app.Path, app);
                loaded = true;
                RefreshList();
                if (search.TextLength != 0) QueueSearch();
            });
        }

        internal void Reposition()
        {
            var box = LayoutBounds(Ui.Monitors(fallbackScale, true), anchor, fallbackScale, out panelScale);
            if (Bounds != box) Bounds = box;
            UpdateOutline();
        }

        internal static Rectangle LayoutBounds(MonitorGeometry[] monitors, Point cursor, float fallback, out float scale)
        {
            int index = DisplayGeometry.MonitorFor(monitors, new Rectangle(cursor, new Size(1, 1)));
            scale = index < 0 ? fallback : monitors[index].Scale;
            if (index < 0) return Rectangle.Empty;
            var work = monitors[index].Work;
            var limit = Rectangle.Inflate(work, -(int)Math.Ceiling(work.Width * .05), -(int)Math.Ceiling(work.Height * .05));
            return DisplayGeometry.Center(limit, new Size(820, 640), scale);
        }

        void UpdateOutline()
        {
            if (ClientSize.Width < 4 || ClientSize.Height < 4) return;
            float radius = Math.Min(28 * panelScale, Math.Min(ClientSize.Width, ClientSize.Height) / 2f - 1);
            Ui.RoundPath(panelOutline, ClientRectangle, radius);
            Region = new Region(panelOutline);
            Ui.RoundPath(panelOutline, new RectangleF(1, 1, ClientSize.Width - 2, ClientSize.Height - 2), radius);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (panelOutline == null) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(panelEdge, panelOutline);
            float inset = Math.Min(32 * panelScale, ClientSize.Width / 2f);
            e.Graphics.DrawLine(panelShine, inset, 1, ClientSize.Width - inset, 1);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; if (animate || glassIntensity >= 0) cp.ExStyle |= 0x80000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (animate || glassIntensity >= 0) SetLayeredWindowAttributes(Handle, 0, 255, 2);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x02E0) Post(Reposition);
        }

        bool CanAnimate { get { return animate && Ui.ClientAreaAnimation && IsHandleCreated && Visible; } }
        byte RestingOpacity { get { return glassIntensity >= 0 && !surface.HasGlass ? (byte)248 : (byte)255; } }

        void SetOpacity(byte value)
        {
            if (value == alpha || !IsHandleCreated) return;
            if (SetLayeredWindowAttributes(Handle, 0, value, 2)) alpha = value;
        }

        void StartFade(byte target)
        {
            fadeAt = Stopwatch.GetTimestamp();
            fadeFrom = alpha;
            fadeTo = target;
            if (fadeTimer == null)
            {
                fadeTimer = new Timer { Interval = 16 };
                fadeTimer.Tick += FadeTick;
                fadeTimer.Start();
            }
        }

        void FadeTick(object sender, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            bool animation = CanAnimate;
            float t = animation ? Math.Min(1f, (now - fadeAt) / (.112f * Stopwatch.Frequency)) : 1;
            SetOpacity((byte)Math.Round(fadeFrom + (fadeTo - fadeFrom) * AnimationShape.EaseOut(t)));
            if (openingTick != 0)
            {
                float dt = Math.Min(.02f, (float)(now - openingTick) / Stopwatch.Frequency);
                bool done = !animation || closingFade || Island.Spring(ref openingScale, ref openingVelocity, 100, dt) ||
                    now - fadeAt >= Stopwatch.Frequency / 4;
                openingTick = done ? 0 : now;
                surface.OpeningScale(done ? 1 : Math.Min(1.008f, openingScale / 100f));
            }
            if (t < 1 || openingTick != 0) return;
            StopFade();
            if (closingFade) CloseNow(returnFocus);
        }

        void StopFade() { if (fadeTimer != null) { fadeTimer.Dispose(); fadeTimer = null; } }

        void Pulse()
        {
            if (!CanAnimate || closingFade || fadeTimer != null) return;
            SetOpacity(243);
            StartFade(RestingOpacity);
        }

        void CloseNow(bool restore)
        {
            returnFocus = restore;
            immediateClose = true;
            Close();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            Post(() =>
            {
                if (!closed && !closingFade && !ContainsFocus) CloseNow(false);
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || immediateClose || closingFade || e.CloseReason != CloseReason.UserClosing || !CanAnimate) return;
            e.Cancel = true;
            closingFade = true;
            StartFade(180);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (returnFocus && previousWindow != IntPtr.Zero && N.IsWindow(previousWindow)) N.SetForegroundWindow(previousWindow);
            base.OnFormClosed(e);
        }

        void QueueSearch()
        {
            searchVersion++;
            surface.DismissMenu();
            status = search.Text.Trim().Length == 0 ? null : "Buscando…";
            if (debounce != null) { debounce.Dispose(); debounce = null; }
            if (status == null) { matches = null; RefreshList(true); return; }
            matches = new List<LauncherEntry>();
            RefreshList(true);
            debounce = new Timer { Interval = 140 };
            debounce.Tick += BeginSearch;
            debounce.Start();
        }

        void BeginSearch(object sender, EventArgs e)
        {
            debounce.Dispose(); debounce = null;
            string query = search.Text.Trim();
            int version = searchVersion;
            var apps = catalog;
            var docs = documents;
            var shortcuts = destinations;
            var anchored = pins.Where(byPath.ContainsKey).Select(path => byPath[path]).ToArray();
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                if (closed || version != searchVersion) return;
                var score = Spotlight.Scorer(query);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var results = new List<LauncherEntry>();
                if (query.Any(char.IsDigit) && query.Any(c => "+-*/%^()xX×÷−–".IndexOf(c) >= 0))
                {
                    string answer = Calc.Try(query);
                    if (answer != null) results.Add(new LauncherEntry(answer, "= " + answer, true, true));
                }
                results.AddRange(anchored.Concat(apps).Where(entry => seen.Add(entry.Path))
                    .Select(entry => new { entry, rank = score(entry.Name) }).Where(item => item.rank > 0)
                    .OrderByDescending(item => item.rank).Take(48).Select(item => item.entry));
                results.AddRange(shortcuts.Where(entry => entry.Path.StartsWith("ms-settings:", StringComparison.Ordinal))
                    .Select(entry => new { entry, rank = score(entry.Name) })
                    .Where(item => item.rank > 0).OrderByDescending(item => item.rank).Select(item => item.entry));
                results.AddRange(SystemCommands.Where(entry => score(entry.Name) > 0));
                results.AddRange(docs.Concat(shortcuts.Where(entry => !entry.Path.StartsWith("ms-settings:", StringComparison.Ordinal)))
                    .Select(entry => new { entry, rank = score(entry.Name) }).Where(item => item.rank > 0)
                    .OrderByDescending(item => item.rank).Select(item => item.entry).Take(8));
                var web = LauncherActions.Web(query, webEngine);
                if (web != null) results.Add(web);
                if (!closed && version == searchVersion) SetMatches(version, results);
            });
        }

        void SetMatches(int version, List<LauncherEntry> result)
        {
            Post(() =>
            {
                if (version != searchVersion) return;
                var selected = surface.Selection;
                matches = result;
                status = null;
                RefreshList();
                Pulse();
                surface.SelectEntry(selected, true);
            });
        }

        void SearchKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down && e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            surface.Navigate(e.KeyCode, true);
        }

        void SetStatus(string message)
        {
            status = message;
            RefreshList();
        }

        void RefreshList(bool reset = false)
        {
            int pad = surface.Px(16), width = surface.Width - 2 * pad;
            if (width < surface.Px(100) || surface.Height < surface.Px(120)) return;
            surface.Begin();
            int button = surface.Px(40);
            searchPill.SetBounds(pad, pad, width - button - surface.Px(8), button);
            surface.MenuTop = searchPill.Bottom;
            int y = searchPill.Bottom + surface.Px(10);
            var more = new Rectangle(pad + width - button, searchPill.Top, button, button);
            surface.Add(more, LauncherSurface.Style.Command, "…", true, () => ShowOptions(new Point(more.Left, more.Bottom)));
            int footer = AddFooter(pad, width, button);
            int bottom = footer - surface.Px(8);
            if (status != null)
            {
                bottom -= surface.Px(34);
                surface.Add(new Rectangle(pad, bottom, width, surface.Px(30)), LauncherSurface.Style.Note, status, true);
            }
            var view = new Rectangle(pad, y, width, Math.Max(0, bottom - y));
            width -= surface.Px(matches == null && !listView ? 54 : 10);
            int content = 0;
            if (!loaded || matches != null)
            {
                if (matches != null && matches.Count != 0)
                    content = AddEntries(matches, width, 0, LauncherSurface.Style.Result, false, false);
                else if (status == null)
                    surface.Add(new Rectangle(0, 0, width, surface.Px(38)), LauncherSurface.Style.Note,
                        !loaded ? "Cargando aplicaciones…" : "No hay resultados.");
            }
            else
            {
                content = AddChips(width);
                content = Heading("Favoritos", width, content);
                var favorites = pins.Where(byPath.ContainsKey).Select(path => byPath[path]).ToList();
                int limit = 2 * Columns(width);
                if (favorites.Count == 0)
                {
                    surface.Add(new Rectangle(0, content, width, surface.Px(26)), LauncherSurface.Style.Caption,
                        "Ancla apps con clic derecho");
                    content += surface.Px(27);
                }
                else
                {
                    if (favorites.Count > limit)
                        surface.Add(new Rectangle(width - surface.Px(102), content - surface.Px(36), surface.Px(102), surface.Px(32)),
                            LauncherSurface.Style.Command, showAllPins ? "Ver menos" : "Ver todos",
                            run: () => { showAllPins = !showAllPins; RefreshList(); });
                    content = AddEntries(showAllPins ? favorites : favorites.Take(limit), width, content,
                        LauncherSurface.Style.Tile, true, false);
                }
                if (!hideRecent && recent.Count != 0)
                {
                    recentTop = content + surface.Px(6);
                    content = Heading("Recientes", width, content + surface.Px(6));
                    content = AddEntries(recent.Take(4), width, content, LauncherSurface.Style.Pill, false, false);
                }
                content = Heading("Todas las aplicaciones", width, content + surface.Px(10));
                surface.Add(new Rectangle(width - surface.Px(90), content - surface.Px(36), surface.Px(90), surface.Px(32)),
                    LauncherSurface.Style.Command, reverseOrder ? "Z–A ↑" : "A–Z ↓", run: ChangeOrder);
                var apps = catalog.Where(entry => (showSystemTools || !entry.SystemTool) && (otherFolders ? Array.FindIndex(groups, group =>
                    string.Equals(group, entry.Folder, StringComparison.CurrentCultureIgnoreCase)) >= CategoryLimit :
                    selectedFolder == null || string.Equals(entry.Folder, selectedFolder, StringComparison.CurrentCultureIgnoreCase)));
                if (reverseOrder) apps = apps.Reverse();
                if (!apps.Any()) surface.Add(new Rectangle(0, content, width, surface.Px(38)), LauncherSurface.Style.Note,
                    "No hay aplicaciones disponibles.");
                content = AddEntries(apps, width, content, listView ? LauncherSurface.Style.Row : LauncherSurface.Style.Tile, false, !listView);
                if (!listView) AddAlphabet(view);
            }
            surface.End(view, content, reset);
            if (jumpToRecent) { jumpToRecent = false; surface.RevealRow(recentTop); }
        }

        void AddAlphabet(Rectangle view)
        {
            var letters = surface.Cells.Where(cell => cell.Style == LauncherSurface.Style.Group).ToArray();
            int size = surface.Px(22), perColumn = Math.Max(1, view.Height / size);
            if (view.Height < size || letters.Length > perColumn * 2) return;
            for (int i = 0; i < letters.Length; i++)
            {
                var marker = letters[i];
                int col = i / perColumn, row = i % perColumn;
                surface.Add(new Rectangle(view.Right - surface.Px(6) - (col + 1) * size, view.Top + row * size, size, size),
                    LauncherSurface.Style.Index, marker.Text, true, () => surface.RevealRow(marker.Box.Top));
            }
        }

        int AddFooter(int pad, int width, int height)
        {
            int y = surface.ClientSize.Height - Math.Max(pad, surface.Px(22)) - height, right = pad + width;
            int action = Math.Min(surface.Px(112), width / 3);
            const int maxFolders = 4;
            int folder = Math.Max(surface.Px(105), surface.Measure("Documentos") + surface.Px(22));
            bool compact = width < 2 * action + maxFolders * folder + surface.Px(132);
            int profileWidth = compact ? width - 2 * action : width - 2 * action - maxFolders * folder;
            var profile = surface.Add(new Rectangle(pad, y, profileWidth, height), LauncherSurface.Style.Profile,
                user, true, () => OpenEntry(new LauncherEntry(LauncherDestinations.ProfileUri, "Tu información"), false));
            profile.Initials = initials;
            surface.Add(new Rectangle(right - 2 * action, y, action, height), LauncherSurface.Style.Lock, "Bloquear", true,
                () => RunPower(LauncherPower.Lock));
            surface.Add(new Rectangle(right - action, y, action, height), LauncherSurface.Style.Power, "Energía", true,
                () => ShowPower(new Point(right - surface.Px(280), y - surface.Px(140))));
            if (quickFolders.Length == 0) return y;
            int start = pad + profileWidth;
            if (compact) { y -= height; start = pad; folder = width / quickFolders.Length; }
            for (int i = 0; i < quickFolders.Length; i++)
            {
                var entry = quickFolders[i];
                string label = entry.Path.StartsWith("shell:", StringComparison.Ordinal) ? "Explorador" : entry.Name;
                surface.Add(new Rectangle(start + i * folder, y, folder, height), LauncherSurface.Style.Command, label, true,
                    () => OpenEntry(entry, false));
            }
            return y;
        }

        void ChangeOrder() { reverseOrder = !reverseOrder; RefreshList(); }

        int Heading(string text, int width, int y)
        {
            surface.Add(new Rectangle(0, y, width, surface.Px(36)), LauncherSurface.Style.Heading, text);
            return y + surface.Px(36);
        }

        int AddChips(int width)
        {
            if (!showCategories) return 0;
            bool haveRecent = !hideRecent && recent.Count > 0;
            if (groups.Length == 0 && !haveRecent) return 0;
            int x = 0, y = 0, height = surface.Px(30), gap = surface.Px(6);
            int count = Math.Min(CategoryLimit, groups.Length), last = count + (groups.Length > CategoryLimit ? 1 : 0);
            for (int i = -1; i < last + (haveRecent ? 1 : 0); i++)
            {
                bool recentChip = i == last, other = i == count && !recentChip;
                string folder = i < 0 || other || recentChip ? null : groups[i];
                string label = recentChip ? "Recientes" : other ? "Otras" : folder == null ? "Todas" : CategoryLabel(folder);
                int w = Math.Min(width, surface.Measure(label) + surface.Px(24));
                if (x != 0 && x + w > width) { x = 0; y += height + gap; }
                surface.Add(new Rectangle(x, y, w, height), LauncherSurface.Style.Chip, label,
                    run: () => {
                        if (recentChip) { jumpToRecent = true; RefreshList(); }
                        else { selectedFolder = folder; otherFolders = other; RefreshList(); }
                    },
                    activeState: !recentChip && (other ? otherFolders : !otherFolders && selectedFolder == folder));
                x += w + gap;
            }
            return y + height + gap;
        }

        internal static string CategoryLabel(string folder)
        {
            switch (folder.ToUpperInvariant())
            {
                case "ACCESSIBILITY": case "WINDOWS EASE OF ACCESS": return "Accesibilidad";
                case "ACCESSORIES": case "WINDOWS ACCESSORIES": return "Accesorios";
                case "ADMINISTRATIVE TOOLS": case "WINDOWS ADMINISTRATIVE TOOLS": return "Herramientas administrativas";
                case "SYSTEM TOOLS": case "WINDOWS SYSTEM": return "Sistema";
                case "WINDOWS POWERSHELL": return "PowerShell";
                case "GAMES": return "Juegos";
                case "UTILITIES": return "Utilidades";
                default: return folder;
            }
        }

        int Columns(int width) { return Math.Max(1, Math.Min(6, width / surface.Px(106))); }

        int AddEntries(IEnumerable<LauncherEntry> entries, int width, int y, LauncherSurface.Style style, bool pin, bool groups)
        {
            int columns = style == LauncherSurface.Style.Tile ? Columns(width) :
                style == LauncherSurface.Style.Pill ? Math.Max(1, Math.Min(4, width / surface.Px(146))) : 1;
            int cell = width / columns, column = 0;
            int height = surface.Px(style == LauncherSurface.Style.Tile ? 108 : style == LauncherSurface.Style.Result ? 44 : 36);
            char previous = '\0';
            foreach (var entry in entries)
            {
                if (groups)
                {
                    char letter = entry.Name.Length == 0 || !char.IsLetter(entry.Name[0]) ? '#' : char.ToUpper(entry.Name[0]);
                    if (letter != previous)
                    {
                        surface.Add(new Rectangle(column * cell + surface.Px(3), y, surface.Px(20), surface.Px(22)),
                            LauncherSurface.Style.Group, letter.ToString());
                        previous = letter;
                    }
                }
                surface.Add(new Rectangle(column * cell, y, Math.Max(1, cell - surface.Px(4)), height - surface.Px(3)),
                    style, entry.Name, entry: entry, pin: pin);
                if (++column == columns) { column = 0; y += height; }
            }
            return column == 0 ? y : y + height;
        }

        void OpenEntry(LauncherEntry entry, bool elevated)
        {
            if (entry.Power.HasValue) { RunPower(entry.Power.Value); return; }
            if (entry.Calculation)
            {
                try { Clipboard.SetText(entry.Path); SetStatus("Resultado copiado."); }
                catch (ExternalException) { SetStatus("No se pudo copiar el resultado."); }
                return;
            }
            if (elevated && !entry.App) return;
            ShellStaWorker.Enqueue(() =>
            {
                try
                {
                    if (!LauncherActions.Open(entry.Path, elevated, LauncherActions.Execute)) return;
                }
                catch (Win32Exception) { Post(() => SetStatus("No se pudo abrir " + entry.Name + ".")); return; }
                catch (InvalidOperationException) { Post(() => SetStatus("No se pudo abrir " + entry.Name + ".")); return; }
                Post(() => CloseNow(false));
                if (entry.App) LauncherData.RecordNow(entry.Path);
            });
        }

        void ShowOptions(Point anchor)
        {
            var items = new List<LauncherSurface.Cell> {
                LauncherSurface.Command(listView ? "Vista en cuadrícula" : "Vista en lista",
                    () => { listView = !listView; RefreshList(); Pulse(); }),
                LauncherSurface.Command(reverseOrder ? "Orden A–Z" : "Orden Z–A", ChangeOrder),
                LauncherSurface.Command(hideRecent ? "Mostrar recientes" : "Ocultar recientes", ChangeRecentVisibility)
            };
            if (recent.Count != 0) items.Add(LauncherSurface.Command("Borrar recientes", ClearRecent));
            surface.ShowMenu(anchor, items.ToArray());
        }

        internal void ShowItemMenu(LauncherEntry entry, Point anchor)
        {
            var items = new List<LauncherSurface.Cell> { LauncherSurface.Command("Abrir", () => OpenEntry(entry, false)) };
            if (!entry.Destination)
            {
                if (entry.App)
                {
                    if (!entry.Packaged) items.Add(LauncherSurface.Command("Ejecutar como administrador", () => OpenEntry(entry, true)));
                    items.Add(LauncherSurface.Command(PinIndex(entry.Path) >= 0 ? "Quitar anclado" : "Anclar", () => ChangePin(entry)));
                }
                if (!entry.Packaged)
                    items.Add(LauncherSurface.Command(entry.Document ? "Abrir ubicación del documento" : "Abrir ubicación del acceso directo",
                        () => ShellStaWorker.Enqueue(() => FileOps.ShowInExplorer(entry.Path))));
                if (entry.App)
                    items.Add(LauncherSurface.Command("Desinstalar…",
                        () => OpenEntry(new LauncherEntry("ms-settings:appsfeatures", "Aplicaciones instaladas"), false)));
            }
            surface.ShowMenu(anchor, items.ToArray());
        }

        void ShowPower(Point anchor)
        {
            surface.ShowMenu(anchor,
                LauncherSurface.Command("Suspender", () => RunPower(LauncherPower.Suspend)),
                LauncherSurface.Command("Reiniciar…", () => RunPower(LauncherPower.Restart)),
                LauncherSurface.Command("Apagar…", () => RunPower(LauncherPower.Shutdown)),
                LauncherSurface.Command("Cerrar sesión…", () => RunPower(LauncherPower.Logoff)));
        }

        void RunPower(LauncherPower action, Action<LauncherPower> execute = null)
        {
            Action<LauncherPower> run = execute ?? (choice => { CloseNow(false); LauncherActions.ExecutePower(choice); });
            LauncherActions.Power(action, label =>
            {
                surface.ShowMenu(new Point(surface.Width - surface.Px(290), surface.Height - surface.Px(118)),
                    LauncherSurface.Command("Cancelar", () => { }),
                    LauncherSurface.Command("Confirmar: " + label, () => run(action)));
                return false;
            }, run);
        }

        int PinIndex(string path) { return pins.FindIndex(value => string.Equals(path, value, StringComparison.OrdinalIgnoreCase)); }

        void ChangePin(LauncherEntry entry)
        {
            if (entry == null || !entry.App) return;
            int index = PinIndex(entry.Path);
            if (index >= 0) pins.RemoveAt(index);
            else if (pins.Count < LauncherData.PinLimit) pins.Add(entry.Path);
            else { SetStatus("No caben más aplicaciones ancladas."); return; }
            SavePins();
        }

        void SavePins()
        {
            pinsTouched = true;
            var current = pins.ToArray();
            Persist(() => LauncherData.Write(LauncherData.Pins, current));
            RefreshList();
        }

        void ChangeRecentVisibility()
        {
            bool hide = hideRecent = !hideRecent;
            Persist(() =>
            {
                if (hide) LauncherData.Write(LauncherData.Hidden, new[] { "1" });
                else File.Delete(Path.Combine(Program.DataDir, LauncherData.Hidden));
            });
            RefreshList();
        }

        void ClearRecent()
        {
            recent.Clear();
            Persist(() => File.Delete(Path.Combine(Program.DataDir, LauncherData.Recent)));
            RefreshList();
        }

        void Persist(Action action)
        {
            ShellStaWorker.Enqueue(() =>
            {
                try { action(); }
                catch (Exception ex) { Program.Log(ex); Post(() => SetStatus("No se pudo guardar el cambio.")); }
            });
        }

        void MovePin(string path, string target)
        {
            int from = PinIndex(path), to = PinIndex(target);
            if (from < 0 || to < 0 || from == to) return;
            pins.RemoveAt(from);
            pins.Insert(to, path);
            SavePins();
        }

        bool Post(Action action)
        {
            if (closed) return false;
            try { BeginInvoke(new Action(() => { if (!closed) action(); })); return true; }
            catch (InvalidOperationException) { return false; }
        }

        void RequestVisibleIcons()
        {
            if (!loaded || closed || pendingIcons || !surface.IsHandleCreated) return;
            List<string> want = null;
            int extent = Math.Max(48, Math.Min(64, surface.Px(48)));
            foreach (var item in surface.Cells)
            {
                if (want != null && want.Count == IconLimit) break;
                if (item.Entry == null || item.Entry.Power.HasValue || item.Entry.Calculation ||
                    item.Entry.Path.StartsWith("https:", StringComparison.Ordinal) || !surface.IsVisible(item)) continue;
                var path = item.Entry.Path;
                if (icons.ContainsKey(path) || !requested.Add(path)) continue;
                if (want == null) want = new List<string>();
                want.Add(path);
            }
            if (want == null) return;
            pendingIcons = true;
            ShellStaWorker.Enqueue(() =>
            {
                foreach (var path in want)
                {
                    if (closed) return;
                    var image = Shell.GetIcon(path, extent);
                    lock (imageGate)
                    {
                        if (closed) { if (image != null) image.Dispose(); return; }
                        ready.Add(new KeyValuePair<string, Bitmap>(path, image));
                    }
                }
                if (!Post(AcceptIcons)) DropImages();
            });
        }

        void AcceptIcons()
        {
            lock (imageGate)
            {
                foreach (var pair in ready)
                {
                    int slot = nextSlot++ % IconLimit;
                    if (slots[slot] != null)
                    {
                        var image = icons[slots[slot]];
                        if (image != null) image.Dispose();
                        icons.Remove(slots[slot]); requested.Remove(slots[slot]);
                    }
                    slots[slot] = pair.Key;
                    icons.Add(pair.Key, pair.Value);
                }
                ready.Clear();
            }
            pendingIcons = false;
            surface.Invalidate();
            RequestVisibleIcons();
        }

        void DropImages()
        {
            lock (imageGate)
            {
                foreach (var pair in ready) if (pair.Value != null) pair.Value.Dispose();
                ready.Clear();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (surface.MenuCount != 0 && surface.Navigate(keys, false)) return true;
            if (keys == Keys.Escape)
            {
                if (search.TextLength != 0) { search.Clear(); search.Focus(); }
                else Close();
                return true;
            }
            if (keys == Keys.Tab || keys == (Keys.Shift | Keys.Tab))
            {
                if (search.Focused) surface.EnterSurface(keys != Keys.Tab);
                else if (!surface.Navigate(keys, false)) search.Focus();
                return true;
            }
            if (!search.Focused && surface.Navigate(keys, false)) return true;
            return base.ProcessCmdKey(ref msg, keys);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                closed = true;
                StopFade();
                if (debounce != null) { debounce.Dispose(); debounce = null; }
                DropImages();
                foreach (var image in icons.Values) if (image != null) image.Dispose();
                icons.Clear();
                byPath.Clear();
                catalog = recent = documents = matches = destinations = null;
                if (panelOutline != null) { panelOutline.Dispose(); panelOutline = null; }
                if (panelEdge != null) { panelEdge.Dispose(); panelEdge = null; }
                if (panelShine != null) { panelShine.Dispose(); panelShine = null; }
            }
            base.Dispose(disposing);
        }

        sealed class SearchPill : Panel
        {
            const string Hint = "Buscar aplicaciones, documentos y más…";
            readonly TextBox input;
            readonly string shortcut;
            readonly Font type;
            readonly GraphicsPath shape = new GraphicsPath(), badge = new GraphicsPath();
            readonly SolidBrush fill, badgeFill;
            readonly Pen icon;
            readonly int unit;
            readonly Color badgeInk;
            Rectangle badgeBox;

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            static extern IntPtr SendMessage(IntPtr h, int message, IntPtr wParam, string text);

            internal SearchPill(TextBox input, bool light, float scale, string shortcut)
            {
                this.input = input;
                this.shortcut = shortcut;
                unit = (int)(10 * scale);
                Height = (int)(40 * scale);
                var surface = light ? Color.FromArgb(226, 230, 237) : Color.FromArgb(43, 47, 55);
                ForeColor = Ui.Text(light);
                fill = new SolidBrush(surface);
                badgeFill = new SolidBrush(light ? Color.FromArgb(216, 221, 230) : Color.FromArgb(52, 57, 67));
                badgeInk = light ? Color.FromArgb(71, 77, 91) : Color.FromArgb(191, 198, 209);
                icon = new Pen(ForeColor, Math.Max(1, 1.5f * scale));
                type = new Font(UiFont.Reg, 14 * scale, GraphicsUnit.Pixel);
                input.Font = type;
                input.BorderStyle = BorderStyle.None;
                input.BackColor = surface;
                input.ForeColor = ForeColor;
                input.AccessibleName = Hint;
                input.HandleCreated += (sender, e) => SendMessage(input.Handle, 0x1501, new IntPtr(1), Hint);
                Controls.Add(input);
            }

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                if (input == null || Width < 4 || Height < 4) return;
                Ui.RoundPath(shape, ClientRectangle, Height / 2f);
                int badgeWidth = string.IsNullOrEmpty(shortcut) ? 0 :
                    TextRenderer.MeasureText(shortcut, type).Width + 2 * unit;
                badgeBox = badgeWidth > 0 && Width >= badgeWidth + 20 * unit
                    ? new Rectangle(Width - badgeWidth - unit, unit / 2, badgeWidth, Height - unit) : Rectangle.Empty;
                if (!badgeBox.IsEmpty) Ui.RoundPath(badge, badgeBox, badgeBox.Height / 2f);
                int left = 4 * unit, right = badgeBox.IsEmpty ? Width - 2 * unit : badgeBox.Left - unit;
                input.SetBounds(left, (Height - input.PreferredHeight) / 2, Math.Max(0, right - left), input.PreferredHeight);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(fill, shape);
                int y = (Height - unit) / 2 - 1, x = 2 * unit;
                e.Graphics.DrawEllipse(icon, x, y, unit, unit);
                e.Graphics.DrawLine(icon, x + unit - 1, y + unit - 1, x + unit * 3 / 2, y + unit * 3 / 2);
                if (badgeBox.IsEmpty) return;
                e.Graphics.FillPath(badgeFill, badge);
                TextRenderer.DrawText(e.Graphics, shortcut, type, badgeBox, badgeInk,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); input.Focus(); }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (!disposing) return;
                type.Dispose(); fill.Dispose(); badgeFill.Dispose(); icon.Dispose(); shape.Dispose(); badge.Dispose();
            }
        }

    }
}
