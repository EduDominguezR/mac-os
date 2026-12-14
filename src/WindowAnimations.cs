// WindowAnimations.cs � MacDock: motor central de animaciones de ventana inspiradas en macOS.
// Tres efectos independientes: Apertura Scale, Minimizacion Genie, Cierre Scale+Fade.
// C# 5 / .NET Framework 4 / x64. Sin dependencias nuevas.
//
// ARQUITECTURA:
//   WindowAnimationManager � singleton central que gestiona capturas, overlays, timers y estado.
//   WindowAnimationConfig  � configuracion sincronizada con Config (AnimVentanas, AnimAbrirScale,
//                            AnimMinimizarGenie, AnimCerrarScale).
//   AnimOverlay            � formulario superpuesto click-through sin foco ni Alt+Tab.
//   AnimState              � estado de una animacion activa (una por HWND y generacion).
//
// RESTRICCIONES RESPETADAS:
//   - No modifica ventanas externas (tamano, estilos, transparencia, estado).
//   - No usa SetParent sobre ventanas externas.
//   - No inyecta DLL.
//   - No usa Application.DoEvents().
//   - Timer compartido ~16 ms solo mientras hay animaciones activas.
//   - Maximas 2 animaciones simultaneas.
//   - Captura en segundo plano, dibujo en hilo de UI.
//   - Si la captura o el overlay no son limpios, cancela y deja que Windows opere normalmente.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // -------------------------------------------------------------------------
    // Configuracion de animaciones
    // -------------------------------------------------------------------------
    class WindowAnimationConfig
    {
        public bool AnimVentanas    = false;   // interruptor general (apagado por defecto)
        public bool AnimAbrirScale  = true;    // apertura scale
        public bool AnimMinGenie    = true;    // minimizacion genie
        public int AnimGenieVel = -1;
        public int GenieDurationMs
        {
            get { return DurationForGenie(AnimGenieVel); }
        }

        internal static int DurationForGenie(int speed)
        {
            switch (speed)
            {
                case 0: return 500;
                case 1: return 350;
                case 2: return 250;
                default: return 290;
            }
        }
        public bool AnimCerrarScale = true;    // cierre scale+fade
        public bool Diagnostico     = false;   // logs temporales del motor
        public bool ClientAreaAnimation = true;

        public bool AbrirEnabled   { get { return AnimVentanas && AnimAbrirScale;  } }
        public bool GenieEnabled   { get { return AnimVentanas && AnimMinGenie;    } }
        public bool CerrarEnabled  { get { return AnimVentanas && AnimCerrarScale; } }
    }

    // -------------------------------------------------------------------------
    // Tipo de animacion
    // -------------------------------------------------------------------------
    enum AnimKind { Open, Genie, Close }

    static class AnimationShape
    {
        internal const int OpenDuration = 200, CloseDuration = 160;
        const float OpenStart = 0.88f, CloseEnd = 0.92f, OpenAlphaStart = 210f;

        internal static float ScaleAt(bool opening, float t)
        {
            float ease = EaseOut(t);
            return opening ? OpenStart + (1f - OpenStart) * ease : 1f - (1f - CloseEnd) * ease;
        }

        internal static byte AlphaAt(bool opening, float t)
        {
            float ease = EaseOut(t);
            return opening ? (byte)(OpenAlphaStart + (255 - OpenAlphaStart) * ease) : (byte)(255 * (1f - ease));
        }

        internal static Rectangle Scale(Rectangle bounds, float scale)
        {
            int w = Math.Max(1, (int)(bounds.Width * scale));
            int h = Math.Max(1, (int)(bounds.Height * scale));
            return new Rectangle((bounds.Width - w) / 2, (bounds.Height - h) / 2, w, h);
        }

        internal static RectangleF GenieSegment(int width, int height, Point target, int index, int count, float progress)
        {
            const float iconWidth = 60f;
            float heightPerStrip = (float)height / count;
            float stripProgress = Math.Min(1f, progress + (1f - progress) * ((float)index / count));
            float remaining = 1f - stripProgress;
            float w = Math.Max(1f, width * remaining + iconWidth * stripProgress);
            float y = index * heightPerStrip;
            float top = y * remaining + target.Y * stripProgress;
            float bottom = (y + heightPerStrip) * remaining + target.Y * stripProgress;
            return new RectangleF(target.X - w / 2f, top, w, bottom <= top ? 1f : bottom - top);
        }

        internal static float EaseOut(float t)
        {
            float u = 1f - t;
            return 1f - u * u;
        }

        internal static float EaseInOut(float t)
        {
            return (float)(0.5 - 0.5 * Math.Cos(Math.PI * t));
        }
    }

    // -------------------------------------------------------------------------
    // Estado de una animacion activa
    // -------------------------------------------------------------------------
    class AnimState : IDisposable
    {
        public IntPtr   Hwnd;
        public uint     Pid;
        public long     Generation;   // para detectar reutilizacion de HWND
        public AnimKind Kind;
        public Stopwatch Clock;      // tiempo monotono: no depende del reloj del sistema
        public bool     Finished;

        // Para Genie: destino en pantalla (centro del icono del dock)
        public Point    GenieTarget;
        public bool     GenieFallback;
        public int      GenieDurationMs;

        // Overlay y bitmap de la animacion
        public AnimOverlay Overlay;
        public Bitmap      Snapshot;   // captura de la ventana; propiedad de AnimState

        // Dimensiones originales de la ventana al iniciar la animacion
        public Rectangle OrigBounds;

        public void Dispose()
        {
            try { if (Overlay  != null) { Overlay.SafeClose(); Overlay = null; } } catch { }
            try { if (Snapshot != null) { Snapshot.Dispose(); Snapshot = null; } } catch { }
            try { if (Clock    != null) { Clock.Stop(); Clock = null; } } catch { }
        }
    }

    // -------------------------------------------------------------------------
    // Metadatos de elegibilidad calculados al capturar (clase, estilos, PID...).
    // Se guardan con el snapshot para poder clasificar un cierre cuando la ventana
    // ya no es visible y no se puede volver a consultar.
    // -------------------------------------------------------------------------
    class WinMeta
    {
        public bool   Eligible;
        public bool   HasCaption;
        public bool   HasOwner;
        public bool   Fullscreen;
        public bool   Popup;
        public string Class = "";
        public string Reason = "";
    }

    // -------------------------------------------------------------------------
    // Cierre pendiente: copia del snapshot tomada al ocultarse/destruirse la
    // ventana. Se confirma a los ~80 ms o cuando el HWND deja de existir.
    // -------------------------------------------------------------------------
    class PendingClose
    {
        public IntPtr    Hwnd;
        public long      Gen;
        public uint      Pid;
        public Rectangle Bounds;
        public Bitmap    Image;
        public AnimOverlay Overlay;    // preview mostrado desde el HIDE (evita el hueco)
        public DateTime  At;
        public bool      FromHide;
    }

    // -------------------------------------------------------------------------
    // Formulario overlay: click-through, sin foco, sin Alt+Tab, sin activacion
    // -------------------------------------------------------------------------
    class AnimOverlay : Form
    {
        // Usamos UpdateLayeredWindow para transparencia por pixel
        const int WS_EX_LAYERED    = 0x80000;
        const int WS_EX_TRANSPARENT= 0x20;
        const int WS_EX_NOACTIVATE = 0x8000000;
        const int WS_EX_TOOLWINDOW = 0x80;
        const int WS_EX_TOPMOST    = 0x8;

        bool _closed;
        readonly RenderSurface surface = new RenderSurface(true);

        public AnimOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition   = FormStartPosition.Manual;
            ShowInTaskbar   = false;
            BackColor       = Color.Black;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE |
                              WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        internal Graphics BeginFrame(Rectangle bounds)
        {
            if (_closed) return null;
            var frame = surface.Prepare(bounds.Width, bounds.Height);
            if (frame == null) return null;
            frame.InterpolationMode = InterpolationMode.HighQualityBicubic;
            frame.SmoothingMode = SmoothingMode.HighQuality;
            frame.PixelOffsetMode = PixelOffsetMode.HighQuality;
            frame.Clear(Color.Transparent);
            return frame;
        }

        internal bool Present(Rectangle bounds, byte alpha)
        {
            return !_closed && surface.Present(this, bounds.X, bounds.Y, alpha);
        }

        internal void UpdateFrame(Bitmap bmp, Rectangle bounds, byte alpha)
        {
            var frame = BeginFrame(bounds);
            if (frame == null || bmp == null) return;
            frame.DrawImage(bmp, new Rectangle(Point.Empty, bounds.Size));
            Present(bounds, alpha);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) surface.Dispose();
            base.Dispose(disposing);
        }

        public void SafeClose()
        {
            if (_closed) return;
            _closed = true;
            try { Hide(); }  catch { }
            try { Close(); } catch { }
            try { Dispose(); } catch { }
        }
    }

    // -------------------------------------------------------------------------
    // WindowAnimationManager � singleton central
    // -------------------------------------------------------------------------
    static partial class WindowAnimationManager
    {
        // ----- API adicional necesaria -----
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out N.RECT val, int size);
        [DllImport("user32.dll")]
        static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
        [DllImport("user32.dll")]
        static extern IntPtr GetWindowDC(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")]
        static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")]
        static extern bool GetClientRect(IntPtr hwnd, out N.RECT rect);
        [DllImport("gdi32.dll")]
        static extern bool StretchBlt(IntPtr hdcDest, int nXOriginDest, int nYOriginDest, int nWidthDest, int nHeightDest, IntPtr hdcSrc, int nXOriginSrc, int nYOriginSrc, int nWidthSrc, int nHeightSrc, uint dwRop);
        [DllImport("gdi32.dll")]
        static extern int SetStretchBltMode(IntPtr hdc, int iStretchMode);
        [DllImport("gdi32.dll")]
        static extern bool GdiFlush();
        [DllImport("gdi32.dll")]
        static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint rop);
        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hwnd, int idx);
        [StructLayout(LayoutKind.Sequential)]
        struct WindowPlacement
        {
            public int Length, Flags, ShowCommand;
            public N.POINT MinPosition, MaxPosition;
            public N.RECT Normal;
        }
        [DllImport("user32.dll")]
        static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);
        const uint SRCCOPY = 0x00CC0020;
        const int HALFTONE = 4;

        const int DWMWA_CLOAKED          = 14;
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        const int GWL_STYLE              = -16;
        const int GWL_EXSTYLE            = -20;
        const int WS_CHILD               = 0x40000000;
        const int WS_POPUP               = unchecked((int)0x80000000);
        const int WS_CAPTION             = 0x00C00000;
        const int WS_EX_TOOLWINDOW       = 0x80;
        const int WS_EX_TRANSPARENT      = 0x20;
        const int WS_EX_NOACTIVATE       = 0x8000000;
        static readonly uint _myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        const int MAX_CONCURRENT         = 2;
        const int TIMER_INTERVAL_MS      = 16;

        // Segmentos Genie
        const int   GENIE_SEGMENTS     = 30;
        // Cache de captura: tamano maximo y tiempo maximo de reutilizacion (ms)
        const int   SNAP_MAX_W         = 1920;
        const int   SNAP_MAX_H         = 1080;
        const int   SNAP_MAX_AGE_MS     = 10000;
        const int   OPEN_WAIT_MS        = 120;
        const double SNAP_REFRESH_MS   = 500.0;   // refresco maximo con la misma ventana

        // ----- Estado global -----
        static readonly object _lock = new object();
        static WindowAnimationConfig _cfg = new WindowAnimationConfig();
        static readonly List<AnimState> _active = new List<AnimState>(MAX_CONCURRENT);
        static System.Windows.Forms.Timer _timer;
        static readonly HashSet<System.Windows.Forms.Timer> _deferredTimers = new HashSet<System.Windows.Forms.Timer>();
        static Control _uiControl;   // cualquier control del hilo de UI para BeginInvoke

        // ----- Cache de captura de la ventana de primer plano -----
        static IntPtr   _snapHwnd;
        static uint     _snapPid;
        static RenderSurface _snapSurface = new RenderSurface(true);
        static Bitmap   _snapBmp;
        static long _snapAt;
        static Rectangle _snapBounds;
        static long     _snapGen;
        static WinMeta  _snapMeta;
        static bool _snapMaximized;

        sealed class PendingOpen
        {
            internal uint Pid;
            internal long Gen, Started;
            internal System.Windows.Forms.Timer Timer;
            internal bool Posted;
        }
        static readonly Dictionary<IntPtr, PendingOpen> _pendingOpen = new Dictionary<IntPtr, PendingOpen>();

        // Cierres pendientes de confirmar (HWND -> copia del snapshot + metadatos)
        static readonly Dictionary<IntPtr, PendingClose> _pendingClose = new Dictionary<IntPtr, PendingClose>();
        const int PENDING_CLOSE_MS  = 400;      // confirmacion de cierre: si sigue viva (bandeja) se cancela
        const int PENDING_MAX_MS    = 3000;    // vida maxima de una entrada

        // Contador de generacion por HWND (para detectar reutilizacion)
        static readonly Dictionary<IntPtr, long> _generations = new Dictionary<IntPtr, long>();
        static long _genCounter;

        // Seguimiento para distinguir minimizacion de cierre
        // hwnd -> tiempo del ultimo MINIMIZESTART
        static readonly Dictionary<IntPtr, DateTime> _minimizeStart = new Dictionary<IntPtr, DateTime>();

        // Thread de captura: solo existe mientras AnimVentanas esta activo.
        static Thread _captureThread;
        static volatile int _captureGen;
        static AutoResetEvent _captureRequest;
        static int _captureWorkers;
        static IntPtr _captureTarget;                 // peticion puntual (show/location)
        static IntPtr _foreground;                    // ultima ventana en primer plano
        static bool   _fgEligible;                    // elegibilidad cacheada de _foreground
        static int    _fgRetries;                     // reintentos de elegibilidad al arrancar
        const int     FG_MAX_RETRIES = 6;
        static DateTime _lastCaptureAt = DateTime.MinValue;

        // Referencia al Dock para obtener info de iconos
        static Func<IntPtr, uint, Point?> _getIconCenter;   // hwnd,pid -> punto central del icono en pantalla
        static Func<Rectangle, Point> _getFallbackTarget;

        // -------------------------------------------------------------------------
        // Inicializacion y configuracion
        // -------------------------------------------------------------------------
        public static void Init(Control uiControl, Func<IntPtr, uint, Point?> getIconCenter, Func<Rectangle, Point> getFallbackTarget)
        {
            _uiControl      = uiControl;
            _getIconCenter  = getIconCenter;
            _getFallbackTarget = getFallbackTarget;
            // El hilo de captura no se crea aqui: ApplyConfig lo arranca solo si AnimVentanas
            // esta activo, y lo detiene al desactivarlo.
        }

        public static WindowAnimationConfig Config { get { return _cfg; } }

        public static void ApplyConfig(WindowAnimationConfig cfg)
        {
            lock (_lock)
            {
                _cfg = cfg;
                if (!NeedsForegroundSnapshot(cfg)) DropSnapshot();
            }
            if (cfg.AnimVentanas && cfg.ClientAreaAnimation)
            {
                StartCaptureThread();
                // Sembrar el primer plano actual para no depender de un cambio de ventana.
                IntPtr fg = N.GetForegroundWindow();
                if (fg != IntPtr.Zero && NeedsForegroundSnapshot(cfg))
                {
                    _foreground = fg;
                    _fgEligible = false;
                    _fgRetries = 0;
                    try { _fgEligible = EvaluateWindow(fg).Eligible; }
#if DEBUG
                    catch (Exception ex) { Program.DebugFailure(ex); }
#else
                    catch { }
#endif
                    if (_fgEligible) RequestCapture(fg);
                }
                WakeCapture();
            }
            else
            {
                StopCaptureThread();
                CancelAll();
                lock (_lock) { DropSnapshot(); _foreground = IntPtr.Zero; _fgEligible = false; }
            }
            LogLifecycle("config");
        }

        public static void Shutdown()
        {
            CancelAll();
            StopCaptureThread();
            lock (_lock) { DropSnapshot(); _foreground = IntPtr.Zero; _fgEligible = false; }
            LogLifecycle("cierre");
        }

        static void LogLifecycle(string action)
        {
            if (!_cfg.Diagnostico) return;
            lock (_lock)
            {
                Program.Log("Anim: " + action + " hiloCaptura=" + _captureWorkers +
                    " timers=" + ((_timer != null ? 1 : 0) + _deferredTimers.Count) +
                    " snapshot=" + (_snapBmp != null ? 1 : 0) + " overlays=" + (_active.Count + _pendingClose.Count));
            }
        }

        static bool NeedsForegroundSnapshot(WindowAnimationConfig cfg)
        {
            return cfg.ClientAreaAnimation && (cfg.GenieEnabled || cfg.CerrarEnabled);
        }

        static void Omitted(string effect, IntPtr hwnd, string reason)
        {
            if (_cfg.Diagnostico)
                Program.Log("Anim: " + effect + " omitida hwnd=" + hwnd + " cls=" + N.ClassOf(hwnd) + " motivo=" + reason);
        }

        // -------------------------------------------------------------------------
        // Punto de entrada: evento de WinWatch
        // -------------------------------------------------------------------------
        // Llamar desde el hilo de UI (via BeginInvoke) con el evento y el HWND.
        public static void OnWindowEvent(uint ev, IntPtr hwnd)
        {
            try
            {
                var cfg = _cfg;
                if (!cfg.AnimVentanas) return;
                if (hwnd == IntPtr.Zero) return;
                if (!cfg.ClientAreaAnimation)
                {
                    if (cfg.AbrirEnabled && (ev == 0x8002 || ev == 0x0017)) Omitted("apertura", hwnd, "ClientAreaAnimation=0");
                    if (cfg.GenieEnabled && ev == 0x0016) Omitted("minimización", hwnd, "ClientAreaAnimation=0");
                    if (cfg.CerrarEnabled && ev == 0x8003) Omitted("cierre", hwnd, "ClientAreaAnimation=0");
                    return;
                }

                switch (ev)
                {
                    // Apertura / restauracion
                    case 0x8002:   // EVENT_OBJECT_SHOW
                        CancelPendingClose(hwnd);          // reaparecer cancela un cierre pendiente
                        if (!N.IsIconic(hwnd)) { lock (_lock) { _minimizeStart.Remove(hwnd); } }
                        if (cfg.AbrirEnabled) HandleShow(hwnd);
                        break;
                    case 0x0017:   // EVENT_SYSTEM_MINIMIZEEND (restaurar)
                        CancelPendingClose(hwnd);
                        lock (_lock) { _minimizeStart.Remove(hwnd); }
                        if (cfg.AbrirEnabled) HandleShow(hwnd);
                        break;

                    // Minimizacion
                    case 0x0016:   // EVENT_SYSTEM_MINIMIZESTART
                        // Registrar que esta ventana inicio minimizacion
                        lock (_lock) { _minimizeStart[hwnd] = DateTime.UtcNow; }
                        CancelPendingClose(hwnd);
                        CancelOpen(hwnd);
                        if (cfg.GenieEnabled) HandleMinimize(hwnd);
                        break;

                    // Cierre / destruccion
                    case 0x8003:   // EVENT_OBJECT_HIDE
                        CancelOpen(hwnd);
                        if (cfg.CerrarEnabled) HandleHide(hwnd);
                        break;
                    case 0x8001:   // EVENT_OBJECT_DESTROY
                        HandleDestroy(hwnd);
                        break;
                    case 0x8000:   // EVENT_OBJECT_CREATE
                        // El HWND puede reutilizarse: una creacion invalida pendientes
                        CancelPendingClose(hwnd);
                        CancelOpen(hwnd);
                        ForgetGeneration(hwnd);
                        break;
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // -------------------------------------------------------------------------
        // Primer plano y cambios de geometria adelantan el refresco periodico.
        // -------------------------------------------------------------------------
        public static void OnForegroundChanged(IntPtr hwnd)
        {
            _foreground = hwnd;
            _fgEligible = false;
            _fgRetries  = 0;
            if (hwnd != IntPtr.Zero && NeedsForegroundSnapshot(_cfg))
            {
                WinMeta m = null;
                try { m = EvaluateWindow(hwnd); }
#if DEBUG
                catch (Exception ex) { Program.DebugFailure(ex); }
#else
                catch { }
#endif
                _fgEligible = m != null && m.Eligible;
                if (_fgEligible) RequestCapture(hwnd);
            }
            WakeCapture();
        }

        // Cambio de posicion/tamano de una ventana (EVENT_OBJECT_LOCATIONCHANGE).
        public static void OnLocationChanged(IntPtr hwnd)
        {
            if (!NeedsForegroundSnapshot(_cfg)) return;
            if (hwnd == IntPtr.Zero || hwnd != _foreground || !_fgEligible) return;
            RequestCapture(hwnd);
        }

        static void RequestCapture(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            lock (_lock)
            {
                if (_captureRequest == null) return;
                _captureTarget = hwnd;
                _captureRequest.Set();
            }
        }

        static void WakeCapture()
        {
            lock (_lock) { if (_captureRequest != null) _captureRequest.Set(); }
        }

        static void StartCaptureThread()
        {
            lock (_lock)
            {
                if (_captureThread != null) return;
                int gen = ++_captureGen;
                var signal = new AutoResetEvent(false);
                _captureRequest = signal;
                _captureThread = new Thread(() =>
                {
                    try { CaptureLoop(gen, signal); }
                    finally
                    {
                        lock (_lock)
                        {
                            _captureWorkers--;
                            if (_captureThread == Thread.CurrentThread)
                            {
                                _captureThread = null;
                                _captureRequest = null;
                            }
                            signal.Dispose();
                        }
                        LogLifecycle("hilo terminado");
                    }
                }) { IsBackground = true, Name = "MacDock-Capture", Priority = ThreadPriority.BelowNormal };
                _captureWorkers++;
                _captureThread.Start();
            }
        }

        static void StopCaptureThread()
        {
            lock (_lock)
            {
                _captureGen++;
                _captureTarget = IntPtr.Zero;
                if (_captureRequest != null) _captureRequest.Set();
                _captureRequest = null;
                _captureThread = null;
            }
        }

        // Una ventana puede cambiar su contenido sin cambiar de posicion o de foco.
        // Se conserva una copia reciente para los eventos que llegan despues de ocultarla.
        static void CaptureLoop(int gen, AutoResetEvent signal)
        {
            while (gen == _captureGen)
            {
                IntPtr target;
                lock (_lock)
                {
                    if (gen != _captureGen) break;
                    target = _captureTarget;
                    _captureTarget = IntPtr.Zero;
                }

                bool active  = _cfg.AnimVentanas;
                bool overlay = AnyOverlayActive();
                if (target != IntPtr.Zero && active && !overlay)
                {
                    bool ok = false;
                    try { ok = CaptureWindow(target, gen); }
#if DEBUG
                    catch (Exception ex) { Program.DebugFailure(ex); }
#else
                    catch { }
#endif
                    if (gen == _captureGen && target == _foreground)
                    {
                        _lastCaptureAt = DateTime.UtcNow;
                        _fgEligible = ok;
                        if (ok) _fgRetries = 0;
                    }
                }

                int wait = Timeout.Infinite;
                if (active && overlay)
                    wait = 200;                       // reanudar en cuanto termine el overlay
                else if (NeedsForegroundSnapshot(_cfg) && _foreground != IntPtr.Zero)
                {
                    if (_fgEligible)
                    {
                        int since = _lastCaptureAt == DateTime.MinValue
                                    ? int.MaxValue
                                    : (int)(DateTime.UtcNow - _lastCaptureAt).TotalMilliseconds;
                        if (since >= (int)SNAP_REFRESH_MS)
                        {
                            // El refresco periodico de la ventana usa SNAP_REFRESH_MS.
                            lock (_lock)
                            {
                                if (gen != _captureGen) break;
                                if (_captureTarget == IntPtr.Zero) _captureTarget = _foreground;
                            }
                            continue;
                        }
                        wait = Math.Max(10, (int)SNAP_REFRESH_MS - since);
                    }
                    else if (_fgRetries < FG_MAX_RETRIES)
                    {
                        // La ventana pudo no estar lista al llegar el evento (sin tamano, sin
                        // mostrar): se reintenta unas pocas veces y luego se duerme sin plazo.
                        _fgRetries++;
                        lock (_lock)
                        {
                            if (gen != _captureGen) break;
                            if (_captureTarget == IntPtr.Zero) _captureTarget = _foreground;
                        }
                        wait = 500;
                    }
                }

                signal.WaitOne(wait);
            }
        }

        static bool CaptureWindow(IntPtr hwnd, int gen)
        {
            if (!N.IsWindow(hwnd) || !N.IsWindowVisible(hwnd) || N.IsIconic(hwnd)) return false;

            // Comprobar que no esta cloaked
            int cloaked = 0;
            DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
            if (cloaked != 0) return false;

            // Obtener limites en el mismo espacio de coordenadas que este proceso.
            // GetWindowRect respeta el DPI virtualizado; DWM puede devolver pixeles fisicos.
            N.RECT wr;
            Rectangle bounds;
            if (N.GetWindowRect(hwnd, out wr))
                bounds = new Rectangle(wr.left, wr.top, wr.right - wr.left, wr.bottom - wr.top);
            else
            {
                N.RECT fr;
                if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out fr, Marshal.SizeOf(typeof(N.RECT))) != 0) return false;
                bounds = new Rectangle(fr.left, fr.top, fr.right - fr.left, fr.bottom - fr.top);
            }

            if (bounds.Width <= 0 || bounds.Height <= 0) return false;

            uint pid;
            N.GetWindowThreadProcessId(hwnd, out pid);

            // Metadatos de elegibilidad: se guardan con la captura para poder clasificar un
            // cierre posterior aunque la ventana ya no sea visible ni exista.
            WinMeta meta = EvaluateWindow(hwnd);
            if (!meta.Eligible) return false;

            Size size = CaptureSize(bounds.Size);
            bool captured;
            lock (_lock)
            {
                if (!CaptureStillValid(hwnd, gen)) return false;
                IntPtr dc = _snapSurface.PrepareCapture(size, out _snapBmp);
                captured = CaptureScreen(dc, size, bounds);
                if (captured && !LooksBlank(_snapBmp) && CaptureStillValid(hwnd, gen))
                    StampSnapshot(hwnd, pid, bounds, meta);
                else
                {
                    DropSnapshot();
                    captured = false;
                }
            }

            // shortcut: PrintWindow necesita el tamaño real y puede bloquear, se omite si supera el límite del bitmap.
            if (!captured && size == bounds.Size && CaptureStillValid(hwnd, gen))
            {
                var surface = new RenderSurface(true);
                try
                {
                    Bitmap image;
                    var dc = surface.PrepareCapture(size, out image);
                    captured = dc != IntPtr.Zero && PrintWindow(hwnd, dc, 2) && GdiFlush();
                    if (!captured || LooksBlank(image)) return false;
                    lock (_lock)
                    {
                        if (!CaptureStillValid(hwnd, gen)) return false;
                        DropSnapshot();
                        _snapSurface = surface;
                        surface = null;
                        _snapBmp = image;
                        StampSnapshot(hwnd, pid, bounds, meta);
                    }
                }
                finally { if (surface != null) surface.Dispose(); }
            }
            if (!captured) return false;
            NotifyCapture(hwnd);
            return true;
        }

        static Size CaptureSize(Size source)
        {
            double scale = Math.Min(1, Math.Min((double)SNAP_MAX_W / source.Width, (double)SNAP_MAX_H / source.Height));
            return new Size(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
        }

        static bool CaptureScreen(IntPtr dest, Size size, Rectangle bounds)
        {
            if (dest == IntPtr.Zero) return false;
            IntPtr screen = N.GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            try
            {
                if (size == bounds.Size)
                    return BitBlt(dest, 0, 0, size.Width, size.Height, screen, bounds.X, bounds.Y, SRCCOPY) && GdiFlush();
                SetStretchBltMode(dest, HALFTONE);
                return StretchBlt(dest, 0, 0, size.Width, size.Height, screen, bounds.X, bounds.Y,
                    bounds.Width, bounds.Height, SRCCOPY) && GdiFlush();
            }
            catch (ExternalException) { return false; }
            finally { N.ReleaseDC(IntPtr.Zero, screen); }
        }

        static bool CaptureStillValid(IntPtr hwnd, int gen)
        {
            return gen == _captureGen && _cfg.AnimVentanas && _cfg.ClientAreaAnimation &&
                N.IsWindowVisible(hwnd) && !N.IsIconic(hwnd);
        }

        static void StampSnapshot(IntPtr hwnd, uint pid, Rectangle bounds, WinMeta meta)
        {
            _snapHwnd = hwnd;
            _snapPid = pid;
            _snapAt = Stopwatch.GetTimestamp();
            _snapBounds = bounds;
            _snapGen = GetGen(hwnd);
            _snapMeta = meta;
            _snapMaximized = N.IsZoomed(hwnd);
        }

        // Rechaza capturas totalmente negras (PrintWindow en apps aceleradas por GPU,
        // ventanas protegidas o minimizadas a medias).
        static bool LooksBlank(Bitmap bmp)
        {
            try
            {
                int lit = 0, total = 0;
                for (int y = 0; y < 6; y++)
                    for (int x = 0; x < 6; x++)
                    {
                        int px = Math.Min(bmp.Width - 1, (x + 1) * bmp.Width / 7);
                        int py = Math.Min(bmp.Height - 1, (y + 1) * bmp.Height / 7);
                        Color c = bmp.GetPixel(px, py);
                        total++;
                        if (c.R + c.G + c.B > 24) lit++;
                    }
                return lit * 100 < total * 3;
            }
            catch { return false; }
        }

        // Obtiene (y crea si necesario) el numero de generacion de un HWND
        static long GetGen(IntPtr hwnd)
        {
            long g;
            if (!_generations.TryGetValue(hwnd, out g)) { g = ++_genCounter; _generations[hwnd] = g; }
            return g;
        }

        static void ForgetGeneration(IntPtr hwnd)
        {
            lock (_lock) { _generations.Remove(hwnd); }
        }

        static void DropSnapshot()
        {
            _snapSurface.Dispose();
            _snapBmp = null;
            _snapHwnd = IntPtr.Zero; _snapAt = 0;
        }

        static bool SnapshotSizeMatches(IntPtr hwnd)
        {
            if (!N.IsIconic(hwnd)) return GetWindowBounds(hwnd).Size == _snapBounds.Size;
            var placement = new WindowPlacement { Length = Marshal.SizeOf(typeof(WindowPlacement)) };
            if (!GetWindowPlacement(hwnd, ref placement)) return false;
            const int restoreToMaximized = 2;
            if ((placement.Flags & restoreToMaximized) != 0) return _snapMaximized;
            return !_snapMaximized && placement.Normal.right - placement.Normal.left == _snapBounds.Width &&
                placement.Normal.bottom - placement.Normal.top == _snapBounds.Height;
        }

        static Bitmap CloneSnapshot(IntPtr hwnd, long since, out Rectangle bounds, out uint pid, out long gen, out string reason)
        {
            bounds = Rectangle.Empty; pid = 0; gen = 0;
            lock (_lock)
            {
                reason = "sin-captura";
                if (_snapHwnd != hwnd || _snapBmp == null || _snapAt < since ||
                    Stopwatch.GetTimestamp() - _snapAt > SNAP_MAX_AGE_MS * Stopwatch.Frequency / 1000) return null;
                if (_snapMeta == null || !_snapMeta.Eligible)
                {
                    reason = "no-elegible";
                    return null;
                }
                if (GetGen(hwnd) != _snapGen) return null;
                uint livePid;
                if (N.GetWindowThreadProcessId(hwnd, out livePid) != 0)
                {
                    if (livePid != _snapPid) return null;
                    if (!SnapshotSizeMatches(hwnd))
                    {
                        reason = "captura-de-otro-tamaño";
                        return null;
                    }
                }
                Bitmap copy = null;
                try
                {
                    // El DIB de captura puede liberarse en DESTROY mientras el overlay sigue dibujando.
                    copy = new Bitmap(_snapBmp.Width, _snapBmp.Height, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(copy))
                        g.DrawImageUnscaled(_snapBmp, 0, 0);
                    bounds = _snapBounds;
                    pid    = _snapPid;
                    gen    = _snapGen;
                    return copy;
                }
                catch
                {
                    if (copy != null) copy.Dispose();
                    return null;
                }
            }
        }

        // -------------------------------------------------------------------------
        // Handlers de eventos
        // -------------------------------------------------------------------------
        static void HandleShow(IntPtr hwnd)
        {
            if (AlreadyAnimating(hwnd)) return;
            lock (_lock) { if (_pendingOpen.ContainsKey(hwnd)) return; }
            var meta = EvaluateWindow(hwnd);
            if (!meta.Eligible) { Omitted("apertura", hwnd, "no-elegible:" + meta.Reason); return; }
            if (!HasAnimationSlot("apertura", hwnd)) return;
            var request = new PendingOpen { Gen = GetOrBumpGen(hwnd), Started = Stopwatch.GetTimestamp() };
            N.GetWindowThreadProcessId(hwnd, out request.Pid);
            lock (_lock) { _pendingOpen.Add(hwnd, request); }
            request.Timer = ScheduleOnce(OPEN_WAIT_MS, () => CompleteOpen(hwnd, request));
            RequestCapture(hwnd);
        }

        static void NotifyCapture(IntPtr hwnd)
        {
            PendingOpen request;
            lock (_lock)
            {
                if (!_pendingOpen.TryGetValue(hwnd, out request) || _snapHwnd != hwnd ||
                    _snapGen != request.Gen || _snapAt < request.Started || request.Posted) return;
                request.Posted = true;
            }
            try { _uiControl.BeginInvoke(new Action(() => CompleteOpen(hwnd, request))); }
            catch (InvalidOperationException) { }
        }

        static void CancelOpen(IntPtr hwnd)
        {
            PendingOpen request;
            lock (_lock)
            {
                if (!_pendingOpen.TryGetValue(hwnd, out request)) return;
                _pendingOpen.Remove(hwnd);
            }
            if (_deferredTimers.Remove(request.Timer)) request.Timer.Dispose();
        }

        static void CompleteOpen(IntPtr hwnd, PendingOpen request)
        {
            lock (_lock)
            {
                PendingOpen current;
                if (!_pendingOpen.TryGetValue(hwnd, out current) || current != request) return;
            }
            CancelOpen(hwnd);
            if (!_cfg.AbrirEnabled || !_cfg.ClientAreaAnimation || AlreadyAnimating(hwnd)) return;
            if (!HasAnimationSlot("apertura", hwnd)) return;
            if (!N.IsWindowVisible(hwnd) || N.IsIconic(hwnd) || GetOrBumpGen(hwnd) != request.Gen)
            { Omitted("apertura", hwnd, "no-elegible"); return; }
            if (Stopwatch.GetTimestamp() - request.Started > OPEN_WAIT_MS * Stopwatch.Frequency / 1000)
            { Omitted("apertura", hwnd, "sin-captura-en-120ms"); return; }

            Rectangle snapBounds; uint pid; long gen; string reason;
            Bitmap snap = CloneSnapshot(hwnd, request.Started, out snapBounds, out pid, out gen, out reason);
            if (snap == null) { Omitted("apertura", hwnd, reason); return; }
            if (pid != request.Pid || gen != request.Gen)
            { snap.Dispose(); Omitted("apertura", hwnd, "no-elegible"); return; }
            LaunchOpenAnim(hwnd, pid, gen, snap, GetWindowBounds(hwnd));
        }

        static void LaunchOpenAnim(IntPtr hwnd, uint pid, long gen, Bitmap snap, Rectangle origBounds)
        {
            try
            {

                // Crear overlay
                AnimOverlay overlay;
                try { overlay = new AnimOverlay(); }
                catch { snap.Dispose(); return; }

                overlay.Bounds = origBounds;

                var st = new AnimState
                {
                    Hwnd       = hwnd,
                    Pid        = pid,
                    Generation = gen,
                    Kind       = AnimKind.Open,
                    Clock      = Stopwatch.StartNew(),
                    OrigBounds = origBounds,
                    Overlay    = overlay,
                    Snapshot   = snap
                };

                try { overlay.Show(); } catch { st.Dispose(); return; }

                lock (_lock) { _active.Add(st); }
                EnsureTimer();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static void HandleMinimize(IntPtr hwnd)
        {
            if (AlreadyAnimating(hwnd)) return;
            if (!HasAnimationSlot("minimización", hwnd)) return;

            Rectangle snapBounds; uint pid; long gen; string reason;
            Bitmap snap = CloneSnapshot(hwnd, 0, out snapBounds, out pid, out gen, out reason);
            if (snap == null) { Omitted("minimización", hwnd, reason); return; }

            // Buscar el icono de destino en el dock
            Point? iconCenter = null;
            if (_getIconCenter != null)
            {
                try { iconCenter = _getIconCenter(hwnd, pid); }
#if DEBUG
                catch (Exception ex) { Program.DebugFailure(ex); }
#else
                catch { }
#endif
            }
            bool fallback = !iconCenter.HasValue;
            if (fallback && _cfg.Diagnostico)
                Program.Log("Anim: minimización hwnd=" + hwnd + " cls=" + N.ClassOf(hwnd) + " motivo=sin-icono; escala-y-fundido");
            Point target;
            try { target = iconCenter ?? _getFallbackTarget(snapBounds); }
            catch { snap.Dispose(); Omitted("minimización", hwnd, "sin-destino"); return; }

            AnimOverlay overlay;
            try { overlay = new AnimOverlay(); }
            catch { snap.Dispose(); return; }

            overlay.Bounds = snapBounds;

            var st = new AnimState
            {
                Hwnd        = hwnd,
                Pid         = pid,
                Generation  = gen,
                Kind        = AnimKind.Genie,
                GenieDurationMs = _cfg.GenieDurationMs,
                Clock       = Stopwatch.StartNew(),
                OrigBounds  = snapBounds,
                GenieTarget = target,
                GenieFallback = fallback,
                Overlay     = overlay,
                Snapshot    = snap
            };

            try { overlay.Show(); } catch { st.Dispose(); return; }

            lock (_lock) { _active.Add(st); }
            EnsureTimer();
        }

        static bool HasAnimationSlot(string effect, IntPtr hwnd)
        {
            if (_active.Count + _pendingClose.Count < MAX_CONCURRENT) return true;
            Omitted(effect, hwnd, "límite-de-2");
            return false;
        }

        // La ventana se ha ocultado. No se puede volver a consultar su visibilidad: se toma
        // una copia del ultimo snapshot de ese mismo HWND y se guarda como cierre pendiente.
        static void HandleHide(IntPtr hwnd)
        {
            if (!_cfg.CerrarEnabled) return;
            if (WasRecentlyMinimized(hwnd)) return;       // es Genie, no cierre
            if (AlreadyAnimating(hwnd)) return;
            if (AlreadyPendingClose(hwnd)) return;
            if (!HasAnimationSlot("cierre", hwnd)) return;

            string reason;
            PendingClose pc = MakePendingClose(hwnd, true, out reason);
            if (pc == null) { Omitted("cierre", hwnd, reason); return; }

            // Mostrar ya la copia a opacidad completa: la ventana real acaba de desaparecer y
            // el overlay ocupa su lugar sin dejar un hueco visible mientras se confirma.
            pc.Overlay = ShowClosePreview(pc);

            lock (_lock) { _pendingClose[hwnd] = pc; }
            ConsolidatePending();
            if (_cfg.Diagnostico) Program.Log("Anim: cierre pendiente hwnd=" + hwnd + " overlay=" + (pc.Overlay != null));

            ScheduleOnce(PENDING_CLOSE_MS, () =>
            {
                if (AlreadyPendingClose(hwnd)) ConfirmClose(hwnd, false);
            });
        }

        static void HandleDestroy(IntPtr hwnd)
        {
            CancelOpen(hwnd);
            // Cancelar animaciones de apertura/genie de esta ventana, pero no un cierre ya
            // en curso (es justo lo que queremos conservar).
            CancelAnimOf(hwnd, true);

            bool pending = AlreadyPendingClose(hwnd);
            if (!pending && _cfg.CerrarEnabled && !WasRecentlyMinimized(hwnd))
            {
                // Destruccion sin HIDE previo: tambien cuenta como posible cierre.
                string reason;
                PendingClose pc = MakePendingClose(hwnd, false, out reason);
                if (pc != null) { lock (_lock) { _pendingClose[hwnd] = pc; } pending = true; }
            }
            if (pending) ConfirmClose(hwnd, true);

            // El HWND puede reutilizarse: nueva generacion para la proxima ventana.
            ForgetGeneration(hwnd);
            lock (_lock) { _minimizeStart.Remove(hwnd); }
            lock (_lock) { if (_snapHwnd == hwnd) DropSnapshot(); }
        }

        // Crea una copia independiente del snapshot para clasificarlo como cierre. No exige
        // que la ventana siga visible (en HIDE/DESTROY ya no lo esta): usa los metadatos de
        // elegibilidad guardados al capturar y comprueba HWND, generacion y antiguedad.
        static PendingClose MakePendingClose(IntPtr hwnd, bool fromHide, out string reason)
        {
            Rectangle bounds; uint pid; long gen;
            Bitmap copy = CloneSnapshot(hwnd, 0, out bounds, out pid, out gen, out reason);
            if (copy == null) return null;
            return new PendingClose
            {
                Hwnd     = hwnd,
                Gen      = gen,
                Pid      = pid,
                Bounds   = bounds,
                Image    = copy,
                At       = DateTime.UtcNow,
                FromHide = fromHide
            };
        }

        // Confirma el cierre: la ventana desaparecio o sigue oculta sin minimizacion previa.
        static void ConfirmClose(IntPtr hwnd, bool destroyed)
        {
            PendingClose pc = null;
            lock (_lock)
            {
                if (_pendingClose.TryGetValue(hwnd, out pc)) _pendingClose.Remove(hwnd);
            }
            if (pc == null) return;

            bool animate = true;
            try
            {
                if (!_cfg.CerrarEnabled) animate = false;
                if (WasRecentlyMinimized(hwnd)) animate = false;
                if (AlreadyAnimating(hwnd)) animate = false;
                // Si reaparecio o sigue viva oculta (bandeja/hide temporal): cancelar sin animar.
                if (N.IsWindow(hwnd) && (!destroyed || N.IsWindowVisible(hwnd))) animate = false;
                // HWND reutilizado: la generacion ya no coincide.
                if (!destroyed && GetGen(hwnd) != pc.Gen) animate = false;
                if (animate && !HasAnimationSlot("cierre", hwnd)) return;

                if (_cfg.Diagnostico) Program.Log("Anim: confirmar cierre hwnd=" + hwnd + " destroy=" + destroyed + " animar=" + animate);
                if (animate) StartCloseAnim(pc);
            }
            finally
            {
                if (pc.Image != null) { try { pc.Image.Dispose(); } catch { } pc.Image = null; }
                if (pc.Overlay != null) { try { pc.Overlay.SafeClose(); } catch { } pc.Overlay = null; }
            }
        }

        // Crea y muestra el overlay con la copia a opacidad completa. Devuelve null si no se
        // pudo crear (en ese caso se animara igualmente creandolo al confirmar).
        static AnimOverlay ShowClosePreview(PendingClose pc)
        {
            try
            {
                var overlay = new AnimOverlay();
                overlay.Bounds = pc.Bounds;
                overlay.Show();
                overlay.UpdateFrame(pc.Image, pc.Bounds, 255);
                return overlay;
            }
            catch { return null; }
        }

        static void StartCloseAnim(PendingClose pc)
        {
            AnimOverlay overlay = pc.Overlay;
            if (overlay == null || overlay.IsDisposed)
            {
                try { overlay = new AnimOverlay(); }
                catch { return; }
                overlay.Bounds = pc.Bounds;
                try { overlay.Show(); } catch { return; }
                overlay.UpdateFrame(pc.Image, pc.Bounds, 255);
            }
            pc.Overlay = null;

            var st = new AnimState
            {
                Hwnd       = pc.Hwnd,
                Pid        = pc.Pid,
                Generation = pc.Gen,
                Kind       = AnimKind.Close,
                Clock      = Stopwatch.StartNew(),
                OrigBounds = pc.Bounds,
                Overlay    = overlay,
                Snapshot   = pc.Image
            };
            pc.Image = null;   // la propiedad pasa a AnimState

            lock (_lock) { _active.Add(st); }
            EnsureTimer();
        }

        static bool AlreadyPendingClose(IntPtr hwnd)
        {
            lock (_lock) { return _pendingClose.ContainsKey(hwnd); }
        }

        // Hay overlays visibles (animacion o preview de cierre): no se captura nada.
        static bool AnyOverlayActive()
        {
            lock (_lock) { return _active.Count > 0 || _pendingClose.Count > 0; }
        }

        static void CancelPendingClose(IntPtr hwnd)
        {
            PendingClose pc = null;
            lock (_lock)
            {
                if (_pendingClose.TryGetValue(hwnd, out pc)) _pendingClose.Remove(hwnd);
            }
            if (pc != null && _cfg.Diagnostico) Program.Log("Anim: cierre cancelado hwnd=" + hwnd);
            if (pc != null)
            {
                if (pc.Overlay != null) { try { pc.Overlay.SafeClose(); } catch { } }
                if (pc.Image != null) { try { pc.Image.Dispose(); } catch { } }
            }
        }

        // Libera copias caducadas para que la tabla no crezca nunca.
        static void ConsolidatePending()
        {
            List<PendingClose> dead = null;
            DateTime now = DateTime.UtcNow;
            lock (_lock)
            {
                foreach (var kv in _pendingClose)
                {
                    if ((now - kv.Value.At).TotalMilliseconds > PENDING_MAX_MS)
                    {
                        if (dead == null) dead = new List<PendingClose>();
                        dead.Add(kv.Value);
                    }
                }
                if (dead != null) foreach (var pc in dead) _pendingClose.Remove(pc.Hwnd);
            }
            if (dead != null)
                foreach (var pc in dead)
                {
                    try { if (pc.Overlay != null) pc.Overlay.SafeClose(); } catch { }
                    try { if (pc.Image != null) pc.Image.Dispose(); } catch { }
                }
        }

        // -------------------------------------------------------------------------
        // Timer de animacion (~16 ms por tick)
        // -------------------------------------------------------------------------
        static void EnsureTimer()
        {
            if (!_cfg.AnimVentanas || _timer != null) return;
            _timer = new System.Windows.Forms.Timer { Interval = TIMER_INTERVAL_MS };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        static System.Windows.Forms.Timer ScheduleOnce(int interval, Action action)
        {
            var timer = new System.Windows.Forms.Timer { Interval = interval };
            _deferredTimers.Add(timer);
            timer.Tick += (s, e) =>
            {
                if (!_deferredTimers.Remove(timer)) return;
                timer.Dispose();
                action();
            };
            timer.Start();
            return timer;
        }

        static void OnTick(object sender, EventArgs e)
        {
            List<AnimState> copy;
            lock (_lock) { copy = new List<AnimState>(_active); }

            bool any = false;
            foreach (var st in copy)
            {
                if (st.Finished) continue;
                try { TickAnim(st); } catch (Exception ex) { Program.Log(ex); st.Finished = true; }
                if (!st.Finished) any = true;
            }

            // Eliminar terminadas
            lock (_lock)
            {
                for (int i = _active.Count - 1; i >= 0; i--)
                {
                    if (_active[i].Finished)
                    {
                        try { _active[i].Dispose(); } catch { }
                        _active.RemoveAt(i);
                    }
                }
                any = _active.Count > 0;
            }

            if (!any)
            {
                if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
            }
        }

        static void TickAnim(AnimState st)
        {
            if (st.Clock == null) { st.Finished = true; return; }
            double elapsed = st.Clock.Elapsed.TotalMilliseconds;

            switch (st.Kind)
            {
                case AnimKind.Open:  TickOpen(st, elapsed);  break;
                case AnimKind.Genie: TickGenie(st, elapsed); break;
                case AnimKind.Close: TickClose(st, elapsed); break;
            }
        }

        // ---- Apertura Scale ----
        static void TickOpen(AnimState st, double elapsed)
        {
            if (elapsed >= AnimationShape.OpenDuration) { st.Finished = true; return; }
            if (st.Overlay == null || st.Overlay.IsDisposed) { st.Finished = true; return; }
            if (st.Snapshot == null) { st.Finished = true; return; }

            float t = (float)(elapsed / AnimationShape.OpenDuration);
            float scale = AnimationShape.ScaleAt(true, t);
            byte alpha = AnimationShape.AlphaAt(true, t);

            Rectangle orig = st.OrigBounds;
            // El overlay conserva el tamano original: el escalado se dibuja centrado
            // sobre un lienzo reutilizable con margenes transparentes.
            var frame = st.Overlay.BeginFrame(orig);
            if (frame == null) { st.Finished = true; return; }

            frame.DrawImage(st.Snapshot, AnimationShape.Scale(orig, scale));
            if (!st.Overlay.Present(orig, alpha)) st.Finished = true;
        }

        // ---- Cierre Scale + Fade ----
        static void TickClose(AnimState st, double elapsed)
        {
            if (elapsed >= AnimationShape.CloseDuration) { st.Finished = true; return; }
            if (st.Overlay == null || st.Overlay.IsDisposed) { st.Finished = true; return; }
            if (st.Snapshot == null) { st.Finished = true; return; }

            float t = (float)(elapsed / AnimationShape.CloseDuration);
            float scale = AnimationShape.ScaleAt(false, t);
            byte alpha = AnimationShape.AlphaAt(false, t);

            Rectangle orig = st.OrigBounds;
            var frame = st.Overlay.BeginFrame(orig);
            if (frame == null) { st.Finished = true; return; }

            frame.DrawImage(st.Snapshot, AnimationShape.Scale(orig, scale));
            if (!st.Overlay.Present(orig, alpha)) st.Finished = true;
        }

        // ---- Minimizacion Genie ----
        static void TickGenie(AnimState st, double elapsed)
        {
            if (elapsed >= st.GenieDurationMs)
            {
                st.Finished = true;
                if (_cfg.Diagnostico) Program.Log("Anim: Genie objetivo=" + st.GenieDurationMs +
                    " ms, Stopwatch=" + st.Clock.ElapsedMilliseconds + " ms");
                return;
            }
            if (st.Overlay == null || st.Overlay.IsDisposed) { st.Finished = true; return; }
            if (st.Snapshot == null) { st.Finished = true; return; }

            float t    = (float)(elapsed / st.GenieDurationMs);
            float ease = AnimationShape.EaseInOut(t);

            byte alpha = t < 0.8f ? (byte)255 : (byte)(255 * (1f - (t - 0.8f) / 0.2f));

            Rectangle orig = st.OrigBounds;
            Point dest     = st.GenieTarget;

            if (st.GenieFallback)
            {
                TickGenieFallback(st, orig, dest, ease);
                return;
            }

            var frame = st.Overlay.BeginFrame(orig);
            if (frame == null) { st.Finished = true; return; }
            if (!RenderGenie(frame, st.Snapshot, orig, dest, ease, Point.Empty))
            { st.Finished = true; return; }

            if (!st.Overlay.Present(orig, alpha)) st.Finished = true;
        }

        static void TickGenieFallback(AnimState st, Rectangle orig, Point dest, float progress)
        {
            var screen = Screen.FromRectangle(orig).Bounds;
            dest.X = Math.Max(screen.Left, Math.Min(screen.Right - 1, dest.X));
            dest.Y = Math.Max(screen.Top, Math.Min(screen.Bottom - 1, dest.Y));
            var canvas = Rectangle.Union(orig, new Rectangle(dest, new Size(1, 1)));
            var frame = st.Overlay.BeginFrame(canvas);
            if (frame == null) { st.Finished = true; return; }
            float scale = 1f - .9f * progress;
            float w = orig.Width * scale, h = orig.Height * scale;
            float x = (orig.Left + orig.Width / 2f) * (1 - progress) + dest.X * progress;
            float y = (orig.Top + orig.Height / 2f) * (1 - progress) + dest.Y * progress;
            frame.DrawImage(st.Snapshot, new RectangleF(x - canvas.Left - w / 2f, y - canvas.Top - h / 2f, w, h));
            if (!st.Overlay.Present(canvas, (byte)(255 * (1 - progress)))) st.Finished = true;
        }

        // -------------------------------------------------------------------------
        // Renderizado
        // -------------------------------------------------------------------------
        // Render de la deformacion Genie con malla de segmentos horizontales.
        // Cada segmento se deforma hacia el punto de destino (iconCenter).
        internal static bool RenderGenie(Graphics g, Bitmap src, Rectangle orig, Point dest, float ease, Point offset)
        {
            if (g == null || src == null || orig.Width <= 0 || orig.Height <= 0) return false;
            try
            {
                // Centro del icono en coordenadas relativas al overlay
                var target = new Point(dest.X - orig.X, dest.Y - orig.Y);
                int seg = GENIE_SEGMENTS;
                float segH = (float)src.Height / seg;

                for (int i = 0; i < seg; i++)
                {
                    var srcRect = new RectangleF(0, i * segH, src.Width, segH);
                    var strip = AnimationShape.GenieSegment(orig.Width, orig.Height, target, i, seg, ease);
                    strip.Offset(offset.X, offset.Y);
                    g.DrawImage(src, strip, srcRect, GraphicsUnit.Pixel);
                }
                return true;
            }
            catch { return false; }
        }

        // -------------------------------------------------------------------------
        // Utilidades de ventana
        // -------------------------------------------------------------------------
        // Evalua si una ventana normal puede animarse. No toca GDI ni captura nada.
        // Requiere: nivel superior, visible, con marco (WS_CAPTION), sin dueno, sin
        // estilos de herramienta/click-through, PID y ruta reales, no cloaked, dentro
        // de su monitor y sin ocupar la pantalla completa.
        static WinMeta EvaluateWindow(IntPtr hwnd)
        {
            var meta = new WinMeta();
            if (hwnd == IntPtr.Zero || !N.IsWindow(hwnd)) { meta.Reason = "no-window"; return meta; }

            meta.Class = N.ClassOf(hwnd);
            if (IsSystemClass(meta.Class)) { meta.Reason = "clase-sistema"; return meta; }
            if (!N.IsWindowVisible(hwnd)) { meta.Reason = "oculta"; return meta; }
            if (N.IsIconic(hwnd)) { meta.Reason = "minimizada"; return meta; }
            if (N.GetAncestor(hwnd, 2) != hwnd) { meta.Reason = "no-raiz"; return meta; }   // GA_ROOT

            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0) { meta.Reason = "toolwindow"; return meta; }
            if ((ex & WS_EX_TRANSPARENT) != 0) { meta.Reason = "transparente"; return meta; }
            if ((ex & WS_EX_NOACTIVATE) != 0) { meta.Reason = "noactivate"; return meta; }

            int style = GetWindowLong(hwnd, GWL_STYLE);
            if ((style & WS_CHILD) != 0) { meta.Reason = "hija"; return meta; }
            meta.HasCaption = (style & WS_CAPTION) == WS_CAPTION;
            meta.Popup      = (style & WS_POPUP) != 0 && !meta.HasCaption;
            if (!meta.HasCaption) { meta.Reason = "sin-caption"; return meta; }    // menus, splash, tooltips
            if (N.GetWindow(hwnd, 4) != IntPtr.Zero) { meta.HasOwner = true; meta.Reason = "con-dueno"; return meta; }  // GW_OWNER

            uint pid;
            N.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) { meta.Reason = "sin-pid"; return meta; }
#if A1_TEST
            if (hwnd != _testWindow)
#endif
            {
                if (pid == _myPid) { meta.Reason = "propia"; return meta; }
            }
            string path = N.ProcessPath(pid);
            if (path == "") { meta.Reason = "sin-ruta"; return meta; }
#if A1_TEST
            if (hwnd != _testWindow)
#endif
            {
                if (path.EndsWith("\\MacDock.exe", StringComparison.OrdinalIgnoreCase)) { meta.Reason = "macdock"; return meta; }
            }

            int cloaked = 0;
            DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
            if (cloaked != 0) { meta.Reason = "cloaked"; return meta; }

            Rectangle b = GetWindowBounds(hwnd);
            if (b.Width < 120 || b.Height < 80) { meta.Reason = "pequena " + b.Width + "x" + b.Height; return meta; }

            IntPtr mon = N.MonitorFromWindow(hwnd, 2);
            if (mon != IntPtr.Zero)
            {
                var mi = new N.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(N.MONITORINFO));
                if (N.GetMonitorInfo(mon, ref mi))
                {
                    var mb = Rectangle.FromLTRB(mi.rcMonitor.left, mi.rcMonitor.top,
                                                mi.rcMonitor.right, mi.rcMonitor.bottom);
                    meta.Fullscreen = b.Width >= mb.Width - 2 && b.Height >= mb.Height - 2 && !N.IsZoomed(hwnd);
                    if (meta.Fullscreen) { meta.Reason = "pantalla-completa"; return meta; }
                    if (!mb.Contains(b)) { meta.Reason = "fuera-monitor"; return meta; }
                }
            }

            meta.Eligible = true;
            meta.Reason = "ok";
            return meta;
        }

        static bool IsSystemClass(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return true;
            switch (cls)
            {
                case "Progman":
                case "WorkerW":
                case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd":
                case "NotifyIconOverflowWindow":
                case "Windows.UI.Core.CoreWindow":
                case "#32768":   // menus
                case "#32769":   // escritorio
                case "tooltips_class32":
                case "SysShadow":
                case "MultitaskingViewFrame":
                case "XamlExplorerHostIslandWindow":
                    return true;
            }
            return cls.StartsWith("ToolTip", StringComparison.OrdinalIgnoreCase);
        }

        static Rectangle GetWindowBounds(IntPtr hwnd)
        {
            // GetWindowRect siempre devuelve coordenadas en el mismo espacio que usa este
            // proceso (DPI virtualizado). DWMWA_EXTENDED_FRAME_BOUNDS puede devolver pixeles
            // fisicos en ventanas per-monitor DPI aware (Chrome, Explorer) y descuadrar el overlay.
            N.RECT wr;
            if (N.GetWindowRect(hwnd, out wr))
                return new Rectangle(wr.left, wr.top, wr.right - wr.left, wr.bottom - wr.top);
            N.RECT fr;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out fr, Marshal.SizeOf(typeof(N.RECT))) == 0)
                return new Rectangle(fr.left, fr.top, fr.right - fr.left, fr.bottom - fr.top);
            return Rectangle.Empty;
        }

        static bool AlreadyAnimating(IntPtr hwnd)
        {
            lock (_lock)
            {
                foreach (var st in _active)
                    if (st.Hwnd == hwnd && !st.Finished) return true;
            }
            return false;
        }

        static bool WasRecentlyMinimized(IntPtr hwnd)
        {
            lock (_lock)
            {
                DateTime t;
                if (!_minimizeStart.TryGetValue(hwnd, out t)) return false;
                return (DateTime.UtcNow - t).TotalMilliseconds < 1500;
            }
        }

        static void CancelAnimOf(IntPtr hwnd, bool keepClose)
        {
            lock (_lock)
            {
                foreach (var st in _active)
                    if (st.Hwnd == hwnd && !(keepClose && st.Kind == AnimKind.Close)) st.Finished = true;
            }
        }

        static void CancelAll()
        {
            if (_timer != null) { _timer.Dispose(); _timer = null; }
            foreach (var timer in _deferredTimers) timer.Dispose();
            _deferredTimers.Clear();
            List<AnimState> active;
            lock (_lock)
            {
                active = new List<AnimState>(_active);
                _active.Clear();
                _pendingOpen.Clear();
            }
            foreach (var st in active) st.Dispose();
            List<IntPtr> pending;
            lock (_lock) { pending = new List<IntPtr>(_pendingClose.Keys); }
            foreach (var h in pending) CancelPendingClose(h);
        }

        static long GetOrBumpGen(IntPtr hwnd)
        {
            lock (_lock) { return GetGen(hwnd); }
        }
    }
}
