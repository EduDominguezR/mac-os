using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    enum Kind { App, Start, Clock, Downloads, Trash, Separator, Stack, SystemMenu, Launcher, Peripheral }

    class DockItem
    {
        public Kind Kind; public string Name = ""; public string Lnk; public string Target = ""; public string Args = "";
        public string Aumid;          // AppUserModelID (ventana / .lnk); sirve para agrupar ventanas de la misma app
        public string LauncherExe;    // Discord y otros Squirrel: Update.exe --processStart xx.exe
        public Bitmap Icon; public bool Pinned; public bool IsExplorer;
        public List<IntPtr> Windows = new List<IntPtr>();
        public DateTime LaunchAt = DateTime.MinValue;
        public int Badge;
        string glyphName, glyph;
        public string Glyph
        {
            get
            {
                if (glyph == null || glyphName != Name)
                {
                    glyphName = Name;
                    glyph = string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpperInvariant();
                }
                return glyph;
            }
        }
        public float X, W, Scale = 1f, Cx;
        public bool Running { get { return Windows.Count > 0; } }
    }

    static class Program
    {
        public static bool Clock12;   // reloj en formato de 12 horas (config Clock12h)
        public static string TimeText(DateTime d, bool suffix)
        {
            // Cultura del sistema: en espanol el sufijo queda "a. m." / "p. m." como en Windows.
            var cul = System.Globalization.CultureInfo.CurrentCulture;
            if (!Clock12) return d.ToString("HH:mm", cul);
            return d.ToString(suffix ? "h:mm tt" : "h:mm", cul);
        }

        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock");

        // Recorta la memoria tras cerrar paneles o al quedar en reposo. Unico mecanismo del
        // programa: los caminos de la interfaz (dock, barra, Centro de Control) llegan aqui, sin
        // colecciones dobles ni repetidas gracias al cooldown. Seguro desde cualquier hilo: el
        // trabajo corre en el ThreadPool y no bloquea la interfaz.
        static long lastTrimTicks;
        static int trimBusy;
        public static void TrimMemory()
        {
            // cooldown: si otra operacion recorto hace menos de 2,5 s, esta no aporta nada nuevo
            long now = DateTime.UtcNow.Ticks;
            long last = System.Threading.Interlocked.Read(ref lastTrimTicks);
            if ((now - last) < 2500L * TimeSpan.TicksPerMillisecond) return;
            if (System.Threading.Interlocked.Exchange(ref trimBusy, 1) != 0) return;
            try
            {
                System.Threading.Interlocked.Exchange(ref lastTrimTicks, now);
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        N.SetProcessWorkingSetSize(N.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
                    }
                    catch { }
                    finally { System.Threading.Interlocked.Exchange(ref trimBusy, 0); }
                });
            }
            catch { System.Threading.Interlocked.Exchange(ref trimBusy, 0); }
        }

        static readonly object logLock = new object();
        static readonly object logFileLock = new object();
        static readonly Queue<KeyValuePair<long, string>> logRecent = new Queue<KeyValuePair<long, string>>();

        public static void Log(object o)
        {
            if (o == null) return;
            string text;
            try { text = o.ToString(); } catch { return; }
            lock (logLock)
            {
                long now = Stopwatch.GetTimestamp();
                while (logRecent.Count != 0 && now - logRecent.Peek().Key >= 60L * Stopwatch.Frequency)
                    logRecent.Dequeue();
                if (logRecent.Count >= 30) return;
                foreach (var entry in logRecent)
                    if (now - entry.Key < 5L * Stopwatch.Frequency && entry.Value == text) return;
                logRecent.Enqueue(new KeyValuePair<long, string>(now, text));
            }
            string line = DateTime.Now + "  " + text + "\r\n\r\n";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { WriteLog(line); });
        }

        static void WriteLog(string line)
        {
            try
            {
                lock (logFileLock)
                {
                    Directory.CreateDirectory(DataDir);
                    string f = Path.Combine(DataDir, "error.log");
                    var fi = new FileInfo(f);
                    if (fi.Exists && fi.Length > 256 * 1024)
                    {
                        string old = Path.Combine(DataDir, "error.log.old");
                        try { if (File.Exists(old)) File.Delete(old); } catch { }
                        try { File.Move(f, old); } catch { }
                    }
                    File.AppendAllText(f, line);
                }
            }
            catch { }
        }

        internal static void LogTrayAppearance(string line)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { WriteLog(line + "\r\n"); });
        }

#if DEBUG
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern void OutputDebugString(string message);

        internal static void DebugFailure(Exception error,
            [System.Runtime.CompilerServices.CallerMemberName] string member = null)
        {
            OutputDebugString("MacDock " + member + ": " + error);
        }
#endif

        // --datos <carpeta>: carpeta de configuracion alternativa para pruebas. Rechaza rutas
        // relativas y la carpeta real para no tocar nunca la configuracion del usuario.
        static string[] UseDataDir(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] != "--datos") continue;
                string folder;
                try { folder = Path.GetFullPath(args[i + 1]); }
                catch { folder = null; }
                string real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock");
                if (folder == null || !Path.IsPathRooted(args[i + 1]) ||
                    string.Equals(folder.TrimEnd('\\'), real.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    Environment.Exit(2);
                }
                DataDir = folder;
                var rest = new string[args.Length - 2];
                Array.Copy(args, 0, rest, 0, i);
                Array.Copy(args, i + 2, rest, i, args.Length - i - 2);
                return rest;
            }
            return args;
        }

        [STAThread]
        static void Main(string[] args)
        {
            args = UseDataDir(args);
#if L1_TEST
            if (args.Length == 2 && args[0] == "--l1-test")
            {
                Environment.ExitCode = LauncherDryRun.Run(args[1]);
                return;
            }
#endif
            // La instancia nueva espera a que la actual cierre antes de tomar el unico puesto.
            if (args.Length >= 2 && args[0] == AdminRestart.Argument)
            {
                AdminRestart.WaitForParent(args[1]);
                args = new string[0];
            }
            if (args.Length == 1 && args[0] == ShellIconRecovery.Argument)
            {
                Environment.ExitCode = ShellIconRecovery.RunElevated(DataDir);
                return;
            }
            if (args.Length > 0 && args[0] == "--battery-probe")
            {
                Environment.ExitCode = BatteryHub.Probe();
                return;
            }
            if (args.Length > 0 && (args[0] == "--finder" || args[0] == "--spotlight"))
            {
                IntPtr h = N.FindWindow(null, "MacDockWindow");
                if (h != IntPtr.Zero) N.PostMessage(h, N.RegisterWindowMessage(args[0] == "--finder" ? "MacDockOpenFinder" : "MacDockOpenSpotlight"), IntPtr.Zero, IntPtr.Zero);
                else if (args[0] == "--finder") System.Diagnostics.Process.Start("explorer.exe");
                return;
            }
            if (args.Length > 0 && args[0] == "--exit")
            {
                IntPtr h = N.FindWindow(null, "MacDockWindow");
                if (h != IntPtr.Zero) N.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            if (args.Length > 0 && args[0] == "--trim")
            {
                IntPtr h = N.FindWindow(null, "MacDockWindow");
                if (h != IntPtr.Zero) N.PostMessage(h, N.RegisterWindowMessage("MacDockTrim"), IntPtr.Zero, IntPtr.Zero);
                return;
            }
            string exeName = Path.GetFileNameWithoutExtension(Application.ExecutablePath).ToLowerInvariant();
            bool uninstall = args.Length > 0 && args[0] == "--uninstall" || exeName == "desinstalar macdock";
            bool install = !uninstall && (args.Length > 0 && args[0] == "--install" || exeName == "instalar macdock");
            if (uninstall || install)
            {
                try { N.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
                Application.EnableVisualStyles();
                if (uninstall) Setup.Uninstall(); else Setup.Install();
                return;
            }
            bool created;
            using (var mutex = new Mutex(true, "MacDock_Singleton_v1", out created))
            {
                if (!created) return;
                try { N.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.EnableVisualStyles();
                var form = new DockForm();
                Application.ThreadException += (s, e) => { Log(e.Exception); form.SafeRestore(); Application.Exit(); };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log(e.ExceptionObject); form.CriticalRestore(); };
                // ProcessExit no corre en el hilo de interfaz: solo restauraciones criticas y seguras.
                AppDomain.CurrentDomain.ProcessExit += (s, e) => form.CriticalRestore();
                Application.Run(form);
                form.SafeRestore();
                form.FlushSettings();
            }
        }
    }

    class Config
    {
        public int IconSize = 48;
        public float Magnification = 1.8f;
        public bool ReserveSpace = false;
        public bool AutoHide = true;
        public bool AutoRefresh = false;
        public bool AppNap = false;
        public bool HotCorners = false;
        public bool MenuBar = true;
        public bool MenuBarAutoHide = false;
        public bool BarraMinima = false;
        public bool MenuSistemaCompacto = true;
        public bool AutoTheme = false;
        public bool UseFinder = true;
        public bool SpotlightKey = true;
        public bool LanzadorEnDock = true;
        public bool InicioEnDock = true;
        public bool LanzadorEnBarra, LanzadorTeclaWin;
        public int LanzadorAtajo = 1;
        public int LanzadorBuscadorWeb;
        public bool LanzadorCategorias = true, LanzadorAncladosIniciales;
        public bool LanzadorHerramientas;
        public bool LanzadorVidrio;
        public int LanzadorVidrioIntensidad = 65, LanzadorVidrioDesenfoque = 35;
        public int LanzadorEsquina;
        public bool QuickLookExplorer;
        public bool DesktopMenu;
        public bool SpotlightHistory = true, FinderHidden, BatteryHub = true;
        public bool PerifericosDock = true, PerifericosIsla = true, PerifericosCentro, PerifericosPorcentaje = true;
        public int PerifericosLado = 1, PerifericosColor, PerifericosForma;
        public int FinderDefaultView;
        public TimeSpan LightFrom = new TimeSpan(7, 0, 0);
        public TimeSpan DarkFrom = new TimeSpan(18, 30, 0);
        public bool HideTaskbar = true;
        public bool Clock12h = false;
        public bool AnimApertura  = false;   // legacy — solo para migracion a AnimVentanas
        public bool AnimVentanas  = false;   // interruptor general de animaciones de ventana
        public bool AnimAbrirScale  = true;  // apertura scale
        public bool AnimMinGenie    = true;  // minimizacion genie
        public int AnimGenieVel = -1;
        public bool VistaPrevia = true;
        public bool AnimCerrarScale = true;  // cierre scale+fade
        public bool Magnify = true;
        public bool Diagnostico = false;   // logs de diagnostico (duplicados, barra visible); 0 por defecto
        public bool VolumeHud;
        public int VolumeHudStyle, VolumeHudPosition;
        public int VolumeHudDurationMs = 1500;
        public bool Isla, IslaMedia, IslaBateria, IslaLetras;
        public int IslaPrioridad;
        Dictionary<string, string> batteryNames;
        internal bool BatteryHidden(string id) { return BatteryName(id) == ""; }
        internal string BatteryName(string id)
        {
            string name;
            return batteryNames != null && batteryNames.TryGetValue(id, out name) ? name : null;
        }

        internal void SetBatteryName(string id, string name)
        {
            if (id.Length == 0 || id.Length > 512 || name.Length > 64 || name.Any(char.IsControl)) return;
            if (batteryNames == null) batteryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (batteryNames.Count < 256 || batteryNames.ContainsKey(id)) batteryNames[id] = name;
        }

        internal bool HasHiddenPeripherals
        {
            get
            {
                if (batteryNames == null) return false;
                foreach (var v in batteryNames.Values) if (v.Length == 0) return true;
                return false;
            }
        }

        internal void UnhidePeripherals()
        {
            if (batteryNames == null) return;
            var ids = new List<string>();
            foreach (var kv in batteryNames) if (kv.Value.Length == 0) ids.Add(kv.Key);
            foreach (var id in ids) batteryNames.Remove(id);
        }

        internal static string CleanCity(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            value = value.Trim();
            if (value.Length > 64) value = value.Substring(0, 64);
            foreach (char c in value) if (char.IsControl(c) || c == '|') return "";
            return value;
        }

        void ReadBatteryName(string entry)
        {
            int split = entry.IndexOf('|');
            if (split < 1 || entry.Length > 2400) return;
            try { SetBatteryName(Uri.UnescapeDataString(entry.Substring(0, split)), Uri.UnescapeDataString(entry.Substring(split + 1))); }
            catch (UriFormatException) { }
        }
        public int IslaTamano = 1;
        public int IslaOjos;
        public bool IslaParpadeo;
        public int IslaReposo;
        public bool IslaBrillo = true;
        public bool IslaVidrio = true;
        public bool IslaBrilloCaratula = true;
        public bool IslaRecordarPanel = true;
        public int IslaUltimoPanel;
        public int IslaModo, IslaAncho = 1, IslaEscala = 100, IslaTema, IslaUmbralBateria = 20, IslaAvisoSeg = 4;
        public int IslaPosicion, IslaSeparacion = 8;
        public bool IslaMovible = true;
        public bool IslaPanelHoy = true, IslaPanelSistema = true;
        public int IslaDX, IslaDY;
        public int IslaAnimaciones = 1;
        public bool IslaAutoContraer, IslaExpandirHover, IslaExpandirEventos;
        public int IslaAutoContraerSeg = 5, IslaExpandirHoverMs = 350;
        public int CentroEstilo, CentroPiezas = 1023;
        public bool CentroVidrio = true;
        public int CentroVidrioIntensidad = 65;
        public int CentroVidrioDesenfoque = 35;
        public string CentroOrden = ControlCenter.DefaultPieceOrder, CentroTamanos = ControlCenter.DefaultPieceSizes;
        public bool IslaClima;
        public string IslaCiudad = "";
        readonly string path;
        readonly object saveLock = new object();
        string pendingSave;
        bool writing;

        public Config(string p)
        {
            path = p;
            if (!File.Exists(p)) { LanzadorAncladosIniciales = true; Save(); return; }
            bool haveMaster = false;
            foreach (var line in File.ReadAllLines(p))
            {
                var kv = line.Split(new[] { '=' }, 2); if (kv.Length < 2) continue;
                string k = kv[0].Trim().ToLowerInvariant(), v = kv[1].Trim();
                float f; int i;
                if (k == "iconsize" && int.TryParse(v, out i)) IconSize = Math.Max(24, Math.Min(96, i));
                else if (k == "magnification" && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) Magnification = Math.Max(1f, Math.Min(2.5f, f));
                else if (k == "reservespace") ReserveSpace = v == "1";
                else if (k == "hidetaskbar") HideTaskbar = v == "1";
                else if (k == "clock12h") { Clock12h = v == "1"; Program.Clock12 = Clock12h; }
                else if (k == "animapertura")
                {
                    // Legacy: si no hay AnimVentanas todavia, migramos el valor
                    AnimApertura = v == "1";
                }
                else if (k == "animventanas") { AnimVentanas = v == "1"; haveMaster = true; }
                else if (k == "animabrirscale")  AnimAbrirScale  = v == "1";
                else if (k == "animmingenie")    AnimMinGenie    = v == "1";
                else if (k == "animgenievel" && int.TryParse(v, out i) && i >= 0 && i <= 2) AnimGenieVel = i;
                else if (k == "vistaprevia") VistaPrevia = v == "1";
                else if (k == "animcerrarscale") AnimCerrarScale = v == "1";
                else if (k == "animcerrascale")  AnimCerrarScale = v == "1";   // variante antigua mal escrita
                else if (k == "diagnostico") Diagnostico = v == "1";
                else if (k == "isla") Isla = v == "1";
                else if (k == "islamedia") IslaMedia = v == "1";
                else if (k == "islabateria") IslaBateria = v == "1";
                else if (k == "islaletras") IslaLetras = v == "1";
                else if (k == "islaprioridad" && int.TryParse(v, out i)) IslaPrioridad = Math.Max(0, Math.Min(1, i));
                else if (k == "islatamano" && int.TryParse(v, out i)) IslaTamano = Math.Max(0, Math.Min(2, i));
                else if (k == "islaojos" && int.TryParse(v, out i)) IslaOjos = Math.Max(0, Math.Min(3, i));
                else if (k == "islareposo" && int.TryParse(v, out i)) IslaReposo = Math.Max(0, Math.Min(1, i));
                else if (k == "islabrillo" && (v == "0" || v == "1")) IslaBrillo = v == "1";
                else if (k == "islavidrio" && int.TryParse(v, out i)) IslaVidrio = i > 0;
                else if (k == "islabrillocaratula" && (v == "0" || v == "1")) IslaBrilloCaratula = v == "1";
                else if (k == "islarecordarpanel" && (v == "0" || v == "1")) IslaRecordarPanel = v == "1";
                else if (k == "islaultimopanel" && int.TryParse(v, out i)) IslaUltimoPanel = Math.Max(0, Math.Min(1, i));
                else if (k == "islaparpadeo") IslaParpadeo = v == "1";
                else if (k == "islamodo" && int.TryParse(v, out i)) IslaModo = Math.Max(0, Math.Min(2, i));
                else if (k == "islaposicion" && int.TryParse(v, out i)) IslaPosicion = Math.Max(0, Math.Min(1, i));
                else if (k == "islaseparacion" && int.TryParse(v, out i)) IslaSeparacion = Math.Max(4, Math.Min(16, i));
                else if (k == "islamovible" && int.TryParse(v, out i)) IslaMovible = i > 0;
                else if (k == "islapanelhoy" && int.TryParse(v, out i)) IslaPanelHoy = i > 0;
                else if (k == "islapanelsistema" && int.TryParse(v, out i)) IslaPanelSistema = i > 0;
                else if (k == "isladx" && int.TryParse(v, out i)) IslaDX = Island.BoundOffset(i);
                else if (k == "islady" && int.TryParse(v, out i)) IslaDY = Island.BoundOffset(i);
                else if (k == "islaanimaciones" && int.TryParse(v, out i)) IslaAnimaciones = Math.Max(0, Math.Min(2, i));
                else if (k == "lanzadorendock" && (v == "0" || v == "1")) LanzadorEnDock = v == "1";
                else if (k == "inicioendock" && (v == "0" || v == "1")) InicioEnDock = v == "1";
                else if (k == "lanzadorenbarra" && (v == "0" || v == "1")) LanzadorEnBarra = v == "1";
                else if (k == "lanzadorteclawin" && (v == "0" || v == "1")) LanzadorTeclaWin = v == "1";
                else if (k == "lanzadoratajo" && int.TryParse(v, out i)) LanzadorAtajo = Math.Max(0, Math.Min(3, i));
                else if (k == "lanzadorbuscadorweb" && int.TryParse(v, out i)) LanzadorBuscadorWeb = Math.Max(0, Math.Min(3, i));
                else if (k == "lanzadorcategorias" && (v == "0" || v == "1")) LanzadorCategorias = v == "1";
                else if (k == "lanzadorherramientas" && (v == "0" || v == "1")) LanzadorHerramientas = v == "1";
                else if (k == "lanzadorancladosiniciales" && (v == "0" || v == "1")) LanzadorAncladosIniciales = v == "1";
                else if (k == "lanzadorvidrio" && (v == "0" || v == "1")) LanzadorVidrio = v == "1";
                else if (k == "lanzadorvidriointensidad" && int.TryParse(v, out i)) LanzadorVidrioIntensidad = ControlCenter.ClampGlassIntensity(i);
                else if (k == "lanzadorvidriodesenfoque" && int.TryParse(v, out i)) LanzadorVidrioDesenfoque = ControlCenter.ClampGlassIntensity(i);
                else if (k == "lanzadoresquina" && int.TryParse(v, out i)) LanzadorEsquina = Math.Max(0, Math.Min(4, i));
                else if (k == "islaautocontraer" && int.TryParse(v, out i)) IslaAutoContraer = i != 0;
                else if (k == "islaautocontraerseg" && int.TryParse(v, out i)) IslaAutoContraerSeg = Math.Max(1, Math.Min(60, i));
                else if (k == "islaexpandirhover" && int.TryParse(v, out i)) IslaExpandirHover = i != 0;
                else if (k == "islaexpandirhoverms" && int.TryParse(v, out i)) IslaExpandirHoverMs = Math.Max(150, Math.Min(1500, (i / 50) * 50));
                else if (k == "islaexpandireventos" && int.TryParse(v, out i)) IslaExpandirEventos = i != 0;
                else if (k == "centroestilo" && int.TryParse(v, out i)) CentroEstilo = Math.Max(0, Math.Min(1, i));
                else if (k == "centrovidrio" && int.TryParse(v, out i)) CentroVidrio = i != 0;
                else if (k == "centrovidriointensidad" && int.TryParse(v, out i)) CentroVidrioIntensidad = ControlCenter.ClampGlassIntensity(i);
                else if (k == "centrovidriodesenfoque" && int.TryParse(v, out i)) CentroVidrioDesenfoque = ControlCenter.ClampGlassIntensity(i);
                else if (k == "centropiezas" && int.TryParse(v, out i)) CentroPiezas = Math.Max(0, Math.Min(1023, i));
                else if (k == "centroorden") CentroOrden = ControlCenter.ValidatePieceOrder(v);
                else if (k == "centrotamanos") CentroTamanos = ControlCenter.ValidatePieceSizes(v);
                else if (k == "islaancho" && int.TryParse(v, out i)) IslaAncho = Math.Max(0, Math.Min(2, i));
                else if (k == "islaescala" && int.TryParse(v, out i)) IslaEscala = Math.Max(80, Math.Min(130, (i / 10) * 10));
                else if (k == "islatema" && int.TryParse(v, out i)) IslaTema = Math.Max(0, Math.Min(2, i));
                else if (k == "islaumbralbateria" && int.TryParse(v, out i)) IslaUmbralBateria = Math.Max(5, Math.Min(50, i));
                else if (k == "islaavisoseg" && int.TryParse(v, out i)) IslaAvisoSeg = Math.Max(2, Math.Min(10, i));
                else if (k == "islaclima") IslaClima = v == "1";
                else if (k == "islaciudad") IslaCiudad = CleanCity(v);
                else if (k == "volumehud") VolumeHud = v == "1";
                else if (k == "volumehudstyle" && int.TryParse(v, out i) && i >= 0 && i <= 1) VolumeHudStyle = i;
                else if (k == "volumehudposition" && int.TryParse(v, out i)) VolumeHudPosition = i == 1 ? 1 : 0;
                else if (k == "volumehuddurationms" && int.TryParse(v, out i))
                {
                    if (i == 600 || i == 1000) VolumeHudDurationMs = 1000;
                    else if (i == 1800 || i == 2500) VolumeHudDurationMs = 2500;
                    else if (i == 980 || i == 1500) VolumeHudDurationMs = 1500;
                }
                else if (k == "magnify") Magnify = v == "1";
                else if (k == "autohide") AutoHide = v == "1";
                else if (k == "autorefresh") AutoRefresh = v == "1";
                else if (k == "appnap") AppNap = v == "1";
                else if (k == "hotcorners") HotCorners = v == "1";
                else if (k == "menubar") MenuBar = v == "1";
                else if (k == "menubarautohide") MenuBarAutoHide = v == "1";
                else if (k == "barraminima") BarraMinima = v == "1";
                else if (k == "menusistemacompacto") MenuSistemaCompacto = v == "1";
                else if (k == "autotheme") AutoTheme = v == "1";
                else if (k == "usefinder") UseFinder = v == "1";
                else if (k == "spotlight") SpotlightKey = v == "1";
                else if (k == "spotlighthistory" && int.TryParse(v, out i)) SpotlightHistory = Math.Max(0, Math.Min(1, i)) == 1;
                else if (k == "batteryhub" && int.TryParse(v, out i)) BatteryHub = Math.Max(0, Math.Min(1, i)) == 1;
                else if (k == "perifericosdock") PerifericosDock = v == "1";
                else if (k == "perifericosisla") PerifericosIsla = v == "1";
                else if (k == "perifericoscentro") PerifericosCentro = v == "1";
                else if (k == "perifericoslado" && int.TryParse(v, out i)) PerifericosLado = Math.Max(0, Math.Min(1, i));
                else if (k == "perifericoscolor" && int.TryParse(v, out i)) PerifericosColor = Math.Max(0, Math.Min(8, i));
                else if (k == "perifericosforma" && int.TryParse(v, out i)) PerifericosForma = Math.Max(0, Math.Min(1, i));
                else if (k == "perifericosporcentaje") PerifericosPorcentaje = v == "1";
                else if (k == "batteryhubdevice") ReadBatteryName(v);
                else if (k == "finderhidden" && int.TryParse(v, out i)) FinderHidden = Math.Max(0, Math.Min(1, i)) == 1;
                else if (k == "finderdefaultview" && int.TryParse(v, out i)) FinderDefaultView = Math.Max(0, Math.Min(3, i));
                else if (k == "quicklookexplorer") QuickLookExplorer = v == "1";
                // "macbuttons" ya no existe: se ignora sin error en configs antiguas.
                else if (k == "desktopmenu") DesktopMenu = v == "1";
                else if (k == "lightfrom") { TimeSpan t; if (TimeSpan.TryParse(v, out t)) LightFrom = t; }
                else if (k == "darkfrom") { TimeSpan t; if (TimeSpan.TryParse(v, out t)) DarkFrom = t; }
            }
            // Migracion: AnimApertura (legacy) -> AnimVentanas si no habia clave nueva
            if (!haveMaster && AnimApertura) AnimVentanas = true;
        }

        public void Save()
        {
            try
            {
                string text =
                    "# Configuracion del dock. Cambia un valor, guarda y reinicia el dock.\r\n" +
                    "IconSize=" + IconSize + "\r\n" +
                    "Magnification=" + Magnification.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n" +
                    "Magnify=" + (Magnify ? 1 : 0) + "\r\n" +
                    "AutoHide=" + (AutoHide ? 1 : 0) + "\r\n" +
                    "AutoRefresh=" + (AutoRefresh ? 1 : 0) + "\r\n" +
                    "AppNap=" + (AppNap ? 1 : 0) + "\r\n" +
                    "HotCorners=" + (HotCorners ? 1 : 0) + "\r\n" +
                    "MenuBar=" + (MenuBar ? 1 : 0) + "\r\n" +
                    "MenuBarAutoHide=" + (MenuBarAutoHide ? 1 : 0) + "\r\n" +
                    "BarraMinima=" + (BarraMinima ? 1 : 0) + "\r\n" +
                    "MenuSistemaCompacto=" + (MenuSistemaCompacto ? 1 : 0) + "\r\n" +
                    "AutoTheme=" + (AutoTheme ? 1 : 0) + "\r\n" +
                    "LightFrom=" + LightFrom.ToString(@"hh\:mm") + "\r\n" +
                    "DarkFrom=" + DarkFrom.ToString(@"hh\:mm") + "\r\n" +
                    "UseFinder=" + (UseFinder ? 1 : 0) + "\r\n" +
                    "Spotlight=" + (SpotlightKey ? 1 : 0) + "\r\n" +
                    "SpotlightHistory=" + (SpotlightHistory ? 1 : 0) + "\r\n" +
                    "BatteryHub=" + (BatteryHub ? 1 : 0) + "\r\n" +
                    "PerifericosDock=" + (PerifericosDock ? 1 : 0) + "\r\n" +
                    "PerifericosIsla=" + (PerifericosIsla ? 1 : 0) + "\r\n" +
                    "PerifericosCentro=" + (PerifericosCentro ? 1 : 0) + "\r\n" +
                    "PerifericosLado=" + PerifericosLado + "\r\n" +
                    "PerifericosColor=" + PerifericosColor + "\r\n" +
                    "PerifericosForma=" + PerifericosForma + "\r\n" +
                    "PerifericosPorcentaje=" + (PerifericosPorcentaje ? 1 : 0) + "\r\n" +
                    "FinderHidden=" + (FinderHidden ? 1 : 0) + "\r\n" +
                    "FinderDefaultView=" + FinderDefaultView + "\r\n" +
                    "QuickLookExplorer=" + (QuickLookExplorer ? 1 : 0) + "\r\n" +
                    "DesktopMenu=" + (DesktopMenu ? 1 : 0) + "\r\n" +
                    "ReserveSpace=" + (ReserveSpace ? 1 : 0) + "\r\n" +
                    "HideTaskbar=" + (HideTaskbar ? 1 : 0) + "\r\n" +
                    "Clock12h=" + (Clock12h ? 1 : 0) + "\r\n" +
                    "AnimVentanas=" + (AnimVentanas ? 1 : 0) + "\r\n" +
                    "AnimAbrirScale=" + (AnimAbrirScale ? 1 : 0) + "\r\n" +
                    "AnimMinGenie=" + (AnimMinGenie ? 1 : 0) + "\r\n" +
                    (AnimGenieVel < 0 ? "" : "AnimGenieVel=" + AnimGenieVel + "\r\n") +
                    "VistaPrevia=" + (VistaPrevia ? 1 : 0) + "\r\n" +
                    "AnimCerrarScale=" + (AnimCerrarScale ? 1 : 0) + "\r\n" +
                    "Diagnostico=" + (Diagnostico ? 1 : 0) + "\r\n" +
                    "VolumeHud=" + (VolumeHud ? 1 : 0) + "\r\n" +
                    "VolumeHudStyle=" + VolumeHudStyle + "\r\n" +
                    "VolumeHudPosition=" + VolumeHudPosition + "\r\n" +
                    "VolumeHudDurationMs=" + VolumeHudDurationMs + "\r\n" +
                    "Isla=" + (Isla ? 1 : 0) + "\r\n" +
                    "IslaMedia=" + (IslaMedia ? 1 : 0) + "\r\n" +
                    "IslaBateria=" + (IslaBateria ? 1 : 0) + "\r\n" +
                    "IslaLetras=" + (IslaLetras ? 1 : 0) + "\r\n" +
                    "IslaPrioridad=" + IslaPrioridad + "\r\n" +
                    "IslaTamano=" + IslaTamano + "\r\n" +
                    "IslaOjos=" + IslaOjos + "\r\n" +
                    "IslaParpadeo=" + (IslaParpadeo ? 1 : 0) + "\r\n" +
                    "IslaReposo=" + IslaReposo + "\r\n" +
                    "IslaBrillo=" + (IslaBrillo ? 1 : 0) + "\r\n" +
                    "IslaVidrio=" + (IslaVidrio ? 1 : 0) + "\r\n" +
                    "IslaBrilloCaratula=" + (IslaBrilloCaratula ? 1 : 0) + "\r\n" +
                    "IslaRecordarPanel=" + (IslaRecordarPanel ? 1 : 0) + "\r\n" +
                    "IslaUltimoPanel=" + IslaUltimoPanel + "\r\n" +
                    "IslaModo=" + IslaModo + "\r\n" +
                    "IslaPosicion=" + IslaPosicion + "\r\n" +
                    "IslaSeparacion=" + IslaSeparacion + "\r\n" +
                    "IslaMovible=" + (IslaMovible ? 1 : 0) + "\r\n" +
                    "IslaPanelHoy=" + (IslaPanelHoy ? 1 : 0) + "\r\n" +
                    "IslaPanelSistema=" + (IslaPanelSistema ? 1 : 0) + "\r\n" +
                    "IslaDX=" + IslaDX + "\r\n" +
                    "IslaDY=" + IslaDY + "\r\n" +
                    "IslaAnimaciones=" + IslaAnimaciones + "\r\n" +
                    "LanzadorEnDock=" + (LanzadorEnDock ? 1 : 0) + "\r\n" +
                    "InicioEnDock=" + (InicioEnDock ? 1 : 0) + "\r\n" +
                    "LanzadorEnBarra=" + (LanzadorEnBarra ? 1 : 0) + "\r\n" +
                    "LanzadorTeclaWin=" + (LanzadorTeclaWin ? 1 : 0) + "\r\n" +
                    "LanzadorAtajo=" + LanzadorAtajo + "\r\n" +
                    "LanzadorBuscadorWeb=" + LanzadorBuscadorWeb + "\r\n" +
                    "LanzadorCategorias=" + (LanzadorCategorias ? 1 : 0) + "\r\n" +
                    "LanzadorHerramientas=" + (LanzadorHerramientas ? 1 : 0) + "\r\n" +
                    "LanzadorAncladosIniciales=" + (LanzadorAncladosIniciales ? 1 : 0) + "\r\n" +
                    "LanzadorVidrio=" + (LanzadorVidrio ? 1 : 0) + "\r\n" +
                    "LanzadorVidrioIntensidad=" + LanzadorVidrioIntensidad + "\r\n" +
                    "LanzadorVidrioDesenfoque=" + LanzadorVidrioDesenfoque + "\r\n" +
                    "LanzadorEsquina=" + LanzadorEsquina + "\r\n" +
                    "IslaAutoContraer=" + (IslaAutoContraer ? 1 : 0) + "\r\n" +
                    "IslaAutoContraerSeg=" + IslaAutoContraerSeg + "\r\n" +
                    "IslaExpandirHover=" + (IslaExpandirHover ? 1 : 0) + "\r\n" +
                    "IslaExpandirHoverMs=" + IslaExpandirHoverMs + "\r\n" +
                    "IslaExpandirEventos=" + (IslaExpandirEventos ? 1 : 0) + "\r\n" +
                    "CentroEstilo=" + CentroEstilo + "\r\n" +
                    "CentroVidrio=" + (CentroVidrio ? 1 : 0) + "\r\n" +
                    "CentroVidrioIntensidad=" + CentroVidrioIntensidad + "\r\n" +
                    "CentroVidrioDesenfoque=" + CentroVidrioDesenfoque + "\r\n" +
                    "CentroPiezas=" + CentroPiezas + "\r\n" +
                    "CentroOrden=" + CentroOrden + "\r\n" +
                    "CentroTamanos=" + CentroTamanos + "\r\n" +
                    "IslaAncho=" + IslaAncho + "\r\n" +
                    "IslaEscala=" + IslaEscala + "\r\n" +
                    "IslaTema=" + IslaTema + "\r\n" +
                    "IslaUmbralBateria=" + IslaUmbralBateria + "\r\n" +
                    "IslaAvisoSeg=" + IslaAvisoSeg + "\r\n" +
                    "IslaClima=" + (IslaClima ? 1 : 0) + "\r\n" +
                    "IslaCiudad=" + IslaCiudad + "\r\n";
                if (batteryNames != null)
                    foreach (var pair in batteryNames)
                        text += "BatteryHubDevice=" + Uri.EscapeDataString(pair.Key) + "|" + Uri.EscapeDataString(pair.Value) + "\r\n";
                lock (saveLock)
                {
                    pendingSave = text;
                    if (writing) return;
                    writing = true;
                }
                ThreadPool.QueueUserWorkItem(_ => SavePending());
            }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch (Exception ex) { Program.Log(ex); }
#endif
        }

        void SavePending()
        {
            while (true)
            {
                string text;
                lock (saveLock)
                {
                    text = pendingSave;
                    if (text == null) { writing = false; Monitor.PulseAll(saveLock); return; }
                    pendingSave = null;
                }
                try { File.WriteAllText(path, text); }
                catch (Exception ex) { Program.Log(ex); }
            }
        }

        public void WaitForSave()
        {
            lock (saveLock) if (writing) Monitor.Wait(saveLock, 1000);
        }
    }

    class DarkColors : ProfessionalColorTable
    {
        static Color bg = Color.FromArgb(44, 44, 48), sel = Color.FromArgb(10, 100, 220), bd = Color.FromArgb(70, 70, 76);
        public override Color ToolStripDropDownBackground { get { return bg; } }
        public override Color ImageMarginGradientBegin { get { return bg; } }
        public override Color ImageMarginGradientMiddle { get { return bg; } }
        public override Color ImageMarginGradientEnd { get { return bg; } }
        public override Color MenuBorder { get { return bd; } }
        public override Color MenuItemBorder { get { return sel; } }
        public override Color MenuItemSelected { get { return sel; } }
        public override Color SeparatorDark { get { return bd; } }
        public override Color SeparatorLight { get { return bg; } }
    }

    struct WinTapState
    {
        internal enum Result { None, Tap, Shortcut }
        int held;
        bool pending;
        uint started;

        internal Result Input(int vk, bool down, uint time, bool eligible)
        {
            int win = vk == 0x5B ? 1 : vk == 0x5C ? 2 : 0;
            if (win == 0)
            {
                if (!pending) return Result.None;
                pending = false;
                return Result.Shortcut;
            }
            if (down)
            {
                if ((held & win) != 0) return Result.None;
                bool chord = held != 0;
                bool cancelled = chord && pending;
                held |= win;
                pending = !chord && eligible;
                started = time;
                return cancelled ? Result.Shortcut : Result.None;
            }
            if ((held & win) == 0) return Result.None;
            held &= ~win;
            bool tap = pending && eligible && unchecked(time - started) <= 500;
            pending = false;
            return tap ? Result.Tap : Result.None;
        }

        internal bool Pending { get { return pending; } }
    }

    partial class DockForm : Form
    {
        Config cfg;
        string appsDir, orderFile;
        float s = 1f;
        DockItem startItem, clockItem, downloadsItem, trashItem, sepItem, stackItem, sysItem, launcherItem;
        StackPopup stackPopup; DateTime stackClosedAt = DateTime.MinValue; Kind stackKind, closedKind;
        List<DockItem> pinned = new List<DockItem>();
        List<DockItem> transient = new List<DockItem>();
        List<DockItem> all = new List<DockItem>();
        Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        System.Windows.Forms.Timer fast = new System.Windows.Forms.Timer();
        System.Windows.Forms.Timer slow = new System.Windows.Forms.Timer();
        FileSystemWatcher watcher;

        readonly RenderSurface surface = new RenderSurface();
        readonly GraphicsPath dockPath = new GraphicsPath();
        readonly LinearGradientBrush startFill = new LinearGradientBrush(new RectangleF(0, 0, 1, 1),
            Color.FromArgb(77, 163, 255), Color.FromArgb(16, 92, 214), 90f);
        readonly LinearGradientBrush systemFill = new LinearGradientBrush(new RectangleF(0, 0, 1, 1),
            Color.FromArgb(96, 96, 104), Color.FromArgb(38, 38, 44), 90f);
        long paintedClockMinute = -1;
        bool paintedClock12;
        System.Globalization.CultureInfo paintedClockCulture;
        string clockDayText, clockFaceText, clockHoverText, dockBatteryText, badgeText;
        int paintedBattery = -1, paintedBadge = -1;
        // Pinceles, lapices y fuentes reutilizados: Render() corre hasta a 60 fps al ampliar y no
        // debe crear objetos GDI nuevos en cada fotograma.
        readonly Dictionary<int, SolidBrush> brushCache = new Dictionary<int, SolidBrush>();
        readonly Dictionary<long, Pen> penCache = new Dictionary<long, Pen>();
        readonly Dictionary<long, Font> fontCache = new Dictionary<long, Font>();
        StringFormat sfCenter;
        int winX, winY, W, H;
        float mag = 0f, lastMx = -1;
        long animStamp;                 // reloj monotono del ultimo fotograma (Stopwatch)
        int hoverIdx = -1;
        bool hiddenFull = false, light = false, appBarOn = false, trashFull = false;
        volatile bool restored;
        bool savedAutoHide = false, haveSavedState = false;
        string lastClock = "";
        DateTime idleSince = DateTime.MaxValue;
        int appBarMsg, taskbarCreatedMsg;

        DockItem pressItem; Point pressPt; bool dragging;
        DockItem previewItem;
        static readonly UIntPtr PreviewTimerId = new UIntPtr(0x4D50);
        bool previewHover;
        long previewDeadline;
        volatile DockPreview preview;
        IntPtr previewHwnd;
        IntPtr previewForeground;
        Rectangle previewAnchor;
        long previewCrossingUntil;
        bool sessionWatch;
        Point? previewDismissedAt;
        Point lastCursor; float lastMag = -1; int stillFrames;
        float magX = -1f; bool wasInside;
        // PERF2: calidad barata mientras el Dock se mueve y fotograma final a calidad completa.
        float paintedMagX = float.MinValue, paintedMag = float.MinValue; bool fastFrame;
        // PERF4: anillo fijo de tiempos de fotograma. Solo se toca con Diagnostico=1.
        const int DiagRing = 512;
        readonly double[] diagMs = new double[DiagRing];
        int diagIndex, diagFrames;
        long diagNextLog;
        internal int DiagSamples { get { return diagFrames; } }
        System.Windows.Forms.Timer edge = new System.Windows.Forms.Timer();
        volatile bool fullApp;
        bool peeking, menuOpen; DateTime leaveSince = DateTime.MaxValue;
        Action<uint, IntPtr> winWatchHandler;
        Microsoft.Win32.UserPreferenceChangedEventHandler prefHandler;
        EventHandler dispHandler;
        Microsoft.Win32.PowerModeChangedEventHandler powerHandler;
        bool runRefreshQueued;
        float slide = 0f, slideTarget = 0f;
        bool animateClientArea = Ui.ClientAreaAnimation;
        static readonly uint myPid = (uint)Process.GetCurrentProcess().Id;
        PowerLineStatus lastPower = (PowerLineStatus)(-1);
        DateTime refreshCheckAt = DateTime.MinValue;
        DateTime trashCheckAt = DateTime.MinValue;
        DateTime fixAt = DateTime.MinValue;
        bool loweredRefresh;
        // Modo claro/oscuro automático (se revisa cada 30 s).
        DateTime lookAt = DateTime.MinValue;
        void UpdateLook()
        {
            try
            {
                var now = DateTime.Now.TimeOfDay;
                if (cfg.AutoTheme)
                {
                    bool wantLight = cfg.LightFrom <= cfg.DarkFrom ? (now >= cfg.LightFrom && now < cfg.DarkFrom) : !(now >= cfg.DarkFrom && now < cfg.LightFrom);
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", true))
                    {
                        if (k != null && Convert.ToInt32(k.GetValue("SystemUsesLightTheme", 0)) != (wantLight ? 1 : 0))
                        {
                            k.SetValue("SystemUsesLightTheme", wantLight ? 1 : 0, RegistryValueKind.DWord);
                            k.SetValue("AppsUseLightTheme", wantLight ? 1 : 0, RegistryValueKind.DWord);
                            N.BroadcastSetting("ImmersiveColorSet");
                        }
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // =====================  funciones tipo Mac: Spotlight, Quick Look, soltar en el dock, aviso de descargas  =====================
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public N.RECT rcCaret; }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

        internal static bool HasActiveMenu()
        {
            const int menuFlags = 4 | 8 | 16; // GUI_INMENUMODE, GUI_SYSTEMMENUMODE, GUI_POPUPMENUMODE
            var info = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            return GetGUIThreadInfo(0, ref info) && (info.flags & menuFlags) != 0;
        }

        LowLevelKeyboardProc kbProc; IntPtr kbHook = IntPtr.Zero;
        WinTapState winTap;
        bool winTapPrepared;
        volatile bool winDndBlocked = true;
        const int WinTapMessage = 0x804C;
        int winSoloCount, winShortcutCount;
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct WinMaskInput
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Vk;
            [FieldOffset(16)] public uint Flags;
        }
        static readonly WinMaskInput[] winMask = {
            new WinMaskInput { Type = 1, Vk = 0xE8 },
            new WinMaskInput { Type = 1, Vk = 0xE8, Flags = 2 }
        };
        [DllImport("user32.dll")] static extern uint SendInput(uint count, [In] WinMaskInput[] inputs, int size);
        int msgFinder = N.RegisterWindowMessage("MacDockOpenFinder"), msgSpot = N.RegisterWindowMessage("MacDockOpenSpotlight");
        int msgTrim = N.RegisterWindowMessage("MacDockTrim");
        FileSystemWatcher dlWatcher;

        void InitMacFeatures()
        {
            if (cfg.SpotlightKey) RegisterHotKey(Handle, 7, 0x0001 | 0x4000, 0x20);   // Alt + Espacio
            if (cfg.VolumeHud && !SetVolumeHud(true)) { cfg.VolumeHud = false; cfg.Save(); }
            SyncKeyHook();
            AllowDrop = true;
            SetDesktopMenu(cfg.DesktopMenu);
            WatchDownloads();
            WatchTaskbarPins();
            RegisterLauncherKey(false);
        }

        // ---- clic derecho en el escritorio: menu estilo Mac (el de Windows sigue disponible en "Mas opciones de Windows") ----
        [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public N.POINT pt; public int mouseData, flags, time; public IntPtr extra; }
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(N.POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int flags);
        LowLevelKeyboardProc msProc; IntPtr msHook = IntPtr.Zero; bool eatRightUp; DateTime nativeUntil = DateTime.MinValue;

        void SetDesktopMenu(bool on)
        {
            OnHookThread(() =>
            {
                if (on && msHook == IntPtr.Zero) { msProc = MouseHook; msHook = SetWindowsHookEx(14, msProc, GetModuleHandle(null), 0); }
                else if (!on && msHook != IntPtr.Zero) { UnhookWindowsHookEx(msHook); msHook = IntPtr.Zero; }
            });
        }

        void SyncKeyHook()
        {
            RefreshWinTapAvailability();
            SetKeyHook(cfg.QuickLookExplorer || cfg.LanzadorTeclaWin);
        }

        void RefreshWinTapAvailability()
        {
            winDndBlocked = !cfg.LanzadorTeclaWin || SysToggles.GetDnd();
        }

        void SetKeyHook(bool on)
        {
            if (!on && kbHook == IntPtr.Zero) return;
            OnHookThread(() =>
            {
                winTap = default(WinTapState);
                if (on && cfg.LanzadorTeclaWin && !winTapPrepared)
                {
                    try
                    {
                        const BindingFlags methods = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                        foreach (string name in new[] { "KeyboardHook", "HandleWinTap", "HeldKey" })
                            RuntimeHelpers.PrepareMethod(typeof(DockForm).GetMethod(name, methods).MethodHandle);
                        RuntimeHelpers.PrepareMethod(typeof(WinTapState).GetMethod("Input", methods).MethodHandle);
                        winTapPrepared = true;
                    }
                    catch (Exception ex) { if (cfg.Diagnostico) Program.Log(ex); }
                }
                bool needed = on && (winTapPrepared || cfg.QuickLookExplorer);
                if (needed && kbHook == IntPtr.Zero)
                {
                    kbProc = KeyboardHook;
                    kbHook = SetWindowsHookEx(13, kbProc, GetModuleHandle(null), 0);
                    if (kbHook == IntPtr.Zero && cfg.Diagnostico)
                        Program.Log("No se pudo instalar el hook de teclado; Windows conserva Inicio.");
                }
                else if (!needed && kbHook != IntPtr.Zero) { UnhookWindowsHookEx(kbHook); kbHook = IntPtr.Zero; }
            });
        }

        // Los ganchos de mouse y teclado viven en su propio hilo: Windows espera la respuesta en cada movimiento del
        // mouse, y si el hilo del dock esta dibujando, el cursor se traba. Aqui responden al instante.
        static Control hookCtl;
        static void OnHookThread(Action a)
        {
            if (hookCtl == null)
            {
                var ready = new System.Threading.ManualResetEvent(false);
                var th = new System.Threading.Thread(() =>
                {
                    var ctl = new Control(); ctl.CreateControl(); var hh = ctl.Handle; hookCtl = ctl; ready.Set();
                    Application.Run();
                });
                th.IsBackground = true; th.Name = "ganchos"; th.SetApartmentState(System.Threading.ApartmentState.STA); th.Start();
                ready.WaitOne(3000);
            }
            try { if (hookCtl != null) hookCtl.Invoke(a); } catch (Exception ex) { Program.Log(ex); }
        }

        static bool IsDesktopAt(N.POINT p)
        {
            IntPtr h = WindowFromPoint(p);
            if (h == IntPtr.Zero) return false;
            IntPtr root = GetAncestor(h, 2);
            string rc = N.ClassOf(root), hc = N.ClassOf(h);
            return (rc == "Progman" || rc == "WorkerW") && (hc == "SHELLDLL_DefView" || hc == "SysListView32" || hc == "WorkerW" || hc == "Progman");
        }

        IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                int msg = wParam.ToInt32();
                if (nCode >= 0 && (msg == 0x204 || msg == 0x205) && DateTime.Now > nativeUntil)
                {
                    var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    if (msg == 0x204 && IsDesktopAt(info.pt) && DesktopIcons.Visible == false) { eatRightUp = true; return new IntPtr(1); }
                    if (msg == 0x205 && eatRightUp) { eatRightUp = false; var pt = new Point(info.pt.x, info.pt.y); BeginInvoke(new Action(() => DesktopMenuAt(pt))); return new IntPtr(1); }
                }
            }
            catch { }
            return CallNextHookEx(msHook, nCode, wParam, lParam);
        }

        ShellMenu lastShellMenu;
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        static IntPtr DesktopView()
        {
            IntPtr dv = IntPtr.Zero, w = IntPtr.Zero;
            IntPtr pm = N.FindWindow("Progman", null);
            dv = FindWindowEx(pm, IntPtr.Zero, "SHELLDLL_DefView", null);
            while (dv == IntPtr.Zero && (w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero) dv = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
            return dv;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string cls, string title);

        void DesktopMenuAt(Point pt)
        {
            ClosePreview();
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var m = NewMenu();
            // estilo Mac
            Add(m, "Nueva carpeta", () => { FileOps.NewFolder(desk); Finder.OpenOrFocus(light, s, desk); });
            Add(m, "Abrir el escritorio en Finder", () => Finder.OpenOrFocus(light, s, desk));
            Add(m, "Ver lo que hay en el escritorio (pila)", () => { if (stackItem != null) ToggleStack(stackItem); });
            Add(m, DesktopIcons.Visible ? "Ocultar iconos del escritorio" : "Mostrar iconos del escritorio", () => DesktopIcons.Toggle());
            Add(m, "Cambiar fondo de pantalla...", () => Process.Start("ms-settings:personalization-background"));
            m.Items.Add(new ToolStripSeparator());
            // Ordenar por / Actualizar (los mismos comandos que usa el escritorio de Windows)
            var sort = new ToolStripMenuItem("Ordenar por");
            string[] names = { "Nombre", "Tamaño", "Tipo de elemento", "Fecha de modificación" };
            for (int i = 0; i < names.Length; i++) { int cmd = 0x7602 + i; var si = new ToolStripMenuItem(names[i]); si.Click += (o, e) => { IntPtr dv = DesktopView(); if (dv != IntPtr.Zero) SendMessage(dv, 0x111, new IntPtr(cmd), IntPtr.Zero); }; sort.DropDownItems.Add(si); }
            m.Items.Add(sort);
            Add(m, "Actualizar", () => { IntPtr dv = DesktopView(); if (dv != IntPtr.Zero) SendMessage(dv, 0x111, new IntPtr(0x7103), IntPtr.Zero); });
            m.Items.Add(new ToolStripSeparator());
            // todas las opciones reales de Windows (Pegar, Nuevo, Git, NVIDIA, Configuracion de pantalla, Personalizar...)
            if (lastShellMenu != null) { lastShellMenu.Dispose(); lastShellMenu = null; }
            var sm = new ShellMenu();
            if (sm.AppendTo(m.Items, Handle)) lastShellMenu = sm; else sm.Dispose();
            while (m.Items.Count > 0 && m.Items[m.Items.Count - 1] is ToolStripSeparator) m.Items.RemoveAt(m.Items.Count - 1);
            menuOpen = true;
            m.Closed += (o, e) => { menuOpen = false; };
            N.SetForegroundWindow(Handle);
            m.Show(pt);
        }
        void StopMacFeatures()
        {
            ClearLauncherKey();
            try { UnregisterHotKey(Handle, 7); } catch { }
            try { SetVolumeHud(false); } catch { }
            try { SetKeyHook(false); } catch { }
            try { if (dlWatcher != null) dlWatcher.Dispose(); } catch { }
            try { SetDesktopMenu(false); } catch { }
        }

        void HandleWinTap(int key, bool down, uint time, bool injected)
        {
            bool isWin = key == 0x5B || key == 0x5C;
            if (!isWin && !winTap.Pending) return;
            if (injected && isWin && !winTap.Pending) return;
            bool eligible = !injected && !fullApp && !winDndBlocked && !sessionLocked && !restored;
            if (eligible && isWin && down)
                eligible = !HeldKey(0x10) && !HeldKey(0x11) && !HeldKey(0x12) && !HeldKey(0x5B) && !HeldKey(0x5C);
            var result = winTap.Input(injected ? 0 : key, down, time, eligible);
            if (result == WinTapState.Result.Shortcut && cfg.Diagnostico)
                N.PostMessage(cachedHwnd, WinTapMessage, new IntPtr(2), IntPtr.Zero);
            else if (result == WinTapState.Result.Tap && cachedHwnd != IntPtr.Zero)
            {
                // No se consume Win arriba: Windows debe liberar el modificador aunque falle SendInput.
                if (SendInput(2, winMask, 40) == 2)
                    N.PostMessage(cachedHwnd, WinTapMessage, new IntPtr(1), IntPtr.Zero);
                else if (cfg.Diagnostico)
                    N.PostMessage(cachedHwnd, WinTapMessage, new IntPtr(3), IntPtr.Zero);
            }
        }

        static bool HeldKey(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

        // Espacio en el Explorador (lista de archivos) = Quick Look del archivo seleccionado. Se ignora si estas escribiendo.
        IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                int message = wParam.ToInt32();
                if (nCode == 0 && cfg.LanzadorTeclaWin && winTapPrepared && message >= 0x100 && message <= 0x105 && (message & 2) == 0)
                {
                    int key = Marshal.ReadInt32(lParam);
                    if (key == 0x5B || key == 0x5C || winTap.Pending)
                        HandleWinTap(key, (message & 1) == 0, unchecked((uint)Marshal.ReadInt32(lParam, 12)),
                            (Marshal.ReadInt32(lParam, 8) & 0x10) != 0);
                }
                if (nCode >= 0 && cfg.QuickLookExplorer && message == 0x100 && Marshal.ReadInt32(lParam) == 0x20)
                {
                    bool mods = HeldKey(0x10) || HeldKey(0x11) || HeldKey(0x12) || HeldKey(0x5B) || HeldKey(0x5C);
                    if (!mods)
                    {
                        if (QuickLook.IsOpenAndFocused()) { BeginInvoke(new Action(() => QuickLook.Toggle(null, light))); return new IntPtr(1); }
                        IntPtr fg = N.GetForegroundWindow();
                        string cls = fg == IntPtr.Zero ? "" : N.ClassOf(fg);
                        if (cls == "CabinetWClass")
                        {
                            uint pid; uint tid = N.GetWindowThreadProcessId(fg, out pid);
                            var gi = new GUITHREADINFO(); gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                            if (GetGUIThreadInfo(tid, ref gi) && gi.hwndCaret == IntPtr.Zero)
                            {
                                string fc = gi.hwndFocus == IntPtr.Zero ? "" : N.ClassOf(gi.hwndFocus);
                                if (fc == "DirectUIHWND" || fc == "SysListView32")
                                {
                                    BeginInvoke(new Action(() => QuickLookExplorer(fg)));
                                    return new IntPtr(1);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return CallNextHookEx(kbHook, nCode, wParam, lParam);
        }

        void QuickLookExplorer(IntPtr explorerWnd)
        {
            try
            {
                var t = Type.GetTypeFromProgID("Shell.Application");
                dynamic sh = Activator.CreateInstance(t);
                foreach (dynamic w in sh.Windows())
                {
                    try
                    {
                        if (new IntPtr((long)w.HWND) != explorerWnd) continue;
                        dynamic items = w.Document.SelectedItems();
                        if (items.Count > 0) { string p = items.Item(0).Path; QuickLook.Toggle(p, light); }
                        break;
                    }
                    catch (Exception ex) { Program.Log(ex); }
                }
                Marshal.ReleaseComObject(sh);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // ---- aviso de descargas: rebote + numerito ----
        void WatchDownloads()
        {
            try
            {
                if (downloadsItem == null || !Directory.Exists(downloadsItem.Target)) return;
                dlWatcher = new FileSystemWatcher(downloadsItem.Target) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
                FileSystemEventHandler onNew = (o, e) => NewDownload(e.FullPath);
                dlWatcher.Created += onNew;
                dlWatcher.Renamed += (o, e) => NewDownload(e.FullPath);
                dlWatcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static bool IsTempDownload(string p)
        {
            string n = Path.GetFileName(p).ToLowerInvariant();
            return n.StartsWith("~") || n.StartsWith(".") || n.EndsWith(".crdownload") || n.EndsWith(".part") || n.EndsWith(".tmp") || n.EndsWith(".download") || n.EndsWith(".partial") || n == "desktop.ini";
        }

        void NewDownload(string path)
        {
            if (IsTempDownload(path)) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (downloadsItem == null) return;
                    downloadsItem.Badge++;
                    downloadsItem.LaunchAt = DateTime.Now;
                    StartAnim(); Render();
                }));
            }
            catch { }
        }

        void DrawBadge(Graphics g, RectangleF icon, int n)
        {
            n = Math.Min(n, 100);
            if (paintedBadge != n) { paintedBadge = n; badgeText = n > 99 ? "99+" : n.ToString(); }
            string t = badgeText;
            var f = F(UiFont.Semi, Math.Max(9f, icon.Width * 0.2f), FontStyle.Regular);
            var sz = g.MeasureString(t, f);
            float h = sz.Height * 1.05f, w = Math.Max(h, sz.Width + h * 0.5f);
            var r = new RectangleF(icon.Right - w * 0.75f, icon.Top - h * 0.2f, w, h);
            Ui.RoundPath(dockPath, r, h / 2);
            g.FillPath(B(Color.FromArgb(255, 59, 48)), dockPath);
            g.DrawString(t, f, Brushes.White, new RectangleF(r.X, r.Y + 0.5f, r.Width, r.Height), sfCenter);
        }

        static bool AllApps(string[] files)
        {
            return files.Length > 0 && files.All(f => { string x = Path.GetExtension(f).ToLowerInvariant(); return x == ".lnk" || x == ".exe" || x == ".url" || x == ".appref-ms"; });
        }

        // fija apps en el dock (copia el acceso directo a la carpeta del dock) en la posicion indicada
        void PinApps(string[] files, int at)
        {
            try
            {
                var order = pinned.Select(p => Path.GetFileName(p.Lnk)).ToList();
                foreach (var f in files)
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (ext == ".exe") { try { var vi = FileVersionInfo.GetVersionInfo(f); if (!string.IsNullOrEmpty(vi.FileDescription) && vi.FileDescription.Length < 40) name = vi.FileDescription; } catch { } }
                    name = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
                    string dst = Path.Combine(appsDir, name + (ext == ".exe" ? ".lnk" : ext == ".lnk" ? ".lnk" : ext));
                    if (File.Exists(dst)) { order.Remove(Path.GetFileName(dst)); }
                    else if (ext == ".exe") Shell.CreateLnk(dst, f);
                    else File.Copy(f, dst, true);
                    order.Insert(Math.Min(at, order.Count), Path.GetFileName(dst)); at++;
                }
                File.WriteAllLines(orderFile, order);
                ScheduleReload();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // lo que fijes en la barra de tareas de Windows aparece solo en el dock
        FileSystemWatcher pinWatcher;
        void WatchTaskbarPins()
        {
            try
            {
                string tb = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                if (!Directory.Exists(tb)) return;
                pinWatcher = new FileSystemWatcher(tb, "*.lnk") { IncludeSubdirectories = false };
                FileSystemEventHandler h = (o, e) =>
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            string t, a; Shell.ReadLnk(e.FullPath, out t, out a);
                            bool exists = pinned.Any(p => string.Equals(Path.GetFileName(p.Lnk), Path.GetFileName(e.FullPath), StringComparison.OrdinalIgnoreCase)
                                                       || (t != "" && string.Equals(p.Target, t, StringComparison.OrdinalIgnoreCase) && p.Args == a));
                            if (!exists) PinApps(new[] { e.FullPath }, pinned.Count);
                        }));
                    }
                    catch { }
                };
                pinWatcher.Created += h;
                pinWatcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // ---- soltar archivos en el dock: Papelera = borrar, app = abrir con ella, carpeta = mover/copiar ----
        DockItem dropItem;

        static string[] DraggedFiles(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
            return e.Data.GetData(DataFormats.FileDrop) as string[];
        }

        DragDropEffects DropEffectFor(DockItem it, DragEventArgs e, string[] files)
        {
            if (files == null || files.Length == 0) return DragDropEffects.None;
            if (AllApps(files)) return DragDropEffects.Link;   // fijar apps en el dock
            if (it == null) return DragDropEffects.None;
            switch (it.Kind)
            {
                case Kind.Trash: return DragDropEffects.Move;
                case Kind.Downloads:
                case Kind.Stack:
                    if ((e.KeyState & 8) != 0) return DragDropEffects.Copy;
                    return string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(it.Target), StringComparison.OrdinalIgnoreCase) ? DragDropEffects.Move : DragDropEffects.Copy;
                case Kind.App: return (it.IsExplorer || (it.Target != "" && File.Exists(it.Target))) ? DragDropEffects.Link : DragDropEffects.None;
            }
            return DragDropEffects.None;
        }

        protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); StartAnim(); OnDragOver(e); }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            var pt = PointToClient(new Point(e.X, e.Y));
            int i = HitIndex(pt.X);
            dropItem = i >= 0 ? all[i] : null;
            e.Effect = DropEffectFor(dropItem, e, DraggedFiles(e));
            StartAnim();
        }

        protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropItem = null; }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            var files = DraggedFiles(e);
            var it = dropItem; dropItem = null;
            if (files != null && AllApps(files))
            {
                var pt0 = PointToClient(new Point(e.X, e.Y));
                int at = pinned.Count;
                for (int i = 0; i < pinned.Count; i++) if (pt0.X < pinned[i].X + pinned[i].W / 2) { at = i; break; }
                BeginInvoke(new Action(() => PinApps(files, at)));
                return;
            }
            if (files == null || it == null) return;
            Keys mods = (e.KeyState & 8) != 0 ? Keys.Control : Keys.None;
            BeginInvoke(new Action(() =>
            {
                try
                {
                    switch (it.Kind)
                    {
                        case Kind.Trash: FileOps.Recycle(Handle, files); trashFull = N.RecycleBinFull(); trashItem.Icon = TrashIcon() ?? trashItem.Icon; Render(); break;
                        case Kind.Downloads:
                        case Kind.Stack: FileOps.Drop(Handle, files, it.Target, mods); break;
                        case Kind.App:
                            if (it.IsExplorer) { Finder.OpenOrFocus(light, s, Directory.Exists(files[0]) ? files[0] : Path.GetDirectoryName(files[0])); break; }
                            string args = string.Join(" ", files.Select(f => "\"" + f + "\"").ToArray());
                            if (!string.IsNullOrEmpty(it.Args)) args = it.Args + " " + args;
                            using (var p = Process.Start(new ProcessStartInfo(it.Target, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(it.Target) })) { }
                            it.LaunchAt = DateTime.Now; StartAnim();
                            break;
                    }
                }
                catch (Exception ex) { Program.Log(ex); }
            }));
        }

        // Algunas apps (navegadores basados en Chromium) se maximizan a su manera y quedan debajo de la barra superior.
        // Si la ventana activa ocupa todo el ancho y empieza encima del area de trabajo, se ajusta al espacio correcto.
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out N.RECT r, int size);
        HashSet<string> fixedOnce = new HashSet<string>();
        void FixUnderMenuBar()
        {
            try
            {
                if (bar == null || fullApp) return;
                IntPtr h = N.GetForegroundWindow();
                if (h == IntPtr.Zero || N.IsIconic(h)) return;
                uint pid; N.GetWindowThreadProcessId(h, out pid); if (pid == myPid) return;
                string cls = N.ClassOf(h);
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Windows.UI.Core.CoreWindow" || cls == "XamlExplorerHostIslandWindow") return;
                int style = N.GetWindowLong(h, -16);
                if ((style & 0x00040000) == 0 && (style & 0x00C00000) == 0) return;   // sin borde redimensionable ni titulo: probablemente pantalla completa o popup
                N.RECT r; if (DwmGetWindowAttribute(h, 9, out r, 16) != 0) N.GetWindowRect(h, out r);   // borde visible real
                var scr = Screen.FromHandle(h); var wa = scr.WorkingArea; var b = scr.Bounds;
                if (N.IsZoomed(h)) return;   // las ventanas maximizadas por Windows ya respetan la barra
                if (r.top >= wa.Top - 2 || r.left > b.Left + 2 || r.right < b.Right - 2) return;
                string key = h + "|" + r.top + "|" + r.bottom; if (fixedOnce.Contains(key)) return; fixedOnce.Add(key);
                N.SetWindowPos(h, IntPtr.Zero, wa.Left, wa.Top, wa.Width, wa.Height, 0x0004 | 0x0010);
            }
            catch { }
        }

        // Docker / WSL: su maquina virtual sigue gastando RAM y bateria aunque cierres la ventana de Docker.
        static readonly string[] DockerProcs = { "Docker Desktop", "com.docker.backend", "com.docker.build" };
        static bool DockerRunning()
        {
            foreach (var n in DockerProcs)
            {
                Process[] ps = null;
                try
                {
                    ps = Process.GetProcessesByName(n);
                    if (ps.Length > 0) return true;
                }
                finally { if (ps != null) foreach (var p in ps) p.Dispose(); }
            }
            return false;
        }

        void StopDocker()
        {
            if (MessageBox.Show("Se cerrara Docker Desktop y se apagara WSL (sus contenedores se detienen).\n\nGuarda lo que tengas corriendo ahi. Continuar?",
                "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var th = new Thread(() =>
            {
                try
                {
                    string docker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Docker\Docker\resources\bin\docker.exe");
                    if (File.Exists(docker)) RunHidden(docker, "desktop stop", 40000);
                    foreach (var n in DockerProcs)
                    {
                        Process[] ps = null;
                        try
                        {
                            ps = Process.GetProcessesByName(n);
                            foreach (var p in ps) { try { p.Kill(); p.Dispose(); } catch { } }
                        }
                        finally { if (ps != null) foreach (var p in ps) { try { p.Dispose(); } catch { } } }
                    }
                    RunHidden(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "--shutdown", 30000);
                    BeginInvoke(new Action(() => MessageBox.Show("Listo: Docker y WSL estan apagados. La RAM y la bateria que usaban ya quedaron libres.", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Information)));
                }
                catch (Exception ex) { Program.Log(ex); }
            });
            th.IsBackground = true; th.Start();
        }

        static void RunHidden(string exe, string args, int waitMs)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                if (p == null) return;
                try { p.WaitForExit(waitMs); } finally { p.Dispose(); }
            }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch (Exception ex) { Program.Log(ex); }
#endif
        }

        // Bandeja del sistema: abre el cuadro nativo de iconos ocultos junto al ^ de MacDock.
        // Sin temporizador de 350 ms: se espera al EVENT_OBJECT_SHOW del cuadro (maximo 1,5 s).
        N.WinEventProc trayShowProc, trayHideProc;
        IntPtr trayShowHook = IntPtr.Zero, trayHideHook = IntPtr.Zero, trayWnd = IntPtr.Zero;
        System.Windows.Forms.Timer trayWait, trayPos;
        Point trayAnchor;
        bool trayEnterSent;
        long trayWaitUntil;
        string trayEvent;
        Dictionary<IntPtr, KeyValuePair<long, string>> traySightings;

        void TrayEvent(string name) { if (cfg.Diagnostico) trayEvent = name; }

        static bool IsOverflowClass(string c)
        {
            return c == "NotifyIconOverflowWindow" || c == "TopLevelWindowForOverflowXamlIsland";
        }

        static bool Cloaked(IntPtr h)
        {
            int c;
            return N.DwmGetWindowAttribute(h, 14, out c, 4) == 0 && c != 0;
        }

        static IntPtr FindOverflow(bool visibleOnly)
        {
            string[] classes = { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" };
            foreach (var c in classes)
            {
                IntPtr h = N.FindWindow(c, null);
                if (h == IntPtr.Zero || Cloaked(h)) continue;
                if (visibleOnly && !N.IsWindowVisible(h)) continue;
                return h;
            }
            return IntPtr.Zero;
        }

        void ShowTray(Point anchor)
        {
            ClosePreview();
            try
            {
                if (fullApp) return;
                if (cfg.Diagnostico) Program.Log("Tray: solicitud anchor=" + anchor);
                IntPtr open = FindOverflow(true);
                if (open != IntPtr.Zero)
                {
                    N.SetForegroundWindow(open);
                    N.PressKeys(0x1B);   // Esc cierra el cuadro
                    TrayClosed();
                    return;
                }
                IntPtr tray = N.FindWindow("Shell_TrayWnd", null);
                if (tray == IntPtr.Zero) return;
                trayAnchor = anchor;
                TrayEvent("Win+B");
                StopTrayWatch();
                StopTrayEnd();
                trayWnd = IntPtr.Zero;
                trayEnterSent = false;
                trayWaitUntil = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency;
                SaveTrayForeground();       // paso 0: recordar la ventana activa antes de Win+B
                RestoreTrayHiding();        // por si quedara algo de un cuadro anterior
                BeginTrayInvisible();       // paso 2: barra invisible mientras el cuadro esta abierto
                trayShowProc = OnTrayShow;
                trayShowHook = N.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, trayShowProc, 0, 0, 0);
                if (trayWait == null)
                {
                    trayWait = new System.Windows.Forms.Timer { Interval = 170 };
                    trayWait.Tick += OnTrayWait;
                }
                trayWait.Interval = 170;
                trayWait.Stop(); trayWait.Start();
                N.ShowWindow(tray, 5);
                N.SetForegroundWindow(tray);
                N.PressKeys(0x5B, 0x42);   // Win + B (Enter se envia 170 ms despues, en OnTrayWait)
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void OnTrayShow(IntPtr hk, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj != 0 || child != 0 || hwnd == IntPtr.Zero || !IsOverflowClass(N.ClassOf(hwnd))) return;
            try { BeginInvoke(new Action<IntPtr>(TrayShown), hwnd); } catch { }
        }

        void OnTrayHide(IntPtr hk, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (hwnd != trayWnd) return;
            try { BeginInvoke(new Action(TrayClosed)); } catch { }
        }

        void OnTrayWait(object sender, EventArgs e)
        {
            if (trayWnd != IntPtr.Zero) return;
            if (!trayEnterSent)
            {
                trayEnterSent = true;
                trayWait.Interval = 1500;
                N.PressKeys(0x0D);   // Enter: abre el cuadro despues de que Windows procese Win+B
                return;
            }
            IntPtr h = FindOverflow(true);
            if (h != IntPtr.Zero) { TrayShown(h); return; }
            if (cfg.Diagnostico) Program.Log("Tray: timeout sin flyout, restaurando barra");
            StopTrayWatch();
            EndTray(true);
        }

        void TrayShown(IntPtr h)
        {
            if (trayWaitUntil == 0 || trayWnd != IntPtr.Zero || h == IntPtr.Zero || !N.IsWindowVisible(h)) return;
            trayWnd = h;
            if (cfg.Diagnostico) Program.Log("Tray: flyout detectado hwnd=" + h);
            StopTrayWatch();
            PositionTray(h);
            RepeatTrayPos();
            trayHideProc = OnTrayHide;
            trayHideHook = N.SetWinEventHook(0x8003, 0x8003, IntPtr.Zero, trayHideProc, 0, 0, 0);
            // La barra ya quedo invisible en BeginTrayInvisible, antes de Win+B.
        }

        // Windows termina de medir el cuadro unos milisegundos despues de mostrarlo: se reajusta una vez.
        void RepeatTrayPos()
        {
            if (trayPos == null)
            {
                trayPos = new System.Windows.Forms.Timer { Interval = 80 };
                trayPos.Tick += (o, e) =>
                {
                    trayPos.Stop();
                    if (trayWnd != IntPtr.Zero) PositionTray(trayWnd);
                };
            }
            trayPos.Stop(); trayPos.Start();
        }

        void PositionTray(IntPtr h)
        {
            N.RECT r;
            if (!N.GetWindowRect(h, out r)) return;
            int w = r.right - r.left, hh = r.bottom - r.top;
            if (w <= 0 || hh <= 0) return;
            float dpi = 1f;
            try { uint d = N.GetDpiForWindow(h); if (d > 0) dpi = d / 96f; } catch { }
            var wa = Screen.PrimaryScreen.WorkingArea;
            int gap = (int)(4 * dpi);
            int x = trayAnchor.X - w / 2;
            int y = trayAnchor.Y + gap;
            x = Math.Max(wa.Left + 4, Math.Min(wa.Right - w - 4, x));
            if (y + hh > wa.Bottom) y = Math.Max(wa.Top, trayAnchor.Y - hh - gap);
            N.SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);   // sin tamano, z-order ni activacion
        }

        // Cierre del cuadro por cualquier via (Esc, clic fuera, otro clic en el ^, fallo al abrir).
        void TrayClosed() { EndTray(true); }

        void EndTray(bool refocus)
        {
            StopTrayEnd();
            StopTrayWatch();
            if (trayPos != null) trayPos.Stop();
            trayWnd = IntPtr.Zero; trayShowHook = IntPtr.Zero;
            // Orden para que la barra de Windows no se vea ni un fotograma al cerrar: primero el foco,
            // luego SW_HIDE mientras la barra sigue con alfa 0, y solo al final se restaura el estilo.
            if (refocus) RestoreTrayFocus();
            HideTaskbarNow();
            RestoreTrayHiding();
            if (cfg.Diagnostico) Program.Log("Tray: barra restaurada/ocultada");
            trayPrevFg = IntPtr.Zero;
        }

        // ---- Paso 0: foco ----
        IntPtr trayPrevFg = IntPtr.Zero;
        static bool IsTrayFocusClass(string c)
        {
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "XamlExplorerHostIslandWindow" || IsOverflowClass(c);
        }

        static bool IsTrayForeground(IntPtr hwnd, string cls)
        {
            if (IsTrayFocusClass(cls)) return true;
            if (cls != "Windows.UI.Core.CoreWindow" && cls != "Windows.UI.Composition.DesktopWindowContentBridge")
                return false;
            uint pid;
            N.GetWindowThreadProcessId(hwnd, out pid);
            var name = Path.GetFileName(N.ProcessPath(pid));
            return string.Equals(name, "ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "explorer.exe", StringComparison.OrdinalIgnoreCase);
        }

        void CheckTrayFlow(IntPtr fg, string cls)
        {
            bool waiting = trayWaitUntil != 0;
            if (!waiting && trayWnd == IntPtr.Zero) return;
            if (waiting && Stopwatch.GetTimestamp() >= trayWaitUntil)
            {
                if (cfg.Diagnostico) Program.Log("Tray: límite de espera Win+B");
                EndTray(true);
            }
            else if ((fg != IntPtr.Zero && fg != trayWnd && !IsTaskbarWindow(fg) && !IsTrayForeground(fg, cls)) ||
                (trayWnd != IntPtr.Zero && (!N.IsWindow(trayWnd) || !N.IsWindowVisible(trayWnd))))
                EndTray(false);
        }

        void SaveTrayForeground()
        {
            trayPrevFg = IntPtr.Zero;
            try
            {
                IntPtr fg = N.GetForegroundWindow();
                if (fg == IntPtr.Zero) return;
                uint pid; N.GetWindowThreadProcessId(fg, out pid);
                using (var me = Process.GetCurrentProcess()) if (pid == (uint)me.Id) return;
                if (ShellWindow(N.ClassOf(fg))) return;
                trayPrevFg = fg;
            }
            catch { }
        }

        // Si el foco sigue en la bandeja (Win+B), una barra en auto-ocultar se mantiene revelada: se devuelve a la ventana anterior.
        // Si el usuario ya paso a otra ventana (clic fuera), no se le quita.
        void RestoreTrayFocus()
        {
#if L1_TEST
            if (testTrays != null) return;
#endif
            try
            {
                IntPtr fg = N.GetForegroundWindow();
                if (fg != IntPtr.Zero && !IsTrayFocusClass(N.ClassOf(fg))) return;
                if (trayPrevFg != IntPtr.Zero && N.IsWindow(trayPrevFg) && N.IsWindowVisible(trayPrevFg)) { N.SetForegroundWindow(trayPrevFg); return; }
                IntPtr desk = N.FindWindow("Progman", null);
                if (desk != IntPtr.Zero) N.SetForegroundWindow(desk);
            }
            catch { }
        }

        void LogTrayVisible(IntPtr tray, bool visible, string source = null)
        {
            if (!cfg.Diagnostico) return;
            if (!visible)
            {
                KeyValuePair<long, string> seen;
                if (traySightings == null || !traySightings.TryGetValue(tray, out seen)) return;
                traySightings.Remove(tray);
                Program.LogTrayAppearance(seen.Value + " ocultación_ms=" +
                    (1000.0 * (Stopwatch.GetTimestamp() - seen.Key) / Stopwatch.Frequency).ToString("F1"));
                return;
            }
            if (traySightings == null) traySightings = new Dictionary<IntPtr, KeyValuePair<long, string>>();
            if (traySightings.ContainsKey(tray)) return;
            var fg = TrayForeground();
            var cursor = Cursor.Position;
            int edge = Screen.FromPoint(cursor).Bounds.Bottom - 1 - cursor.Y;
            traySightings.Add(tray, new KeyValuePair<long, string>(Stopwatch.GetTimestamp(),
                "Barra visible " + DateTime.Now.ToString("HH:mm:ss.fff") + " hwnd=" + tray +
                " primer_plano=" + (fg == IntPtr.Zero ? "-" : N.ClassOf(fg)) + " trayWnd=" + trayWnd +
                " trayShowHook=" + trayShowHook + " evento=" + (trayEvent ?? "Inicio") +
                " origen=" + (source ?? "Comprobación") + " borde_inferior_px=" + edge));
        }

        // ---- Paso 2: ocultar la barra sin SW_HIDE mientras el cuadro esta abierto ----
        class TrayState
        {
            public int Idx; public IntPtr H;
            public int Ex; public bool AddedLayered; public uint CrKey, Flags; public byte Alpha;
            public bool Styled;
            public string Device;   // monitor de la barra (\\.\DISPLAYn): identificador estable entre reinicios de Explorer
        }
        readonly List<TrayState> trayStates = new List<TrayState>();
        readonly object trayStateLock = new object();
        bool markerAutoHide;
        const int GWL_EXSTYLE = -20, WS_EX_LAYERED = 0x80000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONITORINFOEXW { public int cbSize; public N.RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr hmon, ref MONITORINFOEXW info);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);

        // Identificador estable del monitor de una barra (no cambia al reiniciar Explorer).
        string MonitorDeviceOf(IntPtr hwnd)
        {
            try
            {
                IntPtr m = MonitorFromWindow(hwnd, 2);
                if (m == IntPtr.Zero) return null;
                var mi = new MONITORINFOEXW(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEXW));
                if (!GetMonitorInfoW(m, ref mi) || string.IsNullOrEmpty(mi.szDevice)) return null;
                return mi.szDevice;
            }
            catch { return null; }
        }

        // Paso 2: antes de Win+B, la barra pasa a layered con alfa 0 (sigue "visible" para Windows).
        void BeginTrayInvisible()
        {
            if (!cfg.HideTaskbar) return;
            try
            {
                int i = 0;
                foreach (var t in Trays())
                {
                    var st = new TrayState { Idx = i++, H = t, Device = MonitorDeviceOf(t) };
                    st.Ex = N.GetWindowLong(t, GWL_EXSTYLE);
                    st.AddedLayered = (st.Ex & WS_EX_LAYERED) == 0;
                    if (!st.AddedLayered) N.GetLayeredWindowAttributes(t, out st.CrKey, out st.Alpha, out st.Flags);
                    st.Styled = true;
                    lock (trayStateLock) trayStates.Add(st);
                    WriteMarker();   // antes de tocar nada: si el proceso muere, RestoreStaleTaskbar lo deshace
                    try
                    {
                        N.SetWindowLong(t, GWL_EXSTYLE, st.Ex | WS_EX_LAYERED);
                        N.SetLayeredWindowAttributes(t, 0, 0, 2);
                    }
                    catch (Exception ex) { Program.Log(ex); }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // Restaura exactamente lo guardado (quita WS_EX_LAYERED solo si lo puso MacDock). Idempotente.
        public void RestoreTrayHiding()
        {
            lock (trayStateLock)
            {
                if (trayStates.Count == 0) return;
                foreach (var t in trayStates)
                {
                    if (!t.Styled) continue;
                    try
                    {
                        if (!N.IsWindow(t.H)) continue;
                        N.SetWindowLong(t.H, GWL_EXSTYLE, t.Ex);
                        if (!t.AddedLayered) N.SetLayeredWindowAttributes(t.H, t.CrKey, t.Alpha, t.Flags);
                    }
                    catch { }
                }
                trayStates.Clear();
            }
            WriteMarker();
        }

        // Explorer recreo la barra (TaskbarCreated): los HWND guardados ya no valen y la barra nueva trae su estilo original.
        void DiscardTrayState()
        {
            StopTrayEnd(); StopTrayWatch();
            if (trayPos != null) trayPos.Stop();
            trayWnd = IntPtr.Zero; trayShowHook = IntPtr.Zero; trayPrevFg = IntPtr.Zero;
            RestoreTrayHiding();
            trayCacheReady = false; trayMain = IntPtr.Zero; trayAll.Clear();
        }

        // taskbar.marker v3: "A|1" = MacDock activo el auto-ocultar (el original era off);
        // "B|<monitor>|exOriginal|agregoLayered|crKey|alfa|flags" = estilo guardado de la barra de
        // ese monitor. Los formatos anteriores ("1", "R|idx|l|t|r|b", "S|idx|...") los sigue
        // entendiendo RestoreStaleTaskbar. Escritura atomica con flush a disco: nunca queda un
        // marker parcial si el proceso muere.
        void WriteMarker()
        {
            try
            {
                var txt = new System.Text.StringBuilder();
                if (markerAutoHide) txt.Append("A|1\r\n");
                lock (trayStateLock)
                {
                    foreach (var t in trayStates)
                    {
                        if (!t.Styled) continue;
                        txt.Append("B|").Append(t.Device ?? ("#" + t.Idx)).Append('|').Append(t.Ex).Append('|')
                           .Append(t.AddedLayered ? 1 : 0).Append('|').Append(t.CrKey).Append('|')
                           .Append(t.Alpha).Append('|').Append(t.Flags).Append("\r\n");
                    }
                }
                N.WriteMarkerFile(TaskbarMarker, txt.ToString());
            }
            catch { }
        }

        void StopTrayWatch()
        {
            trayWaitUntil = 0;
            if (trayWait != null) trayWait.Stop();
            if (trayShowHook != IntPtr.Zero) { try { N.UnhookWinEvent(trayShowHook); } catch { } trayShowHook = IntPtr.Zero; }
        }

        void StopTrayEnd()
        {
            if (trayHideHook != IntPtr.Zero) { try { N.UnhookWinEvent(trayHideHook); } catch { } trayHideHook = IntPtr.Zero; }
        }

        void HideTaskbarNow()
        {
            if (!cfg.HideTaskbar || fullApp || restored) return;
            try { foreach (var t in Trays()) HideTray(t); } catch { }
        }

        void HideTray(IntPtr tray)
        {
            if (N.IsWindowVisible(tray))
            {
                LogTrayVisible(tray, true);
                N.ShowWindow(tray, 0);
            }
            if (!N.IsWindowVisible(tray)) LogTrayVisible(tray, false);
        }

        // Boton sol/luna: cambia claro <-> oscuro al instante. Si estaba el modo automatico, se apaga (manda tu eleccion).
        void ToggleTheme()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", true))
                {
                    if (k == null) return;
                    int next = Convert.ToInt32(k.GetValue("SystemUsesLightTheme", 0)) == 1 ? 0 : 1;
                    k.SetValue("SystemUsesLightTheme", next, RegistryValueKind.DWord);
                    k.SetValue("AppsUseLightTheme", next, RegistryValueKind.DWord);
                }
                if (cfg.AutoTheme) { cfg.AutoTheme = false; cfg.Save(); }
                N.BroadcastSetting("ImmersiveColorSet");
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        MenuBar bar;
        Ajustes settings;
        List<DockSetting> settingsList;
        BatteryHub batteryHub;
        bool closingDock;
        System.Windows.Forms.Timer batteryRefreshTimer, batteryReconnectTimer;
        Action batteryChanged;
        readonly PeripheralState peripheralState = new PeripheralState();
#if L1_TEST
        internal int renderCount;
#endif
#if PERF_TEST
        internal long p1Frames, p1Clear, p1Bg, p1Icons, p1Tip, p1Push, p1Periph, p1Clock, p1Measure;
        // PERF4: coste real por icono y estado de la cache (solo pruebas).
        internal int p4Draws, p4Hits, p4Misses, p4Exact, p4Scaled, p4Fmt, p4Step, p4Bytes;
        internal readonly double[] p4RestTimes = new double[8192];
        internal readonly double[] p4MoveTimes = new double[8192];
        internal int p4RestN, p4MoveN;
        internal void P4Reset()
        {
            p4Draws = p4Hits = p4Misses = p4Exact = p4Scaled = 0;
            p4RestN = p4MoveN = 0;
        }
        // Perfil de SlowTick: una fila por tarea, en el orden de las marcas.
        internal static readonly string[] SlowNames =
        {
            "isla bateria/reposo/reloj", "clima", "tecla Win", "bandeja", "apps en ejecucion",
            "refresco de pantalla", "app nap", "tema automatico", "ventana bajo la barra",
            "cursor", "papelera", "energia + isla", "isla: panel", "reloj de texto",
            "perifericos", "reintento AUMID"
        };
        internal static readonly long[] SlowCalls = new long[SlowNames.Length];
        internal static readonly long[] SlowTicks = new long[SlowNames.Length];
        static long SlowStep(int index, long mark)
        {
            long now = Stopwatch.GetTimestamp();
            SlowCalls[index]++;
            SlowTicks[index] += now - mark;
            return now;
        }
        internal static void SlowReset()
        {
            Array.Clear(SlowCalls, 0, SlowCalls.Length);
            Array.Clear(SlowTicks, 0, SlowTicks.Length);
        }
#endif
        DockItem peripheralItem;
        PeripheralPopup peripheralPopup;
        readonly List<PeripheralEntry> peripheralVisible = new List<PeripheralEntry>();
        DateTime peripheralAgeAt;
        Island isla;
        Action islandBatteryChanged;
        IList<DeviceBattery> islandBatteries;
        HashSet<string> islandLowNotified;
        PowerLineStatus islandPower = PowerLineStatus.Unknown;
        int islandPowerPercent = -1;
        bool weatherBusy;
        int weatherEpoch;
        DateTime weatherNext = DateTime.MinValue;

        void WatchIslandBattery()
        {
            if (islandBatteryChanged != null && batteryHub != null) batteryHub.Changed -= islandBatteryChanged;
            islandBatteryChanged = null;
            islandBatteries = null;
            if (isla == null) return;
            isla.ShowBattery(null, false);
            if (batteryHub == null || !cfg.IslaBateria) return;
            var hub = batteryHub;
            var target = isla;
            islandBatteryChanged = () =>
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (hub == batteryHub && target == isla && cfg.IslaBateria) UpdateIslandBattery(hub.Snapshot);
                    }));
                }
                catch (InvalidOperationException) { }
            };
            hub.Changed += islandBatteryChanged;
            UpdateIslandBattery(hub.Snapshot);
        }

        void UpdateIslandBattery(IList<DeviceBattery> readings)
        {
            if (readings == null) readings = new DeviceBattery[0];
            if (islandLowNotified == null) islandLowNotified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DeviceBattery notice = null;
            bool low = false;
            foreach (var device in readings)
            {
                DeviceBattery old = islandBatteries == null ? null : islandBatteries.FirstOrDefault(
                    d => string.Equals(d.Id, device.Id, StringComparison.OrdinalIgnoreCase));
                bool charging = device.EstaCargando == true;
                int threshold = cfg.IslaUmbralBateria;
                if (device.Porcentaje.HasValue && device.Porcentaje.Value <= threshold && !charging)
                {
                    bool crossed = old == null || !old.Porcentaje.HasValue || old.Porcentaje.Value > threshold;
                    if (crossed && islandLowNotified.Add(device.Id) && notice == null) { notice = device; low = true; }
                }
                else if (charging || (device.Porcentaje.HasValue && device.Porcentaje.Value > threshold + 5))
                    islandLowNotified.Remove(device.Id);
                if (notice == null && old != null && old.EstaCargando.HasValue && device.EstaCargando.HasValue &&
                    old.EstaCargando.Value != device.EstaCargando.Value) notice = device;
            }
            var connected = readings.FirstOrDefault(d => islandBatteries == null ||
                !islandBatteries.Any(old => string.Equals(old.Id, d.Id, StringComparison.OrdinalIgnoreCase)));
            islandBatteries = readings;
            if (notice == null) notice = connected;
            if (notice != null) isla.ShowBattery(notice, low);
        }

        IslandStyle IslandStyleNow()
        {
            return new IslandStyle { Size = cfg.IslaTamano, Eyes = cfg.IslaOjos, Blink = cfg.IslaParpadeo,
                Media = cfg.IslaMedia, Lyrics = cfg.IslaLetras, MediaFirst = cfg.IslaPrioridad == 1,
                Clock = cfg.IslaReposo == 1, NoShine = !cfg.IslaBrillo, NoCoverGlow = !cfg.IslaBrilloCaratula,
                Glass = cfg.IslaVidrio,
                ForgetPanel = !cfg.IslaRecordarPanel, Mode = cfg.IslaModo, Width = cfg.IslaAncho,
                Position = cfg.IslaPosicion, Separation = cfg.IslaSeparacion,
                Movable = cfg.IslaMovible, Offset = new Point(cfg.IslaDX, cfg.IslaDY), DpiScale = s,
                Today = cfg.IslaPanelHoy, SystemPanel = cfg.IslaPanelSistema,
                NoticeSeconds = cfg.IslaAvisoSeg, Animations = cfg.IslaAnimaciones,
                AutoContract = cfg.IslaAutoContraer, AutoContractSeconds = cfg.IslaAutoContraerSeg,
                HoverExpand = cfg.IslaExpandirHover, HoverMilliseconds = cfg.IslaExpandirHoverMs,
                EventExpand = cfg.IslaExpandirEventos,
                Light = cfg.IslaTema == 1 || cfg.IslaTema == 2 && light };
        }

        void UpdateIslandPower(PowerStatus power, float fraction, BatteryChargeStatus status)
        {
            if (isla == null || !cfg.IslaBateria || !cfg.BatteryHub ||
                !(fraction >= 0 && fraction <= 1) ||
                (status & BatteryChargeStatus.NoSystemBattery) != 0)
            {
                islandPower = PowerLineStatus.Unknown;
                islandPowerPercent = -1;
                return;
            }
            var line = power.PowerLineStatus;
            int percent = (int)Math.Round(fraction * 100);
            bool plugged = line == PowerLineStatus.Online;
            bool changed = line != PowerLineStatus.Unknown && islandPower != PowerLineStatus.Unknown && line != islandPower;
            bool low = !plugged && islandPowerPercent > cfg.IslaUmbralBateria && percent <= cfg.IslaUmbralBateria;
            islandPower = line;
            islandPowerPercent = percent;
            if (changed || low)
                isla.ShowBattery(new DeviceBattery("isla-sistema", "Batería del equipo", "Equipo", percent,
                    null, line == PowerLineStatus.Unknown ? (bool?)null : plugged, "Windows"), low);
        }

        void SaveIslandPosition(Point position)
        {
            if (cfg.IslaDX == position.X && cfg.IslaDY == position.Y) return;
            cfg.IslaDX = position.X; cfg.IslaDY = position.Y;
            cfg.Save();
        }

        void SetIsland(bool enabled)
        {
            if (enabled && isla == null)
            {
                isla = new Island(s * cfg.IslaEscala / 100f, IslandStyleNow());
                isla.PositionChanged = SaveIslandPosition;
                isla.RestorePanel(cfg.IslaUltimoPanel == 1);
                isla.PanelChanged = devices => { cfg.IslaUltimoPanel = devices ? 1 : 0; cfg.Save(); };
                isla.SetPeripherals(cfg.PerifericosIsla ? VisibleEntries() : null,
                    cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
                if (fullApp) isla.SetFull(true);
                WireIslandBar();
                weatherNext = DateTime.MinValue;
                isla.Open();
            }
            else if (!enabled && isla != null)
            {
                ResetWeather();
                isla.Close();
                isla.Dispose();
                isla = null;
                StackPopup.ClearSharedIcons();
                WireIslandBar();
            }
            WatchIslandBattery();
            IslandOptions.Notify();
        }

        void WireIslandBar()
        {
            if (bar != null)
            {
                bar.AutoVisibilityChanged = isla == null ? (Action<bool>)null : isla.SetBarHidden;
                bar.OnIsland = isla == null ? (Func<Point, bool>)null : isla.ContainsPointer;
            }
            if (isla != null) isla.SetBarHeight(bar != null ? bar.BarHeight : 0);
            if (isla != null) isla.SetBarHidden(bar != null && bar.AutoHidden);
        }

        void RefreshIsland()
        {
            if (isla != null) isla.Configure(IslandStyleNow(), s * cfg.IslaEscala / 100f);
            IslandOptions.Notify();
        }

        void ResetWeather()
        {
            weatherEpoch++;
            weatherNext = DateTime.MinValue;
            if (isla != null) isla.SetWeather(false, 0, 0);
        }

        void TickWeather()
        {
            if (isla == null || !cfg.IslaClima || cfg.IslaCiudad.Length == 0) return;
            if (weatherBusy || DateTime.UtcNow < weatherNext) return;
            weatherBusy = true;
            int epoch = weatherEpoch;
            string city = cfg.IslaCiudad;
            var target = isla;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                int temp = 0, code = 0;
                bool ok = false;
                try { ok = IslandWeather.TryLoad(city, out temp, out code); }
                catch (Exception ex) { Program.Log(ex); }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        weatherBusy = false;
                        if (epoch != weatherEpoch) return;
                        weatherNext = DateTime.UtcNow.AddMinutes(30);
                        if (target == isla) target.SetWeather(ok, temp, code);
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        void SetBatteryHub(bool enabled)
        {
            if (enabled)
            {
                if (batteryHub != null) return;
                var hub = batteryHub = new BatteryHub(BatteryHub.Providers);
                batteryChanged = () =>
                {
                    try { BeginInvoke(new Action(() => { if (batteryHub == hub) UpdatePeripheralData(hub.Snapshot); })); }
                    catch (InvalidOperationException) { }
                };
                hub.Changed += batteryChanged;
                batteryRefreshTimer = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };
                batteryRefreshTimer.Tick += (o, e) => hub.Refresh();
                batteryRefreshTimer.Start();
                ControlCenter.RefreshPeripherals = hub.Refresh;
                WatchIslandBattery();
                SyncBatteryRefresh();
            }
            else if (batteryHub != null)
            {
                ControlCenter.RefreshPeripherals = null;
                batteryRefreshTimer.Dispose(); batteryRefreshTimer = null;
                if (batteryReconnectTimer != null) { batteryReconnectTimer.Dispose(); batteryReconnectTimer = null; }
                batteryHub.Changed -= batteryChanged;
                batteryChanged = null;
                batteryHub.Dispose();
                batteryHub = null;
                WatchIslandBattery();
                peripheralState.Clear();
                peripheralVisible.Clear();
                peripheralItem = null;
                if (peripheralPopup != null) { peripheralPopup.Close(); peripheralPopup = null; }
            }
            else return;   // sin fuente que quitar: no hay nada que recomponer
            // Al cerrar no se recompone: puede haber superficies ya liberadas (crash al salir).
            if (!closingDock)
            {
                UpdatePeripheralPanel();
                if (all.Count > 0) { Compose(); Relayout(); }
            }
        }

        // La bateria de perifericos solo se relee si algo la muestra: Dock, Isla, Centro o
        // la bateria del equipo en la Isla. Con todo apagado no hay lectura periodica.
        void SyncBatteryRefresh()
        {
            if (batteryRefreshTimer == null) return;
            bool wanted = cfg.PerifericosDock || cfg.PerifericosIsla || cfg.PerifericosCentro || cfg.IslaBateria;
            if (wanted) { if (!batteryRefreshTimer.Enabled) batteryRefreshTimer.Start(); }
            else if (batteryRefreshTimer.Enabled) batteryRefreshTimer.Stop();
        }

        void UpdatePeripheralData(IList<DeviceBattery> readings)
        {
            peripheralState.Apply(readings, DateTime.Now);
            UpdatePeripheralPanel();
            Compose();
            Relayout();
            if (peripheralPopup != null && !peripheralPopup.IsDisposed)
            {
                var visible = VisibleEntries();
                if (visible.Count == 0) { peripheralPopup.Close(); peripheralPopup = null; }
                else peripheralPopup.SetEntries(visible);
            }
        }

        void UpdatePeripheralPanel()
        {
            var visible = cfg.PerifericosIsla || cfg.PerifericosCentro ? VisibleEntries() : null;
            ControlCenter.SetPeripherals(cfg.PerifericosCentro ? visible : null,
                cfg.BatteryName, (id, name) =>
                {
                    // Ocultar o renombrar cambia el grupo del Dock sin esperar al refresco.
                    cfg.SetBatteryName(id, name); cfg.Save(); UpdatePeripheralPanel();
                    if (all.Count > 0) { Compose(); Relayout(); }
                },
                cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
            if (isla != null)
                isla.SetPeripherals(cfg.PerifericosIsla ? visible : null,
                    cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
        }

        // Orden estable para el usuario: primero los que tienen lectura, luego por nombre.
        // El modelo conserva el orden en que llegan las lecturas.
        internal static int ComparePeripherals(PeripheralEntry a, PeripheralEntry b, DateTime now)
        {
            int ba = a.Bucket(now), bb = b.Bucket(now);
            if (ba != bb) return ba.CompareTo(bb);
            return string.Compare(a.Name ?? "", b.Name ?? "", StringComparison.CurrentCultureIgnoreCase);
        }

        IList<PeripheralEntry> VisibleEntries()
        {
            var list = new List<PeripheralEntry>();
            foreach (var entry in peripheralState.Entries)
                if (!cfg.BatteryHidden(entry.Id)) list.Add(entry);
            DateTime now = DateTime.Now;
            list.Sort((a, b) => ComparePeripherals(a, b, now));
            return list;
        }

        void RefreshPeripheralVisible()
        {
            peripheralVisible.Clear();
            peripheralVisible.AddRange(VisibleEntries());
        }

        void QueueBatteryReconnect()
        {
            if (batteryHub == null) return;
            if (batteryReconnectTimer == null)
            {
                batteryReconnectTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                batteryReconnectTimer.Tick += (o, e) =>
                {
                    batteryReconnectTimer.Stop();
                    if (batteryHub != null) batteryHub.Refresh();
                };
            }
            batteryReconnectTimer.Stop();
            batteryReconnectTimer.Start();
        }

        List<DockSetting> SettingsList()
        {
            if (settingsList != null) return settingsList;
            var options = new List<DockSetting>();
            options.Add(new DockSetting { Key = "CentroEstilo", Title = "Estilo", Section = "Centro de Control",
                Choices = new[] { "Clásico", "Cápsulas" }, Read = () => cfg.CentroEstilo,
                Apply = v => { cfg.CentroEstilo = Math.Max(0, Math.Min(1, v)); cfg.Save(); } });
            options.Add(new DockSetting { Key = "CentroVidrio", Title = "Liquid Glass", Section = "Centro de Control",
                Available = () => cfg.CentroEstilo == 1, Read = () => cfg.CentroVidrio ? 1 : 0,
                Apply = v => { if (cfg.CentroVidrio != (v != 0)) { cfg.CentroVidrio = v != 0; cfg.Save(); } } });
            options.Add(new DockSetting { Key = "CentroVidrioIntensidad", Title = "Intensidad del cristal",
                 Section = "Centro de Control", Slider = true, Available = () => cfg.CentroEstilo == 1 && cfg.CentroVidrio,
                Read = () => cfg.CentroVidrioIntensidad, Apply = v =>
                {
                    v = ControlCenter.ClampGlassIntensity(v);
                    if (cfg.CentroVidrioIntensidad != v) { cfg.CentroVidrioIntensidad = v; cfg.Save(); }
                 } });
            options.Add(new DockSetting { Key = "CentroVidrioDesenfoque", Title = "Desenfoque del cristal",
                Section = "Centro de Control", Slider = true, Available = () => cfg.CentroEstilo == 1 && cfg.CentroVidrio,
                Read = () => cfg.CentroVidrioDesenfoque, Apply = v =>
                {
                    v = ControlCenter.ClampGlassIntensity(v);
                    if (cfg.CentroVidrioDesenfoque != v) { cfg.CentroVidrioDesenfoque = v; cfg.Save(); }
                } });
            options.Add(new DockSetting { Title = "Restaurar controles", Section = "Centro de Control",
                ButtonText = "Restaurar", Apply = _ =>
                {
                    cfg.CentroPiezas = 1023; cfg.CentroOrden = ControlCenter.DefaultPieceOrder;
                    cfg.CentroTamanos = ControlCenter.DefaultPieceSizes; cfg.Save();
                    ControlCenter.CloseIfOpen();
                } });
            Action<string, string, string, Func<bool>, Action<bool>> add = (key, label, section, read, write) =>
                options.Add(new DockSetting { Key = key, Title = label, Section = section, Read = () => read() ? 1 : 0,
                    Apply = value => { write(value != 0); cfg.Save(); } });
            add("AutoRefresh", "Pantalla a 60 Hz con batería", "General", () => cfg.AutoRefresh, v => {
                cfg.AutoRefresh = v; lastPower = (PowerLineStatus)(-1); ApplyRefresh();
            });
            add("DesktopMenu", "Menú de Mac al hacer clic derecho en el escritorio", "General", () => cfg.DesktopMenu, v => {
                cfg.DesktopMenu = v; SetDesktopMenu(v);
            });
            options[options.Count - 1].Note = "Opcional: usa un gancho de ratón mientras está activo para abrir el menú de MacDock en el escritorio.";
            add("AppNap", "Modo eficiencia con batería (App Nap)", "General", () => cfg.AppNap, v => { cfg.AppNap = v; UpdateNap(); });
            add("BatteryHub", "Batería de periféricos",
                "General", () => cfg.BatteryHub, v => { cfg.BatteryHub = v; SetBatteryHub(v); });
            options[options.Count - 1].Note = "Puede aumentar la memoria y la CPU. En la prueba en reposo con la isla activa: +0,59 MiB y 0,039 % de CPU mediana frente a 0,020 % con la isla sola.";
            add("HotCorners", "Esquinas activas", "General", () => cfg.HotCorners, v => { cfg.HotCorners = v; UpdateEdgeTimer(); });
            options.Add(new DockSetting { Key = "SysInicio", Title = "Menú Inicio", Section = "Sistema",
                ButtonText = "Abrir", Apply = _ => SystemActions.StartMenu() });
            options.Add(new DockSetting { Key = "SysAcerca", Title = "Acerca de este equipo", Section = "Sistema",
                ButtonText = "Abrir", Apply = _ => SystemActions.About() });
            options.Add(new DockSetting { Key = "SysCentro", Title = "Centro de Control", Section = "Sistema",
                ButtonText = "Abrir", Apply = _ =>
                {
                    var scr = Screen.PrimaryScreen;
                    var anchor = new Point(scr.Bounds.Left + (int)(200 * s), scr.Bounds.Top + (bar != null ? bar.BarHeight : (int)(26 * s)) + (int)(6 * s));
                    SystemActions.OpenControlCenter(s, light, anchor, scr.WorkingArea, ToggleTheme);
                } });
            options.Add(new DockSetting { Key = "SysConfig", Title = "Configuración de Windows", Section = "Sistema",
                ButtonText = "Abrir", Apply = _ => SystemActions.WindowsSettings() });
            add("MenuSistemaCompacto", "Menú del sistema compacto", "Sistema", () => cfg.MenuSistemaCompacto, v =>
            {
                cfg.MenuSistemaCompacto = v; if (bar != null) bar.CompactSystemMenu = v;
            });
            options.Add(new DockSetting { Key = "AutoStart", Title = "Iniciar MacDock con Windows", Section = "General",
                NoteText = () =>
                {
                    if (!Setup.CanManageStartup)
                        return "No disponible con --datos: esta copia no modifica el Inicio real.";
                    var state = Setup.AutoStartStatus();
                    if (state == Setup.AutoStartState.Stale)
                    {
                        string target = Setup.AutoStartTarget();
                        return "Ruta distinta: el acceso directo apunta a " +
                            (string.IsNullOrEmpty(target) ? "una ruta desconocida" : target) +
                            ". Usa Reparar para apuntarlo a esta copia o Quitar para eliminarlo.";
                    }
                    if (state == Setup.AutoStartState.Enabled)
                        return "Activo: Windows abre esta copia al iniciar sesión mediante un acceso directo en Inicio.";
                    return "Desactivado por defecto. Crea un acceso directo en Inicio para esta copia (sin clave Run ni tareas programadas).";
                },
                Read = () => Setup.AutoStartStatus() == Setup.AutoStartState.Enabled ? 1 : 0, Apply = v =>
                {
                    try { Setup.SetAutoStart(v != 0); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "MacDock"); }
                } });
            options.Add(new DockSetting { Key = "AutoStartRepair", Title = "Reparar el acceso directo de Inicio", Section = "General",
                ButtonText = "Reparar", Available = () => Setup.AutoStartStatus() == Setup.AutoStartState.Stale,
                Note = "Solo aparece si MacDock.lnk apunta a otra ruta. Lo reescribe hacia esta copia.",
                Apply = _ =>
                {
                    try { Setup.RepairAutoStart(); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "MacDock"); }
                } });
            options.Add(new DockSetting { Key = "AutoStartRemove", Title = "Quitar el acceso directo de Inicio", Section = "General",
                ButtonText = "Quitar", Available = Setup.AutoStartLinkExists,
                Note = "Elimina solo MacDock.lnk de la carpeta Inicio; no toca otros accesos directos.",
                Apply = _ =>
                {
                    try { Setup.RemoveAutoStart(); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "MacDock"); }
                } });
            options.Add(new DockSetting { Key = "LegacyShellIcons", Title = "Restaurar iconos antiguos de Explorer", Section = "Sistema",
                Available = () => Setup.UserRegistration && File.Exists(Path.Combine(Program.DataDir, ShellIconRecovery.BackupName)),
                ButtonText = "Restaurar…", Apply = _ => ShellIconRecovery.RestoreFromSettings(this) });
            options.Add(new DockSetting { Key = "DockApps", Title = "Abrir carpeta de apps del dock", Section = "General",
                ButtonText = "Abrir carpeta", Apply = _ => Process.Start("explorer.exe", "\"" + appsDir + "\"") });
            options.Add(new DockSetting { Key = "ImportTaskbar", Title = "Importar de nuevo las apps de la barra de Windows", Section = "General",
                ButtonText = "Importar", Apply = _ => { ImportTaskbarPins(); ScheduleReload(); } });
            options.Add(new DockSetting { Key = "StopDocker", Title = "Apagar Docker y WSL (libera RAM y batería)", Section = "General",
                ButtonText = "Apagar", Available = DockerRunning, Apply = _ => StopDocker() });
            options.Add(new DockSetting { Key = "CloseDock", Title = "Cerrar MacDock y volver a la barra de Windows", Section = "General",
                ButtonText = "Cerrar MacDock", Apply = _ => Close() });
            add("Magnify", "Efecto lupa", "Dock", () => cfg.Magnify, v => { cfg.Magnify = v; Relayout(); });
            add("AutoHide", "Ocultar cuando una ventana lo tape", "Dock", () => cfg.AutoHide && !cfg.ReserveSpace, v => {
                cfg.AutoHide = v;
                if (v && cfg.ReserveSpace) { cfg.ReserveSpace = false; UnregisterAppBar(); }
                UpdateEdgeTimer();
            });
            add("ReserveSpace", "Reservar espacio para el dock", "Dock", () => cfg.ReserveSpace, v => {
                cfg.ReserveSpace = v; if (v) RegisterAppBar(); else UnregisterAppBar(); UpdateEdgeTimer();
            });
            options.Add(new DockSetting { Key = "IconSize", Title = "Tamaño de los iconos", Section = "Dock",
                Choices = new[] { "Pequeño", "Mediano", "Grande" }, Read = DockSizeIndex, Apply = v => SetDockSize(DockSizes[v]) });
            options.Add(new DockSetting { Key = "PerifericosDock", Title = "Mostrar periféricos en el Dock", Section = "Dock",
                Available = () => cfg.BatteryHub, Read = () => cfg.PerifericosDock ? 1 : 0,
                Note = "Muestra un anillo por periférico junto al Dock. Requiere «Batería de periféricos» en General.",
                Apply = v => { cfg.PerifericosDock = v != 0; cfg.Save(); Compose(); Relayout(); SyncBatteryRefresh(); } });
            options.Add(new DockSetting { Key = "PerifericosIsla", Title = "Mostrar periféricos en la isla", Section = "Dock",
                Available = () => cfg.BatteryHub, Read = () => cfg.PerifericosIsla ? 1 : 0,
                Apply = v => { cfg.PerifericosIsla = v != 0; cfg.Save(); UpdatePeripheralPanel(); SyncBatteryRefresh(); } });
            options.Add(new DockSetting { Key = "PerifericosCentro", Title = "Mostrar periféricos en el Centro de Control", Section = "Dock",
                Available = () => cfg.BatteryHub, Read = () => cfg.PerifericosCentro ? 1 : 0,
                Apply = v => { cfg.PerifericosCentro = v != 0; cfg.Save(); UpdatePeripheralPanel(); SyncBatteryRefresh(); } });
            options.Add(new DockSetting { Key = "PerifericosLado", Title = "Lado del Dock", Section = "Dock",
                Choices = new[] { "Izquierda", "Derecha" }, Read = () => cfg.PerifericosLado,
                Apply = v => { cfg.PerifericosLado = Math.Max(0, Math.Min(1, v)); cfg.Save(); Compose(); Relayout(); } });
            options.Add(new DockSetting { Key = "PerifericosColor", Title = "Color de la batería", Section = "Dock", Palette = true,
                Read = () => cfg.PerifericosColor, Apply = v =>
                {
                    cfg.PerifericosColor = Math.Max(0, Math.Min(8, v)); cfg.Save();
                    if (peripheralPopup != null && !peripheralPopup.IsDisposed)
                        peripheralPopup.Configure(cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
                    UpdatePeripheralPanel();
                    Render();
                } });
            options.Add(new DockSetting { Key = "PerifericosForma", Title = "Forma del anillo", Section = "Dock",
                Choices = new[] { "270°", "360°" }, Read = () => cfg.PerifericosForma,
                Apply = v =>
                {
                    cfg.PerifericosForma = Math.Max(0, Math.Min(1, v)); cfg.Save();
                    if (peripheralPopup != null && !peripheralPopup.IsDisposed)
                        peripheralPopup.Configure(cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
                    UpdatePeripheralPanel();
                    Render();
                } });
            options.Add(new DockSetting { Key = "PerifericosPorcentaje", Title = "Mostrar porcentaje", Section = "Dock",
                Read = () => cfg.PerifericosPorcentaje ? 1 : 0,
                Apply = v =>
                {
                    cfg.PerifericosPorcentaje = v != 0; cfg.Save(); Compose(); Relayout();
                    if (peripheralPopup != null && !peripheralPopup.IsDisposed)
                        peripheralPopup.Configure(cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
                    UpdatePeripheralPanel();
                } });
            options.Add(new DockSetting { Key = "PerifericosMostrarOcultos", Title = "Perif\u00e9ricos ocultos", Section = "Dock",
                ButtonText = "Mostrar", Available = () => cfg.BatteryHub && cfg.HasHiddenPeripherals,
                Apply = _ =>
                {
                    cfg.UnhidePeripherals(); cfg.Save();
                    UpdatePeripheralPanel();
                    if (all.Count > 0) { Compose(); Relayout(); }
                } });
            add("MenuBar", "Mostrar barra superior", "Barra superior", () => cfg.MenuBar, v => { cfg.MenuBar = v; SetMenuBar(v); });
            add("MenuBarAutoHide", "Ocultar la barra automáticamente", "Barra superior", () => cfg.MenuBarAutoHide, v => {
                cfg.MenuBarAutoHide = v; if (bar != null) bar.SetAutoHide(v); UpdateEdgeTimer();
            });
            add("BarraMinima", "Barra mínima (sin menú ni app activa)", "Barra superior", () => cfg.BarraMinima, v => {
                cfg.BarraMinima = v; if (bar != null) bar.SetMinimal(v); Compose(); Relayout();
            });
            add("Clock12h", "Reloj de 12 horas (AM/PM)", "Barra superior", () => cfg.Clock12h, v => {
                cfg.Clock12h = v; Program.Clock12 = v; lastClock = ""; Render(); if (bar != null) bar.Invalidate();
            });
            add("AnimVentanas", "Animaciones de ventanas", "Animaciones", () => cfg.AnimVentanas, v => { cfg.AnimVentanas = v; SyncAnimConfig(); });
            add("AnimAbrirScale", "Animar al abrir", "Animaciones", () => cfg.AnimAbrirScale, v => { cfg.AnimAbrirScale = v; SyncAnimConfig(); });
            add("AnimMinGenie", "Minimizar con Genie", "Animaciones", () => cfg.AnimMinGenie, v => { cfg.AnimMinGenie = v; SyncAnimConfig(); });
            options.Add(new DockSetting { Key = "AnimGenieVel", Title = "Velocidad de Genie", Section = "Animaciones",
                Choices = new[] { "Original (290 ms)", "Normal (500 ms)", "Rápida (350 ms)", "Muy rápida (250 ms)" },
                Read = () => cfg.AnimGenieVel + 1,
                Apply = v => { cfg.AnimGenieVel = v - 1; SyncAnimConfig(); cfg.Save(); } });
            add("AnimCerrarScale", "Animar al cerrar", "Animaciones", () => cfg.AnimCerrarScale, v => { cfg.AnimCerrarScale = v; SyncAnimConfig(); });
            add("VistaPrevia", "Vista previa al pasar el ratón", "Animaciones", () => cfg.VistaPrevia, v => { cfg.VistaPrevia = v; ClosePreview(); });
            add("AutoTheme", "Modo claro de día, oscuro de noche", "Apariencia", () => cfg.AutoTheme, v => { cfg.AutoTheme = v; lookAt = DateTime.MinValue; });
            options.Add(new DockSetting { Key = "DesktopIcons", Title = "Ocultar iconos del escritorio", Section = "Apariencia",
                Read = () => DesktopIcons.Visible ? 0 : 1, Apply = v => { if ((v == 0) != DesktopIcons.Visible) DesktopIcons.Toggle(); } });
            add("UseFinder", "Abrir Finder en vez del Explorador", "Spotlight y Finder", () => cfg.UseFinder, v => cfg.UseFinder = v);
            options.Add(new DockSetting { Key = "FinderDefaultView", Title = "Vista por defecto de Finder", Section = "Spotlight y Finder",
                Choices = new[] { "Iconos", "Lista", "Columnas", "Galería" }, Read = () => cfg.FinderDefaultView,
                Apply = v => { cfg.FinderDefaultView = v; Finder.SetDefaultView(v); cfg.Save(); } });
            add("FinderHidden", "Mostrar archivos ocultos en Finder", "Spotlight y Finder", () => cfg.FinderHidden,
                v => { cfg.FinderHidden = v; Finder.SetDefaultHidden(v); });
            add("Spotlight", "Spotlight con Alt + Espacio", "Spotlight y Finder", () => cfg.SpotlightKey, v => {
                cfg.SpotlightKey = v; if (v) RegisterHotKey(Handle, 7, 0x0001 | 0x4000, 0x20); else UnregisterHotKey(Handle, 7);
            });
            add("SpotlightHistory", "Guardar historial de Spotlight en este equipo", "Spotlight y Finder", () => cfg.SpotlightHistory,
                v => { cfg.SpotlightHistory = v; Spotlight.SetHistoryEnabled(v); });
            options.Add(new DockSetting { Title = "Borrar historial de Spotlight", Section = "Spotlight y Finder", ButtonText = "Borrar",
                Apply = _ => Spotlight.ClearHistory() });
            add("QuickLookExplorer", "Vista rápida con Espacio en el Explorador", "Spotlight y Finder", () => cfg.QuickLookExplorer, v => {
                cfg.QuickLookExplorer = v; SyncKeyHook();
            });
            options[options.Count - 1].Note = "Opcional: usa un gancho de teclado mientras está activo para abrir la vista previa con Espacio en el Explorador.";
            add("VolumeHud", "Mostrar indicador de volumen de MacDock", "Apariencia", () => cfg.VolumeHud, v => {
                cfg.VolumeHud = v && SetVolumeHud(true);
                if (!v) SetVolumeHud(false);
                else if (!cfg.VolumeHud)
                    MessageBox.Show(settings, "No se pudieron registrar las teclas de volumen. Windows seguirá manejándolas.",
                        "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            options.Add(new DockSetting { Key = "VolumeHudStyle", Title = "Estilo del indicador de volumen", Section = "Apariencia",
                Choices = new[] { "Segmentos", "Continua" }, Read = () => cfg.VolumeHudStyle,
                Apply = v => { cfg.VolumeHudStyle = v; RefreshVolumeIndicator(); } });
            options.Add(new DockSetting { Key = "VolumeHudPosition", Title = "Posición del indicador de volumen", Section = "Apariencia",
                Choices = new[] { "Sobre el dock", "Centro de la pantalla" }, Read = () => cfg.VolumeHudPosition,
                Apply = v => { cfg.VolumeHudPosition = v; RefreshVolumeIndicator(); } });
            options.Add(new DockSetting { Key = "VolumeHudDurationMs", Title = "Duración del indicador de volumen", Section = "Apariencia",
                Choices = new[] { "Corta (1 s)", "Normal (1,5 s)", "Larga (2,5 s)" },
                Read = () => cfg.VolumeHudDurationMs == 1000 ? 0 : cfg.VolumeHudDurationMs == 2500 ? 2 : 1,
                Apply = v => { cfg.VolumeHudDurationMs = v == 0 ? 1000 : v == 2 ? 2500 : 1500; RefreshVolumeIndicator(); } });
            const string islandSection = "Isla dinámica";
            Func<bool> islandOn = () => cfg.Isla;
            add("Isla", "Mostrar isla dinámica", islandSection, islandOn, v => { cfg.Isla = v; SetIsland(v); });
            options[options.Count - 1].Note = "Activar la isla dinámica y sus módulos puede aumentar un poco el uso de memoria y CPU de MacDock. Con solo los ojos activos: −0,14 MiB (dentro del ruido) y 0,020 % de CPU mediana en reposo.";
            add("IslaMedia", "Mostrar música en la isla", islandSection, () => cfg.IslaMedia, v => { cfg.IslaMedia = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options[options.Count - 1].Note = "Con Spotify en pausa, música y letras añadieron 7,7 MiB de memoria privada y 0,015 puntos de CPU. Para evitar esa carga, apaga también Letras sincronizadas.";
            add("IslaBateria", "Batería", islandSection, () => cfg.IslaBateria, v => { cfg.IslaBateria = v; WatchIslandBattery(); SyncBatteryRefresh(); });
            options[options.Count - 1].Available = () => cfg.Isla && cfg.BatteryHub;
            options[options.Count - 1].Note = "Requiere activar «Batería de periféricos» en General.";
            options.Add(new DockSetting { Key = "IslaUmbralBateria", Title = "Umbral de batería baja", Section = islandSection,
                Choices = new[] { "5 %", "10 %", "15 %", "20 %", "25 %", "30 %", "35 %", "40 %", "45 %", "50 %" },
                Read = () => Math.Max(0, Math.Min(9, (cfg.IslaUmbralBateria - 5) / 5)),
                Apply = v => { cfg.IslaUmbralBateria = 5 + Math.Max(0, Math.Min(9, v)) * 5; cfg.Save(); RefreshIsland(); } });
            options[options.Count - 1].Available = () => cfg.Isla && cfg.BatteryHub;
            options.Add(new DockSetting { Key = "IslaAvisoSeg", Title = "Duración de los avisos", Section = islandSection,
                Choices = new[] { "2 s", "3 s", "4 s", "5 s", "6 s", "7 s", "8 s", "9 s", "10 s" },
                Read = () => Math.Max(0, Math.Min(8, cfg.IslaAvisoSeg - 2)),
                Apply = v => { cfg.IslaAvisoSeg = 2 + Math.Max(0, Math.Min(8, v)); cfg.Save(); RefreshIsland(); } });
            options[options.Count - 1].Available = islandOn;
            options.Add(new DockSetting { Key = "IslaNotificaciones", Title = "Notificaciones", Section = islandSection,
                Available = () => false, Read = () => 0, Note = "No disponible. Windows no permite recibir los eventos." });
            options.Add(new DockSetting { Key = "IslaPrioridad", Title = "Prioridad de multimedia", Section = islandSection,
                Available = islandOn, OrderButtons = true, Read = () => cfg.IslaPrioridad,
                Apply = v => { cfg.IslaPrioridad = Math.Max(0, Math.Min(1, v)); cfg.Save(); RefreshIsland(); } });
            add("IslaLetras", "Letras sincronizadas", islandSection, () => cfg.IslaLetras, v => { cfg.IslaLetras = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options[options.Count - 1].Note = "Se envían el título y el artista a LRCLIB.";
            options.Add(new DockSetting { Key = "IslaTamano", Title = "Tamaño de la isla", Section = islandSection, Available = islandOn,
                Choices = new[] { "Pequeña", "Mediana", "Grande" }, Read = () => cfg.IslaTamano,
                Apply = v => { cfg.IslaTamano = Math.Max(0, Math.Min(2, v)); cfg.Save(); RefreshIsland(); } });
            options.Add(new DockSetting { Key = "IslaReposo", Title = "Contenido en reposo", Section = islandSection, Available = islandOn,
                Choices = new[] { "Ojos", "Reloj" }, Read = () => cfg.IslaReposo,
                Apply = v => { cfg.IslaReposo = Math.Max(0, Math.Min(1, v)); cfg.Save(); RefreshIsland(); } });
            options.Add(new DockSetting { Key = "IslaModo", Title = "Modo de visibilidad", Section = islandSection, Available = islandOn,
                Choices = new[] { "Fija", "Asomar", "Inteligente" }, Read = () => cfg.IslaModo,
                Apply = v => { cfg.IslaModo = Math.Max(0, Math.Min(2, v)); cfg.Save(); RefreshIsland(); } });
            options.Add(new DockSetting { Key = "IslaPosicion", Title = "Posición de la isla", Section = islandSection, Available = islandOn,
                Choices = new[] { "Integrada en la barra", "Flotante debajo" }, Read = () => cfg.IslaPosicion,
                Apply = v => { cfg.IslaPosicion = Math.Max(0, Math.Min(1, v)); cfg.Save(); RefreshIsland(); } });
            options.Add(new DockSetting { Key = "IslaSeparacion", Title = "Separación de la barra", Section = islandSection,
                Available = () => cfg.Isla && cfg.IslaPosicion == 1,
                Choices = new[] { "4 px", "6 px", "8 px", "10 px", "12 px", "14 px", "16 px" },
                Read = () => Math.Max(0, Math.Min(6, (cfg.IslaSeparacion - 4) / 2)),
                Apply = v => { cfg.IslaSeparacion = 4 + Math.Max(0, Math.Min(6, v)) * 2; cfg.Save(); RefreshIsland(); } });
            add("IslaMovible", "Permitir arrastrar la isla", islandSection, () => cfg.IslaMovible,
                v => { cfg.IslaMovible = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            add("IslaPanelHoy", "Panel Hoy", islandSection, () => cfg.IslaPanelHoy,
                v => { cfg.IslaPanelHoy = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            add("IslaPanelSistema", "Panel Sistema", islandSection, () => cfg.IslaPanelSistema,
                v => { cfg.IslaPanelSistema = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options.Add(new DockSetting { Title = "Restablecer posición de la isla", Section = islandSection,
                ButtonText = "Restablecer", Apply = _ =>
                {
                    if (isla != null) isla.ResetPosition();
                    else SaveIslandPosition(Point.Empty);
                } });
            add("IslaAutoContraer", "Contraer sola", islandSection, () => cfg.IslaAutoContraer,
                v => { cfg.IslaAutoContraer = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options.Add(new DockSetting { Key = "IslaAutoContraerSeg", Title = "Tiempo antes de contraer",
                Section = islandSection, Slider = true, SliderMin = 1, SliderMax = 60, SliderStep = 1, SliderSuffix = " s",
                Available = () => cfg.Isla && cfg.IslaAutoContraer,
                Read = () => cfg.IslaAutoContraerSeg, Apply = v =>
                {
                    v = Math.Max(1, Math.Min(60, v));
                    if (cfg.IslaAutoContraerSeg != v) { cfg.IslaAutoContraerSeg = v; cfg.Save(); RefreshIsland(); }
                } });
            add("IslaExpandirHover", "Expandir al pasar el mouse", islandSection, () => cfg.IslaExpandirHover,
                v => { cfg.IslaExpandirHover = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options.Add(new DockSetting { Key = "IslaExpandirHoverMs", Title = "Espera antes de expandir",
                Section = islandSection, Slider = true, SliderMin = 150, SliderMax = 1500, SliderStep = 50, SliderSuffix = " ms",
                Available = () => cfg.Isla && cfg.IslaExpandirHover,
                Read = () => cfg.IslaExpandirHoverMs, Apply = v =>
                {
                    v = Math.Max(150, Math.Min(1500, (v / 50) * 50));
                    if (cfg.IslaExpandirHoverMs != v) { cfg.IslaExpandirHoverMs = v; cfg.Save(); RefreshIsland(); }
                } });
            add("IslaExpandirEventos", "Expandir con eventos", islandSection, () => cfg.IslaExpandirEventos,
                v => { cfg.IslaExpandirEventos = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options.Add(new DockSetting { Key = "IslaAnimaciones", Title = "Animaciones de la isla", Section = islandSection, Available = islandOn,
                Choices = new[] { "Apagadas", "Suaves", "Completas" }, Read = () => cfg.IslaAnimaciones,
                Apply = v => { cfg.IslaAnimaciones = Math.Max(0, Math.Min(2, v)); cfg.Save(); RefreshIsland(); } });
            add("LanzadorEnDock", "Lanzador en el Dock", "Dock", () => cfg.LanzadorEnDock, value =>
            { cfg.LanzadorEnDock = value; Compose(); Relayout(); });
            add("InicioEnDock", "Mostrar el icono de Inicio en el Dock", "Dock", () => cfg.InicioEnDock, value =>
            { cfg.InicioEnDock = value; Compose(); Relayout(); });
            add("LanzadorEnBarra", "Lanzador en la barra superior (MacDock)", "Barra superior", () => cfg.LanzadorEnBarra, value =>
            {
                cfg.LanzadorEnBarra = value;
                if (bar != null) bar.SetLauncher(value ? (Action)ToggleLauncher : null);
            });
            options.Add(new DockSetting { Key = "LanzadorAtajo", Title = "Atajo del lanzador", Section = "Dock",
                Note = (cfg.LanzadorAtajo != 0 && !launcherKeyRegistered ? "Windows rechazó este atajo. Elige otra combinación. " : "") +
                    "Puedes configurar la tecla Windows por separado en Lanzador.",
                Choices = new[] { "Ninguno", "Ctrl+Mayús+F12", "Ctrl+Mayús+F11", "Ctrl+Alt+Espacio" }, Read = () => cfg.LanzadorAtajo,
                Apply = value => { cfg.LanzadorAtajo = Math.Max(0, Math.Min(3, value)); cfg.Save(); RegisterLauncherKey(true); } });
            options.Add(new DockSetting { Key = "LanzadorEsquina", Title = "Esquina que abre el lanzador", Section = "Dock",
                Choices = new[] { "Ninguna", "Arriba izquierda", "Arriba derecha", "Abajo izquierda", "Abajo derecha" },
                Read = () => cfg.LanzadorEsquina, Apply = value =>
                { cfg.LanzadorEsquina = Math.Max(0, Math.Min(4, value)); cfg.Save(); UpdateEdgeTimer(); } });
            options.Add(new DockSetting { Key = "LanzadorBuscadorWeb", Title = "Buscador web", Section = "Dock",
                Note = "Solo se envía la consulta si eliges «Buscar en la web».",
                Choices = new[] { "Bing", "Google", "DuckDuckGo", "Ninguno" }, Read = () => cfg.LanzadorBuscadorWeb,
                Apply = value => { cfg.LanzadorBuscadorWeb = Math.Max(0, Math.Min(3, value)); cfg.Save(); } });
            add("LanzadorCategorias", "Mostrar categorías del lanzador", "Dock", () => cfg.LanzadorCategorias,
                value => cfg.LanzadorCategorias = value);
            add("LanzadorHerramientas", "Mostrar herramientas de Windows en la lista", "Lanzador", () => cfg.LanzadorHerramientas,
                value => cfg.LanzadorHerramientas = value);
            add("LanzadorTeclaWin", "Reemplazar el menú Inicio con el lanzador", "Lanzador", () => cfg.LanzadorTeclaWin,
                value => { cfg.LanzadorTeclaWin = value; SyncKeyHook(); });
            options[options.Count - 1].Note = "Usa un hook de teclado; puede avisar a algunos antivirus. Solo actúa con la tecla Windows sola.";
            add("LanzadorVidrio", "Liquid Glass", "Lanzador", () => cfg.LanzadorVidrio, value => cfg.LanzadorVidrio = value);
            options[options.Count - 1].Note = "Captura solo el área del panel al abrirlo. El fondo no se actualiza mientras está abierto.";
            options.Add(new DockSetting { Key = "LanzadorVidrioIntensidad", Title = "Intensidad del cristal", Section = "Lanzador",
                Slider = true, Read = () => cfg.LanzadorVidrioIntensidad,
                Apply = value => { cfg.LanzadorVidrioIntensidad = ControlCenter.ClampGlassIntensity(value); cfg.Save(); } });
            options.Add(new DockSetting { Key = "LanzadorVidrioDesenfoque", Title = "Desenfoque del cristal", Section = "Lanzador",
                Slider = true, Read = () => cfg.LanzadorVidrioDesenfoque,
                Apply = value => { cfg.LanzadorVidrioDesenfoque = ControlCenter.ClampGlassIntensity(value); cfg.Save(); } });
            options.Add(new DockSetting { Key = "LanzadorVidrioVista", Title = "Vista previa del cristal", Section = "Lanzador",
                ButtonText = "Ver muestra", Apply = _ => OpenLauncher(true) });
            options.Add(new DockSetting { Key = "IslaAncho", Title = "Ancho en reposo", Section = islandSection, Available = islandOn,
                Choices = new[] { "Compacto", "Normal", "Ancho" }, Read = () => cfg.IslaAncho,
                Apply = v => { cfg.IslaAncho = Math.Max(0, Math.Min(2, v)); cfg.Save(); RefreshIsland(); } });
            options.Add(new DockSetting { Key = "IslaEscala", Title = "Escala", Section = islandSection, Available = islandOn,
                Choices = new[] { "80 %", "90 %", "100 %", "110 %", "120 %", "130 %" },
                Read = () => Math.Max(0, Math.Min(5, (cfg.IslaEscala - 80) / 10)),
                Apply = v => { cfg.IslaEscala = 80 + Math.Max(0, Math.Min(5, v)) * 10; cfg.Save(); RefreshIsland(); } });
            options.Add(new DockSetting { Key = "IslaTema", Title = "Tema de la isla", Section = islandSection, Available = islandOn,
                Choices = new[] { "Oscuro", "Claro", "Automático" }, Read = () => cfg.IslaTema,
                Apply = v => { cfg.IslaTema = Math.Max(0, Math.Min(2, v)); cfg.Save(); RefreshIsland(); } });
            add("IslaBrillo", "Brillo del contorno", islandSection, () => cfg.IslaBrillo, v => { cfg.IslaBrillo = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            add("IslaVidrio", "Acabado de cristal", islandSection, () => cfg.IslaVidrio, v => { cfg.IslaVidrio = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            add("IslaBrilloCaratula", "Brillo de la carátula", islandSection, () => cfg.IslaBrilloCaratula,
                v => { cfg.IslaBrilloCaratula = v; RefreshIsland(); });
            options[options.Count - 1].Available = () => cfg.Isla && cfg.IslaMedia;
            add("IslaRecordarPanel", "Recordar el último panel", islandSection, () => cfg.IslaRecordarPanel,
                v => { cfg.IslaRecordarPanel = v; if (!v) cfg.IslaUltimoPanel = 0; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            add("IslaParpadeo", "Parpadeo de los ojos", islandSection, () => cfg.IslaParpadeo,
                v => { cfg.IslaParpadeo = v; RefreshIsland(); });
            options[options.Count - 1].Available = islandOn;
            options[options.Count - 1].Note = "Usa un temporizador de un disparo mientras la isla está visible. Respeta el movimiento reducido.";
            options.Add(new DockSetting { Key = "IslaOjos", Title = "Color de los ojos", Section = islandSection, Available = islandOn,
                Choices = new[] { "Blanco", "Verde", "Azul", "Ámbar" }, Read = () => cfg.IslaOjos,
                Apply = v => { cfg.IslaOjos = Math.Max(0, Math.Min(3, v)); cfg.Save(); RefreshIsland(); } });
            add("IslaClima", "Clima junto al reloj", islandSection, () => cfg.IslaClima, v =>
            {
                cfg.IslaClima = v; ResetWeather(); IslandOptions.Notify();
            });
            options[options.Count - 1].Available = islandOn;
            options[options.Count - 1].Note = "Usa internet (Open-Meteo).";
            options.Add(new DockSetting { Key = "IslaCiudad", Title = "Ciudad del clima", Section = islandSection,
                ReadText = () => cfg.IslaCiudad, TextApply = v =>
                {
                    string city = Config.CleanCity(v);
                    if (cfg.IslaCiudad != city) { cfg.IslaCiudad = city; ResetWeather(); cfg.Save(); }
                }, Available = () => cfg.Isla && cfg.IslaClima });
            options.Add(new DockSetting { Key = "IslaProbar", Title = "Probar aviso en la isla", Section = islandSection,
                ButtonText = "Probar", Available = islandOn, Apply = _ => { if (isla != null) isla.PreviewBattery(); } });
            options.Add(new DockSetting { Key = "IslaRestablecer", Title = "Restablecer valores por defecto", Section = islandSection,
                ButtonText = "Restablecer", Apply = v =>
                {
                    cfg.Isla = cfg.IslaMedia = cfg.IslaBateria = cfg.IslaLetras = cfg.IslaParpadeo = false;
                    cfg.IslaOjos = cfg.IslaPrioridad = 0;
                    cfg.IslaTamano = 1;
                    cfg.IslaReposo = 0;
                    cfg.IslaBrillo = true;
                    cfg.IslaVidrio = true;
                    cfg.IslaBrilloCaratula = true;
                    cfg.IslaRecordarPanel = true;
                    cfg.IslaUltimoPanel = 0;
                    cfg.IslaModo = 0;
                    cfg.IslaAnimaciones = 1;
                    cfg.IslaAutoContraer = cfg.IslaExpandirHover = cfg.IslaExpandirEventos = false;
                    cfg.IslaAutoContraerSeg = 5;
                    cfg.IslaExpandirHoverMs = 350;
                    cfg.IslaMovible = true; cfg.IslaDX = cfg.IslaDY = 0;
                    cfg.IslaPanelHoy = cfg.IslaPanelSistema = true;
                    cfg.IslaAncho = 1;
                    cfg.IslaEscala = 100;
                    cfg.IslaTema = 0;
                    cfg.IslaUmbralBateria = 20;
                    cfg.IslaAvisoSeg = 4;
                    cfg.IslaClima = false;
                    cfg.IslaCiudad = "";
                    ResetWeather();
                    SetIsland(false);
                    cfg.Save();
                } });
            add("Diagnostico", "Registrar diagnósticos", "Avanzado", () => cfg.Diagnostico, v => { cfg.Diagnostico = v; SyncAnimConfig(); });
            bool admin = AdminRestart.Elevated();
            bool sameUser = AdminRestart.SameUser();
            options.Add(new DockSetting
            {
                Key = "AdminEstado", Section = "Avanzado", Status = true,
                Title = admin ? "Estado: administrador (solo esta sesión)" : "Estado: estándar",
                Note = admin
                    ? "Los permisos se pierden al cerrar MacDock; el autoarranque sigue siendo estándar."
                    : "MacDock abrió con los permisos normales de tu cuenta."
            });
            options.Add(new DockSetting
            {
                Key = "AdminReiniciar", Section = "Avanzado", ButtonText = "Reiniciar",
                Title = admin ? "Reiniciar sin privilegios" : "Reiniciar como administrador (solo esta sesión)",
                Available = () => sameUser,
                Apply = _ => { if (AdminRestart.ConfirmRestart(this, !admin)) Close(); },
                Note = !sameUser
                    ? "La cuenta elevada no coincide con tu perfil; reiniciar cambiaría la configuración guardada. Se desactiva."
                    : admin
                        ? "Pide confirmación; no se guarda y MacDock vuelve a estándar al cerrarse."
                        : "Pide confirmación de Windows (UAC); no se guarda y MacDock vuelve a estándar al cerrarse. Un fallo tendría permisos de administrador."
            });
            settingsList = options;
            return options;
        }

        internal void FlushSettings() { cfg.WaitForSave(); }

        const int VolumeKeyBase = 20;
        readonly Queue<int> volumeKeys = new Queue<int>();
        bool volumeBusy, volumeRegistered;
        volatile bool sessionLocked;
        int volumeEpoch;
        VolumeIndicator volumeIndicator;

        void RefreshVolumeIndicator()
        {
            cfg.Save();
            if (volumeIndicator != null)
                volumeIndicator.Configure(cfg.VolumeHudStyle, cfg.VolumeHudPosition, cfg.VolumeHudDurationMs);
        }

        bool SetVolumeHud(bool enabled)
        {
            if (enabled && volumeRegistered) return true;
            if (enabled)
            {
                if (!sessionWatch) sessionWatch = N.WTSRegisterSessionNotification(Handle, 0);
                if (!sessionWatch) return false;
                int i = 0;
                for (; i < 3; i++)
                    if (!RegisterHotKey(Handle, VolumeKeyBase + i, 0x4000, 0xAD + i)) break;
                if (i == 3) { volumeRegistered = true; return true; }
                while (i > 0) UnregisterHotKey(Handle, VolumeKeyBase + --i);
            }
            else if (volumeRegistered)
            {
                ReleaseVolumeKeys(cachedHwnd);
                volumeRegistered = false;
            }
            volumeEpoch++;
            volumeKeys.Clear();
            if (volumeIndicator != null) { volumeIndicator.Dispose(); volumeIndicator = null; }
            return false;
        }

        static void ReleaseVolumeKeys(IntPtr window)
        {
            if (window == IntPtr.Zero) return;
            for (int i = 0; i < 3; i++) UnregisterHotKey(window, VolumeKeyBase + i);
        }

        void ProcessVolumeKey()
        {
            if (volumeBusy || volumeKeys.Count == 0 || !volumeRegistered) return;
            int key = volumeKeys.Dequeue(), epoch = volumeEpoch;
            volumeBusy = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                float level;
                bool muted;
                bool ok = AudioSessions.StepVolume(key, out level, out muted);
                bool transparency = false;
                if (ok)
                    try
                    {
                        transparency = Equals(Registry.GetValue(
                            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                            "EnableTransparency", 1), 1);
                    }
                    catch (System.Security.SecurityException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        volumeBusy = false;
                        if (restored) return;
                        if (epoch == volumeEpoch && volumeRegistered)
                        {
                            if (ok && !fullApp && !sessionLocked)
                            {
                                if (volumeIndicator == null)
                                {
                                    volumeIndicator = new VolumeIndicator();
                                    volumeIndicator.Disposed += (o, e) => volumeIndicator = null;
                                }
                                volumeIndicator.Configure(cfg.VolumeHudStyle, cfg.VolumeHudPosition, cfg.VolumeHudDurationMs);
                                int top = winY + (int)Math.Floor(BarTop);
                                var screen = Screen.FromPoint(new Point(winX + W / 2, top));
                                int edge = DockShown && slide <= 0.01f ? top : screen.WorkingArea.Bottom;
                                volumeIndicator.ShowLevel(level, muted, screen.Bounds, edge, s, transparency);
                            }
                            else if (!ok)
                            {
                                SetVolumeHud(false);
                                cfg.VolumeHud = false;
                                cfg.Save();
                                if (settings != null) settings.RefreshValues();
                            }
                        }
                        ProcessVolumeKey();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        void OpenSettings()
        {
            if (settings != null && !settings.IsDisposed)
            {
                settings.RefreshValues();
                if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
                settings.Activate();
                return;
            }
            string path = Path.Combine(Program.DataDir, "config.ini");
            try
            {
                settings = new Ajustes(SettingsList(), light, path);
                settings.FormClosed += (sender, args) =>
                {
                    settings = null;
                    Program.TrimMemory();
                };
                settings.Show(this);
                settings.Activate();
            }
            catch (Exception ex)
            {
                if (settings != null) { settings.Dispose(); settings = null; }
                ThreadPool.QueueUserWorkItem(_ => Program.Log(ex));
                MessageBox.Show("No se pudieron abrir los ajustes. Archivo de configuración:\n" + path, "MacDock");
            }
        }

        void SetMenuBar(bool on)
        {
            if (on && bar == null)
            {
                bar = new MenuBar(s, light);
                bar.ToggleTheme = ToggleTheme;
                bar.ShowTray = ShowTray;
                bar.OpenSettings = OpenSettings;
                if (cfg.LanzadorEnBarra) bar.SetLauncher(ToggleLauncher);
                bar.Show();
                bar.SetAutoHide(cfg.MenuBarAutoHide);
                bar.SetMinimal(cfg.BarraMinima);
                bar.CompactSystemMenu = cfg.MenuSistemaCompacto;
                if (fullApp) bar.SetFull(true);
                UpdateEdgeTimer();
            }
            else if (!on && bar != null)
            {
                bar.Close(); bar.Dispose(); bar = null;
                UpdateEdgeTimer();
            }
            WireIslandBar();
            if (isla != null) isla.OnDisplayChanged();
        }
        AppNap nap = new AppNap();
        HotCorners corners = new HotCorners();
        HashSet<string> windowExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTime napAt = DateTime.MinValue;

        void UpdateNap()
        {
            try
            {
                bool battery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
                if (!cfg.AppNap || !battery) { if (nap.Count > 0) nap.WakeAll(); return; }
                string fgExe = "";
                IntPtr fg = N.GetForegroundWindow();
                if (fg != IntPtr.Zero) { uint pid; N.GetWindowThreadProcessId(fg, out pid); fgExe = N.ProcessPath(pid); }
                nap.Update(windowExes, fgExe);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // Con bateria: pantalla a 60 Hz (ahorra mucha energia). Enchufado: la maxima (ej. 144 Hz).
        void ApplyRefresh()
        {
            try
            {
                var pw = SystemInformation.PowerStatus.PowerLineStatus;
                if (pw == lastPower && Display.Current(Screen.PrimaryScreen.DeviceName) != 0) return;
                lastPower = pw;
                if (!cfg.AutoRefresh) { if (loweredRefresh) RestoreRefresh(); return; }
                string dev = Screen.PrimaryScreen.DeviceName;
                var rates = Display.Rates(dev);
                if (rates.Count < 2) return;
                int cur = Display.Current(dev);
                int target;
                if (pw == PowerLineStatus.Offline)
                {
                    target = rates.Contains(60) ? 60 : rates.Where(r => r >= 48).DefaultIfEmpty(rates[0]).Min();
                    if (cur != target && Display.Set(dev, target)) loweredRefresh = true;
                }
                else
                {
                    target = rates.Max();
                    if (cur != target) Display.Set(dev, target);
                    loweredRefresh = false;
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void RestoreRefresh()
        {
            try
            {
                string dev = Screen.PrimaryScreen.DeviceName;
                var rates = Display.Rates(dev);
                if (rates.Count > 0) Display.Set(dev, rates.Max());
                loweredRefresh = false;
            }
            catch { }
        }

        public DockForm()
        {
            Text = "MacDockWindow";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(0, 0, 1, 1);
            Directory.CreateDirectory(Program.DataDir);
            DisplayBrightness.Init();
            ControlCenter.FullscreenBlock = () => fullApp;
            appsDir = Path.Combine(Program.DataDir, "Apps");
            orderFile = Path.Combine(Program.DataDir, "order.txt");
            cfg = new Config(Path.Combine(Program.DataDir, "config.ini"));
            ControlCenter.UseCapsules = () => cfg.CentroEstilo == 1;
            ControlCenter.ReadGlass = () => cfg.CentroVidrio;
            ControlCenter.ReadGlassIntensity = () => cfg.CentroVidrioIntensidad;
            ControlCenter.ReadGlassBlur = () => cfg.CentroVidrioDesenfoque;
            ControlCenter.ReadPieces = () => cfg.CentroPiezas;
            ControlCenter.ReadPieceOrder = () => cfg.CentroOrden;
            ControlCenter.ReadPieceSizes = () => cfg.CentroTamanos;
            ControlCenter.SavePieces = (mask, order, sizes) =>
            {
                cfg.CentroPiezas = mask; cfg.CentroOrden = order; cfg.CentroTamanos = sizes; cfg.Save();
            };
            Spotlight.SetHistoryEnabled(cfg.SpotlightHistory);
            Finder.SetDefaultView(cfg.FinderDefaultView);
            Finder.SetDefaultHidden(cfg.FinderHidden);
            ControlCenter.Diag = () => cfg.Diagnostico;
            PowerActions.Diag = () => cfg.Diagnostico;
            PowerActions.Light = () => light;
            appBarMsg = N.RegisterWindowMessage("MacDockAppBarMsg");
            taskbarCreatedMsg = N.RegisterWindowMessage("TaskbarCreated");
            sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            fast.Interval = 16; fast.Tick += FastTick;   // ~60 fps; solo mientras hay cambios visuales
            slow.Interval = 1000; slow.Tick += SlowTick;
            edge.Interval = 120; edge.Tick += EdgeTick;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8; return cp; }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        // ---------- metrics ----------
        static readonly int[] DockSizes = { 40, 48, 60 };
        float Ic { get { return cfg.IconSize * s; } }
        float IconUnit { get { return cfg.IconSize / 48f; } }
        float Gap { get { return 7 * s * IconUnit; } }
        float SepW { get { return 17 * s * IconUnit; } }
        float PadX { get { return 5 * s * IconUnit; } }
        float PadY { get { return 5 * s * IconUnit; } }
        float BarH { get { return Ic + PadY * 2 + 3 * s * IconUnit; } }
        float BottomM { get { return 5 * s; } }
        float MaxMag { get { return cfg.Magnify ? cfg.Magnification : 1f; } }
        float BarTop { get { return H - BottomM - BarH; } }
        // Como maximo tres anillos: el resto se resume con +N y sigue en el cuadro.
        const int PeripheralMax = 3;
        float PeripheralRingSize { get { return Ic * 0.66f; } }
        float PeripheralMore { get { return peripheralVisible.Count > PeripheralMax ? PeripheralRingSize * 0.55f + PeripheralGap : 0; } }
        float PeripheralGap { get { return 4 * s * IconUnit; } }
        float PeripheralTextHeight { get { return cfg.PerifericosPorcentaje ? 11 * s * IconUnit : 0; } }
        // Los anillos visibles se limitan a lo que cabe con holgura en pantalla; el resto
        // sigue en el cuadro de periféricos.
        int PeripheralCount()
        {
            return Math.Min(peripheralVisible.Count, PeripheralMax);
        }
        float PeripheralSlot()
        {
            int count = PeripheralCount();
            if (count < 1) return 0;
            return count * PeripheralRingSize + (count - 1) * PeripheralGap + PeripheralGap * 2 + PeripheralMore;
        }
        float Slot(DockItem it)
        {
            if (it.Kind == Kind.Separator) return SepW;
            if (it.Kind == Kind.Peripheral) return PeripheralSlot();
            return Ic + Gap;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
#if L1_TEST
            if (testTrays != null) return;
#endif
            try { s = N.GetDpiForWindow(Handle) / 96f; } catch { s = DeviceDpi / 96f; }
            if (s <= 0) s = 1f;
            ReadTheme();
            prefHandler = (o, a) =>
            {
                ReadTheme(); Render();
                if (bar != null) bar.SetTheme(light);
                if (settings != null) settings.SetTheme(light);
                if (isla != null && cfg.IslaTema == 2) RefreshIsland();
            };
            dispHandler = (o, a) => BeginInvoke(new Action(RefreshDisplay));
            powerHandler = (o, a) => BeginInvoke(new Action(() => { lastPower = (PowerLineStatus)(-1); refreshCheckAt = DateTime.Now.AddSeconds(2); }));
            SystemEvents.UserPreferenceChanged += prefHandler;
            SystemEvents.DisplaySettingsChanged += dispHandler;
            BuildItems();
            SetupTaskbar();
            if (cfg.ReserveSpace) RegisterAppBar();
            RefreshRunning();
            Relayout();
            SetupWatcher();
            SystemEvents.PowerModeChanged += powerHandler;
            ApplyRefresh();
            if (cfg.MenuBar) SetMenuBar(true);
            if (cfg.Isla) SetIsland(true);
            if (cfg.BatteryHub) SetBatteryHub(true);
            InitMacFeatures();
            WindowAnimationManager.Init(this, GetDockIconCenter, GetDockFallbackTarget);
            animateClientArea = Ui.ClientAreaAnimation;
            SyncAnimConfig();
            winWatchHandler = OnWinWatch;
            WinWatch.Add(winWatchHandler);
            InstallLocHook();
            CheckFullscreen();
            slow.Start();
            UpdateEdgeTimer();
            idleSince = DateTime.Now;
        }

        void ReadTheme()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    light = k != null && Convert.ToInt32(k.GetValue("SystemUsesLightTheme", 0)) == 1;
            }
            catch { light = false; }
        }

        // ---------- items ----------
        int IconPx { get { int need = (int)Math.Ceiling(Ic * Math.Max(1f, MaxMag)); return need <= 128 ? 128 : 256; } }

        Bitmap IconFor(string parsingName)
        {
            Bitmap b;
            if (iconCache.TryGetValue(parsingName, out b)) return b;
            b = Shell.GetIcon(parsingName, IconPx);
            if (b != null) iconCache[parsingName] = b;
            return b;
        }

        void DropCached(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            Bitmap b;
            if (iconCache.TryGetValue(key, out b)) { iconCache.Remove(key); if (b != null) b.Dispose(); }
        }

        // Los iconos de apps cerradas y no fijadas no deben quedarse en memoria.
        void PruneIconCache()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pinned) if (!string.IsNullOrEmpty(p.Lnk)) used.Add(p.Lnk);
            foreach (var t in transient) if (!string.IsNullOrEmpty(t.Target)) used.Add(t.Target);
            var dead = new List<string>();
            foreach (var k in iconCache.Keys) if (!used.Contains(k)) dead.Add(k);
            foreach (var k in dead) DropCached(k);
        }

        void DisposeCanvas()
        {
            surface.Dispose();
        }

        void TrimMemory()
        {
            try
            {
                // El canvas se conserva mientras el dock este visible: recrearlo cuesta GDI.
                if (!Visible || hiddenFull) DisposeCanvas();
            }
            catch { }
            Program.TrimMemory();   // politica unica: cooldown y trabajo fuera de la interfaz
        }

        int DockSizeIndex()
        {
            int best = 1, diff = int.MaxValue;
            for (int i = 0; i < DockSizes.Length; i++)
            {
                int d = Math.Abs(cfg.IconSize - DockSizes[i]);
                if (d < diff) { diff = d; best = i; }
            }
            return best;
        }

        void RefreshIcons()
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in all)
            {
                if (it.Kind != Kind.App) continue;
                string key = it.Lnk ?? it.Target;
                if (!string.IsNullOrEmpty(key)) keys.Add(key);
            }
            var downloads = downloadsItem;
            var stack = stackItem;
            var trash = trashItem;
            string downloadPath = downloads == null ? null : downloads.Target;
            string stackPath = stack == null ? null : stack.Target;
            int size = IconPx, revision = ++iconRefreshRevision;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
                Bitmap downloadIcon = null, stackIcon = null, trashIcon = null;
                try
                {
                    foreach (string key in keys)
                    {
                        if (Thread.VolatileRead(ref iconRefreshRevision) != revision || IsDisposed) return;
                        Bitmap icon = Shell.GetIcon(key, size);
                        if (icon != null) icons.Add(key, icon);
                    }
                    if (downloadPath != null) downloadIcon = Shell.GetIcon(downloadPath, size);
                    if (stackPath != null) stackIcon = Shell.GetIcon(stackPath, size);
                    if (trash != null) trashIcon = Shell.GetIcon("::{645FF040-5081-101B-9F08-00AA002F954E}", size);
                    Invoke(new Action(() =>
                    {
                        if (restored || revision != iconRefreshRevision) return;
                        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var it in all)
                        {
                            if (it.Kind != Kind.App) continue;
                            string key = it.Lnk ?? it.Target;
                            Bitmap icon;
                            if (string.IsNullOrEmpty(key) || !icons.TryGetValue(key, out icon)) continue;
                            it.Icon = icon;
                            used.Add(key);
                        }
                        foreach (string key in used)
                        {
                            DropCached(key);
                            iconCache[key] = icons[key];
                            icons.Remove(key);
                        }
                        if (downloads != null && downloadsItem == downloads) ReplaceIcon(downloads, ref downloadIcon);
                        if (stack != null && stackItem == stack) ReplaceIcon(stack, ref stackIcon);
                        if (trash != null && trashItem == trash) ReplaceIcon(trash, ref trashIcon);
                        idleSince = DateTime.Now;
                        Render();
                        TrimMemory();
                    }));
                }
                catch (InvalidOperationException) { }
                catch (Exception ex) { Program.Log(ex); }
                finally
                {
                    foreach (Bitmap icon in icons.Values) icon.Dispose();
                    if (downloadIcon != null) downloadIcon.Dispose();
                    if (stackIcon != null) stackIcon.Dispose();
                    if (trashIcon != null) trashIcon.Dispose();
                }
            });
        }

        int iconRefreshRevision;

        static void ReplaceIcon(DockItem item, ref Bitmap icon)
        {
            if (icon == null) return;
            if (item.Icon != null) item.Icon.Dispose();
            item.Icon = icon;
            icon = null;
        }

        void SetDockSize(int px)
        {
            if (cfg.IconSize == px) return;
            cfg.IconSize = px; cfg.Save();
            RefreshIcons();
            Relayout();
            if (appBarOn) SetAppBarPos();
        }

        void BuildItems()
        {
            Directory.CreateDirectory(appsDir);
            bool first = !File.Exists(orderFile);
            if (first) ImportTaskbarPins();

            var order = File.Exists(orderFile) ? File.ReadAllLines(orderFile).ToList() : new List<string>();
            var files = Directory.GetFiles(appsDir, "*.lnk").ToList();
            files = files.OrderBy(f => { int i = order.IndexOf(Path.GetFileName(f)); return i < 0 ? 10000 : i; })
                         .ThenBy(f => Path.GetFileName(f)).ToList();

            foreach (var p in pinned) if (p.Lnk != null) DropCached(p.Lnk);
            pinned.Clear();
            foreach (var f in files)
            {
                var it = new DockItem { Kind = Kind.App, Lnk = f, Pinned = true, Name = Path.GetFileNameWithoutExtension(f) };
                Shell.ReadLnk(f, out it.Target, out it.Args);
                string n = it.Name.ToLowerInvariant();
                string argsLower = (it.Args ?? "").ToLowerInvariant();
                it.Aumid = N.PathAumid(f);
                int af = argsLower.IndexOf("shell:appsfolder\\");
                if (string.IsNullOrEmpty(it.Aumid) && af >= 0)
                    it.Aumid = it.Args.Substring(af + "shell:appsfolder\\".Length).Trim();
                bool bundled = af >= 0;   // .lnk de app de la Store: explorer.exe shell:AppsFolder\<AUMID>
                it.IsExplorer = !bundled && (it.Target.ToLowerInvariant().EndsWith("\\explorer.exe") ||
                                (it.Target == "" && (n.Contains("explorer") || n.Contains("explorador"))) ||
                                string.Equals(it.Aumid, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase));
                // Squirrel (Discord, Slack...): el .lnk apunta a Update.exe --processStart App.exe
                // Tambien existe --processStartAndWait; el valor puede ir con espacio o "=" y con comillas.
                var launch = Regex.Match(it.Args ?? "", "--process(?:startandwait|start)(?:\\s*=\\s*|\\s+)(?:\"([^\"]+)\"|(\\S+))",
                                         RegexOptions.IgnoreCase);
                if (launch.Success)
                    it.LauncherExe = Path.GetFileName(launch.Groups[1].Success ? launch.Groups[1].Value : launch.Groups[2].Value);
                if (it.IsExplorer) it.Name = "Explorador de archivos";
                it.Icon = IconFor(f);
                pinned.Add(it);
            }
            if (first) SaveOrder();

            if (startItem == null)
            {
                startItem = new DockItem { Kind = Kind.Start, Name = "Inicio" };
                sysItem = new DockItem { Kind = Kind.SystemMenu, Name = "Menú del sistema" };
                clockItem = new DockItem { Kind = Kind.Clock, Name = "Centro de control" };
                string dl = N.Downloads();
                downloadsItem = new DockItem { Kind = Kind.Downloads, Name = "Descargas", Target = dl, Icon = Shell.GetIcon(dl, IconPx) };
                trashFull = N.RecycleBinFull();
                trashItem = new DockItem { Kind = Kind.Trash, Name = "Papelera", Icon = TrashIcon() };
                sepItem = new DockItem { Kind = Kind.Separator };
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                stackItem = new DockItem { Kind = Kind.Stack, Name = "Escritorio", Target = desk, Icon = Shell.GetIcon(desk, IconPx) };
            }
            Compose();
            TrimMemory();
        }

        Bitmap TrashIcon() { return Shell.GetIcon("::{645FF040-5081-101B-9F08-00AA002F954E}", IconPx); }

        void ImportTaskbarPins()
        {
            string src = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            if (Directory.Exists(src))
            {
                var lnks = Directory.GetFiles(src, "*.lnk")
                    .OrderBy(f => { var n = Path.GetFileName(f).ToLowerInvariant(); return (n.Contains("explorer") || n.Contains("explorador")) ? 0 : 1; })
                    .ThenBy(f => f).ToList();
                foreach (var f in lnks)
                {
                    string t, a; Shell.ReadLnk(f, out t, out a);
                    string key = (t + "|" + a).ToLowerInvariant();
                    if (t != "" && !seen.Add(key)) continue;
                    try { File.Copy(f, Path.Combine(appsDir, Path.GetFileName(f)), true); names.Add(Path.GetFileName(f)); }
#if DEBUG
                    catch (Exception ex) { Program.DebugFailure(ex); }
#else
                    catch (Exception ex) { Program.Log(ex); }
#endif
                }
            }
            try { File.WriteAllLines(orderFile, names); }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch (Exception ex) { Program.Log(ex); }
#endif
        }

        void SaveOrder()
        {
            try { File.WriteAllLines(orderFile, pinned.Select(p => Path.GetFileName(p.Lnk)).ToArray()); }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch (Exception ex) { Program.Log(ex); }
#endif
        }

        // Diagnostico de elementos repetidos en el dock (iconos pequenos sobre el reloj). Se activa con Diagnostico=1.
        string lastDupSig = "";
        string lastDupRaw = "";

        static bool SameApp(DockItem a, DockItem b)
        {
            if (a == b || a.Kind != Kind.App || b.Kind != Kind.App) return false;
            if (!string.IsNullOrEmpty(a.Aumid) && string.Equals(a.Aumid, b.Aumid, StringComparison.OrdinalIgnoreCase)) return true;
            if (a.Target != "" && b.Target != "" && !a.IsExplorer && !b.IsExplorer && NormPath(a.Target) == NormPath(b.Target)) return true;
            // El nombre solo cuenta si ninguna tiene AUMID y ademas coincide el .exe: dos apps distintas
            // (Java, Launcher, Setup...) pueden compartir descripcion y no deben fusionarse.
            if (!string.IsNullOrEmpty(a.Aumid) || !string.IsNullOrEmpty(b.Aumid)) return false;
            string ea = ExeNameOf(a), eb = ExeNameOf(b);
            if (ea == "" || eb == "") return false;
            return string.Equals(ea, eb, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }

        static string ExeNameOf(DockItem d)
        {
            if (!string.IsNullOrEmpty(d.LauncherExe)) return d.LauncherExe;
            return string.IsNullOrEmpty(d.Target) ? "" : Path.GetFileName(d.Target);
        }

        // Una sola linea por cambio (no por tick): nombre, ruta, AUMID, X y ancho de cada elemento repetido.
        void LogDuplicates(string where)
        {
            if (!cfg.Diagnostico) return;
            try
            {
                // Firma barata (cantidad + nombres) antes del escaneo O(n^2): en reposo no cambia nada
                // y asi no se recorre la lista cada refresco.
                var raw = new StringBuilder();
                raw.Append(all.Count);
                for (int i = 0; i < all.Count; i++) raw.Append('|').Append(all[i].Name);
                string rawSig = raw.ToString();
                if (rawSig == lastDupRaw) return;
                lastDupRaw = rawSig;

                var dups = new List<DockItem>();
                for (int i = 0; i < all.Count; i++)
                    for (int j = i + 1; j < all.Count; j++)
                        if (SameApp(all[i], all[j])) { if (!dups.Contains(all[i])) dups.Add(all[i]); if (!dups.Contains(all[j])) dups.Add(all[j]); }
                string line = "";
                foreach (var d in dups)
                    line += (line == "" ? "" : " | ") + (d.Pinned ? "fijo" : "transitorio") + " nombre=" + d.Name + " ruta=" + (d.Lnk ?? d.Target) +
                            " aumid=" + d.Aumid + " X=" + (int)d.X + " W=" + (int)d.W + " ventanas=" + d.Windows.Count;
                if (line == lastDupSig) return;
                lastDupSig = line;
                if (line != "") Program.Log("Dock: elementos repetidos (" + where + "): " + line);
            }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch { }
#endif
        }

        // Un elemento transitorio que coincide con uno fijo (p. ej. se fijo una app que ya estaba abierta) no debe
        // dibujarse aparte: sus ventanas pasan al fijo.
        void MergeTransientIntoPinned()
        {
            for (int ti = transient.Count - 1; ti >= 0; ti--)
            {
                var t = transient[ti];
                for (int pi = 0; pi < pinned.Count; pi++)
                {
                    var p = pinned[pi];
                    if (!SameApp(t, p)) continue;
                    foreach (var w in t.Windows) if (!p.Windows.Contains(w)) p.Windows.Add(w);
                    transient.RemoveAt(ti);
                    break;
                }
            }
        }

        void Compose()
        {
            RefreshPeripheralVisible();
            MergeTransientIntoPinned();
            all = new List<DockItem>();
            if (cfg.BarraMinima) all.Add(sysItem);
            if (cfg.InicioEnDock) all.Add(startItem);
            if (cfg.LanzadorEnDock)
                all.Add(launcherItem ?? (launcherItem = new DockItem { Kind = Kind.Launcher, Name = "Lanzador" }));
            all.AddRange(pinned);
            all.AddRange(transient);
            all.Add(sepItem);
            all.Add(clockItem);
            all.Add(stackItem);
            all.Add(downloadsItem);
            all.Add(trashItem);
            if (PeripheralDockVisible())
            {
                var item = peripheralItem ?? (peripheralItem = new DockItem { Kind = Kind.Peripheral, Name = "Perif\u00e9ricos" });
                if (cfg.PerifericosLado == 0) all.Insert(0, item);
                else all.Add(item);
            }
            else peripheralItem = null;
        }

        bool PeripheralDockVisible()
        {
            return cfg.BatteryHub && cfg.PerifericosDock && peripheralVisible.Count > 0;
        }

        void SetupWatcher()
        {
            try
            {
                watcher = new FileSystemWatcher(appsDir, "*.lnk");
                watcher.IncludeSubdirectories = false;
                FileSystemEventHandler h = (o, e) => BeginInvoke(new Action(ScheduleReload));
                watcher.Created += h; watcher.Deleted += h; watcher.Changed += h;
                watcher.Renamed += (o, e) => BeginInvoke(new Action(ScheduleReload));
                watcher.EnableRaisingEvents = true;
            }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch { }
#endif
        }

        System.Windows.Forms.Timer reloadTimer;
        void ScheduleReload()
        {
            if (reloadTimer == null)
            {
                reloadTimer = new System.Windows.Forms.Timer { Interval = 600 };
                reloadTimer.Tick += (o, e) => { reloadTimer.Stop(); BuildItems(); RefreshRunning(); Relayout(); LogDuplicates("Recarga"); idleSince = DateTime.Now; };
            }
            reloadTimer.Stop(); reloadTimer.Start();
        }

        // ---------- running windows ----------
        // Por ventana se guardan pid, ruta, clase y AUMID; la ruta tambien se guarda por pid.
        // La entrada se invalida si la ventana se destruye (se poda al no volver a enumerarse)
        // o si el pid de la ventana cambia. La agrupacion resultante es la misma de antes.
        struct WinInfo { public uint Pid; public string Path; public string Cls; public string Aumid; }
        readonly Dictionary<IntPtr, WinInfo> winInfoCache = new Dictionary<IntPtr, WinInfo>();
        readonly Dictionary<uint, string> pidPathCache = new Dictionary<uint, string>();

        // Reintentos de AUMID: algunas ventanas (sobre todo ApplicationFrameWindow) aun no lo exponen cuando
        // se ven por primera vez. Espera progresiva (0,5 s, 1 s, 2 s... hasta 32 s) con tope total de 60 s;
        // se cancela si la ventana desaparece, cambia de pid (el cache se reinicia antes) o el AUMID aparece.
        struct AumidRetry { public int Count; public DateTime FirstSeen; public DateTime Last; }
        readonly Dictionary<IntPtr, AumidRetry> aumidRetries = new Dictionary<IntPtr, AumidRetry>();
        bool aumidRetryPending;
        static readonly int[] AumidDelays = { 500, 1000, 2000, 4000, 8000, 16000, 32000 };

        // true si toca releer el AUMID ahora; pending informa de que queda algun reintento para el SlowTick.
        bool ShouldRetryAumid(IntPtr h, WinInfo wi, out bool pending)
        {
            pending = false;
            if (wi.Aumid != "" || wi.Path == "") return false;
            DateTime now = DateTime.Now;
            if (!N.IsWindow(h)) { aumidRetries.Remove(h); return false; }   // la ventana se cerro
            AumidRetry st;
            if (!aumidRetries.TryGetValue(h, out st))
            {
                st = new AumidRetry { Count = 0, FirstSeen = now, Last = now };
                aumidRetries[h] = st;
            }
            if (st.Count >= AumidDelays.Length || (now - st.FirstSeen).TotalSeconds > 60) return false;
            if ((now - st.Last).TotalMilliseconds < AumidDelays[st.Count]) { pending = true; return false; }
            return true;
        }

        void RefreshRunning()
        {
            aumidRetryPending = false;
            var wins = new List<KeyValuePair<IntPtr, WinInfo>>();
            var seen = new HashSet<IntPtr>();
            IntPtr me = Handle;
            N.EnumWindows((h, l) =>
            {
                if (h == me || !N.IsWindowVisible(h)) return true;
                uint wpid; N.GetWindowThreadProcessId(h, out wpid); if (wpid == myPid) return true;
                if (N.GetWindow(h, 4) != IntPtr.Zero) return true;
                int ex = N.GetWindowLong(h, -20);
                if ((ex & 0x80) != 0) return true;
                if (N.GetWindowTextLength(h) == 0) return true;
                int cloaked; N.DwmGetWindowAttribute(h, 14, out cloaked, 4);
                if (cloaked != 0) return true;
                uint pid; N.GetWindowThreadProcessId(h, out pid);
                WinInfo wi;
                if (!winInfoCache.TryGetValue(h, out wi) || wi.Pid != pid)
                {
                    string path;
                    if (!pidPathCache.TryGetValue(pid, out path)) { path = N.ProcessPath(pid); pidPathCache[pid] = path; }
                    wi = new WinInfo { Pid = pid, Path = path, Cls = N.ClassOf(h), Aumid = path != "" ? (N.WindowAumid(h) ?? "") : "" };
                    winInfoCache[h] = wi;
                    aumidRetries.Remove(h);   // ventana nueva o pid distinto: el conteo empieza de cero
                    if (wi.Aumid == "" && wi.Path != "")
                    {
                        // Primera lectura vacia: deja el reintento programado para que SlowTick lo active.
                        aumidRetries[h] = new AumidRetry { Count = 0, FirstSeen = DateTime.Now, Last = DateTime.Now };
                        aumidRetryPending = true;
                    }
                }
                else
                {
                    bool pending;
                    if (ShouldRetryAumid(h, wi, out pending))
                    {
                        var st = aumidRetries[h];
                        st.Count++; st.Last = DateTime.Now;
                        aumidRetries[h] = st;
                        string again = N.WindowAumid(h) ?? "";
                        if (again != "")
                        {
                            wi.Aumid = again;
                            winInfoCache[h] = wi;
                            aumidRetries.Remove(h);
                        }
                        else if (st.Count < 3) pending = true;
                    }
                    if (pending && aumidRetries.ContainsKey(h)) aumidRetryPending = true;
                }
                seen.Add(h);
                if (wi.Path.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase) && wi.Cls != "CabinetWClass") return true;
                wins.Add(new KeyValuePair<IntPtr, WinInfo>(h, wi));
                return true;
            }, IntPtr.Zero);

            if (winInfoCache.Count > seen.Count)
            {
                var dead = new List<IntPtr>();
                foreach (var k in winInfoCache.Keys) if (!seen.Contains(k)) dead.Add(k);
                foreach (var k in dead) winInfoCache.Remove(k);
                foreach (var k in dead) aumidRetries.Remove(k);
                if (dead.Count > 0)
                {
                    var live = new HashSet<uint>();
                    foreach (var v in winInfoCache.Values) live.Add(v.Pid);
                    var drop = new List<uint>();
                    foreach (var k in pidPathCache.Keys) if (!live.Contains(k)) drop.Add(k);
                    foreach (var k in drop) pidPathCache.Remove(k);
                }
            }

            windowExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in wins) if (w.Value.Path != "") windowExes.Add(w.Value.Path);
            var before = new int[all.Count];
            for (int i = 0; i < all.Count; i++) before[i] = all[i].Windows.Count;
            int beforeCount = all.Count;
            foreach (var p in pinned) p.Windows.Clear();
            foreach (var t in transient) t.Windows.Clear();
            DockItem explorerItem = null;
            foreach (var p in pinned) if (p.IsExplorer) { explorerItem = p; break; }
            if (explorerItem != null && Finder.Current != null && !Finder.Current.IsDisposed && Finder.Current.Visible) explorerItem.Windows.Add(Finder.Current.Handle);

            foreach (var kv in wins)
            {
                IntPtr h = kv.Key;
                string path = kv.Value.Path;
                if (path == "") continue;
                bool explorerWin = path.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase);
                if (explorerWin)
                {
                    if (explorerItem != null) explorerItem.Windows.Add(h);
                    continue;
                }
                string aumid = kv.Value.Aumid ?? "";
                string winCls = kv.Value.Cls;

                // 1) AppUserModelID: agrupa todas las ventanas de la misma app (Store/UWP, Squirrel...).
                DockItem it = ByAumid(pinned, aumid);
                if (it == null) it = ByAumid(transient, aumid);
                // 2) Ruta normalizada (misma app aunque cambie la carpeta de version).
                if (it == null)
                {
                    string np = NormPath(path);
                    foreach (var p in pinned)
                        if (!p.IsExplorer && p.Target != "" && NormPath(p.Target) == np) { it = p; break; }
                    if (it == null)
                        foreach (var t in transient)
                            if (t.Target != "" && NormPath(t.Target) == np) { it = t; break; }
                }
                // 3) Nombre del .exe y --processStart de Squirrel (Update.exe -> Discord.exe).
                if (it == null)
                {
                    string exe = Path.GetFileName(path);
                    it = ByExe(pinned, exe);
                }
                if (it == null)
                {
                    // Sin AUMID no se pueden agrupar las ventanas de ApplicationFrameHost.
                    bool frame = string.Equals(winCls, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) ||
                                 path.EndsWith("\\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
                    if (aumid == "" && frame) continue;
                    // Solo las apps empaquetadas (AUMID con "!") o alojadas en ApplicationFrameHost se abren
                    // con shell:AppsFolder. Las demas usan su .exe y guardan el AUMID solo para agrupar.
                    bool packed = aumid != "" && (aumid.IndexOf('!') >= 0 || frame);
                    string target = packed ? "shell:AppsFolder\\" + aumid : path, name;
                    if (packed) name = NameFromAumid(aumid);
                    else
                    {
                        name = Path.GetFileNameWithoutExtension(path);
                        try { var vi = FileVersionInfo.GetVersionInfo(path); if (!string.IsNullOrEmpty(vi.FileDescription)) name = vi.FileDescription; } catch { }
                    }
                    it = new DockItem { Kind = Kind.App, Target = target, Name = name, Aumid = aumid, Icon = IconFor(target) };
                    transient.Add(it);
                }
                it.Windows.Add(h);
            }
            transient.RemoveAll(t => t.Windows.Count == 0);
            PruneIconCache();
            Compose();

            bool changed = all.Count != beforeCount;
            if (!changed) for (int i = 0; i < all.Count; i++) if ((all[i].Windows.Count > 0) != (before[i] > 0)) { changed = true; break; }
            if (changed) { if (all.Count != beforeCount) Relayout(); else Render(); }
            LogDuplicates("RefreshRunning");
        }

        static string NormPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try { p = Path.GetFullPath(p); } catch { }
            return p.TrimEnd('\\').ToLowerInvariant();
        }

        static DockItem ByAumid(List<DockItem> list, string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return null;
            foreach (var it in list)
                if (!string.IsNullOrEmpty(it.Aumid) && string.Equals(it.Aumid, aumid, StringComparison.OrdinalIgnoreCase)) return it;
            return null;
        }

        // Por nombre de .exe solo si no hay ambiguedad: dos apps distintas pueden llamarse igual.
        static DockItem ByExe(List<DockItem> pinned, string exe)
        {
            if (string.IsNullOrEmpty(exe)) return null;
            DockItem hit = null; int n = 0;
            foreach (var p in pinned)
            {
                if (p.IsExplorer) continue;
                bool m = string.Equals(Path.GetFileName(p.Target), exe, StringComparison.OrdinalIgnoreCase) ||
                         (!string.IsNullOrEmpty(p.LauncherExe) && string.Equals(p.LauncherExe, exe, StringComparison.OrdinalIgnoreCase));
                if (m) { hit = p; n++; }
            }
            return n == 1 ? hit : null;
        }

        static string NameFromAumid(string aumid)
        {
            string s = aumid ?? "";
            int i = s.IndexOf('!'); if (i > 0) s = s.Substring(0, i);
            i = s.IndexOf('_'); if (i > 0) s = s.Substring(0, i);
            i = s.LastIndexOf('.'); if (i >= 0 && i + 1 < s.Length) s = s.Substring(i + 1);
            return s;
        }

        // ---------- timers ----------
        void SlowTick(object sender, EventArgs e)
        {
            try
            {
#if PERF_TEST
                long mark = Stopwatch.GetTimestamp();
#endif
                if (isla != null) { isla.ExpireBattery(); isla.ExpireRest(); isla.TickClock(); }
#if PERF_TEST
                mark = SlowStep(0, mark);
#endif
                TickWeather();
#if PERF_TEST
                mark = SlowStep(1, mark);
#endif
                if (cfg.LanzadorTeclaWin) RefreshWinTapAvailability();
#if PERF_TEST
                mark = SlowStep(2, mark);
#endif
                UpdateTrayPolicy();
#if PERF_TEST
                mark = SlowStep(3, mark);
#endif
                if (aumidRetryPending) { aumidRetryPending = false; RefreshRunning(); }
#if PERF_TEST
                mark = SlowStep(15, mark);
#endif
                if (DateTime.Now >= refreshCheckAt) { refreshCheckAt = DateTime.Now.AddSeconds(5); ApplyRefresh(); }
#if PERF_TEST
                mark = SlowStep(5, mark);
#endif
                if (DateTime.Now >= napAt) { napAt = DateTime.Now.AddSeconds(3); UpdateNap(); }
#if PERF_TEST
                mark = SlowStep(6, mark);
#endif
                if (DateTime.Now >= lookAt) { lookAt = DateTime.Now.AddSeconds(30); UpdateLook(); }
#if PERF_TEST
                mark = SlowStep(7, mark);
#endif
                if (DateTime.Now >= fixAt) { fixAt = DateTime.Now.AddSeconds(2); FixUnderMenuBar(); }
#if PERF_TEST
                mark = SlowStep(8, mark);
#endif
                if (!hiddenFull && !fast.Enabled && mag > 0f && Cursor.Position != lastCursor) StartAnim();
#if PERF_TEST
                mark = SlowStep(9, mark);
#endif
                if (DateTime.Now >= trashCheckAt) { trashCheckAt = DateTime.Now.AddSeconds(30); bool tf = N.RecycleBinFull(); if (tf != trashFull) { trashFull = tf; trashItem.Icon = TrashIcon() ?? trashItem.Icon; Render(); } }
#if PERF_TEST
                mark = SlowStep(10, mark);
#endif
                var power = SystemInformation.PowerStatus;
                float fraction = power.BatteryLifePercent;
                if (isla != null)
                {
                    var status = power.BatteryChargeStatus;
                    UpdateIslandPower(power, fraction, status);
                    isla.SetClockPower(fraction, status);
                }
#if PERF_TEST
                mark = SlowStep(11, mark);
#endif
                if (isla != null) isla.TickPanel(power, fraction);
#if PERF_TEST
                mark = SlowStep(12, mark);
#endif
                string clk = Program.TimeText(DateTime.Now, true) + fraction;
                if (clk != lastClock) { lastClock = clk; if (!fast.Enabled) Render(); }
#if PERF_TEST
                mark = SlowStep(13, mark);
#endif
                if (DateTime.Now >= peripheralAgeAt)
                {
                    peripheralAgeAt = DateTime.Now.AddSeconds(30);
                    if (peripheralState.NeedsRepaint(DateTime.Now))
                    {
                        if (!fast.Enabled) Render();
                        if (peripheralPopup != null && !peripheralPopup.IsDisposed) peripheralPopup.Invalidate();
                    }
                }
#if PERF_TEST
                SlowStep(14, mark);
#endif
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void StartAnim()
        {
            if (!fast.Enabled)
            {
                animStamp = Stopwatch.GetTimestamp();
                fast.Start();
            }
            idleSince = DateTime.MaxValue;
        }

        static double BounceSeconds(DockItem it)
        {
            return it.Kind == Kind.Downloads ? 0.9 : 1.6;
        }

        bool AnyBouncing()
        {
            if (!animateClientArea) return false;
            DateTime now = DateTime.Now;
            foreach (var it in all) if (it.LaunchAt != DateTime.MinValue)
                {
                    if (it.Running || (now - it.LaunchAt).TotalSeconds > BounceSeconds(it)) it.LaunchAt = DateTime.MinValue;
                    else return true;
                }
            return false;
        }

        void FastTick(object sender, EventArgs e)
        {
            if (hiddenFull) { fast.Stop(); return; }

            // Interpolacion dependiente del tiempo real transcurrido (no de un numero fijo de
            // fotogramas): el movimiento es igual de suave a 60 Hz que si Windows entrega menos
            // ticks. Se limita dt para que una pausa del hilo no produzca un salto.
            long stamp = Stopwatch.GetTimestamp();
            double dt = (stamp - animStamp) / (double)Stopwatch.Frequency;
            animStamp = stamp;
            if (dt <= 0.0 || dt > 0.10) dt = 0.016;

            bool sliding = slide != slideTarget;
            if (sliding)
            {
                if (!animateClientArea) slide = slideTarget;
                else slide += (slideTarget - slide) * (float)(1.0 - Math.Exp(-dt / 0.050));
                if (Math.Abs(slideTarget - slide) < 0.015f) slide = slideTarget;
                if (slide >= 1f && slideTarget >= 1f)
                {
                    hiddenFull = true; mag = 0f; hoverIdx = -1; fast.Stop();
                    N.ShowWindow(Handle, 0); idleSince = DateTime.Now;
                    TrimMemory();   // una sola operacion al terminar la interaccion, no por fotograma
                    return;
                }
            }
            Point c = Cursor.Position;
            if (preview != null && preview.IsUnderPointer(c))
            {
                previewCrossingUntil = 0;
                fast.Stop();
                return;
            }
            if (preview != null && InPreviewApproach(c))
            {
                if (N.WindowFromPoint(new N.POINT { x = c.X, y = c.Y }) == Handle)
                {
                    previewCrossingUntil = 0;
                    fast.Stop();
                    return;
                }
                if (previewCrossingUntil == 0)
                    previewCrossingUntil = stamp + Stopwatch.Frequency / 5;
                if (stamp < previewCrossingUntil) return;
                previewDismissedAt = c;
                ClosePreview();
            }
            float mx = c.X - winX, my = c.Y - (winY + SlidePx);
            float left = all[0].X - PadX, right = all[all.Count - 1].X + all[all.Count - 1].W + PadX;
            float topZone = BarTop - (mag > 0.05f ? Ic * (MaxMag - 1f) : 0f);
            bool inside = mx >= left - 2 && mx <= right + 2 && my >= topZone && my <= H + 2;
            if (dragging) inside = true;
            float prevMx = lastMx;
            float target = inside ? 1f : 0f;
            if (!animateClientArea) mag = target;
            else mag += (target - mag) * (float)(1.0 - Math.Exp(-dt / 0.060));
            if (Math.Abs(target - mag) < 0.01f) mag = target;
            if (inside)
            {
                if (!animateClientArea || !wasInside || magX < 0f) magX = mx;
                else magX += (mx - magX) * (float)(1.0 - Math.Exp(-dt / 0.022));
                lastMx = magX;
            }
            wasInside = inside;
            hoverIdx = inside ? HitIndex(mx) : -1;
            bool bouncing = AnyBouncing();
            bool same = c == lastCursor && mag == lastMag && Math.Abs(magX - prevMx) < 0.01f && !bouncing && !dragging && !sliding;
            lastCursor = c; lastMag = mag;
            if (same)
            {
                // El ultimo fotograma rapido se repinta una vez con la calidad completa.
                if (fastFrame) Render();
                // Ni con el mouse encima hace falta seguir a 60 fps si nada se mueve: se apaga
                // tras unos fotogramas y OnMouseMove/OnMouseLeave lo vuelven a arrancar.
                if (++stillFrames > 10) { fast.Stop(); stillFrames = 0; idleSince = DateTime.Now; }
                return;
            }
            stillFrames = 0;
            DoLayout(lastMx, mag);
            if (cfg.VistaPrevia) TrackPreview(c);
            Render();
            if (!inside && mag == 0f && !bouncing && !dragging && slide == slideTarget)
            {
                fast.Stop(); hoverIdx = -1; Render(); if (fastFrame) Render(); idleSince = DateTime.Now;
            }
        }

        // ---------- layout ----------
        void Relayout()
        {
            Screen scr = Screen.PrimaryScreen;
            float restTotal = 0; foreach (var i in all) restTotal += Slot(i);
            W = (int)Math.Min(scr.Bounds.Width, restTotal + PadX * 2 + Ic * (MaxMag - 1f) * 3f + 240 * s);
            H = (int)(BottomM + BarH + Ic * Math.Max(MaxMag - 1f, 0.6f) + 50 * s);
            winX = scr.Bounds.X + (scr.Bounds.Width - W) / 2;
            winY = scr.Bounds.Bottom - H;
            DoLayout(lastMx, mag);
            Render();
        }

        void DoLayout(float mx, float m)
        {
            float restTotal = 0; foreach (var it in all) restTotal += Slot(it);
            float restStart = (W - restTotal) / 2f;
            float cx = restStart;
            foreach (var it in all) { float sl = Slot(it); it.Cx = cx + sl / 2f; cx += sl; }
            float total = 0;
            float spread = Ic * 2.7f;
            foreach (var it in all)
            {
                it.Scale = 1f;
                if (m > 0 && it.Kind != Kind.Separator && it.Kind != Kind.Peripheral && MaxMag > 1f)
                {
                    float d = Math.Abs(mx - it.Cx) / spread;
                    if (d < 1f) it.Scale = 1f + (MaxMag - 1f) * m * (float)((Math.Cos(Math.PI * d) + 1) / 2);
                }
                it.W = Slot(it) + (it.Kind == Kind.Separator || it.Kind == Kind.Peripheral ? 0 : Ic * (it.Scale - 1f));
                total += it.W;
            }
            float t = restTotal > 0 ? Math.Max(0f, Math.Min(1f, (mx - restStart) / restTotal)) : 0.5f;
            float start = restStart - (total - restTotal) * t;
            float x = start;
            foreach (var it in all) { it.X = x; x += it.W; }
        }

        int HitIndex(float mx)
        {
            for (int i = 0; i < all.Count; i++)
                if (mx >= all[i].X && mx < all[i].X + all[i].W) return all[i].Kind == Kind.Separator ? -1 : i;
            return -1;
        }

        // ---------- rendering ----------
        float Bounce(DockItem it)
        {
            if (!animateClientArea || it.LaunchAt == DateTime.MinValue) return 0;
            double t = (DateTime.Now - it.LaunchAt).TotalSeconds;
            double dur = BounceSeconds(it);
            if (t <= 0 || t > dur) return 0;
            // Rebote amortiguado: tres saltos decrecientes en vez de una onda de amplitud fija.
            double amp = Ic * (it.Kind == Kind.Downloads ? 0.22 : 0.34);
            double decay = Math.Exp(-3.6 * (t / dur));
            double phase = t * Math.PI / (dur * 0.28);
            return (float)(amp * Math.Abs(Math.Sin(phase)) * decay);
        }

        // ---- recursos de dibujo reutilizados ----
        SolidBrush B(Color c)
        {
            int k = c.ToArgb(); SolidBrush b;
            if (!brushCache.TryGetValue(k, out b)) { b = new SolidBrush(c); brushCache[k] = b; }
            return b;
        }

        Pen P(Color c, float w)
        {
            long k = ((long)(uint)c.ToArgb() << 24) | (long)Math.Round(w * 16f);
            Pen p;
            if (!penCache.TryGetValue(k, out p)) { p = new Pen(c, w); penCache[k] = p; }
            return p;
        }

        // Identificador estable por familia (nombre -> id). Antes solo habia 3 ids fijos y cualquier
        // familia nueva caia en 0, pudiendo compartir entrada de cache con otra distinta.
        readonly Dictionary<string, int> famIds = new Dictionary<string, int>(StringComparer.Ordinal);
        int nextFamId;

        int FamId(string fam)
        {
            if (fam == null) fam = "";
            int id;
            if (famIds.TryGetValue(fam, out id)) return id;
            id = nextFamId++;
            famIds[fam] = id;
            return id;
        }

        Font F(string fam, float px, FontStyle style)
        {
            if (px <= 0) px = 1;
            int bucket = (int)Math.Round(px * 4f);
            long k = ((long)FamId(fam) << 32) | ((long)bucket << 4) | ((long)style & 0xF);
            Font f;
            if (!fontCache.TryGetValue(k, out f)) { f = new Font(fam, bucket / 4f, style, GraphicsUnit.Pixel); fontCache[k] = f; }
            return f;
        }

        void DisposeRenderCache()
        {
            dockPath.Dispose();
            startFill.Dispose();
            systemFill.Dispose();
            foreach (var b in brushCache.Values) { try { b.Dispose(); } catch { } }
            foreach (var p in penCache.Values) { try { p.Dispose(); } catch { } }
            foreach (var f in fontCache.Values) { try { f.Dispose(); } catch { } }
            brushCache.Clear(); penCache.Clear(); fontCache.Clear();
            ClearIconCache();
            if (bgColumn != null) { try { bgColumn.Dispose(); } catch { } bgColumn = null; }
            if (bgCaps != null) { try { bgCaps.Dispose(); } catch { } bgCaps = null; }
            if (sfCenter != null) { try { sfCenter.Dispose(); } catch { } sfCenter = null; }
        }

        void Render()
        {
            if (W <= 0 || H <= 0 || all.Count == 0 || hiddenFull) return;
#if L1_TEST
            renderCount++;
#endif
            bool diag = cfg.Diagnostico;
            long diagT0 = diag ? Stopwatch.GetTimestamp() : 0;
#if PERF_TEST
            long p1t0 = Stopwatch.GetTimestamp();
#endif
            var g = surface.Prepare(W, H);
            if (g == null) return;
            g.Clear(Color.Transparent);
#if PERF_TEST
            long p1t1 = Stopwatch.GetTimestamp(); p1Clear += p1t1 - p1t0;
#endif
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Mientras la lupa se mueve, interpolacion y mezcla baratas; al quedar quieto se
            // repinta con la calidad de siempre, asi el fotograma final es identico.
            fastFrame = Math.Abs(magX - paintedMagX) > 0.5f || Math.Abs(mag - paintedMag) > 0.01f;
            paintedMagX = magX; paintedMag = mag;
            g.InterpolationMode = fastFrame ? InterpolationMode.Bilinear
                : mag > 0.01f ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.CompositingQuality = fastFrame ? CompositingQuality.HighSpeed : CompositingQuality.HighQuality;

                float left = all[0].X - PadX, right = all[all.Count - 1].X + all[all.Count - 1].W + PadX;
                float top = BarTop, bottom = H - BottomM;
                DrawDockBackgroundLayered(g, left, top, right, bottom);
#if PERF_TEST
                long p1t2 = Stopwatch.GetTimestamp(); p1Bg += p1t2 - p1t1;
#endif

                DockItem hover = hoverIdx >= 0 && hoverIdx < all.Count ? all[hoverIdx] : null;
                float hoverTop = 0;
                foreach (var it in all)
                {
                    if (it.Kind == Kind.Separator)
                    {
                        float sx = it.X + it.W / 2f;
                        float sy0 = top + PadY + 7 * s * IconUnit;
                        float sy1 = bottom - PadY - 7 * s * IconUnit;
                        g.DrawLine(P(light ? Color.FromArgb(46, 0, 0, 0) : Color.FromArgb(58, 255, 255, 255),
                                     Math.Max(1f, s * 0.8f)), sx, sy0, sx, sy1);
                        g.DrawLine(P(light ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255),
                                     Math.Max(1f, s * 0.7f)), sx + Math.Max(1f, s), sy0, sx + Math.Max(1f, s), sy1);
                        continue;
                    }
                    float size = Ic * it.Scale;
                    float ix = it.X + (it.W - size) / 2f;
                    float iy = top + PadY + Ic - size - Bounce(it);
                    var r = new RectangleF(ix, iy, size, size);
                    if (it.Kind == Kind.Start) DrawStart(g, r);
                    else if (it.Kind == Kind.Launcher) DrawLauncher(g, r);
                    else if (it.Kind == Kind.SystemMenu) DrawSystemMenuIcon(g, r);
                    else if (it.Kind == Kind.Clock)
                    {
#if PERF_TEST
                        long q = Stopwatch.GetTimestamp();
#endif
                        DrawClock(g, r);
#if PERF_TEST
                        p1Clock += Stopwatch.GetTimestamp() - q;
#endif
                    }
                    else if (it.Kind == Kind.Peripheral)
                    {
#if PERF_TEST
                        long q = Stopwatch.GetTimestamp();
#endif
                        DrawPeripherals(g, it, top);
#if PERF_TEST
                        p1Periph += Stopwatch.GetTimestamp() - q;
#endif
                    }
                    else if (it.Icon != null) DrawIcon(g, it, r);
                    else DrawPlaceholder(g, r, it.Glyph);
                    if (it == hover) hoverTop = it.Kind == Kind.Peripheral ? top + PadY : iy; if (it.Badge > 0) DrawBadge(g, r, it.Badge);

                    if (it.Running)
                    {
                        float dr = 2.2f * s * IconUnit;
                        float dcx = it.X + it.W / 2f;
                        g.FillEllipse(B(light ? Color.FromArgb(200, 30, 30, 30) : Color.FromArgb(220, 255, 255, 255)),
                            dcx - dr, bottom - PadY / 2f - dr - 0.5f * s, dr * 2, dr * 2);
                    }
                }

#if PERF_TEST
                long p1t3 = Stopwatch.GetTimestamp(); p1Icons += p1t3 - p1t2;
#endif
                if (hover != null && mag > 0.35f && !dragging)
                {
                    string label = hover.Name;
                    if (hover.Kind == Kind.Clock) { FormatDockClock(); label = clockHoverText; }
                    else if (hover.Kind == Kind.Peripheral) label = PeripheralTooltip(hover);
                    var font = F(UiFont.Reg, 12.5f * s, FontStyle.Regular);
                    {
#if PERF_TEST
                        long p1m = Stopwatch.GetTimestamp();
#endif
                        var ts = g.MeasureString(label, font);
#if PERF_TEST
                        p1Measure += Stopwatch.GetTimestamp() - p1m;
#endif
                        float lw = ts.Width + 18 * s, lh = ts.Height + 8 * s;
                        float lx = hover.X + hover.W / 2 - lw / 2, ly = hoverTop - lh - 9 * s;
                        lx = Math.Max(2, Math.Min(W - lw - 2, lx)); ly = Math.Max(1, ly);
                        int a = (int)(255 * Math.Min(1f, (mag - 0.35f) / 0.4f));
                        a = (a / 8) * 8;   // pasos de 8: evita un pincel distinto por fotograma
                        Ui.RoundPath(dockPath, new RectangleF(lx, ly, lw, lh), 6 * s);
                        int ca = a * 235 / 255;
                        g.FillPath(B(light ? Color.FromArgb(ca, 250, 250, 252) : Color.FromArgb(ca, 40, 40, 44)), dockPath);
                        g.DrawPath(P(light ? Color.FromArgb(a / 5, 0, 0, 0) : Color.FromArgb(a / 4, 255, 255, 255), Math.Max(1f, s * 0.8f)), dockPath);
                        g.DrawString(label, font, B(light ? Color.FromArgb(a, 20, 20, 20) : Color.FromArgb(a, 240, 240, 242)), lx + 9 * s, ly + 4 * s);
                    }
                }
#if PERF_TEST
            long p1t4 = Stopwatch.GetTimestamp(); p1Tip += p1t4 - p1t3;
#endif
            Push();
#if PERF_TEST
            p1Push += Stopwatch.GetTimestamp() - p1t4; p1Frames++;
#endif
            if (diag) DiagFrame(diagT0);
        }

        // Registra el coste del fotograma en el anillo; vuelca como maximo cada 5 minutos.
        void DiagFrame(long t0)
        {
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            diagMs[diagIndex] = ms;
            diagIndex = (diagIndex + 1) % DiagRing;
            if (diagFrames < DiagRing) diagFrames++;
            long now = Stopwatch.GetTimestamp();
            if (diagNextLog == 0) diagNextLog = now + 300L * Stopwatch.Frequency;
            else if (now >= diagNextLog) { DiagFlush("5 min"); diagNextLog = now + 300L * Stopwatch.Frequency; }
        }

        internal void DiagFlush(string motivo)
        {
            int n = diagFrames;
            if (n == 0) return;
            var copy = new double[n];
            Array.Copy(diagMs, copy, n);
            Array.Sort(copy);
            int over16 = 0, over24 = 0;
            for (int i = 0; i < n; i++) { if (copy[i] > 16) over16++; if (copy[i] > 24) over24++; }
            int dpi = 0;
            try { dpi = (int)N.GetDpiForWindow(Handle); } catch { }
            Program.Log(string.Format(
                "Fotogramas ({0}): n={1} p50={2:F2} p95={3:F2} max={4:F2} ms; >16={5} >24={6}; escala={7:F2} dpi={8}",
                motivo, n, copy[n / 2], copy[(int)((n - 1) * 0.95)], copy[n - 1], over16, over24, s, dpi));
            diagFrames = 0; diagIndex = 0;
        }

        // Fondo del dock: sombra suave, material translucido, luz superior y borde fino. No usa
        // capturas de pantalla ni blur: conserva el escritorio real y evita halos oscuros.
        // El material del fondo es igual en horizontal: solo cambian las esquinas. Se pinta
        // una columna una vez, se replica en el cuerpo y las tapas se recortan y dibujan aparte.
        Bitmap bgColumn;
        Region bgCaps;
        float bgColumnTop, bgColumnBottom, bgColumnLight, bgColumnScale;

        // Icono preescalado por pasos de 4 px: escalar el original en cada fotograma cuesta
        // ~0,7 ms por icono. El bitmap cacheado se dibuja casi 1:1 con bilineal.
        sealed class ScaledIcon { internal Bitmap Bitmap; internal int Step; internal Image Source; }
        readonly Dictionary<DockItem, ScaledIcon> iconScaled = new Dictionary<DockItem, ScaledIcon>();

        void ClearIconCache()
        {
            foreach (var c in iconScaled.Values)
                if (c != null && c.Bitmap != null) { try { c.Bitmap.Dispose(); } catch { } }
            iconScaled.Clear();
        }

        void PruneIcons()
        {
            var drop = new List<DockItem>();
            foreach (var k in iconScaled.Keys) if (!all.Contains(k)) drop.Add(k);
            foreach (var k in drop)
            {
                var c = iconScaled[k];
                if (c != null && c.Bitmap != null) { try { c.Bitmap.Dispose(); } catch { } }
                iconScaled.Remove(k);
            }
        }

        void DrawIcon(Graphics g, DockItem it, RectangleF r)
        {
#if PERF_TEST
            long q0 = Stopwatch.GetTimestamp();
#endif
            if (iconScaled.Count > all.Count * 2) PruneIcons();
            int step = (int)Math.Round(r.Width / 4f) * 4;
            if (step < 4) step = 4;
            ScaledIcon cache;
            if (!iconScaled.TryGetValue(it, out cache) || cache == null || cache.Step != step || !ReferenceEquals(cache.Source, it.Icon))
            {
                if (cache != null && cache.Bitmap != null) { try { cache.Bitmap.Dispose(); } catch { } }
                Bitmap bmp = null;
                try
                {
                    bmp = new Bitmap(step, step, PixelFormat.Format32bppArgb);
                    using (var gi = Graphics.FromImage(bmp))
                    {
                        gi.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        gi.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        gi.SmoothingMode = SmoothingMode.AntiAlias;
                        gi.CompositingQuality = CompositingQuality.HighQuality;
                        gi.DrawImage(it.Icon, new Rectangle(0, 0, step, step));
                    }
                }
                catch { if (bmp != null) { bmp.Dispose(); bmp = null; } }
                cache = new ScaledIcon { Bitmap = bmp, Step = step, Source = it.Icon };
                iconScaled[it] = cache;
#if PERF_TEST
                p4Misses++;
                if (bmp != null) { p4Fmt = (int)bmp.PixelFormat; p4Step = step; p4Bytes = step * step * 4; }
#endif
            }
#if PERF_TEST
            else p4Hits++;
            p4Draws++;
            if (Math.Abs(r.Width - step) < 0.01f) p4Exact++; else p4Scaled++;
#endif
            if (cache.Bitmap == null) { g.DrawImage(it.Icon, r); }
            else
            {
                // El bitmap ya esta a la escala del destino: muestreo bilineal barato.
                var im = g.InterpolationMode; var po = g.PixelOffsetMode; var cq = g.CompositingQuality;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.CompositingQuality = CompositingQuality.Default;
                g.DrawImage(cache.Bitmap, r);
                g.InterpolationMode = im; g.PixelOffsetMode = po; g.CompositingQuality = cq;
            }
#if PERF_TEST
            double ms = (Stopwatch.GetTimestamp() - q0) * 1000.0 / Stopwatch.Frequency;
            var p4arr = fastFrame ? p4MoveTimes : p4RestTimes;
            int p4n = fastFrame ? p4MoveN : p4RestN;
            if (p4n < p4arr.Length) { p4arr[p4n] = ms; if (fastFrame) p4MoveN++; else p4RestN++; }
#endif
        }
        Bitmap BgColumn(float top, float bottom)
        {
            if (bgColumn != null && bgColumn.Height == H &&
                bgColumnTop == top && bgColumnBottom == bottom &&
                bgColumnLight == (light ? 1f : 0f) && bgColumnScale == s) return bgColumn;
            if (bgColumn != null) bgColumn.Dispose();
            bgColumn = null;
            try
            {
                using (var full = new Bitmap(W, H, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(full))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        DrawDockBackground(g, 0f, top, W, bottom);
                    }
                    bgColumn = full.Clone(new Rectangle(W / 2, 0, 1, H), PixelFormat.Format32bppArgb);
                }
            }
            catch { bgColumn = null; return null; }
            bgColumnTop = top; bgColumnBottom = bottom;
            bgColumnLight = light ? 1f : 0f; bgColumnScale = s;
            return bgColumn;
        }

        void DrawDockBackgroundLayered(Graphics g, float left, float top, float right, float bottom)
        {
            float radius = Math.Min(Ic * 0.34f, (bottom - top) / 2f);
            int cap = (int)Math.Ceiling(radius + 8 * s);
            int x0 = (int)Math.Floor(left) + cap, x1 = (int)Math.Ceiling(right) - cap;
            var column = x1 - x0 < 2 ? null : BgColumn(top, bottom);
            if (column == null) { DrawDockBackground(g, left, top, right, bottom); return; }

            // Copia de bytes, no DrawImage: GDI+ redondea al recomponer (1 nivel).
            if (!surface.TileColumn(column, x0, x1 - x0, H)) { DrawDockBackground(g, left, top, right, bottom); return; }

            int capsLeft = (int)Math.Floor(left - 3 * s) - 2;
            int capsRight = (int)Math.Ceiling(right + 3 * s) + 2;
            if (bgCaps == null) bgCaps = new Region();
            bgCaps.MakeEmpty();
            bgCaps.Union(new Rectangle(capsLeft, 0, x0 - capsLeft, H));
            bgCaps.Union(new Rectangle(x1, 0, capsRight - x1, H));
            var state = g.Save();
            g.SetClip(bgCaps, CombineMode.Replace);
            DrawDockBackground(g, left, top, right, bottom);
            g.Restore(state);
        }

        void DrawDockBackground(Graphics g, float left, float top, float right, float bottom)
        {
            float w = right - left, h = bottom - top;
            if (w <= 2 || h <= 2) return;
            float radius = Math.Min(Ic * 0.34f, h / 2f);

            // Sombra en dos capas muy tenues, desplazada hacia abajo. Alpha bajo para que no
            // aparezca un halo negro alrededor del dock.
            Ui.RoundPath(dockPath, new RectangleF(left + 1 * s, top + 3 * s, w - 2 * s, h + 1 * s), radius + 1 * s);
            g.FillPath(B(Color.FromArgb(light ? 24 : 34, 0, 0, 0)), dockPath);
            Ui.RoundPath(dockPath, new RectangleF(left - 2 * s, top + 7 * s, w + 4 * s, h), radius + 3 * s);
            g.FillPath(B(Color.FromArgb(light ? 12 : 18, 0, 0, 0)), dockPath);

            var bar = new RectangleF(left, top, w, h);
            Ui.RoundPath(dockPath, bar, radius);
            g.FillPath(B(light ? Color.FromArgb(194, 248, 248, 250) : Color.FromArgb(182, 30, 30, 36)), dockPath);

            // Luz cenital y sombra inferior, recortadas al contorno redondeado: dan la
            // sensacion de material esmerilado sin tocar el contenido del escritorio.
            var clip = g.Save();
            g.SetClip(dockPath, CombineMode.Intersect);
            g.FillRectangle(B(Color.FromArgb(light ? 30 : 24, 255, 255, 255)), left, top, w, h * 0.42f);
            g.FillRectangle(B(Color.FromArgb(light ? 12 : 30, 0, 0, 0)), left, bottom - h * 0.30f, w, h * 0.30f);
            g.Restore(clip);

            // Borde exterior discreto + linea interior clara en el borde superior.
            g.DrawPath(P(light ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(54, 255, 255, 255),
                         Math.Max(1f, s * 0.8f)), dockPath);
            g.DrawLine(P(light ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(34, 255, 255, 255),
                         Math.Max(1f, s * 0.7f)),
                       left + radius, top + Math.Max(1f, s * 0.8f),
                       right - radius, top + Math.Max(1f, s * 0.8f));
        }

        void DrawStart(Graphics g, RectangleF r)
        {
            DrawDockGlyphBack(g, r, startFill);
            float q = r.Width * 0.19f, gap = r.Width * 0.035f;
            float ox = r.X + (r.Width - q * 2 - gap) / 2, oy = r.Y + (r.Height - q * 2 - gap) / 2;
            var w = B(Color.FromArgb(245, 255, 255, 255));
            g.FillRectangle(w, ox, oy, q, q); g.FillRectangle(w, ox + q + gap, oy, q, q);
            g.FillRectangle(w, ox, oy + q + gap, q, q); g.FillRectangle(w, ox + q + gap, oy + q + gap, q, q);
        }

        // Icono del Dock para el menu del sistema cuando la barra es minima (GDI+, mismo estilo).
        void DrawSystemMenuIcon(Graphics g, RectangleF r)
        {
            DrawDockGlyphBack(g, r, systemFill);
            float q = r.Width * 0.17f, gap = r.Width * 0.045f;
            float ox = r.X + (r.Width - q * 2 - gap) / 2, oy = r.Y + (r.Height - q * 2 - gap) / 2;
            var w = B(Color.FromArgb(245, 255, 255, 255));
            g.FillRectangle(w, ox, oy, q, q); g.FillRectangle(w, ox + q + gap, oy, q, q);
            g.FillRectangle(w, ox, oy + q + gap, q, q); g.FillRectangle(w, ox + q + gap, oy + q + gap, q, q);
        }

        void DrawDockGlyphBack(Graphics g, RectangleF r, LinearGradientBrush brush)
        {
            Ui.RoundPath(dockPath, r, r.Width * 0.225f);
            brush.ResetTransform();
            brush.ScaleTransform(r.Width, r.Height);
            brush.TranslateTransform(r.X, r.Y, MatrixOrder.Append);
            g.FillPath(brush, dockPath);
        }

        static readonly string[] ClockDays = { "DOM", "LUN", "MAR", "MIÉ", "JUE", "VIE", "SÁB" };

        void FormatDockClock()
        {
            var now = DateTime.Now;
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (minute == paintedClockMinute && paintedClock12 == Program.Clock12 && paintedClockCulture == culture) return;
            paintedClockMinute = minute;
            paintedClock12 = Program.Clock12;
            paintedClockCulture = culture;
            clockDayText = ClockDays[(int)now.DayOfWeek] + " " + now.Day + (Program.Clock12 ? (now.Hour < 12 ? " AM" : " PM") : "");
            clockFaceText = Program.TimeText(now, false);
            clockHoverText = now.ToString("dddd d 'de' MMMM, ", culture) + Program.TimeText(now, true);
        }

        void DrawClock(Graphics g, RectangleF r)
        {
            Ui.RoundPath(dockPath, r, r.Width * 0.225f);
            g.FillPath(B(Color.FromArgb(252, 252, 252)), dockPath);
            g.DrawPath(P(Color.FromArgb(40, 0, 0, 0), Math.Max(1f, s * 0.6f)), dockPath);
            FormatDockClock();
            var sf = sfCenter;
            g.DrawString(clockDayText, F(UiFont.Semi, r.Width * 0.155f, FontStyle.Regular), B(Color.FromArgb(255, 59, 48)),
                new RectangleF(r.X, r.Y + r.Height * 0.08f, r.Width, r.Height * 0.22f), sf);
            g.DrawString(clockFaceText, F(UiFont.Semi, r.Width * 0.27f, FontStyle.Regular), B(Color.FromArgb(28, 28, 30)),
                new RectangleF(r.X, r.Y + r.Height * 0.3f, r.Width, r.Height * 0.36f), sf);

            var ps = SystemInformation.PowerStatus;
            float pct = ps.BatteryLifePercent;
            if (pct >= 0 && pct <= 1 && ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery)
            {
                float bw = r.Width * 0.24f, bh = r.Height * 0.11f;
                float bx = r.X + r.Width * 0.2f, by = r.Y + r.Height * 0.73f;
                Ui.RoundPath(dockPath, new RectangleF(bx, by, bw, bh), bh * 0.25f);
                g.DrawPath(P(Color.FromArgb(140, 0, 0, 0), Math.Max(1f, r.Width * 0.018f)), dockPath);
                Color fill = pct <= 0.2f ? Color.FromArgb(255, 59, 48) : (ps.PowerLineStatus == PowerLineStatus.Online ? Color.FromArgb(52, 199, 89) : Color.FromArgb(60, 60, 64));
                g.FillRectangle(B(fill), bx + bw * 0.1f, by + bh * 0.22f, (bw * 0.8f) * pct, bh * 0.56f);
                g.FillRectangle(B(Color.FromArgb(140, 0, 0, 0)), bx + bw, by + bh * 0.3f, bw * 0.07f, bh * 0.4f);
                int percent = (int)Math.Round(pct * 100);
                if (paintedBattery != percent) { paintedBattery = percent; dockBatteryText = percent + "%"; }
                g.DrawString(dockBatteryText, F(UiFont.Reg, r.Width * 0.13f, FontStyle.Regular), B(Color.FromArgb(90, 90, 96)),
                    bx + bw * 1.15f, by - r.Height * 0.035f);
            }
        }

        void DrawPeripherals(Graphics g, DockItem it, float top)
        {
            var entries = peripheralVisible;
            if (entries.Count == 0) return;
            float ring = PeripheralRingSize, gap = PeripheralGap, textHeight = PeripheralTextHeight;
            float textGap = textHeight > 0 ? 2 * s : 0;
            float total = ring + textGap + textHeight;
            float y = top + (BarH - total) / 2f;
            float x = it.X + gap;
            DateTime now = DateTime.Now;
            int count = PeripheralCount();
            for (int i = 0; i < count; i++)
            {
                var entry = entries[i];
                var box = new RectangleF(x, y, ring, ring);
                PeripheralRing.Paint(g, box, entry, now, light, cfg.PerifericosForma, cfg.PerifericosColor, entry.Stale(now));
                if (cfg.PerifericosPorcentaje)
                {
                    int? pct = entry.DisplayPercent(now);
                    string text = pct.HasValue ? pct.Value + "%" : "\u2014";
                    Color color = entry.Stale(now)
                        ? (light ? Color.FromArgb(150, 90, 90, 96) : Color.FromArgb(150, 180, 180, 190))
                        : (light ? Color.FromArgb(40, 40, 44) : Color.FromArgb(240, 240, 244));
                    g.DrawString(text, F(UiFont.Semi, Math.Max(7f, ring * 0.29f), FontStyle.Regular), B(color),
                        new RectangleF(x, y + ring + textGap, ring, textHeight + 2), sfCenter);
                }
                x += ring + gap;
            }
            int extra = entries.Count - count;
            if (extra > 0)
            {
                Color color = light ? Color.FromArgb(150, 80, 80, 88) : Color.FromArgb(150, 200, 200, 210);
                g.DrawString("+" + extra, F(UiFont.Semi, Math.Max(7f, ring * 0.30f), FontStyle.Regular), B(color),
                    new RectangleF(x, y, PeripheralMore, ring), sfCenter);
            }
        }

        int PeripheralIndexAt(DockItem it, float point)
        {
            if (it == null) return -1;
            float step = PeripheralRingSize + PeripheralGap;
            if (step <= 0) return -1;
            float x = point - (it.X + PeripheralGap);
            if (x < 0) return -1;
            int index = (int)Math.Floor(x / step);
            return index >= 0 && index < PeripheralCount() ? index : -1;
        }

        string PeripheralTooltip(DockItem it)
        {
            int index = PeripheralIndexAt(it, lastMx);
            if (index >= 0)
            {
                var entry = peripheralVisible[index];
                return entry.Name + " \u00b7 " + entry.StatusText(DateTime.Now, true);
            }
            return "Perif\u00e9ricos (" + peripheralVisible.Count + ")";
        }

        void DrawPlaceholder(Graphics g, RectangleF r, string glyph)
        {
            Ui.RoundPath(dockPath, r, r.Width * 0.225f);
            g.FillPath(B(Color.FromArgb(120, 120, 128)), dockPath);
            g.DrawString(glyph,
                F(UiFont.Semi, r.Width * 0.42f, FontStyle.Regular), Brushes.White, r, sfCenter);
        }

        void Push()
        {
            surface.Present(this, winX, winY + (int)SlidePx, 255);
        }

        // ---------- mouse ----------
        bool PreviewBlocked()
        {
            return restored || !cfg.VistaPrevia || fullApp || !DockShown || slide > 0.01f ||
                menuOpen || (bar != null && bar.MenuOpen) || trayWnd != IntPtr.Zero ||
                (trayWait != null && trayWait.Enabled) || stackPopup != null ||
                peripheralPopup != null || ControlCenter.Current != null || dragging || pressItem != null;
        }

        Rectangle PreviewIcon(DockItem item)
        {
            float size = Ic * item.Scale;
            return Rectangle.Round(new RectangleF(winX + item.X + (item.W - size) / 2,
                winY + SlidePx + BarTop + PadY + Ic - size - Bounce(item), size, size));
        }

        DockItem PreviewHit(Point cursor)
        {
            if (PreviewBlocked()) return null;
            int i = HitIndex(cursor.X - winX);
            if (i < 0) return null;
            var item = all[i];
            return item.Kind == Kind.App && item.Running && PreviewIcon(item).Contains(cursor) ? item : null;
        }

        void TrackPreview(Point cursor)
        {
            if (!cfg.VistaPrevia) return;
            if (preview != null && (preview.IsUnderPointer(cursor) || InPreviewApproach(cursor))) return;
            if (previewDismissedAt == cursor) return;
            previewDismissedAt = null;
            var item = PreviewHit(cursor);
            if (item == previewItem) return;
            int delay = preview != null ? 120 : 400;
            ClosePreview();
            if (item == null || N.WindowFromPoint(new N.POINT { x = cursor.X, y = cursor.Y }) != Handle) return;
            previewItem = item;
            previewForeground = N.GetForegroundWindow();
            previewDeadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * delay / 1000;
            previewHover = N.SetTimer(Handle, PreviewTimerId, (uint)delay, IntPtr.Zero) != UIntPtr.Zero;
            if (!previewHover) previewItem = null;
        }

        void StopPreviewHover()
        {
            if (!previewHover) return;
            previewHover = false;
            if (IsHandleCreated) N.KillTimer(Handle, PreviewTimerId);
        }

        void ShowPreview()
        {
            StopPreviewHover();
            Point cursor = Cursor.Position;
            if (previewItem == null || PreviewHit(cursor) != previewItem ||
                N.WindowFromPoint(new N.POINT { x = cursor.X, y = cursor.Y }) != Handle ||
                N.GetForegroundWindow() != previewForeground || FindOverflow(true) != IntPtr.Zero)
            {
                ClosePreview();
                return;
            }
            try
            {
                previewAnchor = PreviewIcon(previewItem);
                preview = new DockPreview(previewItem, previewAnchor, s, h =>
                {
                    ClosePreview();
                    Focus(h);
                }, () => { ClosePreview(); StartAnim(); }, p =>
                {
                    StartAnim();
                    return InPreviewApproach(p) || (previewItem != null && PreviewHit(p) == previewItem);
                });
                if (preview.IsEmpty) ClosePreview();
                else
                {
                    if (!sessionWatch) sessionWatch = N.WTSRegisterSessionNotification(Handle, 0);
                    Interlocked.Exchange(ref previewHwnd, preview.Handle);
                    preview.Show();
                    if (cfg.Diagnostico) Program.Log("Vista previa: visible " + preview.Text +
                        " " + preview.Bounds + " foco=" + (previewForeground == N.GetForegroundWindow()));
                }
            }
            catch (Exception ex) { ClosePreview(); Program.Log(ex); }
        }

        void ClosePreview()
        {
            StopPreviewHover();
            previewItem = null;
            previewCrossingUntil = 0;
            var card = preview;
            if (card == null) return;
            preview = null;
            card.Dispose();
        }

        void UpdateDockScale()
        {
            float current;
            try { current = N.GetDpiForWindow(Handle) / 96f; } catch { current = DeviceDpi / 96f; }
            s = Ui.ScaleAt(Screen.PrimaryScreen.Bounds.Location, current > 0 ? current : s);
        }

        void RefreshDisplay()
        {
            if (restored) return;
            ClosePreview();
            UpdateDockScale();
            Relayout();
            if (appBarOn) SetAppBarPos();
            if (bar != null) bar.OnDisplayChanged(s);
            if (isla != null)
            {
                isla.SetBarHeight(bar != null ? bar.BarHeight : 0);
                isla.OnDisplayChanged(s);
            }
            Ui.KeepOnScreen(settings);
            Ui.KeepOnScreen(Finder.Current);
            Ui.KeepOnScreen(Spotlight.Current);
            Ui.KeepOnScreen(QuickLook.Current);
            if (launcher != null) launcher.Reposition();
            if (ControlCenter.Current != null && !ControlCenter.Current.IsDisposed) ControlCenter.Current.RefitDisplay();
            CheckFullscreen();
            TrayEvent("Cambio de pantalla");
            if (cfg.HideTaskbar)
            {
                trayCacheReady = false;
                ApplyTaskbarPolicy();
            }
        }

        bool InPreviewApproach(Point p)
        {
            return preview != null && p.X >= previewAnchor.Left && p.X < previewAnchor.Right &&
                p.Y >= preview.Bounds.Bottom - 3 && p.Y < previewAnchor.Top + Math.Max(4, (int)(20 * s));
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (volumeRegistered) SetVolumeHud(false);
            if (sessionWatch)
            {
                N.WTSUnRegisterSessionNotification(Handle);
                sessionWatch = false;
            }
            base.OnHandleDestroyed(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            StartAnim();
            TrackPreview(Cursor.Position);
            if (pressItem != null && e.Button == MouseButtons.Left && pressItem.Pinned)
            {
                if (!dragging && (Math.Abs(e.X - pressPt.X) > 8 * s || Math.Abs(e.Y - pressPt.Y) > 8 * s)) dragging = true;
                if (dragging)
                {
                    int cur = pinned.IndexOf(pressItem);
                    int target = cur;
                    for (int i = 0; i < pinned.Count; i++)
                        if (e.X >= pinned[i].X && e.X < pinned[i].X + pinned[i].W) { target = i; break; }
                    if (target != cur && cur >= 0) { pinned.RemoveAt(cur); pinned.Insert(target, pressItem); Compose(); }
                }
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Point cursor = Cursor.Position;
            if (preview == null || (!preview.IsUnderPointer(cursor) && !InPreviewApproach(cursor))) ClosePreview();
            // El timer puede haberse apagado con la lupa ya abierta: al salir hay que reactivarlo
            // para que la magnificacion vuelva a 1 sin esperar al timer de 120 ms.
            StartAnim();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            ClosePreview();
            int i = HitIndex(e.X);
            pressItem = i >= 0 ? all[i] : null;
            pressPt = e.Location;
            dragging = false;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var item = pressItem; pressItem = null;
            if (dragging) { dragging = false; SaveOrder(); return; }
            int i = HitIndex(e.X);
            var it = i >= 0 ? all[i] : null;
            try
            {
                // Se usa el elemento pulsado, no el que este bajo el cursor al soltar: la lupa mueve los
                // iconos entre el clic y el soltar y antes se perdia el primer clic. Solo se activa si el
                // cursor no se alejo mas de medio icono y no hubo arrastre.
                bool near = Math.Abs(e.X - pressPt.X) <= Ic / 2f && Math.Abs(e.Y - pressPt.Y) <= Ic / 2f;
                if (e.Button == MouseButtons.Left && item != null && near) Activate(item);
                else if (e.Button == MouseButtons.Right) ShowMenu(it);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void Launch(DockItem it)
        {
            var psi = new ProcessStartInfo(it.Lnk ?? it.Target) { UseShellExecute = true };
            if (it.Lnk == null && it.Target != "") psi.WorkingDirectory = Path.GetDirectoryName(it.Target);
            using (var p = Process.Start(psi)) { }
            LauncherData.Record(psi.FileName);
            if (!it.IsExplorer) { it.LaunchAt = DateTime.Now; StartAnim(); }
        }

        Launcher launcher;
        const int LauncherKeyId = 27;
        bool launcherKeyRegistered;
        IntPtr launcherMenuFocus;

        void ClearLauncherKey()
        {
            if (!launcherKeyRegistered) return;
            if (IsHandleCreated) UnregisterHotKey(Handle, LauncherKeyId);
            launcherKeyRegistered = false;
        }

        void RegisterLauncherKey(bool showError)
        {
            ClearLauncherKey();
            if (cfg.LanzadorAtajo == 0) return;
            launcherKeyRegistered = cfg.LanzadorAtajo == 3 ? RegisterHotKey(Handle, LauncherKeyId, 0x4003, 0x20) :
                RegisterHotKey(Handle, LauncherKeyId, 0x4006, cfg.LanzadorAtajo == 1 ? 0x7B : 0x7A);
            if (launcherKeyRegistered) return;
            string message = "Windows rechazó el atajo del lanzador. Elige otro atajo en Ajustes → Dock.";
            Program.Log(message);
            if (showError) MessageBox.Show(this, message, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void DrawLauncher(Graphics g, RectangleF box)
        {
            float step = box.Width * .20f, dot = box.Width * .13f;
            var brush = B(light ? Ui.LightInk : Color.WhiteSmoke);
            for (int y = 0; y != 3; y++)
                for (int x = 0; x != 3; x++)
                    g.FillEllipse(brush, box.X + box.Width / 2 - dot / 2 + (x - 1) * step,
                        box.Y + box.Height / 2 - dot / 2 + (y - 1) * step, dot, dot);
        }

        void ToggleLauncher() { OpenLauncher(false); }

        void OpenLauncher(bool glassPreview)
        {
            if (launcher != null) { launcher.Close(); return; }
            var previous = N.GetForegroundWindow();
            if (previous == Handle) previous = launcherMenuFocus;
            launcherMenuFocus = IntPtr.Zero;
            string shortcut = !launcherKeyRegistered ? null : cfg.LanzadorAtajo == 1 ? "Ctrl+Mayús+F12" :
                cfg.LanzadorAtajo == 2 ? "Ctrl+Mayús+F11" : "Ctrl+Alt+Espacio";
            launcher = new Launcher(light, s, LauncherCatalog.StartFolders(), null, cfg.IslaAnimaciones != 0, previous, shortcut,
                webEngine: cfg.LanzadorBuscadorWeb, showCategories: cfg.LanzadorCategorias, seedPins: cfg.LanzadorAncladosIniciales,
                glassIntensity: cfg.LanzadorVidrio || glassPreview ? cfg.LanzadorVidrioIntensidad : -1, glassBlur: cfg.LanzadorVidrioDesenfoque,
                showSystemTools: cfg.LanzadorHerramientas);
            launcher.FormClosed += (sender, e) => launcher = null;
            launcher.Show();
            launcher.Activate();
            N.SetForegroundWindow(launcher.Handle);
        }

        // ---------- animaciones de ventanas estilo macOS ----------
        void SyncAnimConfig()
        {
            var wac = new WindowAnimationConfig
            {
                AnimVentanas = cfg.AnimVentanas,
                ClientAreaAnimation = animateClientArea,
                AnimAbrirScale = cfg.AnimAbrirScale,
                AnimMinGenie = cfg.AnimMinGenie,
                AnimGenieVel = cfg.AnimGenieVel,
                AnimCerrarScale = cfg.AnimCerrarScale,
                Diagnostico = cfg.Diagnostico
            };
            WindowAnimationManager.ApplyConfig(wac);
        }

        Point? GetDockIconCenter(IntPtr hwnd, uint pid)
        {
            if (!DockShown || !Visible) return null;
            try
            {
                DockItem found = null;
                // 1. Buscar en listas de ventanas conocidas de cada item
                foreach (var it in all)
                {
                    if (it.Windows.Contains(hwnd)) { found = it; break; }
                }

                // 2. Si no, correlacionar por PID y ejecutable / AUMID
                if (found == null)
                {
                    string path = N.ProcessPath(pid);
                    string aumid = N.WindowAumid(hwnd);
                    string name = Path.GetFileName(path ?? "");

                    foreach (var it in all)
                    {
                        if (it.Kind != Kind.App) continue;
                        if (!string.IsNullOrEmpty(aumid) && string.Equals(it.Aumid, aumid, StringComparison.OrdinalIgnoreCase)) { found = it; break; }
                        if (!string.IsNullOrEmpty(path) && string.Equals(it.Target, path, StringComparison.OrdinalIgnoreCase)) { found = it; break; }
                        if (!string.IsNullOrEmpty(it.LauncherExe) && string.Equals(it.LauncherExe, name, StringComparison.OrdinalIgnoreCase)) { found = it; break; }
                        if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(it.Target) && string.Equals(Path.GetFileName(it.Target), name, StringComparison.OrdinalIgnoreCase)) { found = it; break; }
                    }
                }

                if (found == null) return null;

                int cx = winX + (int)(found.X + found.W / 2);
                int iy = winY + (int)(SlidePx + BarTop + BarH / 2);
                return new Point(cx, iy);
            }
            catch { return null; }
        }

        Point GetDockFallbackTarget(Rectangle origin)
        {
            if (Visible && DockShown)
                return new Point(winX + Width / 2, winY + (int)(SlidePx + BarTop + BarH));

            var screen = Screen.FromRectangle(origin);
            var taskbar = new N.APPBARDATA { cbSize = Marshal.SizeOf(typeof(N.APPBARDATA)) };
            if (N.SHAppBarMessage(5, ref taskbar) != IntPtr.Zero)
            {
                var r = taskbar.rc;
                var tray = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
                if (screen.Bounds.IntersectsWith(tray))
                {
                    int x = tray.Left + tray.Width / 2, y = tray.Top + tray.Height / 2;
                    switch (taskbar.uEdge)
                    {
                        case 0: return new Point(tray.Right, y);
                        case 1: return new Point(x, tray.Bottom);
                        case 2: return new Point(tray.Left, y);
                        default: return new Point(x, tray.Top);
                    }
                }
            }
            var work = screen.WorkingArea;
            return new Point(work.Left + work.Width / 2, work.Bottom - 1);
        }

        void AnimOpenStop()
        {
            WindowAnimationManager.Shutdown();
        }

        void Activate(DockItem it)
        {
            switch (it.Kind)
            {
                case Kind.Start: N.PressKeys(0x5B); return;
                case Kind.Launcher: ToggleLauncher(); return;
                case Kind.SystemMenu:
                    if (bar != null) bar.ShowSystemMenu(new Point(winX + (int)(it.X + it.W / 2), winY + (int)(SlidePx + BarTop - 8 * s)));
                    return;
                case Kind.Clock:
                    {
                        var ccAnchor = new Point(winX + (int)(it.X + it.W / 2), winY + (int)(SlidePx + BarTop - 6 * s));
                        var scr = Screen.FromPoint(new Point(winX + (int)(it.X + it.W / 2), winY + (int)(SlidePx + BarTop)));
                        ControlCenter.Toggle(s, light, ccAnchor, scr.WorkingArea, false, ToggleTheme);
                        return;
                    }
                case Kind.Downloads: it.Badge = 0; Render(); ToggleStack(it); return;
                case Kind.Stack: ToggleStack(it); return;
                case Kind.Peripheral: TogglePeripherals(it); return;
                case Kind.Trash: Process.Start("explorer.exe", "shell:RecycleBinFolder"); return;
            }
            RefreshRunning();
            var ws = it.Windows;
            if (ws.Count == 0) { if (it.IsExplorer && cfg.UseFinder) { Finder.OpenOrFocus(light, s); return; } Launch(it); return; }
            IntPtr fg = N.GetForegroundWindow();
            if (fg != IntPtr.Zero && Owns(ws, fg))
            {
                foreach (var h in ws) if (!N.IsIconic(h)) N.ShowWindow(h, 6);
                return;
            }
            // EnumWindows devuelve las ventanas en orden Z: la primera visible es la ultima usada.
            IntPtr target = IntPtr.Zero;
            foreach (var h in ws) if (!N.IsIconic(h)) { target = h; break; }
            if (target == IntPtr.Zero) target = ws[0];
            Focus(target);
        }

        static IntPtr RootOf(IntPtr h)
        {
            if (h == IntPtr.Zero) return h;
            IntPtr root = N.GetAncestor(h, 2);   // GA_ROOT
            if (root != IntPtr.Zero) h = root;
            IntPtr owner = N.GetAncestor(h, 3);  // GA_ROOTOWNER
            return owner != IntPtr.Zero ? owner : h;
        }

        static bool Owns(List<IntPtr> ws, IntPtr h)
        {
            IntPtr r = RootOf(h);
            foreach (var w in ws) if (w == h || w == r || RootOf(w) == r) return true;
            return false;
        }

        void TogglePeripherals(DockItem it)
        {
            int index = PeripheralIndexAt(it, lastMx);
            string id = index >= 0 && index < peripheralVisible.Count ? peripheralVisible[index].Id : null;
            if (peripheralPopup != null && !peripheralPopup.IsDisposed)
            {
                // Un clic en otro anillo cambia la seleccion en vez de cerrar el cuadro.
                if (id != null) { peripheralPopup.SelectEntry(id); N.SetForegroundWindow(peripheralPopup.Handle); return; }
                peripheralPopup.Close();
                return;
            }
            var anchor = new Point(winX + (int)(it.X + it.W / 2f), winY + (int)(SlidePx + BarTop - 8 * s));
            var screen = Screen.FromPoint(new Point(anchor.X, winY + (int)(SlidePx + BarTop))).WorkingArea;
            peripheralPopup = new PeripheralPopup(s, light, anchor, screen, peripheralState.Entries,
                cfg.PerifericosForma, cfg.PerifericosColor, cfg.PerifericosPorcentaje);
            peripheralPopup.FormClosed += (o, e) => { peripheralPopup = null; };
            peripheralPopup.Show();
            if (id != null) peripheralPopup.SelectEntry(id);
            N.SetForegroundWindow(peripheralPopup.Handle);
        }

        void ToggleStack(DockItem it)
        {
            if (stackPopup != null && !stackPopup.IsDisposed)
            {
                bool same = stackKind == it.Kind;
                stackPopup.Close();
                if (same) return;
                stackClosedAt = DateTime.MinValue;
            }
            stackKind = it.Kind;
            // el clic que cierra el panel (al perder foco) no debe volver a abrirlo
            if ((DateTime.Now - stackClosedAt).TotalMilliseconds < 300 && closedKind == it.Kind) return;
            var anchor = new Point(winX + (int)(it.X + it.W / 2), winY + (int)(SlidePx + BarTop - 8 * s));
            stackPopup = it.Kind == Kind.Downloads
                ? new StackPopup(s, light, anchor, Screen.PrimaryScreen.Bounds, "Descargas", new[] { it.Target }, true)
                : new StackPopup(s, light, anchor, Screen.PrimaryScreen.Bounds);
            stackPopup.FormClosed += (o, e) => { stackClosedAt = DateTime.Now; closedKind = stackKind; stackPopup = null; };
            stackPopup.Show();
            N.SetForegroundWindow(stackPopup.Handle);
        }

        void Focus(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            IntPtr fg = N.GetForegroundWindow();
            uint tid = 0, ftid = 0;
            N.GetWindowThreadProcessId(h, out tid);
            if (fg != IntPtr.Zero) N.GetWindowThreadProcessId(fg, out ftid);
            bool attach = tid != 0 && ftid != 0 && tid != ftid;
            if (attach) N.AttachThreadInput(ftid, tid, true);
            try
            {
                if (N.IsIconic(h)) N.ShowWindow(h, 9);
                N.BringWindowToTop(h);
                N.SetForegroundWindow(h);
                if (N.GetForegroundWindow() != h) N.SwitchToThisWindow(h, true);
            }
            finally { if (attach) N.AttachThreadInput(ftid, tid, false); }
        }

        // ---------- context menu ----------
        ContextMenuStrip NewMenu()
        {
            return MenuStyle.New(light);
        }

        void Add(ContextMenuStrip m, string text, Action a, bool bold = false)
        {
            Add(m.Items, text, a, bold);
        }

        void Add(ToolStripItemCollection items, string text, Action a, bool bold = false)
        {
            var mi = new ToolStripMenuItem(text);
            if (bold) mi.Font = MenuStyle.BoldFont;
            mi.Click += (o, e) => { try { a(); } catch (Exception ex) { Program.Log(ex); } };
            items.Add(mi);
        }

        ContextMenuStrip BuildDockMenu(DockItem it)
        {
            var m = NewMenu();
            if (it != null && it.Kind == Kind.App)
            {
                Add(m, it.Running ? "Nueva ventana" : "Abrir", () => Launch(it), !it.Running);
                var options = new ToolStripMenuItem("Opciones");
                var windows = new ToolStripMenuItem("Ventanas abiertas");
                foreach (var h in it.Windows.Take(10))
                {
                    var hh = h; string t = N.TitleOf(h); if (t.Length > 60) t = t.Substring(0, 57) + "...";
                    Add(windows.DropDownItems, t.Length == 0 ? it.Name : t, () => Focus(hh));
                }
                if (windows.HasDropDownItems) options.DropDownItems.Add(windows);
                else windows.Dispose();
                if (it.Pinned)
                    Add(options.DropDownItems, "Quitar del dock", () =>
                    {
                        try { File.Delete(it.Lnk); }
#if DEBUG
                        catch (Exception ex) { Program.DebugFailure(ex); }
#else
                        catch (Exception ex) { Program.Log(ex); }
#endif
                    });
                else if (it.Target != "")
                    Add(options.DropDownItems, "Mantener en el dock", () =>
                    {
                        string name = string.Join("_", it.Name.Split(Path.GetInvalidFileNameChars()));
                        string lnk = Path.Combine(appsDir, name + ".lnk");
                        Shell.CreateLnk(lnk, it.Target);
                        var order = pinned.Select(p => Path.GetFileName(p.Lnk)).ToList(); order.Add(Path.GetFileName(lnk));
                        try { File.WriteAllLines(orderFile, order); }
#if DEBUG
                        catch (Exception ex) { Program.DebugFailure(ex); }
#else
                        catch (Exception ex) { Program.Log(ex); }
#endif
                    });
                if (options.HasDropDownItems) m.Items.Add(options);
                else options.Dispose();
                if (it.Running)
                {
                    IntPtr w0 = it.Windows[0];
                    Add(m, "Minimizar", () => { foreach (var h in it.Windows) N.ShowWindow(h, 6); });
                    Add(m, N.IsZoomed(w0) ? "Restaurar tamaño" : "Maximizar", () => N.ShowWindow(w0, N.IsZoomed(w0) ? 9 : 3));
                    Add(m, it.Windows.Count > 1 ? "Cerrar todas las ventanas" : "Cerrar", () => { foreach (var h in it.Windows) N.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); });
                }
            }
            else if (it != null && it.Kind == Kind.Trash)
            {
                Add(m, "Abrir", () => Activate(it), true);
                Add(m, "Vaciar papelera...", () => { N.SHEmptyRecycleBin(Handle, null, 0); });
            }
            else if (it != null && it.Kind == Kind.Clock)
            {
                Add(m, "Wi-Fi, volumen y batería", () => N.PressKeys(0x5B, 0x41), true);
                Add(m, "Notificaciones y calendario", () => N.PressKeys(0x5B, 0x4E));
                Add(m, "Configuración de Windows", () => Process.Start("ms-settings:"));
            }
            else if (it != null && it.Kind == Kind.Peripheral)
            {
                Add(m, "Ver periféricos", () => TogglePeripherals(it), true);
            }
            else if (it != null && it.Kind == Kind.Stack)
            {
                Add(m, "Ver lo que hay en el escritorio", () => ToggleStack(it), true);
                Add(m, DesktopIcons.Visible ? "Ocultar iconos del escritorio" : "Mostrar iconos del escritorio", () => DesktopIcons.Toggle());
                Add(m, "Abrir en el Explorador", () => Process.Start("explorer.exe", "\"" + it.Target + "\""));
            }
            else if (it != null && it.Kind == Kind.Downloads)
            {
                Add(m, "Ver descargas", () => ToggleStack(it), true);
                Add(m, "Abrir en el Explorador", () => Process.Start("explorer.exe", "\"" + it.Target + "\""));
            }

            if (m.Items.Count != 0) m.Items.Add(new ToolStripSeparator());
            Add(m, "Lanzador", () => BeginInvoke(new Action(ToggleLauncher)));
            Add(m, "Ajustes de MacDock…", OpenSettings);
            Add(m, "Cerrar MacDock", () => Close());
            return m;
        }

        void ShowMenu(DockItem it)
        {
            launcherMenuFocus = N.GetForegroundWindow();
            ClosePreview();
            var m = BuildDockMenu(it);
            menuOpen = true;
            m.Closed += (o, e) =>
            {
                menuOpen = false;
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(m.Dispose));
                else m.Dispose();
            };
            N.SetForegroundWindow(Handle);
            m.Show(Cursor.Position);
        }

        // ---------- taskbar / appbar ----------
        // Los handles de la barra se buscan una vez y se refrescan solo si Explorer los recrea
        // (TaskbarCreated) o si un handle deja de ser ventana. Antes se llamaba a FindWindow y
        // EnumWindows en cada SlowTick y en cada cierre del cuadro de la bandeja.
        IntPtr trayMain;
        readonly List<IntPtr> trayAll = new List<IntPtr>();
        readonly Dictionary<IntPtr, bool> trayOriginalVisibility = new Dictionary<IntPtr, bool>();
        bool trayCacheReady;

        IntPtr TrayForeground()
        {
#if L1_TEST
            if (testTrays != null) return testTrayForeground;
#endif
            return N.GetForegroundWindow();
        }

        IntPtr FindTaskbar()
        {
#if L1_TEST
            if (testTrays != null) return testTrays[0];
#endif
            return N.FindWindow("Shell_TrayWnd", null);
        }

        void RefreshTrayCache()
        {
            trayMain = FindTaskbar();
            trayAll.Clear();
            if (trayMain != IntPtr.Zero) trayAll.Add(trayMain);
#if L1_TEST
            if (testTrays != null) trayAll.Add(testTrays[1]);
            else
#endif
                N.EnumWindows((h, l) => { if (N.ClassOf(h) == "Shell_SecondaryTrayWnd") trayAll.Add(h); return true; }, IntPtr.Zero);
            trayCacheReady = true;
        }

        bool TrayCacheValid()
        {
            if (!trayCacheReady) return false;
            if (trayMain != IntPtr.Zero && !N.IsWindow(trayMain)) return false;
            foreach (var t in trayAll) if (!N.IsWindow(t)) return false;
            return true;
        }

        List<IntPtr> Trays()
        {
            if (!TrayCacheValid()) RefreshTrayCache();
            return trayAll;
        }

        string TaskbarMarker { get { return Path.Combine(Program.DataDir, "taskbar.marker"); } }

        // Si el proceso anterior murio sin restaurar (Procesos > Finalizar), devuelve la barra de Windows
        // al arrancar (y tambien en TaskbarCreated). Se ejecuta siempre ANTES de volver a modificar la
        // barra. Entiende el marker v3 ("A|1", "B|<monitor>|...") y los antiguos ("1",
        // "R|idx|l|t|r|b", "S|idx|ex|add|cr|al|fl"). El marker solo se borra cuando toda la
        // restauracion termino bien; si algo fallo se conserva para reintentar.
        void RestoreStaleTaskbar()
        {
            try
            {
                if (!File.Exists(TaskbarMarker)) return;
                string txt = File.ReadAllText(TaskbarMarker);
                IntPtr tray = FindTaskbar();
                if (tray == IntPtr.Zero) { Program.Log("taskbar.marker pendiente: la barra de Windows todavia no existe; se conserva para reintentar"); return; }
                bool restoreAutoHide = txt.Trim() == "1";   // formato muy antiguo: "1" = autohide activo por MacDock
                bool ok = true;
                var trays = Trays().ToList();
                var byDev = new Dictionary<string, IntPtr>();
                foreach (var t in trays) { string d = MonitorDeviceOf(t); if (d != null && !byDev.ContainsKey(d)) byDev[d] = t; }
                foreach (var raw in txt.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    if (line.Length == 0) continue;
                    string[] p = line.Split('|');
                    int idx;
                    try
                    {
                        if (p[0] == "A" && p.Length >= 2 && p[1] == "1") restoreAutoHide = true;
                        else if (p[0] == "B" && p.Length >= 7)
                        {
                            IntPtr h;
                            if (p[1].StartsWith("#"))
                            {
                                if (!int.TryParse(p[1].Substring(1), out idx) || idx < 0 || idx >= trays.Count) continue;
                                h = trays[idx];
                            }
                            else if (!byDev.TryGetValue(p[1], out h)) continue;   // esa barra ya no existe: no hay estilo que deshacer
                            int ex, add; uint cr, fl; byte al;
                            if (!int.TryParse(p[2], out ex) || !int.TryParse(p[3], out add) || !uint.TryParse(p[4], out cr) ||
                                !byte.TryParse(p[5], out al) || !uint.TryParse(p[6], out fl)) { ok = false; continue; }
                            N.SetWindowLong(h, GWL_EXSTYLE, ex);
                            if (add == 0) N.SetLayeredWindowAttributes(h, cr, al, fl);
                        }
                        else if (p[0] == "S" && p.Length >= 7 && int.TryParse(p[1], out idx) && idx < trays.Count)   // v2 por indice
                        {
                            int ex, add; uint cr, fl; byte al;
                            if (!int.TryParse(p[2], out ex) || !int.TryParse(p[3], out add) || !uint.TryParse(p[4], out cr) ||
                                !byte.TryParse(p[5], out al) || !uint.TryParse(p[6], out fl)) { ok = false; continue; }
                            N.SetWindowLong(trays[idx], GWL_EXSTYLE, ex);
                            if (add == 0) N.SetLayeredWindowAttributes(trays[idx], cr, al, fl);
                        }
                        else if (p[0] == "R" && p.Length >= 6 && int.TryParse(p[1], out idx) && idx < trays.Count)
                        {
                            int l, t;
                            if (int.TryParse(p[2], out l) && int.TryParse(p[3], out t))
                                N.SetWindowPos(trays[idx], IntPtr.Zero, l, t, 0, 0, 0x0001 | 0x0004 | 0x0010);
                        }
                    }
                    catch (Exception ex2) { ok = false; Program.Log(ex2); }
                }
                N.ShowWindow(tray, 5);
                if (restoreAutoHide)
                {
                    var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA)); abd.hWnd = tray;
                    int state = (int)N.SHAppBarMessage(4, ref abd);
                    abd.lParam = new IntPtr(state & ~1);
                    N.SHAppBarMessage(10, ref abd);
                }
                markerAutoHide = false;
                if (ok) File.Delete(TaskbarMarker);
                else Program.Log("taskbar.marker: restauracion incompleta; el marker se conserva para reintentar");
            }
            catch { }
        }

        void SetupTaskbar()
        {
            RestoreStaleTaskbar();
            ApplyTaskbarPolicy();
        }

        int TaskbarState(IntPtr tray, int? state = null)
        {
#if L1_TEST
            if (testTrays != null)
            {
                if (state.HasValue) testAppBarState = state.Value;
                return testAppBarState;
            }
#endif
            var data = new N.APPBARDATA { cbSize = Marshal.SizeOf(typeof(N.APPBARDATA)), hWnd = tray };
            if (state.HasValue) data.lParam = new IntPtr(state.Value);
            return (int)N.SHAppBarMessage(state.HasValue ? 10 : 4, ref data);
        }

        void ApplyTaskbarPolicy()
        {
            if (!cfg.HideTaskbar || restored) return;
            var trays = Trays();
            if (trayMain == IntPtr.Zero) return;
            int state = TaskbarState(trayMain);
            if (!haveSavedState)
            {
                savedAutoHide = (state & 1) != 0;
                haveSavedState = true;
            }
            lock (trayStateLock)
            {
                foreach (var tray in trays)
                    if (!trayOriginalVisibility.ContainsKey(tray))
                        trayOriginalVisibility.Add(tray, N.IsWindowVisible(tray));
            }
            if ((state & 1) == 0)
            {
                if (!savedAutoHide) { markerAutoHide = true; WriteMarker(); }
                TaskbarState(trayMain, state | 1);
            }
            HideTaskbarIfShown();
        }

        void UpdateTrayPolicy()
        {
            if (trayWnd != IntPtr.Zero || trayWaitUntil != 0)
            {
                var fg = TrayForeground();
                CheckTrayFlow(fg, N.ClassOf(fg));
            }
            HideTaskbarIfShown();
        }

        void HideTaskbarIfShown()
        {
            if (!cfg.HideTaskbar || restored) return;
            bool blocked = fullApp || trayWnd != IntPtr.Zero || trayWaitUntil != 0;
            bool focusChecked = false;
            foreach (var tray in Trays())
            {
                if (!N.IsWindowVisible(tray)) { LogTrayVisible(tray, false); continue; }
                LogTrayVisible(tray, true);
                if (!blocked && !focusChecked)
                {
                    var fg = TrayForeground();
                    blocked = IsTaskbarWindow(fg) || IsTrayForeground(fg, N.ClassOf(fg));
                    focusChecked = true;
                }
                if (!blocked) HideTray(tray);
            }
        }

        bool IsTaskbarWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
#if L1_TEST
            if (testTrays != null) return hwnd == testTrays[0] || hwnd == testTrays[1];
#endif
            string cls = N.ClassOf(hwnd);
            return cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
        }

        void TaskbarVisibilityEvent(uint ev, IntPtr hwnd)
        {
            if (restored) return;
            if (ev == 0x8003) { LogTrayVisible(hwnd, false); return; }
            LogTrayVisible(hwnd, true, "SHOW");
            TrayEvent("SHOW");
            if (!Trays().Contains(hwnd))
            {
                RefreshTrayCache();
                ApplyTaskbarPolicy();
            }
            if (!N.IsWindowVisible(hwnd)) { LogTrayVisible(hwnd, false); return; }
            UpdateTrayPolicy();
        }

        void RegisterAppBar()
        {
            if (appBarOn) return;
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA));
            abd.hWnd = Handle; abd.uCallbackMessage = appBarMsg;
            N.SHAppBarMessage(0, ref abd);
            appBarOn = true;
            SetAppBarPos();
        }

        void SetAppBarPos()
        {
            if (!appBarOn) return;
            var b = Screen.PrimaryScreen.Bounds;
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA));
            abd.hWnd = Handle; abd.uEdge = 3;
            abd.rc.left = b.Left; abd.rc.right = b.Right; abd.rc.bottom = b.Bottom;
            abd.rc.top = b.Bottom - (int)Math.Ceiling(BottomM + BarH + 2 * s);
            N.SHAppBarMessage(2, ref abd);
            abd.rc.top = abd.rc.bottom - (int)Math.Ceiling(BottomM + BarH + 2 * s);
            N.SHAppBarMessage(3, ref abd);
        }

        void UnregisterAppBar()
        {
            if (!appBarOn) return;
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA)); abd.hWnd = Handle;
            N.SHAppBarMessage(1, ref abd);
            appBarOn = false;
        }

        static bool ShellWindow(string c)
        {
            return c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" ||
                   c == "Windows.UI.Core.CoreWindow" || c == "XamlExplorerHostIslandWindow" || c == "#32768" ||
                   c == "TopLevelWindowForOverflowXamlIsland" || c == "MultitaskingViewFrame" ||
                   c == "ForegroundStaging" || c == "ApplicationManager_DesktopShellWindow" || c == "TaskListThumbnailWnd";
        }

        bool fsCheckQueued;
        N.WinEventProc locProc; IntPtr locHook = IntPtr.Zero; uint locPid;

        // El primer plano puede cambiar a otra ventana del mismo proceso (video, F11) sin EVENT_SYSTEM_FOREGROUND.
        // Un hook de LOCATIONCHANGE limitado al pid en primer plano detecta esos cambios sin temporizadores.
        void InstallLocHook()
        {
            IntPtr fg = N.GetForegroundWindow();
            uint pid = 0;
            if (fg != IntPtr.Zero) N.GetWindowThreadProcessId(fg, out pid);
            if (pid == myPid) pid = 0;
            if (locHook != IntPtr.Zero)
            {
                if (pid == locPid) return;
                try { N.UnhookWinEvent(locHook); } catch { } locHook = IntPtr.Zero;
            }
            locPid = pid;
            if (pid == 0) return;
            locProc = OnLocationChanged;
            locHook = N.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, locProc, pid, 0, 0);
        }

        void OnLocationChanged(IntPtr hk, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj != 0 || child != 0) return;
            // Este hook ya esta limitado al proceso en primer plano: sirve para refrescar la
            // captura de esa ventana sin escuchar los cambios de posicion de todo el sistema.
            try { WindowAnimationManager.OnLocationChanged(hwnd); }
#if DEBUG
            catch (Exception ex) { Program.DebugFailure(ex); }
#else
            catch { }
#endif
        }

        void QueueFullscreenCheck()
        {
            if (fsCheckQueued) return;
            fsCheckQueued = true;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    fsCheckQueued = false;
                    CheckFullscreen();
                }));
            }
            catch { fsCheckQueued = false; }
        }

        void OnWinWatch(uint ev, IntPtr hwnd)
        {
            if (cfg.HideTaskbar && (ev == 0x8002 || ev == 0x8003) && IsTaskbarWindow(hwnd))
            {
                try { BeginInvoke(new Action(() => TaskbarVisibilityEvent(ev, hwnd))); } catch { }
                return;
            }
            if (hwnd == Interlocked.CompareExchange(ref previewHwnd, IntPtr.Zero, IntPtr.Zero))
            {
                uint pid;
                N.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == myPid || (pid == 0 && ev == 0x8001)) return;
            }
            var card = preview;
            bool interaction = ev == 0x0004 || ev == 0x0014; // MENUSTART / SWITCHSTART
            if (card != null && (interaction ||
                ((ev == 0x8000 || ev == 0x8001 || ev == 0x8003 || ev == 0x0016 || ev == 0x0017)
                    && card.AffectsSource(hwnd))))
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (preview != card) return;
                        previewDismissedAt = Cursor.Position;
                        ClosePreview();
                        StartAnim();
                    }));
                }
                catch { }
            }
            if (ev == 0x0003)
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (previewItem != null && (N.GetForegroundWindow() != previewForeground ||
                            FindOverflow(true) != IntPtr.Zero))
                        {
                            previewDismissedAt = Cursor.Position;
                            ClosePreview();
                            StartAnim();
                        }
                        InstallLocHook();
                        UpdateTrayPolicy();
                        QueueFullscreenCheck();
                        WindowAnimationManager.OnForegroundChanged(hwnd);
                    }));
                }
                catch { }
                return;
            }
            if (ev == 0x800B)
            {
                // Cambio de posicion/tamano: refresca la captura de la ventana en primer plano.
                // Es barato y no toca la interfaz, asi que se atiende directamente.
                try { WindowAnimationManager.OnLocationChanged(hwnd); }
#if DEBUG
                catch (Exception ex) { Program.DebugFailure(ex); }
#else
                catch { }
#endif
                return;
            }
            if (ev == 0x000A || ev == 0x000B || ev == 0x0016 || ev == 0x0017 ||
                ev == 0x8000 || ev == 0x8001 || ev == 0x8002 || ev == 0x8003)
            {
                QueueRefreshRunning();
                if (ev == 0x0016 || ev == 0x0017 || ev == 0x8000 || ev == 0x8001 || ev == 0x8002 || ev == 0x8003)
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (cfg.HideTaskbar && (ev == 0x0016 || ev == 0x0017))
                                TrayEvent(ev == 0x0016 ? "MINIMIZE" : "MINIMIZE END");
                            WindowAnimationManager.OnWindowEvent(ev, hwnd);
                        }));
                    }
                    catch { }
                }
            }
        }

        void QueueRefreshRunning()
        {
            if (runRefreshQueued) return;
            runRefreshQueued = true;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    runRefreshQueued = false;
                    RefreshRunning();
                }));
            }
            catch { runRefreshQueued = false; }
        }

        // Pantalla completa: SHQueryUserNotificationState y, de respaldo, la ventana en primer plano
        // que ocupa todo el monitor del dock. Solo se revisa cuando cambia el primer plano (WinEvent).
        void CheckFullscreen()
        {
            bool full = false;
            try
            {
                IntPtr fg = N.GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != Handle && !N.IsIconic(fg) && N.IsWindowVisible(fg))
                {
                    uint pid; N.GetWindowThreadProcessId(fg, out pid);
                    string cls = N.ClassOf(fg);
                    bool skip = pid == myPid || ShellWindow(cls);
                    if (!skip)
                    {
                        string path = N.ProcessPath(pid);
                        if (path.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase)) skip = true;
                    }
                    if (!skip)
                    {
                        int state = 0;
                        bool quns = N.SHQueryUserNotificationState(out state) == 0;
                        bool d3d = quns && (state == 3 || state == 4);       // D3D fullscreen / presentacion
                        bool busy = quns && state == 2;                       // ocupado (juego, video...)
                        var mi = new N.MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(N.MONITORINFO));
                        IntPtr mon = N.MonitorFromWindow(Handle, 2);          // MONITOR_DEFAULTTONEAREST
                        if (mon != IntPtr.Zero && N.GetMonitorInfo(mon, ref mi))
                        {
                            N.RECT r;
                            if (N.GetWindowRect(fg, out r))
                            {
                                int tol = Math.Max(2, (int)(s * 2));
                                bool covers = r.left <= mi.rcMonitor.left + tol && r.top <= mi.rcMonitor.top + tol &&
                                              r.right >= mi.rcMonitor.right - tol && r.bottom >= mi.rcMonitor.bottom - tol;
                                bool caption = (N.GetWindowLong(fg, -16) & 0x00C00000) == 0x00C00000;
                                full = covers && (!caption || busy || d3d);
                            }
                        }
                        if (!full && d3d) full = true;
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            ApplyFullscreen(full);
        }

        void ApplyFullscreen(bool full)
        {
            if (full == fullApp) return;
            fullApp = full;
            UpdateEdgeTimer();
            if (bar != null) bar.SetFull(full);
            if (isla != null) isla.SetFull(full);
            if (full) HideForFullscreen(); else ShowAfterFullscreen();
        }

        void HideForFullscreen()
        {
            ClosePreview();
            if (volumeIndicator != null) volumeIndicator.Dispose();
            try
            {
                ControlCenter.CloseIfOpen();
                peeking = false; leaveSince = DateTime.MaxValue;
                if (!hiddenFull)
                {
                    hiddenFull = true; slide = 0f; slideTarget = 0f; mag = 0f; hoverIdx = -1;
                    fast.Stop();
                    N.SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, 0x0013);   // deja de ser TopMost
                    N.ShowWindow(Handle, 0);
                    idleSince = DateTime.Now;
                }
                if (appBarOn) UnregisterAppBar();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void ShowAfterFullscreen()
        {
            try
            {
                N.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);       // vuelve a ser TopMost
                if (cfg.ReserveSpace) RegisterAppBar();
                if (!(cfg.AutoHide && !cfg.ReserveSpace && Covered())) ShowDock();
                TrayEvent("Salida de pantalla completa");
                ApplyTaskbarPolicy();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        float SlidePx { get { return slide * (BottomM + BarH + 8 * s); } }
        bool DockShown { get { return !hiddenFull && slideTarget == 0f; } }

        // Esconde el dock deslizandolo hacia abajo (como el "ocultar automaticamente" de Mac).
        void HideDock()
        {
            ClosePreview();
            peeking = false;
            if (hiddenFull || slideTarget == 1f) return;
            slideTarget = 1f; StartAnim();
        }

        void ShowDock()
        {
            if (hiddenFull)
            {
                hiddenFull = false; slide = 1f;
                N.ShowWindow(Handle, 8);
                N.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }
            slideTarget = 0f;
            magX = -1f; wasInside = false;
            DoLayout(lastMx, mag);
            StartAnim();
        }

        // Una ventana (que no es el escritorio) toca la zona del dock.
        bool Covered()
        {
            IntPtr fg = N.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == Handle || N.IsIconic(fg) || !N.IsWindowVisible(fg)) return false;
            string c = N.ClassOf(fg);
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" ||
                c == "Windows.UI.Core.CoreWindow" || c == "XamlExplorerHostIslandWindow" || c == "#32768" ||
                c == "TopLevelWindowForOverflowXamlIsland" || c.StartsWith("WindowsForms10")) return false;
            uint pid; N.GetWindowThreadProcessId(fg, out pid);
            if (pid == myPid) return false;
            N.RECT r; N.GetWindowRect(fg, out r);
            float left = winX + all[0].X - PadX, right = winX + all[all.Count - 1].X + all[all.Count - 1].W + PadX;
            float top = winY + BarTop;
            return r.bottom > top && r.top < winY + H && r.right > left && r.left < right;
        }

        // El timer de 120 ms solo hace falta si hay algo que vigilar: auto-ocultar, esquinas o barra.
        void UpdateEdgeTimer()
        {
            if (restored) return;
            bool need = !fullApp && (cfg.HotCorners || cfg.LanzadorEsquina != 0 ||
                (cfg.AutoHide && !cfg.ReserveSpace) || (cfg.MenuBarAutoHide && bar != null));
            if (need) { if (!edge.Enabled) edge.Start(); }
            else if (edge.Enabled) edge.Stop();
        }

        // Cada 120 ms: decide si el dock se ve, se esconde o se asoma al llevar el mouse al borde inferior.
        void EdgeTick(object sender, EventArgs e)
        {
            if (restored || all.Count == 0) return;
            if (fullApp) return;
            if (menuOpen || dragging || stackPopup != null ||
                (preview != null && preview.IsUnderPointer(Cursor.Position))) return;
            if (!fullApp && (cfg.HotCorners || cfg.LanzadorEsquina != 0) &&
                corners.Tick(Screen.PrimaryScreen, bar != null, cfg.HotCorners, cfg.LanzadorEsquina) && launcher == null) ToggleLauncher();
            bool hide = fullApp || (cfg.AutoHide && !cfg.ReserveSpace && Covered());
            Point c = Cursor.Position;
            var b = Screen.PrimaryScreen.Bounds;
            if (bar != null && cfg.MenuBarAutoHide && !fullApp) bar.AutoTick(c, b);
            bool inX = c.X >= winX && c.X <= winX + W;
            float zoneTop = winY + BarTop - (mag > 0.05f ? Ic * (MaxMag - 1f) : 0f) - 10 * s;
            bool overZone = inX && c.Y >= zoneTop;

            if (!hide)
            {
                peeking = false;
                if (!DockShown) ShowDock();
                return;
            }
            if (!DockShown)
            {
                if (inX && c.Y >= b.Bottom - 2) { peeking = true; leaveSince = DateTime.MaxValue; ShowDock(); }
                return;
            }
            if (overZone) { peeking = true; leaveSince = DateTime.MaxValue; return; }
            if (leaveSince == DateTime.MaxValue) { leaveSince = DateTime.Now; return; }
            if ((DateTime.Now - leaveSince).TotalMilliseconds > (peeking ? 600 : 0)) { leaveSince = DateTime.MaxValue; HideDock(); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0219 && (m.WParam == IntPtr.Zero || m.WParam.ToInt64() == 0x0007 ||
                m.WParam.ToInt64() == 0x8000 || m.WParam.ToInt64() == 0x8004)) QueueBatteryReconnect();
            if (m.Msg == 0x001A && winWatchHandler != null && !restored)
            {
                bool enabled = Ui.ClientAreaAnimation;
                if (enabled != animateClientArea)
                {
                    animateClientArea = enabled;
                    foreach (var item in all) item.LaunchAt = DateTime.MinValue;
                    SyncAnimConfig();
                    if (!hiddenFull) StartAnim();
                }
            }
            if (m.Msg == 0x02B1)
            {
                int action = m.WParam.ToInt32();
                if (action == 7 || action == 8)
                {
                    sessionLocked = action == 7;
                    if (sessionLocked)
                    {
                        volumeEpoch++;
                        volumeKeys.Clear();
                        if (volumeIndicator != null) volumeIndicator.Dispose();
                    }
                }
            }
            if (m.Msg == 0x02B1 || m.Msg == 0x02E0 || m.Msg == 0x007E)
            {
                previewDismissedAt = Cursor.Position;
                ClosePreview();
                if (m.Msg == 0x02E0 && IsHandleCreated && !restored)
                    BeginInvoke(new Action(RefreshDisplay));
            }
            if (m.Msg == 0x0113 && m.WParam.ToInt64() == (long)PreviewTimerId.ToUInt64())
            {
                if (previewHover)
                {
                    long remaining = previewDeadline - Stopwatch.GetTimestamp();
                    if (remaining <= 0) ShowPreview();
                    else if (N.SetTimer(Handle, PreviewTimerId,
                        (uint)Math.Max(10, (remaining * 1000 + Stopwatch.Frequency - 1) / Stopwatch.Frequency),
                        IntPtr.Zero) == UIntPtr.Zero) ClosePreview();
                }
                return;
            }
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 7) { Spotlight.Toggle(light, s); return; }
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == LauncherKeyId && launcherKeyRegistered)
            { ToggleLauncher(); return; }
            if (m.Msg == 0x0312 && volumeRegistered)
            {
                int index = m.WParam.ToInt32() - VolumeKeyBase;
                if (index >= 0 && index < 3 && ((m.LParam.ToInt64() >> 16) & 0xffff) == 0xAD + index)
                {
                    if (!sessionLocked && volumeKeys.Count < 8) volumeKeys.Enqueue(index == 0 ? 0 : index == 1 ? -1 : 1);
                    ProcessVolumeKey();
                    return;
                }
            }
            if (msgFinder != 0 && m.Msg == msgFinder) { Finder.OpenOrFocus(light, s); return; }
            if (msgSpot != 0 && m.Msg == msgSpot) { Spotlight.Toggle(light, s); return; }
            if (msgTrim != 0 && m.Msg == msgTrim)
            {
                Program.TrimMemory();
                return;
            }
            if (m.Msg == WinTapMessage && cfg != null && cfg.LanzadorTeclaWin && !restored)
            {
                switch (m.WParam.ToInt32())
                {
                    case 1:
                        if (cfg.Diagnostico) Program.Log("Win: toque solo #" + ++winSoloCount);
                        if (!sessionLocked && !fullApp && !SysToggles.GetDnd()) ToggleLauncher();
                        break;
                    case 2:
                        if (cfg.Diagnostico) Program.Log("Win: cancelado por atajo #" + ++winShortcutCount);
                        break;
                    case 3:
                        if (cfg.Diagnostico) Program.Log("Win: no se pudo enmascarar Inicio.");
                        break;
                }
                return;
            }
            if (m.Msg == appBarMsg && appBarMsg != 0)
            {
                if (m.WParam.ToInt32() == 1) SetAppBarPos();
            }
            else if (m.Msg == taskbarCreatedMsg && taskbarCreatedMsg != 0)
            {
                BeginInvoke(new Action(() =>
                {
                    if (restored) return;
                    TrayEvent("TaskbarCreated");
                    DiscardTrayState();
                    if (!haveSavedState) RestoreStaleTaskbar();
                    if (appBarOn) { appBarOn = false; RegisterAppBar(); }
                    if (bar != null) bar.ReRegister();
                    ApplyTaskbarPolicy();
                }));
            }
            else if (m.Msg == 0x0011 || m.Msg == 0x0016)
            {
                SafeRestore();
            }
            base.WndProc(ref m);
        }

        // HWND del dock cacheado para el camino critico: CriticalRestore nunca accede a la
        // propiedad Handle (puede crear el handle o colgarse desde un hilo que no es de UI).
        IntPtr cachedHwnd;
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            cachedHwnd = Handle;
            if (cfg != null && !restored && cfg.VolumeHud && !SetVolumeHud(true))
            {
                cfg.VolumeHud = false;
                cfg.Save();
            }
        }

        // Restauraciones criticas, seguras desde cualquier hilo (ProcessExit / UnhandledException):
        // solo P/Invoke directos y datos cacheados con antelacion (HWND del dock, HWND de las barras
        // en trayMain/trayAll, estado original del autohide en savedAutoHide). No toca formularios,
        // controles, timers ni propiedades de WinForms; no enumera ventanas. Cada paso va en su
        // propio try/catch y se ignora su error. Idempotente via Interlocked: estado 2 = completa;
        // si algo falla vuelve a 0 para permitir reintentar la restauracion incompleta.
        int criticalState;
        public void CriticalRestore()
        {
            if (System.Threading.Interlocked.CompareExchange(ref criticalState, 1, 0) != 0) return;
            bool ok = true;
            try { if (!TrayCritical()) ok = false; } catch { ok = false; }
            try { DisplayBrightness.RestoreGamma(); } catch { ok = false; }
            try { if (cachedHwnd != IntPtr.Zero) UnregisterHotKey(cachedHwnd, 7); } catch { ok = false; }
            try { if (volumeRegistered) ReleaseVolumeKeys(cachedHwnd); } catch { ok = false; }
            try { if (locHook != IntPtr.Zero) { N.UnhookWinEvent(locHook); locHook = IntPtr.Zero; } } catch { ok = false; }
            try { if (trayShowHook != IntPtr.Zero) { N.UnhookWinEvent(trayShowHook); trayShowHook = IntPtr.Zero; } } catch { ok = false; }
            try { if (trayHideHook != IntPtr.Zero) { N.UnhookWinEvent(trayHideHook); trayHideHook = IntPtr.Zero; } } catch { ok = false; }
            try { if (!UnregisterAppBarCritical()) ok = false; } catch { ok = false; }
            criticalState = ok ? 2 : 0;
        }

        // Devuelve la barra de Windows desde el camino critico, con datos cacheados (sin Trays()).
        bool TrayCritical()
        {
            bool ok = true;
            // estilos guardados por barra: datos ya cacheados, solo se comprueba que el HWND siga vivo
            lock (trayStateLock)
            {
                bool styled = trayStates.Count != 0;
                foreach (var t in trayStates)
                {
                    if (!t.Styled) continue;
                    try
                    {
                        if (!N.IsWindow(t.H)) continue;
                        N.SetWindowLong(t.H, GWL_EXSTYLE, t.Ex);
                        if (!t.AddedLayered) N.SetLayeredWindowAttributes(t.H, t.CrKey, t.Alpha, t.Flags);
                    }
                    catch { ok = false; }
                }
                trayStates.Clear();
                if (styled) WriteMarker();
            }
            try { RestoreTaskbarPolicy(); } catch { ok = false; }
            return ok;
        }

        void RestoreTaskbarPolicy()
        {
            if (!haveSavedState) return;
            var main = FindTaskbar();
            if (main != IntPtr.Zero)
            {
                int state = TaskbarState(main), original = savedAutoHide ? state | 1 : state & ~1;
                if (state != original) TaskbarState(main, original);
                if ((TaskbarState(main) & 1) != (original & 1))
                    throw new InvalidOperationException("No se pudo restaurar el auto-ocultamiento de Windows.");
            }
            lock (trayStateLock)
            {
                foreach (var item in trayOriginalVisibility)
                    if (N.IsWindow(item.Key) && N.IsWindowVisible(item.Key) != item.Value)
                    {
                        N.ShowWindow(item.Key, item.Value ? 8 : 0);
                        if (N.IsWindowVisible(item.Key) != item.Value)
                            throw new InvalidOperationException("No se pudo restaurar la visibilidad de la barra de tareas.");
                    }
            }
            if (main != IntPtr.Zero && markerAutoHide)
            {
                markerAutoHide = false;
                WriteMarker();
            }
        }

        bool UnregisterAppBarCritical()
        {
            if (!appBarOn) return true;
            IntPtr h = cachedHwnd;
            if (h == IntPtr.Zero || !N.IsWindow(h)) { appBarOn = false; return true; }
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA)); abd.hWnd = h;
            N.SHAppBarMessage(1, ref abd);
            appBarOn = false;
            return true;
        }

        // Cierre normal en el hilo de interfaz: formularios, recursos y todo lo de WinForms.
        public void SafeRestore()
        {
            if (restored) return;
            restored = true;
            ClosePreview();
            try { AnimOpenStop(); } catch { }
            try { slow.Stop(); fast.Stop(); edge.Stop(); } catch { }
            if (winWatchHandler != null) { try { WinWatch.Remove(winWatchHandler); } catch { } winWatchHandler = null; }
            if (prefHandler != null) { try { SystemEvents.UserPreferenceChanged -= prefHandler; } catch { } prefHandler = null; }
            if (dispHandler != null) { try { SystemEvents.DisplaySettingsChanged -= dispHandler; } catch { } dispHandler = null; }
            if (powerHandler != null) { try { SystemEvents.PowerModeChanged -= powerHandler; } catch { } powerHandler = null; }
            try { if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; } } catch { }
            try { if (pinWatcher != null) { pinWatcher.EnableRaisingEvents = false; pinWatcher.Dispose(); pinWatcher = null; } } catch { }
            if (locHook != IntPtr.Zero) { try { N.UnhookWinEvent(locHook); } catch { } locHook = IntPtr.Zero; }
            StopTrayWatch(); StopTrayEnd(); trayWnd = IntPtr.Zero;
            RestoreTrayHiding();
            if (trayWait != null) { try { trayWait.Stop(); trayWait.Dispose(); } catch { } trayWait = null; }
            if (trayPos != null) { try { trayPos.Stop(); trayPos.Dispose(); } catch { } trayPos = null; }
            if (loweredRefresh) RestoreRefresh();
            try { nap.WakeAll(); } catch { }
            try { StopMacFeatures(); } catch { }
            try { if (bar != null) { bar.Close(); bar = null; } } catch { }
            try { if (isla != null) { isla.Close(); isla.Dispose(); isla = null; } } catch { }
            try { UnregisterAppBar(); } catch { }
            try { RestoreTaskbarPolicy(); } catch (Exception ex) { Program.Log(ex); }
            DisposeCanvas();
            DisposeRenderCache();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { if (cfg.Diagnostico) DiagFlush("cierre"); } catch { }
            SafeRestore();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                closingDock = true;
                SetBatteryHub(false);
                ClosePreview();
                if (isla != null) { isla.Dispose(); isla = null; }
                if (stackPopup != null) { stackPopup.Dispose(); stackPopup = null; }
                if (peripheralPopup != null) { peripheralPopup.Dispose(); peripheralPopup = null; }
                if (launcher != null) { launcher.Dispose(); launcher = null; }
                StackPopup.ClearSharedIcons();
            }
            base.Dispose(disposing);
        }
    }
}
