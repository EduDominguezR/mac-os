using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    // Barra superior estilo Mac: logo (menu del sistema), app activa, y a la derecha Wi-Fi, volumen, bateria y fecha/hora.
    // Se dibuja solo cuando algo cambia (app activa, minuto, bateria, red): casi cero CPU.
    class MenuBar : Form
    {
        float s; bool light;
        int W, H, X, Y;
        bool full, appBarOn, autoHide, autoHidden, menuOpen, minimal;
        internal bool CompactSystemMenu;
        public bool MenuOpen { get { return menuOpen; } }
        float slide = 0f, slideTarget = 0f;
        int appBarMsg;
        DateTime autoLeaveAt = DateTime.MaxValue;
        Action<uint, IntPtr> fgHandler; bool fgOn;
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer();
        NetworkAvailabilityChangedEventHandler netAvail;
        NetworkAddressChangedEventHandler netAddr;
        string appName = "Escritorio", title = "", lastKey = "";
        IntPtr fgWnd = IntPtr.Zero;
        RectangleF rLogo, rApp, rWifi, rVol, rBat, rClock, rTray, rCc, rLauncher;
        Action openLauncher;
        public Action ToggleTheme;   // lo conecta el dock: cambia claro/oscuro
        public Action<Point> ShowTray;   // lo conecta el dock: abre/cierra los iconos ocultos junto al ^
        public Action OpenSettings;
        internal Action<bool> AutoVisibilityChanged;
        internal Func<Point, bool> OnIsland;
        internal bool AutoHidden { get { return autoHidden; } }
        Dictionary<string, string> nameCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly uint myPid = (uint)Process.GetCurrentProcess().Id;

        // Recursos de dibujo persistentes: la barra se redibuja al cambiar de app, tema, hover...
        // y no debe crear fuentes, pinceles, bitmap ni Graphics en cada pasada.
        enum BarPart { None, Logo, App, Tray, Wifi, Volume, Battery, ControlCenter, Clock, Launcher }
        BarPart hoverPart;
        readonly RenderSurface surface = new RenderSurface();
        Font fBold, fReg, fIcon;
        SolidBrush fgB, dimB, hoverB, sheenB, shadeB;
        GraphicsPath hoverPath;
        RectangleF hoverBounds;
        Pen borderP;
        StringFormat sfTitle;
        string resKey = "";

        public MenuBar(float scale, bool lightTheme)
        {
            s = scale; light = lightTheme;
            Text = "MacDockMenuBar";
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(0, 0, 1, 1);
            appBarMsg = N.RegisterWindowMessage("MacDockMenuBarMsg");
            timer.Interval = 10000; timer.Tick += (o, e) => Redraw(false);
            anim.Interval = 15; anim.Tick += AnimTick;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public int BarHeight { get { return (int)Math.Round(26 * s); } }

        internal void SetLauncher(Action open)
        {
            openLauncher = open;
            if (open == null) rLauncher = RectangleF.Empty;
            Redraw(true);
        }

        internal static RectangleF LauncherSlot(float scale, int height, bool enabled)
        {
            return enabled ? new RectangleF(0, 0, 27 * scale, height) : RectangleF.Empty;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var b = Screen.PrimaryScreen.Bounds;
            W = b.Width; H = BarHeight; X = b.Left; Y = b.Top;
            slide = 0f; slideTarget = 0f;
            RegisterAppBar();
            fgHandler = OnWinEvent;
            SubscribeFg();
            netAvail = (o, a) => { if (autoHidden) return; try { BeginInvoke(new Action(() => Redraw(true))); } catch { } };
            netAddr = (o, a) => { if (autoHidden) return; try { BeginInvoke(new Action(() => Redraw(true))); } catch { } };
            NetworkChange.NetworkAvailabilityChanged += netAvail;
            NetworkChange.NetworkAddressChanged += netAddr;
            UpdateActive(Win32Fg());
            timer.Start();
        }

        static IntPtr Win32Fg() { return N.GetForegroundWindow(); }

        void SubscribeFg()
        {
            if (fgOn || IsDisposed) return;
            if (fgHandler == null) fgHandler = OnWinEvent;
            fgOn = true;
            WinWatch.Add(fgHandler);
        }

        void UnsubscribeFg()
        {
            if (!fgOn) return;
            fgOn = false;
            if (fgHandler != null) WinWatch.Remove(fgHandler);
        }

        void OnWinEvent(uint ev, IntPtr hwnd)
        {
            if (ev != 0x0003) return;
            try { BeginInvoke(new Action(() => { if (!IsDisposed) UpdateActive(hwnd); })); } catch { }
        }

        void UpdateActive(IntPtr h)
        {
            try
            {
                if (h == IntPtr.Zero || h == Handle) return;
                uint pid; N.GetWindowThreadProcessId(h, out pid);
                if (pid == myPid) return;
                string cls = N.ClassOf(h);
                if (cls == "Shell_TrayWnd" || cls == "Windows.UI.Core.CoreWindow" || cls == "XamlExplorerHostIslandWindow" || cls == "#32768" ||
                    cls == "TopLevelWindowForOverflowXamlIsland" || cls == "NotifyIconOverflowWindow") return;
                fgWnd = h;
                string path = N.ProcessPath(pid);
                if (cls == "Progman" || cls == "WorkerW") { appName = "Escritorio"; title = ""; }
                else if (path.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase)) { appName = "Explorador"; title = N.TitleOf(h); }
                else { appName = NiceName(path); title = N.TitleOf(h); }
                Redraw(false);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        string NiceName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "App";
            string n;
            if (nameCache.TryGetValue(path, out n)) return n;
            n = Path.GetFileNameWithoutExtension(path);
            try { var vi = FileVersionInfo.GetVersionInfo(path); if (!string.IsNullOrEmpty(vi.FileDescription) && vi.FileDescription.Length < 40) n = vi.FileDescription; } catch { }
            nameCache[path] = n;
            return n;
        }

        public void SetFull(bool f)
        {
            if (f == full) return;
            full = f;
            if (full)
            {
                ControlCenter.CloseIfOpen();
                anim.Stop();
                timer.Stop();
                N.SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, 0x0013);   // deja de ser TopMost
                N.ShowWindow(Handle, 0);
            }
            else if (autoHide)
            {
                slide = 1f; slideTarget = 1f;
                if (!autoHidden) FinishHide();
            }
            else
            {
                autoHidden = false; slide = 0f; slideTarget = 0f;
                if (AutoVisibilityChanged != null) AutoVisibilityChanged(false);
                if (!appBarOn) RegisterAppBar();
                SubscribeFg();
                timer.Start();
                N.ShowWindow(Handle, 8); N.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
                UpdateActive(Win32Fg()); Redraw(true);
            }
        }

        public void SetTheme(bool lightTheme) { light = lightTheme; Redraw(true); }

        // ---------- ocultar automaticamente (como el dock con el borde inferior) ----------
        public void SetAutoHide(bool on)
        {
            if (on == autoHide) return;
            autoHide = on;
            autoLeaveAt = DateTime.MaxValue;
            if (!autoHide && (autoHidden || slideTarget > 0f || slide > 0f)) ShowAuto();
        }

        public void AutoTick(Point c, Rectangle scr)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (!autoHide) { if (autoHidden || slideTarget > 0f || slide > 0f) ShowAuto(); return; }
            if (full) return;
            bool inX = c.X >= scr.Left && c.X < scr.Right;
            bool atTop = inX && c.Y <= scr.Top + 1;
            bool onBar = !autoHidden && inX && c.Y >= scr.Top && c.Y <= scr.Top + BarHeight + (int)(4 * s);
            if (autoHidden) { if (atTop) ShowAuto(); return; }
            if (menuOpen || atTop || onBar || (OnIsland != null && OnIsland(c)))
            {
                autoLeaveAt = DateTime.MaxValue;
                if (slideTarget > 0f) ShowAuto();
                return;
            }
            if (autoLeaveAt == DateTime.MaxValue) { autoLeaveAt = DateTime.Now; return; }
            if ((DateTime.Now - autoLeaveAt).TotalMilliseconds > 500) HideAuto();
        }

        void HideAuto()
        {
            if (autoHidden || IsDisposed) return;
            autoLeaveAt = DateTime.MaxValue;
            if (slideTarget != 1f || !anim.Enabled) StartSlide(1f, Ui.ClientAreaAnimation);
        }

        void ShowAuto()
        {
            if (IsDisposed || !IsHandleCreated || full) return;
            autoLeaveAt = DateTime.MaxValue;
            bool wasHidden = autoHidden;
            if (!wasHidden && slideTarget == 0f && slide == 0f) return;
            autoHidden = false;
            if (!appBarOn) RegisterAppBar();
            SubscribeFg();
            timer.Start();
            if (wasHidden || slide >= 1f)
            {
                slide = 1f;
                MoveBar();
                N.ShowWindow(Handle, 8);
                UpdateActive(Win32Fg());
                Redraw(true);
            }
            StartSlide(0f, Ui.ClientAreaAnimation);
            if (wasHidden && AutoVisibilityChanged != null) AutoVisibilityChanged(false);
        }

        void StartSlide(float target, bool animate)
        {
            slideTarget = target;
            if (animate && slide != target) { if (!anim.Enabled) anim.Start(); return; }
            FinishSlide();
        }

        void FinishSlide()
        {
            anim.Stop();
            slide = slideTarget;
            if (slide >= 1f) FinishHide();
            else MoveBar();
        }

        void AnimTick(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) { anim.Stop(); return; }
            if (menuOpen && slideTarget > 0f) slideTarget = 0f;
            slide += (slideTarget - slide) * 0.34f;
            if (Math.Abs(slideTarget - slide) < 0.01f) slide = slideTarget;
            if (slide == slideTarget) FinishSlide();
            else MoveBar();
        }

        void MoveBar()
        {
            var bounds = DisplayBounds;
            N.SetWindowPos(Handle, new IntPtr(-1), bounds.X, bounds.Y, 0, 0, 0x0001 | 0x0010);
        }

        internal Rectangle DisplayBounds
        {
            get { return new Rectangle(X, Y - (int)Math.Round(slide * H), W, H); }
        }

        void FinishHide()
        {
            autoHidden = true; autoLeaveAt = DateTime.MaxValue;
            slide = 1f; slideTarget = 1f;
            MoveBar();
            try { Unregister(); } catch { }
            try { timer.Stop(); } catch { }
            UnsubscribeFg();
            N.ShowWindow(Handle, 0);
            if (AutoVisibilityChanged != null) AutoVisibilityChanged(true);
        }

        // ---------- dibujo ----------
        void EnsureResources()
        {
            string key = light + "|" + s.ToString("0.###");
            if (resKey == key && fBold != null) return;
            DisposeResources();
            fBold = new Font(UiFont.Semi, 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fReg = new Font(UiFont.Reg, 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fIcon = new Font("Segoe MDL2 Assets", 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fgB = new SolidBrush(light ? Color.FromArgb(255, 20, 20, 22) : Color.FromArgb(255, 245, 245, 247));
            dimB = new SolidBrush(light ? Color.FromArgb(150, 20, 20, 22) : Color.FromArgb(160, 245, 245, 247));
            hoverB = new SolidBrush(Ui.Hover(light));
            sheenB = new SolidBrush(light ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(14, 255, 255, 255));
            shadeB = new SolidBrush(light ? Color.FromArgb(10, 0, 0, 0) : Color.FromArgb(30, 0, 0, 0));
            borderP = new Pen(light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255),
                              Math.Max(1f, s * 0.8f));
            sfTitle = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            resKey = key;
        }

        void DisposeResources()
        {
            if (fBold != null) { fBold.Dispose(); fBold = null; }
            if (fReg != null) { fReg.Dispose(); fReg = null; }
            if (fIcon != null) { fIcon.Dispose(); fIcon = null; }
            if (fgB != null) { fgB.Dispose(); fgB = null; }
            if (dimB != null) { dimB.Dispose(); dimB = null; }
            if (hoverB != null) { hoverB.Dispose(); hoverB = null; }
            if (hoverPath != null) { hoverPath.Dispose(); hoverPath = null; }
            if (sheenB != null) { sheenB.Dispose(); sheenB = null; }
            if (shadeB != null) { shadeB.Dispose(); shadeB = null; }
            if (borderP != null) { borderP.Dispose(); borderP = null; }
            if (sfTitle != null) { sfTitle.Dispose(); sfTitle = null; }
            resKey = "";
        }

        void DrawHover(Graphics g, BarPart part, RectangleF r)
        {
            if (part != hoverPart) return;
            var bounds = RectangleF.Inflate(r, -5 * s, -4 * s);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            if (hoverPath == null || hoverBounds != bounds)
            {
                if (hoverPath != null) hoverPath.Dispose();
                hoverPath = Ui.RoundPath(bounds, Math.Min(6 * s, Math.Min(bounds.Width, bounds.Height) / 2));
                hoverBounds = bounds;
            }
            g.FillPath(hoverB, hoverPath);
        }

        void Redraw(bool force)
        {
            if (full || autoHidden || W <= 0 || IsDisposed) return;
            var ps = SystemInformation.PowerStatus;
            bool net = false; try { net = NetworkInterface.GetIsNetworkAvailable(); } catch { }
            string clock = ClockText();
            string key = appName + "|" + title + "|" + clock + "|" + (int)(ps.BatteryLifePercent * 100) + ps.PowerLineStatus + "|" + net + "|" + light;
            if (!force && key == lastKey) return;
            lastKey = key;

            EnsureResources();
            var g = surface.Prepare(W, H);
            if (g == null) return;
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color bg = light ? Color.FromArgb(190, 246, 246, 248) : Color.FromArgb(150, 18, 18, 22);
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0, 0, W, H);
            g.FillRectangle(sheenB, 0, 0, W, H * 0.55f);
            g.FillRectangle(shadeB, 0, H * 0.70f, W, H * 0.30f);
            g.DrawLine(borderP, 0, H - 1, W, H - 1);

            float cy = H / 2f;
            // izquierda: logo + app activa + titulo
            float x = 14 * s;
            rLauncher = LauncherSlot(s, H, openLauncher != null);
            if (!rLauncher.IsEmpty)
            {
                DrawHover(g, BarPart.Launcher, rLauncher);
                float size = 2.1f * s, gap = 3.8f * s;
                for (int row = -1; row <= 1; row++)
                    for (int col = -1; col <= 1; col++)
                        g.FillEllipse(fgB, rLauncher.Width / 2 + col * gap - size / 2, cy + row * gap - size / 2, size, size);
                x += rLauncher.Width;
            }
            if (minimal) { rLogo = RectangleF.Empty; rApp = RectangleF.Empty; }
            else
            {
                float lq = 5.5f * s, lg = 1.4f * s, ly = cy - lq - lg / 2;
                rLogo = new RectangleF(x - 8 * s, 0, lq * 2 + lg + 16 * s, H);
                DrawHover(g, BarPart.Logo, rLogo);
                g.FillRectangle(fgB, x, ly, lq, lq); g.FillRectangle(fgB, x + lq + lg, ly, lq, lq);
                g.FillRectangle(fgB, x, ly + lq + lg, lq, lq); g.FillRectangle(fgB, x + lq + lg, ly + lq + lg, lq, lq);
                x += lq * 2 + lg + 20 * s;

                var an = g.MeasureString(appName, fBold);
                rApp = new RectangleF(x - 8 * s, 0, an.Width + 16 * s, H);
                DrawHover(g, BarPart.App, rApp);
                g.DrawString(appName, fBold, fgB, x, cy - an.Height / 2);
                x += an.Width + 16 * s;
            }

            // derecha: reloj, bateria, volumen, wifi (de derecha a izquierda)
            float rx = W - 14 * s;
            var cs = g.MeasureString(clock, fReg);
            rx -= cs.Width;
            rClock = new RectangleF(rx - 8 * s, 0, cs.Width + 16 * s, H);
            DrawHover(g, BarPart.Clock, rClock);
            g.DrawString(clock, fReg, fgB, rx, cy - cs.Height / 2);
            rx -= 16 * s;

            // icono Centro de Control estilo macOS (dos interruptores tipo pildora)
            float ccW = 15 * s, ccH = 12 * s;
            rx -= ccW;
            rCc = new RectangleF(rx - 6 * s, 0, ccW + 12 * s, H);
            DrawHover(g, BarPart.ControlCenter, rCc);
            DrawControlCenterIcon(g, rx, cy - ccH / 2, ccW, ccH, fgB.Color, s);
            rx -= 16 * s;

            float pct = ps.BatteryLifePercent;
            if (pct >= 0 && pct <= 1 && ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery)
            {
                string pt = (int)Math.Round(pct * 100) + "%";
                float bw = 22 * s, bh = 11 * s;
                rx -= bw + 2 * s;
                float by = cy - bh / 2;
                var pts = g.MeasureString(pt, fReg);
                float textX = rx - (pts.Width + 3 * s);
                rBat = new RectangleF(textX - 6 * s, 0, pts.Width + bw + 18 * s, H);
                DrawHover(g, BarPart.Battery, rBat);
                using (var pen = new Pen(dimB.Color, Math.Max(1f, 1.1f * s)))
                using (var path = Ui.RoundPath(new RectangleF(rx, by, bw, bh), 3 * s)) g.DrawPath(pen, path);
                g.FillRectangle(dimB, rx + bw + 0.8f * s, cy - 2.2f * s, 1.6f * s, 4.4f * s);
                Color fill = pct <= 0.2f ? Color.FromArgb(255, 69, 58) : (ps.PowerLineStatus == PowerLineStatus.Online ? Color.FromArgb(52, 199, 89) : fgB.Color);
                using (var fb = new SolidBrush(fill))
                using (var path = Ui.RoundPath(new RectangleF(rx + 2 * s, by + 2 * s, Math.Max(1.5f * s, (bw - 4 * s) * pct), bh - 4 * s), 1.5f * s)) g.FillPath(fb, path);
                rx = textX;
                g.DrawString(pt, fReg, fgB, rx, cy - pts.Height / 2);
                rx -= 18 * s;
            }
            else rBat = RectangleF.Empty;

            string vol = "";
            var vs = g.MeasureString(vol, fIcon); rx -= vs.Width;
            rVol = new RectangleF(rx - 6 * s, 0, vs.Width + 12 * s, H);
            DrawHover(g, BarPart.Volume, rVol);
            g.DrawString(vol, fIcon, fgB, rx, cy - vs.Height / 2);
            rx -= 16 * s;

            string wifi = "";
            var ws = g.MeasureString(wifi, fIcon); rx -= ws.Width;
            rWifi = new RectangleF(rx - 6 * s, 0, ws.Width + 12 * s, H);
            DrawHover(g, BarPart.Wifi, rWifi);
            g.DrawString(wifi, fIcon, net ? fgB : dimB, rx, cy - ws.Height / 2);
            if (!net) using (var pen = new Pen(dimB.Color, 1.4f * s)) g.DrawLine(pen, rx, cy + ws.Height / 3, rx + ws.Width, cy - ws.Height / 3);
            rx -= 16 * s;

            // ^ : iconos de la bandeja del sistema (apps en segundo plano)
            string tr = "\uE70E";
            var trs = g.MeasureString(tr, fIcon); rx -= trs.Width;
            rTray = new RectangleF(rx - 6 * s, 0, trs.Width + 12 * s, H);
            DrawHover(g, BarPart.Tray, rTray);
            g.DrawString(tr, fIcon, fgB, rx, cy - trs.Height / 2);
            rx -= 24 * s;

            // titulo de la ventana, atenuado, en el espacio que sobra
            if (!minimal && title != "" && title != appName && rx - x > 80 * s)
            {
                float maxW = Math.Min(rx - x, W * 0.45f);
                g.DrawString(title, fReg, dimB,
                    new RectangleF(x, cy - fReg.Height / 2f - 1, maxW, fReg.Height + 2), sfTitle);
            }

            Push();
        }

        // Icono del Centro de Control (dos interruptores tipo pildora), adaptado de MacDock (MIT).
        static void DrawControlCenterIcon(Graphics g, float x, float y, float w, float h, Color fg, float s)
        {
            float ph = h * 0.42f;
            using (var pen = new Pen(fg, Math.Max(1f, 1.15f * s)))
            using (var b = new SolidBrush(fg))
            {
                using (var p1 = Ui.RoundPath(new RectangleF(x, y, w, ph), ph / 2)) g.DrawPath(pen, p1);
                using (var p2 = Ui.RoundPath(new RectangleF(x, y + h - ph, w, ph), ph / 2)) g.DrawPath(pen, p2);
                float d = ph - 1.6f * s;
                g.FillEllipse(b, x + w - d - 0.8f * s, y + 0.8f * s, d, d);
                g.FillEllipse(b, x + 0.8f * s, y + h - ph + 0.8f * s, d, d);
            }
        }

        static string ClockText()
        {
            var n = DateTime.Now;
            string[] d = { "dom", "lun", "mar", "mié", "jue", "vie", "sáb" };
            string[] m = { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sept", "oct", "nov", "dic" };
            return d[(int)n.DayOfWeek] + " " + n.Day + " " + m[n.Month - 1] + "   " + Program.TimeText(n, true);
        }

        void Push()
        {
            var bounds = DisplayBounds;
            surface.Present(this, bounds.X, bounds.Y, 255);
        }

        // ---------- clics ----------
        BarPart HitPart(Point p)
        {
            if (rLauncher.Contains(p)) return BarPart.Launcher;
            if (rLogo.Contains(p)) return BarPart.Logo;
            if (rApp.Contains(p)) return BarPart.App;
            if (rTray.Contains(p)) return BarPart.Tray;
            if (rWifi.Contains(p)) return BarPart.Wifi;
            if (rVol.Contains(p)) return BarPart.Volume;
            if (rBat.Contains(p)) return BarPart.Battery;
            if (rCc.Contains(p)) return BarPart.ControlCenter;
            if (rClock.Contains(p)) return BarPart.Clock;
            return BarPart.None;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            BarPart hp = HitPart(e.Location);
            if (hp == hoverPart) return;
            hoverPart = hp;
            Redraw(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverPart == BarPart.None) return;
            hoverPart = BarPart.None;
            Redraw(true);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            try
            {
                switch (HitPart(e.Location))
                {
                    case BarPart.Launcher:
                        if (e.Button == MouseButtons.Left && openLauncher != null) openLauncher();
                        break;
                    case BarPart.Tray:
                        if (ShowTray != null) ShowTray(new Point(X + (int)(rTray.Left + rTray.Width / 2), Y + H));
                        break;
                    case BarPart.Logo: SystemMenu(); break;
                    case BarPart.App: AppMenu(); break;
                    case BarPart.Wifi: case BarPart.Volume: case BarPart.Battery: case BarPart.ControlCenter:
                        Point anchor = new Point(X + W - (int)(12 * s), Y + H + (int)(6 * s));
                        ControlCenter.Toggle(s, light, anchor, Screen.FromPoint(anchor).WorkingArea, true, ToggleTheme);
                        break;
                    case BarPart.Clock: N.PressKeys(0x5B, 0x4E); break;
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        ContextMenuStrip NewMenu()
        {
            return MenuStyle.New(light);
        }

        static void Item(ContextMenuStrip m, string text, Action a)
        {
            var mi = new ToolStripMenuItem(text);
            mi.Click += (o, e) => { try { a(); } catch (Exception ex) { Program.Log(ex); } };
            m.Items.Add(mi);
        }

        void SystemMenu()
        {
            Show(SystemMenuItems(), rLogo);
        }

        internal ContextMenuStrip SystemMenuItems()
        {
            var m = NewMenu();
            if (CompactSystemMenu)
            {
                Item(m, "Administrador de tareas", SystemActions.TaskManager);
                m.Items.Add(new ToolStripSeparator());
                if (OpenSettings != null)
                {
                    Item(m, "Ajustes de MacDock...", OpenSettings);
                    m.Items.Add(new ToolStripSeparator());
                }
            }
            else
            {
                Item(m, "Menú Inicio", SystemActions.StartMenu);
                Item(m, "Acerca de este equipo", SystemActions.About);
                m.Items.Add(new ToolStripSeparator());
                Item(m, "Centro de Control...", () =>
                {
                    var anchor = new Point(X + (int)(200 * s), Y + H + (int)(6 * s));
                    SystemActions.OpenControlCenter(s, light, anchor, Screen.FromPoint(anchor).WorkingArea, ToggleTheme);
                });
                Item(m, "Configuración", SystemActions.WindowsSettings);
                Item(m, "Administrador de tareas", SystemActions.TaskManager);
                if (OpenSettings != null)
                {
                    m.Items.Add(new ToolStripSeparator());
                    Item(m, "Ajustes de MacDock...", OpenSettings);
                }
                m.Items.Add(new ToolStripSeparator());
            }
            Item(m, "Suspender", SystemActions.Suspend);
            ((ToolStripMenuItem)m.Items[m.Items.Count - 1]).Enabled = PowerActions.CanSuspend();
            Item(m, "Reiniciar...", SystemActions.Restart);
            Item(m, "Apagar...", SystemActions.Shutdown);
            m.Items.Add(new ToolStripSeparator());
            Item(m, "Bloquear pantalla", SystemActions.Lock);
            Item(m, "Cerrar sesión...", SystemActions.SignOut);
            return m;
        }

        // El icono del Dock reutiliza este mismo menu cuando la barra es minima.
        public void ShowSystemMenu(Point screenPoint)
        {
            Show(SystemMenuItems(), screenPoint);
        }

        void AppMenu()
        {
            IntPtr h = fgWnd;
            if (h == IntPtr.Zero || appName == "Escritorio") return;
            var m = NewMenu();
            Item(m, "Minimizar", () => N.ShowWindow(h, 6));
            Item(m, N.IsZoomed(h) ? "Restaurar tamaño" : "Maximizar", () => N.ShowWindow(h, N.IsZoomed(h) ? 9 : 3));
            m.Items.Add(new ToolStripSeparator());
            Item(m, "Cerrar ventana", () => N.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero));
            Show(m, rApp);
        }

        void Show(ContextMenuStrip m, RectangleF r)
        {
            Show(m, new Point(X + (int)r.X, Y + H));
        }

        void Show(ContextMenuStrip m, Point p)
        {
            N.SetForegroundWindow(Handle);
            menuOpen = true;
            m.Closed += (o, e) =>
            {
                menuOpen = false;
                autoLeaveAt = DateTime.MaxValue;
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(m.Dispose));
                else m.Dispose();
            };
            m.Show(p);
        }

        // ---------- reservar el espacio arriba (como Mac) ----------
        void RegisterAppBar()
        {
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA));
            abd.hWnd = Handle; abd.uCallbackMessage = appBarMsg;
            N.SHAppBarMessage(0, ref abd);
            appBarOn = true;
            SetPos();
        }

        void SetPos()
        {
            if (!appBarOn) return;
            var b = Screen.PrimaryScreen.Bounds;
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA));
            abd.hWnd = Handle; abd.uEdge = 1;
            abd.rc.left = b.Left; abd.rc.right = b.Right; abd.rc.top = b.Top; abd.rc.bottom = b.Top + BarHeight;
            N.SHAppBarMessage(2, ref abd);
            abd.rc.bottom = abd.rc.top + BarHeight;
            N.SHAppBarMessage(3, ref abd);
        }

        public void ReRegister() { if (autoHidden) return; if (appBarOn) { Unregister(); } RegisterAppBar(); Redraw(true); }

        public void SetMinimal(bool on) { minimal = on; Redraw(true); }

        void Unregister()
        {
            if (!appBarOn) return;
            var abd = new N.APPBARDATA(); abd.cbSize = Marshal.SizeOf(typeof(N.APPBARDATA)); abd.hWnd = Handle;
            N.SHAppBarMessage(1, ref abd);
            appBarOn = false;
        }

        public void OnDisplayChanged(float scale)
        {
            s = scale;
            var b = Screen.PrimaryScreen.Bounds;
            W = b.Width; H = BarHeight; X = b.Left; Y = b.Top;
            SetPos(); Redraw(true);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == appBarMsg && appBarMsg != 0 && m.WParam.ToInt32() == 1) SetPos();
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                DisposeResources();
                surface.Dispose();
                anim.Stop(); anim.Dispose();
                if (netAvail != null) NetworkChange.NetworkAvailabilityChanged -= netAvail;
                if (netAddr != null) NetworkChange.NetworkAddressChanged -= netAddr;
                netAvail = null; netAddr = null;
                UnsubscribeFg(); Unregister();
                timer.Stop(); timer.Dispose();
            }
            catch { }
            base.OnFormClosing(e);
        }
    }

    // Centro de Control con el diseno modular Bento de macOS Sonoma / Sequoia.
    // Adaptado del Centro de Control de MacDock (MIT). Ver LICENSE.
    // El constructor no consulta el sistema: todo se lee en un hilo de fondo al crear la ventana.
    // Fuentes, pinceles, lapices y trazados se cachean; OnPaint no crea objetos GDI nuevos.
    partial class ControlCenter : Form
    {
        public static ControlCenter Current;
        public static Func<bool> FullscreenBlock;   // lo conecta el dock: true = app a pantalla completa
        static DateTime closedAt = DateTime.MinValue;

        public static void CloseIfOpen()
        {
            ControlCenter c = Current;
            if (c != null && !c.IsDisposed) { try { c.Close(); } catch { } }
        }

        internal void RefitDisplay()
        {
            var current = Bounds;
            var area = Screen.FromRectangle(current).WorkingArea;
            if (area == monitorBounds && area.Contains(current)) return;
            var fitted = Ui.FitToArea(current, area);
            int dx = fitted.X - current.X, dy = fitted.Y - current.Y;
            monitorBounds = area;
            StopDrawerAnimation();
            capsuleAnchor.Offset(dx, dy);
            originalBounds.Offset(dx, dy);
            baseBounds.Offset(dx, dy);
            originalBounds = Ui.FitToArea(originalBounds, area);
            baseBounds = Ui.FitToArea(baseBounds, area);
            Bounds = fitted;
            LayoutCards();
            if (capsules == null && expandedDrawer != null) ResizeDrawer(expandedDrawer, false);
        }

        public static void Toggle(float scale, bool light, Point anchor, Rectangle screenBounds, bool fromTop, Action toggleThemeAction)
        {
            if (FullscreenBlock != null && FullscreenBlock()) return;
            if (Current != null && !Current.IsDisposed) { Current.Close(); return; }
            if ((DateTime.Now - closedAt).TotalMilliseconds < 250) return;
            Current = new ControlCenter(scale, light, anchor, screenBounds, fromTop, toggleThemeAction);
            Current.openedAt = DateTime.Now.Ticks;
            Current.FormClosed += (o, e) => { closedAt = DateTime.Now; Current = null; };
            if (Current.capsules != null)
            {
                if (Ui.ClientAreaAnimation) Current.Opacity = .38;
                Current.CaptureCapsuleBackdrop();
            }
            Current.Show();
            Current.Activate();
            N.SetForegroundWindow(Current.Handle);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        float s; bool light;
        Action onToggleTheme;
        Rectangle baseBounds, monitorBounds, originalBounds;
        RectangleF wifiChevron, btChevron;
        RectangleF audioHint;
        int connectionPressed;
        DeviceDrawer audioDrawer, wifiDrawer, btDrawer, peripheralDrawer;
        Button peripheralButton;
        ContextMenuStrip peripheralMenu;
        static IList<PeripheralEntry> peripherals;
        static Func<string, string> peripheralName;
        static Action<string, string> savePeripheral;
        static int peripheralShape, peripheralColor;
        static bool peripheralPercent = true;
        internal static Action RefreshPeripherals;

        internal static void SetPeripherals(IList<PeripheralEntry> values, Func<string, string> name, Action<string, string> save,
            int shape, int color, bool percent)
        {
            peripherals = values; peripheralName = name; savePeripheral = save;
            peripheralShape = shape; peripheralColor = color; peripheralPercent = percent;
            if (Current != null && !Current.IsDisposed) Current.UpdatePeripherals();
        }
        DeviceDrawer expandedDrawer;
        readonly bool fromMenuBar;
        readonly RenderSurface drawerFrame = new RenderSurface(true);
        System.Windows.Forms.Timer drawerAnimation;
        long drawerStarted;
        int drawerFrom, drawerTo, drawerFrameHeight;
        int bluetoothShownState = int.MinValue, drawerReadVersion;
        enum DrawerModule { Wifi, Audio, Bluetooth }
        bool confirmingNetwork;
        readonly System.Threading.CancellationTokenSource connectionRead = new System.Threading.CancellationTokenSource();
        float volume = 0.5f, brightness = 0.8f;
        bool muted, netOn = true, isEthernet, dndOn, isDesktop = true, highPerfPlan;
        int wifiState = -2, btState = -2;            // -2 = leyendo, -1 = no disponible, 0 = off, 1 = on
        bool shareOn, busyWifi, busyBt, shareAvailable, dndAvailable = true;
        string wifiName, btDevice, netLabel = "Conectado";
        string mediaTitle = "Reproductor multimedia", mediaApp = "Ahora suena";
        bool mediaPlaying;
        Bitmap art;
        bool mediaAttached;
        int cpuPct = 8, ramPct = 35;
        float ramUsedGb = 6f, ramTotalGb = 16f;
        float batteryPct; bool charging, hasBattery;
        int dragSlider, hoverPart;
        int refreshFast, refreshSlow;
        long openedAt, firstPaintAt, slowAppliedAt;   // tiempos de presentacion (con Diagnostico)

        RectangleF rConnCard, rWifiRow, rBtRow, rShareRow;
        RectangleF rDarkCard, rDndCard, rDispCard;
        RectangleF rBrightCard, rBrightTrack;
        RectangleF rSoundCard, rSoundTrack, rMuteBtn, rAudioOutBtn;
        RectangleF rMediaCard, rMediaIcon, rPrevBtn, rPlayBtn, rNextBtn;
        RectangleF rFootPower, rFootSnip;

        Font fTitle, fSub, fMini, fIcon;
        StringFormat sfCenter, sfEllipsis;
        readonly Dictionary<int, SolidBrush> brushes = new Dictionary<int, SolidBrush>();
        readonly Dictionary<int, Pen> pens = new Dictionary<int, Pen>();
        GraphicsPath pConnCard, pDarkCard, pDndCard, pDispCard, pBrightCard, pSoundCard, pMediaCard;
        GraphicsPath pBrightTrack, pSoundTrack, pHover1, pHover2, pHover3, pMediaIcon, pFootPower, pFootSnip;

        // Ultimo estado conocido del panel: la siguiente apertura lo muestra al instante (< 100 ms)
        // y actualiza los valores reales por detras. Solo campos simples (sin bitmaps ni GDI).
        sealed class KnownState
        {
            public float Volume = 0.5f, Brightness = 0.8f; public bool Muted;
            public int WifiState = -2, BtState = -2; public string WifiName, BtDevice, NetLabel;
            public bool NetOn, IsEth, ShareAvail, ShareOn, DndOn, DndAvail = true, IsDesktop = true, HighPerf;
            public int Cpu = 8, RamPct = 35; public float RamUsed = 6f, RamTotal = 16f;
            public float BatteryPct; public bool Charging, HasBattery;
            public string MediaTitle, MediaApp; public bool MediaPlaying;
        }
        static readonly KnownState Known = new KnownState();
        public static Func<bool> Diag;   // conecta cfg.Diagnostico: registra tiempos de presentacion

        void LoadKnown()
        {
            volume = Known.Volume; brightness = Known.Brightness; muted = Known.Muted;
            wifiState = Known.WifiState; btState = Known.BtState;
            wifiName = Known.WifiName; btDevice = Known.BtDevice; netLabel = Known.NetLabel;
            netOn = Known.NetOn; isEthernet = Known.IsEth;
            shareAvailable = Known.ShareAvail; shareOn = Known.ShareOn;
            dndOn = Known.DndOn; dndAvailable = Known.DndAvail;
            isDesktop = Known.IsDesktop; highPerfPlan = Known.HighPerf;
            cpuPct = Known.Cpu; ramPct = Known.RamPct; ramUsedGb = Known.RamUsed; ramTotalGb = Known.RamTotal;
            batteryPct = Known.BatteryPct; charging = Known.Charging; hasBattery = Known.HasBattery;
            if (Known.MediaTitle != null) { mediaTitle = Known.MediaTitle; mediaApp = Known.MediaApp; mediaPlaying = Known.MediaPlaying; }
        }

        void SaveKnown()
        {
            Known.Volume = volume; Known.Brightness = brightness; Known.Muted = muted;
            Known.WifiState = wifiState; Known.BtState = btState;
            Known.WifiName = wifiName; Known.BtDevice = btDevice; Known.NetLabel = netLabel;
            Known.NetOn = netOn; Known.IsEth = isEthernet;
            Known.ShareAvail = shareAvailable; Known.ShareOn = shareOn;
            Known.DndOn = dndOn; Known.DndAvail = dndAvailable;
            Known.IsDesktop = isDesktop; Known.HighPerf = highPerfPlan;
            Known.Cpu = cpuPct; Known.RamPct = ramPct; Known.RamUsed = ramUsedGb; Known.RamTotal = ramTotalGb;
            Known.BatteryPct = batteryPct; Known.Charging = charging; Known.HasBattery = hasBattery;
            Known.MediaTitle = mediaTitle; Known.MediaApp = mediaApp; Known.MediaPlaying = mediaPlaying;
        }

        ControlCenter(float scale, bool lightTheme, Point anchor, Rectangle screen, bool fromTop, Action toggleTheme)
            : this(scale, lightTheme, anchor, screen, fromTop, toggleTheme, null,
                 ReadGlass == null || ReadGlass(), ReadGlassIntensity == null ? 65 : ReadGlassIntensity(),
                 ReadGlassBlur == null ? DefaultGlassBlur : ReadGlassBlur())
        {
        }

        ControlCenter(float scale, bool lightTheme, Point anchor, Rectangle screen, bool fromTop, Action toggleTheme,
            bool? previewCapsules, bool glass, int intensity, int blur)
        {
            s = scale; light = lightTheme; onToggleTheme = toggleTheme;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            StartPosition = FormStartPosition.Manual; DoubleBuffered = true;
            BackColor = light ? Color.FromArgb(236, 236, 242) : Color.FromArgb(30, 30, 36);

            fromMenuBar = fromTop;
            int w = Math.Min(screen.Width, (int)(332 * s)), h = Math.Min(screen.Height, (int)(430 * s));
            int x = fromTop ? Math.Min(screen.Right - w - (int)(10 * s), Math.Max(screen.Left + (int)(10 * s), anchor.X - w))
                            : Math.Min(screen.Right - w - (int)(10 * s), Math.Max(screen.Left + (int)(10 * s), anchor.X - w / 2));
            int y = fromTop ? anchor.Y : Math.Max(screen.Top + (int)(10 * s), anchor.Y - h - (int)(8 * s));
            Bounds = new Rectangle(Math.Max(screen.Left, x), Math.Max(screen.Top, Math.Min(screen.Bottom - h, y)), w, h);
            originalBounds = baseBounds = Bounds;
            monitorBounds = screen;

            if (!previewCapsules.HasValue) LoadKnown();
            else
            {
                brightness = .65f; volume = .45f; capsuleBrightness = true;
                if (previewCapsules.Value) { wifiState = 1; btState = 0; mediaTitle = "No se reproduce"; }
            }
            CreateResources();
            if (previewCapsules ?? (UseCapsules != null && UseCapsules())) EnableCapsules(anchor, glass, intensity, blur);
            else LayoutCards();
        }

        internal static ControlCenter CreateSettingsPreview(bool capsules, bool light, float scale, bool glass, int intensity, int blur)
        {
            var canvas = new Rectangle(0, 0, 2400, 2400);
            var preview = new ControlCenter(scale, light, new Point(1000, 100), canvas, true, null, capsules, glass, intensity, blur);
            try { if (capsules) preview.SampleCapsuleBackdrop(); return preview; }
            catch { preview.Dispose(); throw; }
        }

        internal Bitmap RenderSettingsPreview(Size maximum, int intensity, int blur)
        {
            SetGlassMaterial(intensity, blur);
            float fit = Math.Min(maximum.Width / (float)Width, maximum.Height / (float)Height);
            var bitmap = new Bitmap(Math.Max(1, (int)(Width * fit)), Math.Max(1, (int)(Height * fit)));
            try
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(BackColor);
                    g.ScaleTransform(fit, fit);
                    if (glassSharp != null) g.DrawImage(glassSharp, BackdropBounds);
                    using (var paint = new PaintEventArgs(g, ClientRectangle)) OnPaint(paint);
                }
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        // ---- recursos GDI cacheados ----
        void CreateResources()
        {
            fTitle = new Font(UiFont.Semi, 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fSub = new Font(UiFont.Reg, 10.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fMini = new Font(UiFont.Semi, 10.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fIcon = new Font("Segoe MDL2 Assets", 13.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            sfEllipsis = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        }

        SolidBrush B(Color c)
        {
            int k = c.ToArgb(); SolidBrush b;
            if (!brushes.TryGetValue(k, out b)) { b = new SolidBrush(c); brushes[k] = b; }
            return b;
        }

        Pen P(Color c)
        {
            int k = c.ToArgb(); Pen p;
            if (!pens.TryGetValue(k, out p)) { p = new Pen(c, 1f); pens[k] = p; }
            return p;
        }

        void ResetColors()
        {
            foreach (var b in brushes.Values) b.Dispose();
            foreach (var p in pens.Values) p.Dispose();
            brushes.Clear(); pens.Clear();
        }

        void DisposePaths()
        {
            var paths = new GraphicsPath[] { pConnCard, pDarkCard, pDndCard, pDispCard, pBrightCard, pSoundCard, pMediaCard,
                pBrightTrack, pSoundTrack, pHover1, pHover2, pHover3, pMediaIcon, pFootPower, pFootSnip };
            foreach (var p in paths) if (p != null) p.Dispose();
            pConnCard = pDarkCard = pDndCard = pDispCard = pBrightCard = pSoundCard = pMediaCard = null;
            pBrightTrack = pSoundTrack = pHover1 = pHover2 = pHover3 = pMediaIcon = pFootPower = pFootSnip = null;
        }

        void DisposeResources()
        {
            DisposePaths();
            ResetColors();
            if (fTitle != null) { fTitle.Dispose(); fTitle = null; }
            if (fSub != null) { fSub.Dispose(); fSub = null; }
            if (fMini != null) { fMini.Dispose(); fMini = null; }
            if (fIcon != null) { fIcon.Dispose(); fIcon = null; }
            if (sfCenter != null) { sfCenter.Dispose(); sfCenter = null; }
            if (sfEllipsis != null) { sfEllipsis.Dispose(); sfEllipsis = null; }
        }

        // ---- colores del tema (structs: no asignan memoria) ----
        Color CardBg { get { return light ? Color.FromArgb(250, 250, 253) : Color.FromArgb(44, 44, 52); } }
        Color CardBorder { get { return light ? Color.FromArgb(22, 0, 0, 0) : Color.FromArgb(32, 255, 255, 255); } }
        Color FgCol { get { return light ? Color.FromArgb(24, 24, 28) : Color.FromArgb(242, 242, 246); } }
        Color SubCol { get { return light ? Color.FromArgb(93, 93, 103) : Color.FromArgb(170, 170, 181); } }
        Color BlueCol { get { return Ui.Accent; } }
        Color GreenCol { get { return Color.FromArgb(48, 209, 88); } }
        Color PurpleCol { get { return Color.FromArgb(94, 92, 230); } }
        Color OffCol { get { return light ? Color.FromArgb(220, 220, 228) : Color.FromArgb(68, 68, 78); } }
        Color HoverCol { get { return Ui.Hover(light); } }

        void LayoutCards()
        {
            if (capsules != null) { LayoutCapsules(); return; }
            float p = 12 * s, gap = 9 * s;
            int width = baseBounds.Width;
            float colW = (width - p * 2 - gap) / 2f;
            float topH = 134 * s;

            rConnCard = new RectangleF(p, p, colW, topH);
            float rh = topH / 3f;
            rWifiRow = new RectangleF(rConnCard.X, rConnCard.Y, colW, rh);
            wifiChevron = new RectangleF(rWifiRow.Right - 24 * s, rWifiRow.Y, 24 * s, rh);
            rBtRow = new RectangleF(rConnCard.X, rConnCard.Y + rh, colW, rh);
            btChevron = new RectangleF(rBtRow.Right - 24 * s, rBtRow.Y, 24 * s, rh);
            rShareRow = new RectangleF(rConnCard.X, rConnCard.Y + rh * 2, colW, rh);

            float rx = p + colW + gap;
            float halfH = (topH - gap) / 2f;
            rDarkCard = new RectangleF(rx, p, colW, halfH);
            if (dndAvailable)
            {
                float miniW = (colW - gap) / 2f;
                rDndCard = new RectangleF(rx, p + halfH + gap, miniW, halfH);
                rDispCard = new RectangleF(rx + miniW + gap, p + halfH + gap, miniW, halfH);
            }
            else
            {
                rDndCard = RectangleF.Empty;
                rDispCard = new RectangleF(rx, p + halfH + gap, colW, halfH);
            }

            float y = p + topH + gap;
            float slCardH = 66 * s;
            rBrightCard = new RectangleF(p, y, width - p * 2, slCardH);
            rBrightTrack = new RectangleF(rBrightCard.X + 12 * s, rBrightCard.Y + 31 * s, rBrightCard.Width - 24 * s, 24 * s);

            y += slCardH + gap;
            rSoundCard = new RectangleF(p, y, width - p * 2, slCardH);
            rSoundTrack = new RectangleF(rSoundCard.X + 12 * s, rSoundCard.Y + 31 * s, rSoundCard.Width - 54 * s, 24 * s);
            rMuteBtn = new RectangleF(rSoundTrack.X, rSoundTrack.Y, 28 * s, rSoundTrack.Height);
            rAudioOutBtn = new RectangleF(rSoundCard.Right - 34 * s, rSoundTrack.Y, 24 * s, 24 * s);
            audioHint = new RectangleF(rAudioOutBtn.Right - 131 * s, rAudioOutBtn.Bottom + 3 * s, 131 * s, 22 * s);

            y += slCardH + gap;
            float mediaH = 58 * s;
            rMediaCard = new RectangleF(p, y, width - p * 2, mediaH);
            float btnSz = 28 * s, btnY = rMediaCard.Y + (mediaH - btnSz) / 2f;
            rNextBtn = new RectangleF(rMediaCard.Right - 10 * s - btnSz, btnY, btnSz, btnSz);
            rPlayBtn = new RectangleF(rNextBtn.X - 4 * s - btnSz, btnY, btnSz, btnSz);
            rPrevBtn = new RectangleF(rPlayBtn.X - 4 * s - btnSz, btnY, btnSz, btnSz);
            float d = 36 * s;
            rMediaIcon = new RectangleF(rMediaCard.X + 11 * s, rMediaCard.Y + (mediaH - d) / 2f, d, d);

            y += mediaH + gap;
            rFootPower = new RectangleF(width - p - 154 * s, y + 1 * s, 88 * s, 25 * s);
            rFootSnip = new RectangleF(width - p - 60 * s, y + 1 * s, 60 * s, 25 * s);

            BuildPaths();
        }

        void BuildPaths()
        {
            DisposePaths();
            float rad = 12 * s;
            pConnCard = Ui.RoundPath(rConnCard, rad);
            pDarkCard = Ui.RoundPath(rDarkCard, rad);
            if (rDndCard.Width > 0) pDndCard = Ui.RoundPath(rDndCard, rad);
            pDispCard = Ui.RoundPath(rDispCard, rad);
            pBrightCard = Ui.RoundPath(rBrightCard, rad);
            pSoundCard = Ui.RoundPath(rSoundCard, rad);
            pMediaCard = Ui.RoundPath(rMediaCard, rad);
            pBrightTrack = Ui.RoundPath(rBrightTrack, rBrightTrack.Height / 2f);
            pSoundTrack = Ui.RoundPath(rSoundTrack, rSoundTrack.Height / 2f);
            pHover1 = Ui.RoundPath(RectangleF.Inflate(rWifiRow, -4 * s, -2 * s), 8 * s);
            pHover2 = Ui.RoundPath(RectangleF.Inflate(rBtRow, -4 * s, -2 * s), 8 * s);
            pHover3 = Ui.RoundPath(RectangleF.Inflate(rShareRow, -4 * s, -2 * s), 8 * s);
            pMediaIcon = Ui.RoundPath(rMediaIcon, 8 * s);
            pFootPower = Ui.RoundPath(rFootPower, rFootPower.Height / 2f);
            pFootSnip = Ui.RoundPath(rFootSnip, rFootSnip.Height / 2f);
        }

        // ---- lectura del sistema en segundo plano ----
        sealed class Snap
        {
            public bool Fast, Slow, CapsuleBrightness;
            public bool Desktop, NetOn, IsEth, Muted, Dnd, DndAvail, Share, ShareAvail, High, Charging, HasBattery;
            public float Volume, Brightness, RamUsed, RamTotal, BatteryPct;
            public int Wifi, Bt, Cpu, RamPct;
            public string Label, Ssid, BtDev;
        }

        void PostSnap(Snap q)
        {
            try
            {
                if (IsHandleCreated) BeginInvoke(new Action<Snap>(Apply), q);
            }
            catch (InvalidOperationException) { }
        }

        // Fase rapida (volumen, brillo, red, CPU/bateria) y fase lenta (antenas, SSID, Bluetooth, multimedia).
        void RefreshAllAsync()
        {
            if (System.Threading.Interlocked.CompareExchange(ref refreshFast, 1, 0) == 0)
            {
                var token = connectionRead.Token;
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    var q = new Snap { Fast = true };
                    try
                    {
                        if (token.IsCancellationRequested) return;
                        q.Desktop = DeviceProfile.IsDesktop;
                        bool net, eth; string lbl;
                        SystemStats.GetNetworkInfo(out net, out eth, out lbl);
                        q.NetOn = net; q.IsEth = eth; q.Label = lbl;
                        bool mut;
                        q.Volume = AudioSessions.GetMasterVolume(out mut); q.Muted = mut;
                        if (capsules == null) q.Brightness = DisplayBrightness.Get();
                        else q.CapsuleBrightness = DisplayBrightness.TryReadPanelBrightness(out q.Brightness);
                        if (q.Desktop)
                        {
                            int cpu, ramPct; float used, total;
                            SystemStats.SampleCpuAndRam(out cpu, out ramPct, out used, out total);
                            q.Cpu = cpu; q.RamPct = ramPct; q.RamUsed = used; q.RamTotal = total;
                            q.High = SystemStats.IsHighPerformancePlan();
                        }
                        else
                        {
                            var ps = SystemInformation.PowerStatus;
                            q.BatteryPct = ps.BatteryLifePercent;
                            q.Charging = ps.PowerLineStatus == PowerLineStatus.Online;
                            q.HasBattery = ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery && ps.BatteryLifePercent >= 0f && ps.BatteryLifePercent <= 1f;
                        }
                    }
                    catch (Exception ex) { Program.Log(ex); }
                    finally
                    {
                        if (!token.IsCancellationRequested) PostSnap(q);
                        System.Threading.Interlocked.Exchange(ref refreshFast, 0);
                        if (!token.IsCancellationRequested) RefreshSlowPhase(token);
                    }
                });
            }
        }

        void RefreshSlowPhase(System.Threading.CancellationToken token)
        {
            if (System.Threading.Interlocked.CompareExchange(ref refreshSlow, 1, 0) != 0) return;
            var q = new Snap { Slow = true };
            try
            {
                if (token.IsCancellationRequested) return;
                q.Wifi = SysToggles.GetRadio(SysToggles.WiFi);
                if (token.IsCancellationRequested) return;
                q.Bt = SysToggles.GetRadio(SysToggles.Bluetooth);
                q.Ssid = q.Wifi == 1 ? SysToggles.GetWifiName() : null;
                var bts = q.Bt == 1 ? SysToggles.GetBluetoothConnected() : new List<string>();
                q.BtDev = bts.Count == 0 ? null : bts.Count == 1 ? bts[0] : bts[0] + " +" + (bts.Count - 1);
                q.ShareAvail = SysToggles.NearShareAvailable;
                q.Share = q.ShareAvail && SysToggles.GetNearShare();
                q.Dnd = SysToggles.GetDnd();
                q.DndAvail = SysToggles.DndAvailable;

            }
            catch (Exception ex) { Program.Log(ex); }
            finally { PostSnap(q); System.Threading.Interlocked.Exchange(ref refreshSlow, 0); }
        }

        void ApplyMedia(MediaMonitor.Track track)
        {
            mediaTitle = track.Title; mediaApp = track.Artist; mediaPlaying = track.Playing; art = track.Art;
            SaveKnown();
            Invalidate(Rectangle.Ceiling(rMediaCard));
        }

        // Un solo punto de aplicacion: cada bloque actualiza solo los campos que trae.
        void Apply(Snap q)
        {
            if (closed || IsDisposed) return;
            if (q.Fast)
            {
                isDesktop = q.Desktop;
                netOn = q.NetOn; isEthernet = q.IsEth; if (q.Label != null) netLabel = q.Label;
                if ((capsuleInput & 2) == 0) { muted = q.Muted; volume = q.Volume; }
                if ((capsuleInput & 1) == 0) brightness = q.Brightness;
                if (capsules != null && capsuleBrightness != q.CapsuleBrightness)
                {
                    capsuleBrightness = q.CapsuleBrightness;
                    LayoutCapsules();
                }
                if (capsules != null) SetCapsuleLevels(dragSlider == 0);
                if (q.Desktop)
                {
                    cpuPct = q.Cpu; ramPct = q.RamPct; ramUsedGb = q.RamUsed; ramTotalGb = q.RamTotal;
                    highPerfPlan = q.High;
                }
                else { batteryPct = q.BatteryPct; charging = q.Charging; hasBattery = q.HasBattery; }
            }
            if (q.Slow)
            {
                if (!busyWifi) { wifiState = q.Wifi; wifiName = q.Ssid; }
                if (!busyBt) { btState = q.Bt; btDevice = q.BtDev; SyncBluetoothDrawer(); }
                shareAvailable = q.ShareAvail; shareOn = q.Share;
                if (dndAvailable != q.DndAvail)
                {
                    dndAvailable = q.DndAvail;
                    LayoutCards();
                }
                dndOn = q.Dnd;
            }
            SaveKnown();
            if (slowAppliedAt == 0 && q.Slow)
            {
                slowAppliedAt = DateTime.Now.Ticks;
                if (Diag != null && Diag())
                {
                    string timing = "CC: presentacion inicial " + ((firstPaintAt - openedAt) / (float)TimeSpan.TicksPerMillisecond).ToString("0") + " ms; actualizacion completa " + ((slowAppliedAt - openedAt) / (float)TimeSpan.TicksPerMillisecond).ToString("0") + " ms tras abrir";
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => Program.Log(timing));
                }
            }
            Invalidate();
        }

        // Al encender/apagar antenas solo se relee lo necesario.
        void ReadRadiosAsync()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int w = SysToggles.GetRadio(SysToggles.WiFi), b = SysToggles.GetRadio(SysToggles.Bluetooth);
                bool n, eth; string lbl;
                SystemStats.GetNetworkInfo(out n, out eth, out lbl);
                string ssid = w == 1 ? SysToggles.GetWifiName() : null;
                var bts = b == 1 ? SysToggles.GetBluetoothConnected() : new List<string>();
                string btName = bts.Count == 0 ? null : bts.Count == 1 ? bts[0] : bts[0] + " +" + (bts.Count - 1);
                try
                {
                    if (!IsHandleCreated) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        if (!busyWifi) { wifiState = w; wifiName = ssid; }
                        if (!busyBt) { btState = b; btDevice = btName; SyncBluetoothDrawer(); }
                        netOn = n; isEthernet = eth; if (lbl != null) netLabel = lbl;
                        Invalidate();
                    }));
                }
                catch { }
            });
        }

        void ToggleRadio(int kind)
        {
            bool isWifi = kind == SysToggles.WiFi;
            int cur = isWifi ? wifiState : btState;
            if (cur < 0) return;
            bool want = cur != 1;
            if (isWifi) { wifiState = want ? 1 : 0; busyWifi = true; } else { btState = want ? 1 : 0; busyBt = true; }
            if (!isWifi) SyncBluetoothDrawer();
            Invalidate();
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = SysToggles.SetRadio(kind, want);
                if (want) System.Threading.Thread.Sleep(isWifi ? 2500 : 3500);
                try
                {
                    if (!IsHandleCreated) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        busyWifi = false; busyBt = false;
                        if (!ok) MessageBox.Show(this, "Windows no dejo cambiar " + (isWifi ? "el Wi-Fi" : "el Bluetooth") + ".\nPuede que este bloqueado por el modo avion o por la configuracion del equipo.", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        ReadRadiosAsync();
                    }));
                }
                catch { }
            });
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwmTheme();
#if L1_TEST
            if (c4SimulatedWindow) return;
#endif
            RefreshAllAsync();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
#if L1_TEST
            if (c4SimulatedWindow) return;
#endif
            mediaAttached = true;
            MediaMonitor.Attach(ApplyMedia, false);
            UpdatePeripherals();
            if (RefreshPeripherals != null) RefreshPeripherals();
            if (capsules != null) AnimateCapsules();
        }

        void DetachMedia()
        {
            if (!mediaAttached) return;
            mediaAttached = false;
            art = null;
            MediaMonitor.Detach(ApplyMedia, false);
        }

        void ApplyDwmTheme()
        {
            try
            {
                int round = capsules == null ? 2 : 1; DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int dark = light ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                int border = capsules == null ? (light ? 0x00CFCFD6 : 0x00484852) : unchecked((int)0xFFFFFFFE);
                DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { }
        }

        bool closed;
        System.Threading.CancellationTokenSource drawerRead;

        void CancelDrawerRead()
        {
            if (drawerRead == null) return;
            drawerRead.Cancel();
            drawerRead.Dispose();
            drawerRead = null;
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (!closed && !confirmingNetwork && !editingPieces) Close(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible && capsules != null)
            {
                StopCapsuleMotion();
                ReleaseCapsuleBackdrop();
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (closed) return;
            closed = true;
            ReleaseCapsuleBackdrop();
            CancelDrawerRead();
            connectionRead.Cancel();
            connectionRead.Dispose();
            DisposeDrawerFrame();
            DetachMedia();
            DisposeResources();
            try { Program.TrimMemory(); } catch { }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCapsules();
                CancelDrawerRead();
                DetachMedia(); DisposeDrawerFrame();
                if (peripheralMenu != null) peripheralMenu.Dispose();
                if (!closed)
                {
                    closed = true;
                    connectionRead.Dispose();
                    DisposeResources();
                }
            }
            base.Dispose(disposing);
        }

        void DisposeDrawerFrame()
        {
            StopDrawerAnimation();
            drawerFrame.Dispose();
        }

        void ToggleConnections(bool audio)
        {
            DeviceDrawer drawer = audio ? audioDrawer : wifiDrawer;
            if (drawer == null)
            {
                drawer = CreateConnections(audio);
                if (audio) audioDrawer = drawer; else wifiDrawer = drawer;
                AddDrawer(drawer);
            }
            ToggleDrawer(drawer, Ui.ClientAreaAnimation);
        }

        void ToggleBluetoothDrawer()
        {
            if (btDrawer == null)
            {
                btDrawer = CreateBluetoothDrawer();
                AddDrawer(btDrawer);
            }
            ToggleDrawer(btDrawer, Ui.ClientAreaAnimation);
        }

        void UpdatePeripherals()
        {
            bool any = peripherals != null && peripherals.Count > 0;
            if (capsules != null)
            {
                if (peripheralDrawer != null)
                {
                    if (!any && expandedDrawer == peripheralDrawer) ToggleDrawer(peripheralDrawer, false);
                    else if (any) FillPeripherals();
                }
                Invalidate();
                return;
            }
            if (any == (peripheralButton != null))
            {
                if (any && peripheralDrawer != null) FillPeripherals();
                return;
            }
            if (!any && peripheralDrawer == expandedDrawer && expandedDrawer != null)
                ToggleDrawer(peripheralDrawer, false);
            int rowHeight = any ? (int)Math.Round(36 * s) : 0;
            if (originalBounds.Height + rowHeight > monitorBounds.Height) return;
            if (!any)
            {
                peripheralButton.Dispose(); peripheralButton = null;
                if (peripheralDrawer != null) { peripheralDrawer.Dispose(); peripheralDrawer = null; }
            }
            baseBounds = originalBounds;
            baseBounds.Height += rowHeight;
            if (!fromMenuBar) baseBounds.Y -= rowHeight;
            baseBounds.Y = Math.Max(monitorBounds.Top, Math.Min(baseBounds.Y, monitorBounds.Bottom - baseBounds.Height));
            StopDrawerAnimation();
            ApplyDrawerHeight(baseBounds.Height);
            if (any)
            {
                peripheralButton = new Button { FlatStyle = FlatStyle.Flat, Text = "Periféricos",
                    AccessibleName = "Periféricos", BackColor = CardBg, ForeColor = FgCol,
                    Bounds = new Rectangle((int)(10 * s), baseBounds.Height - rowHeight + (int)(2 * s),
                        baseBounds.Width - (int)(20 * s), rowHeight - (int)(5 * s)) };
                peripheralButton.FlatAppearance.BorderColor = CardBorder;
                peripheralButton.Click += (o, e) => TogglePeripheralDrawer();
                Controls.Add(peripheralButton);
            }
            if (expandedDrawer != null) ResizeDrawer(expandedDrawer, false);
            Invalidate();
        }

        void TogglePeripheralDrawer()
        {
            if (peripheralDrawer == null)
            {
                if (peripherals == null || peripherals.Count == 0) return;
                peripheralDrawer = new DeviceDrawer(s, light, "Periféricos", "Preferencias de Bluetooth…",
                    () => OpenDevicePreferences("ms-settings:bluetooth"), TogglePeripheralDrawer);
                AddDrawer(peripheralDrawer);
                FillPeripherals();
            }
            ToggleDrawer(peripheralDrawer, Ui.ClientAreaAnimation);
        }

        void FillPeripherals()
        {
            if (peripheralDrawer == null) return;
            peripheralDrawer.RingName = peripheralName;
            peripheralDrawer.RingMenu = (id, name, at) => ShowPeripheralMenu(id, name, at);
            peripheralDrawer.SetPeripherals(peripherals, peripheralShape, peripheralColor, peripheralPercent);
        }

        void ShowPeripheralMenu(string id, string name, Point at)
        {
            if (peripheralMenu != null) peripheralMenu.Dispose();
            var menu = peripheralMenu = new ContextMenuStrip();
            menu.Items.Add("Ocultar", null, (o, e) => { if (savePeripheral != null) savePeripheral(id, ""); });
            menu.Items.Add("Renombrar", null, (o, e) => RenamePeripheral(id, name));
            confirmingNetwork = true;
            menu.Closed += (o, e) =>
            {
                confirmingNetwork = false;
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() =>
                {
                    if (peripheralMenu == menu) { peripheralMenu = null; menu.Dispose(); }
                }));
            };
            menu.Show(at);
        }

        void RenamePeripheral(string id, string name)
        {
            using (var dialog = new Form { Text = "Renombrar periférico", FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false,
                MaximizeBox = false, ClientSize = new Size(325, 84) })
            {
                var input = new TextBox { Bounds = new Rectangle(12, 12, 301, 24), Text = name, MaxLength = 64,
                    AccessibleName = "Nombre del periférico" };
                var accept = new Button { Text = "Guardar", DialogResult = DialogResult.OK, Bounds = new Rectangle(155, 47, 75, 26) };
                var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(238, 47, 75, 26) };
                dialog.Controls.AddRange(new Control[] { input, accept, cancel });
                dialog.AcceptButton = accept; dialog.CancelButton = cancel;
                bool wasConfirming = confirmingNetwork;
                confirmingNetwork = true;
                try
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK && savePeripheral != null && input.Text.Trim().Length > 0)
                        savePeripheral(id, input.Text.Trim());
                }
                finally { confirmingNetwork = wasConfirming; }
            }
        }

        void AddDrawer(DeviceDrawer drawer)
        {
            drawer.Visible = false;
            drawer.ContentChanged += () => { if (expandedDrawer == drawer) ResizeDrawer(drawer, Ui.ClientAreaAnimation); };
            Controls.Add(drawer);
        }

        Point DrawerOrigin { get { return new Point((int)(10*s), baseBounds.Height); } }
        int DrawerRoom
        {
            get { return (fromMenuBar ? monitorBounds.Bottom - baseBounds.Top : baseBounds.Bottom - monitorBounds.Top)
                - baseBounds.Height - DrawerOrigin.X; }
        }

        void ToggleDrawer(DeviceDrawer drawer, bool animate)
        {
            ChangeDrawer(drawer, animate);
            if (expandedDrawer == btDrawer && btDrawer != null)
            {
                bluetoothShownState = int.MinValue;
                SyncBluetoothDrawer();
            }
            else if (expandedDrawer != null && expandedDrawer != peripheralDrawer)
                QueueDrawer(expandedDrawer, expandedDrawer == audioDrawer ? DrawerModule.Audio : DrawerModule.Wifi);
            Invalidate(Rectangle.Ceiling(RectangleF.Union(wifiChevron, btChevron)));
            Invalidate(Rectangle.Ceiling(RectangleF.Union(rAudioOutBtn, audioHint)));
        }

        void ChangeDrawer(DeviceDrawer drawer, bool animate)
        {
            var previous = expandedDrawer;
            expandedDrawer = previous == drawer ? null : drawer;
            ++drawerReadVersion;
            CancelDrawerRead();
            if (previous != null) previous.Hide();
            ResizeDrawer(expandedDrawer ?? previous, animate);
        }

        void ResizeDrawer(DeviceDrawer drawer, bool animate)
        {
            Point origin = DrawerOrigin;
            int width = baseBounds.Width - 2 * origin.X;
            int content = Math.Min(DrawerRoom, drawer.ContentHeight);
            if (width > 1 && content >= (int)(66*s))
                drawer.Bounds = new Rectangle(origin, new Size(width, content));
            else content = 0;
            int target = baseBounds.Height + (expandedDrawer == null || content == 0 ? 0 : content + origin.X);
            bool sameTarget = drawerAnimation != null && target == drawerTo;
            drawerTo = target;
            if (!sameTarget) drawerFrom = Height;
            if (!animate || glassSharp != null && !fromMenuBar || drawerFrom == drawerTo || content == 0)
            {
                FinishDrawerResize();
                return;
            }
            drawerFrameHeight = Math.Max(drawerFrameHeight, content);
            var g = drawerFrame.Prepare(width, drawerFrameHeight);
            if (g == null) { FinishDrawerResize(); return; }
            g.Clear(BackColor);
            drawer.PaintDrawer(g);
            drawer.Hide();
            if (!sameTarget) drawerStarted = Stopwatch.GetTimestamp();
            if (drawerAnimation == null)
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
                drawerAnimation = new System.Windows.Forms.Timer { Interval = 16 };
                drawerAnimation.Tick += DrawerTick;
                drawerAnimation.Start();
            }
            Invalidate(new Rectangle(0, origin.Y, Width, Math.Max(0, Height - origin.Y)));
        }

        void DrawerTick(object sender, EventArgs e)
        {
            float t = (Stopwatch.GetTimestamp() - drawerStarted) / (Stopwatch.Frequency * .18f);
            if (t >= 1) { FinishDrawerResize(); return; }
            ApplyDrawerHeight(drawerFrom + (int)Math.Round((drawerTo - drawerFrom) * AnimationShape.EaseInOut(t)));
        }

        Rectangle DrawerWindowBounds(int height)
        {
            int top = fromMenuBar ? baseBounds.Top : baseBounds.Bottom - height;
            return Ui.FitToArea(new Rectangle(baseBounds.X, top, baseBounds.Width, height), monitorBounds);
        }

        void ApplyDrawerHeight(int height)
        {
            var bounds = DrawerWindowBounds(height);
            if (bounds == Bounds) return;
            int previous = Height;
            Bounds = bounds;
            if (glassSharp != null && !fromMenuBar)
            {
                UpdateGlassTones();
                Invalidate(true);
            }
            else if (Height > previous) Invalidate(new Rectangle(0, previous, Width, Height - previous));
        }

        void StopDrawerAnimation()
        {
            if (drawerAnimation == null) return;
            drawerAnimation.Dispose();
            drawerAnimation = null;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        void FinishDrawerResize()
        {
            StopDrawerAnimation();
            ApplyDrawerHeight(drawerTo);
            if (expandedDrawer != null) expandedDrawer.Visible = drawerTo > baseBounds.Height;
        }

        void SyncBluetoothDrawer()
        {
            if (btDrawer == null || expandedDrawer != btDrawer || bluetoothShownState == btState) return;
            bluetoothShownState = btState;
            if (btState != 1)
            {
                CancelDrawerRead();
                btDrawer.SetRows(null, btState == 0 ? "Bluetooth desactivado" :
                    btState == -2 ? "Consultando Bluetooth…" : "Bluetooth no disponible");
                return;
            }
            QueueDrawer(btDrawer, DrawerModule.Bluetooth);
        }

        DeviceDrawer CreateConnections(bool audio)
        {
            return new DeviceDrawer(s, light, audio ? "Salida de sonido" : "Redes Wi-Fi",
                audio ? "Abrir ajustes de sonido" : "Preferencias de Wi-Fi…",
                () => OpenDevicePreferences(audio ? "ms-settings:sound" : "ms-settings:network-wifi"),
                () => ToggleConnections(audio), capsules == null ? null : this);
        }

        DeviceDrawer CreateBluetoothDrawer()
        {
            return new DeviceDrawer(s, light, "Bluetooth", "Preferencias de Bluetooth…",
                () => OpenDevicePreferences("ms-settings:bluetooth"), ToggleBluetoothDrawer, capsules == null ? null : this);
        }

        bool audioReadOnly;
        bool switchingAudio;

        void ChooseAudio(DeviceDrawer drawer, DeviceRow row, string id)
        {
            if (switchingAudio) return;
            switchingAudio = true;
            drawer.Report(row, true, "Cambiando salida…");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                bool failed = false;
                try { AudioSessions.SetDefaultOutput(id); }
                catch (Exception ex) { failed = true; Program.Log(ex); }
                PostConnections(() =>
                {
                    switchingAudio = false;
                    audioReadOnly |= failed;
                    if (expandedDrawer == drawer) QueueDrawer(drawer, DrawerModule.Audio);
                });
            });
        }

        // La generación descarta respuestas de una apertura anterior.
        void QueueDrawer(DeviceDrawer drawer, DrawerModule module)
        {
            if (closed || expandedDrawer != drawer) return;
            int generation = ++drawerReadVersion;
            bool readOnly = audioReadOnly;
            CancelDrawerRead();
            drawerRead = new System.Threading.CancellationTokenSource();
            var token = drawerRead.Token;
            drawer.SetRows(null, module == DrawerModule.Bluetooth ? "Buscando dispositivos…" :
                module == DrawerModule.Wifi ? "Buscando…" : "Consultando Windows…");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var entries = new List<DeviceRow>();
                string empty = module == DrawerModule.Bluetooth ? "No hay dispositivos emparejados." :
                    module == DrawerModule.Audio ? "No hay salidas de audio activas." : "No se encontraron redes cercanas.";
                try
                {
                    if (module == DrawerModule.Bluetooth)
                    {
                        entries.Add(new DeviceRow { Name = "Emparejados", Glyph = DeviceGlyph.Device });
                        foreach (var d in SysToggles.ReadPairedBluetooth(token))
                            entries.Add(new DeviceRow { Name=d.Name, Glyph=d.Glyph, Active=d.Connected==true,
                                Detail=d.Connected==true ? "Conectado" : d.Connected==false ? "No conectado" : "Estado no disponible",
                                Activate = () => OpenDevicePreferences("ms-settings:bluetooth") });
                        var section = new DeviceRow { Name = "Cercanos", Detail = "Solo Bluetooth clásico", Glyph = DeviceGlyph.Device };
                        entries.Add(section);
                        try
                        {
                            var nearby = SysToggles.ReadNearbyBluetooth(token);
                            if (nearby.Count == 0) section.Detail = "No se detectaron dispositivos clásicos.";
                            foreach (var d in nearby)
                                entries.Add(new DeviceRow { Name = d.Name, Glyph = d.Glyph, Detail = "Emparejar en Windows",
                                    Activate = () => OpenDevicePreferences("ms-settings:bluetooth") });
                        }
                        catch (System.ComponentModel.Win32Exception ex) { section.Detail = "Búsqueda no disponible (" + ex.NativeErrorCode + ")."; }
                    }
                    else if (module == DrawerModule.Audio)
                        foreach (var output in AudioSessions.GetOutputs(token))
                        {
                            string name = DeviceDrawer.DisplayName(output.Name);
                            var row = new DeviceRow { Name = name, Detail = output.Default ? "Predeterminada" :
                                readOnly ? "Cambiar desde Ajustes de sonido" : "Salida de audio",
                                Active = output.Default, Glyph = IsHeadset(name) ? DeviceGlyph.Headset : DeviceGlyph.Speaker };
                            var id = output.Id;
                            if (!output.Default && !readOnly) row.Activate = () => ChooseAudio(drawer, row, id);
                            entries.Add(row);
                        }
                    else
                    {
                        var networks = SavedWifi.Read(token);
                        networks.Sort((a, b) => a.Connected == b.Connected ? b.Signal.CompareTo(a.Signal) : b.Connected.CompareTo(a.Connected));
                        foreach (var profile in networks)
                        {
                            var row = new DeviceRow { Name = profile.Name, Active = profile.Connected, Glyph = DeviceGlyph.Wifi,
                                Detail = (profile.Connected ? "Conectada" : profile.ProfileName != null ? "Guardada" : "Disponible") +
                                    " · " + profile.Signal + "%" };
                            if (!row.Active)
                                row.Activate = profile.ProfileName == null ? (Action)(() => OpenDevicePreferences("ms-settings:network-wifi"))
                                    : () => ConnectProfile(drawer, row, profile);
                            entries.Add(row);
                        }
                        if (entries.Count == 0 && !token.IsCancellationRequested && SavedWifi.LocationDenied())
                            entries.Add(LocationRow());
                    }
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    entries.Clear();
                    if (module == DrawerModule.Wifi && ex.NativeErrorCode == 5) entries.Add(LocationRow());
                    else empty = "Windows no devolvió la lista (" + ex.NativeErrorCode + ").";
                }
                catch { entries.Clear(); empty = "Windows no devolvió la lista."; }
                if (module == DrawerModule.Wifi)
                    entries.Add(new DeviceRow { Name = "Volver a buscar redes", Glyph = DeviceGlyph.Wifi,
                        Detail = entries.Count == 0 ? empty : null, Activate = () => QueueDrawer(drawer, DrawerModule.Wifi) });
                if (token.IsCancellationRequested) return;
                PostConnections(() =>
                {
                    if (!token.IsCancellationRequested && drawerReadVersion == generation && expandedDrawer == drawer)
                        drawer.SetRows(entries, empty);
                });
            });
        }

        DeviceRow LocationRow()
        {
            return new DeviceRow { Name = "Activar ubicación para ver redes", Glyph = DeviceGlyph.Wifi,
                Activate = () => OpenDevicePreferences("ms-settings:privacy-location") };
        }

        static bool IsHeadset(string name)
        {
            name = name.ToLowerInvariant();
            return name.Contains("headset") || name.Contains("headphone") || name.Contains("auricular") ||
                name.Contains("cascos") || name.Contains("airpods");
        }

        void OpenDevicePreferences(string page)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { using (Process.Start(page)) { } }
                catch (Exception e) { Program.Log(e); }
            });
        }

        void ConnectProfile(DeviceDrawer drawer, DeviceRow row, SavedWifi.Profile profile)
        {
            if (row.Active) return;
            confirmingNetwork = true;
            DialogResult result;
            try { result = MessageBox.Show(this, "¿Conectar a «" + profile.Name + "»? La conexión actual puede interrumpirse.",
                "Wi-Fi", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2); }
            finally { confirmingNetwork = false; }
            if (result != DialogResult.Yes) return;
            drawer.Report(row, true, "Conectando…");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string detail = "Solicitud enviada a Windows";
                try { SavedWifi.Connect(profile); }
                catch { detail = "No se pudo iniciar la conexión"; }
                PostConnections(() => drawer.Report(row, false, detail));
            });
        }

        void PostConnections(Action action)
        {
            try { BeginInvoke(new Action(() => { if (!IsDisposed) action(); })); }
            catch (InvalidOperationException) { }
        }

        void DrawChevron(Graphics g, RectangleF bounds, bool expanded)
        {
            int part = bounds == wifiChevron ? 13 : 14;
            if (hoverPart == part || connectionPressed == part)
                g.FillEllipse(B(connectionPressed == part ? OffCol : HoverCol), RectangleF.Inflate(bounds, -3 * s, -9 * s));
            float x = bounds.X + bounds.Width / 2, y = bounds.Y + bounds.Height / 2;
            var pen = P(light ? Color.FromArgb(50, 50, 55) : Color.White);
            if (expanded)
            {
                g.DrawLine(pen, x - 4 * s, y - 2 * s, x, y + 2 * s);
                g.DrawLine(pen, x, y + 2 * s, x + 4 * s, y - 2 * s);
            }
            else
            {
                g.DrawLine(pen, x - 2 * s, y - 4 * s, x + 2 * s, y);
                g.DrawLine(pen, x + 2 * s, y, x - 2 * s, y + 4 * s);
            }
        }

        void DrawCard(Graphics g, GraphicsPath p, bool hov)
        {
            if (p == null) return;
            g.FillPath(B(CardBg), p);
            if (hov) g.FillPath(B(HoverCol), p);
            g.DrawPath(P(CardBorder), p);
        }

        void DrawCircleIconBtn(Graphics g, RectangleF r, string glyph, bool hov)
        {
            if (hov) g.FillEllipse(B(HoverCol), r);
            g.DrawString(glyph, fIcon, B(FgCol), r, sfCenter);
        }

        void DrawConnRow(Graphics g, RectangleF r, GraphicsPath hover, string glyph, string title, string status,
                         bool on, bool enabled, Color onCol, bool hov)
        {
            if (hov && enabled && hover != null) g.FillPath(B(HoverCol), hover);
            float d = 28 * s, cx = r.X + 10 * s, cy = r.Y + (r.Height - d) / 2f;
            Color circle = enabled ? (on ? onCol : OffCol) : OffCol;
            g.FillEllipse(B(circle), cx, cy, d, d);
            Color iconCol = enabled ? (on ? Color.White : FgCol) : SubCol;
            g.DrawString(glyph, fIcon, B(iconCol), new RectangleF(cx, cy, d, d), sfCenter);
            g.DrawString(title, fTitle, B(enabled ? FgCol : SubCol), cx + d + 9 * s, cy - 1 * s);
            float textX = cx + d + 9 * s;
            float textRight = r == rWifiRow ? wifiChevron.Left : r == rBtRow ? btChevron.Left : r.Right - 4 * s;
            g.DrawString(status, fSub, B(SubCol), new RectangleF(textX, cy + 14 * s, Math.Max(1, textRight - textX), 15 * s), sfEllipsis);
        }

        void DrawMiniCard(Graphics g, GraphicsPath p, RectangleF r, string glyph, string label, bool on, Color activeCol, bool hov)
        {
            if (p == null) return;
            if (on) { g.FillPath(B(activeCol), p); g.DrawPath(P(CardBorder), p); }
            else DrawCard(g, p, hov);
            if (hov && on) g.FillPath(B(HoverCol), p);
            Brush b = B(on ? Color.White : FgCol);
            g.DrawString(glyph, fIcon, b, new RectangleF(r.X, r.Y + 6 * s, r.Width, 24 * s), sfCenter);
            g.DrawString(label, fMini, b, new RectangleF(r.X, r.Bottom - 22 * s, r.Width, 18 * s), sfCenter);
        }

        void DrawPillSlider(Graphics g, RectangleF r, GraphicsPath track, float val, string glyph)
        {
            g.FillPath(B(light ? Color.FromArgb(222, 222, 230) : Color.FromArgb(64, 64, 74)), track);
            float fw = Math.Max(r.Height, r.Width * Math.Max(0f, Math.Min(1f, val)));
            var st = g.Save();
            g.SetClip(track);
            g.FillRectangle(B(light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(240, 240, 245)), r.X, r.Y, fw, r.Height);
            g.Restore(st);
            g.DrawPath(P(light ? Color.FromArgb(35, 0, 0, 0) : Ui.WhiteEdge), track);
            g.DrawString(glyph, fIcon, B(Color.FromArgb(95, 95, 105)), new RectangleF(r.X + 4 * s, r.Y, 24 * s, r.Height), sfCenter);
        }

        void DrawPillButton(Graphics g, GraphicsPath p, RectangleF r, string text, Color bg, Color border, Brush fg, Font f, bool hov)
        {
            g.FillPath(B(bg), p);
            if (hov) g.FillPath(B(HoverCol), p);
            g.DrawPath(P(border), p);
            g.DrawString(text, f, fg, r, sfCenter);
        }

        static readonly Color TurboInk = Color.FromArgb(19, 34, 25);

        protected override void OnPaintBackground(PaintEventArgs pe)
        {
            if (glassSharp == null) { base.OnPaintBackground(pe); return; }
            Rectangle b = BackdropBounds;
            if (!b.Contains(pe.ClipRectangle)) base.OnPaintBackground(pe);
            if (b.IntersectsWith(pe.ClipRectangle)) pe.Graphics.DrawImageUnscaled(glassSharp, b.Location);
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            if (Width <= 0 || fTitle == null) return;
            if (firstPaintAt == 0) firstPaintAt = DateTime.Now.Ticks;
            var g = pe.Graphics;
            if (drawerAnimation != null && pe.ClipRectangle.Bottom > baseBounds.Height)
                drawerFrame.DrawUnscaled(g, DrawerOrigin);
            if (pe.ClipRectangle.Top >= baseBounds.Height) return;
            if (capsules != null) { PaintCapsules(g, pe.ClipRectangle); return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Brush fgB = B(FgCol), subB = B(SubCol);

            // Brillo superior muy leve: da volumen al panel sin difuminado falso.
            g.FillRectangle(B(light ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(10, 255, 255, 255)),
                            0, 0, Width, 64 * s);

            // 1) conectividad
            DrawCard(g, pConnCard, false);
            bool showEth = wifiState == -1 && isEthernet;
            string connTitle = showEth ? "Ethernet" : "Wi-Fi";
            string connGlyph = showEth ? "\uE839" : "\uE701";
            string wifiSub = showEth ? netLabel
                           : wifiState == -2 ? "..."
                           : wifiState == -1 ? "No disponible"
                           : wifiState == 0 ? "Desactivado"
                           : busyWifi ? "Conectando..."
                           : wifiName ?? "Activado, sin conexion";
            bool wifiOn = showEth ? netOn : wifiState == 1;
            bool wifiEnabled = wifiState >= 0 || showEth;
            string btSub = btState == -2 ? "..." : btState == -1 ? "No disponible" : btState == 0 ? "Desactivado"
                         : busyBt ? "Activando..." : btDevice ?? "Activado";
            DrawConnRow(g, rWifiRow, pHover1, connGlyph, connTitle, wifiSub, wifiOn, wifiEnabled, BlueCol, hoverPart == 1);
            DrawChevron(g, wifiChevron, wifiDrawer != null && expandedDrawer == wifiDrawer);
            DrawConnRow(g, rBtRow, pHover2, "\uE702", "Bluetooth", btSub, btState == 1, btState >= 0, BlueCol, hoverPart == 2);
            DrawChevron(g, btChevron, btDrawer != null && expandedDrawer == btDrawer);
            string shareSub = !shareAvailable ? "No disponible" : shareOn ? "Mis dispositivos" : "Desactivado";
            DrawConnRow(g, rShareRow, pHover3, "\uE72D", "Compartir", shareSub, shareOn, shareAvailable, BlueCol, hoverPart == 3);

            // 2) modo claro / oscuro
            DrawCard(g, pDarkCard, hoverPart == 7);
            {
                float d = 30 * s, cx = rDarkCard.X + 12 * s, cy = rDarkCard.Y + (rDarkCard.Height - d) / 2f;
                g.FillEllipse(B(!light ? BlueCol : Color.FromArgb(255, 159, 10)), cx, cy, d, d);
                g.DrawString(light ? "\uE706" : "\uE708", fIcon, light ? fgB : Brushes.White,
                    new RectangleF(cx, cy, d, d), sfCenter);
                g.DrawString(light ? "Modo claro" : "Modo oscuro", fTitle, fgB, cx + d + 10 * s, cy + 1 * s);
                g.DrawString("Cambiar tema", fSub, subB, cx + d + 10 * s, cy + 16 * s);
            }

            // 3) mini tarjetas
            if (dndAvailable) DrawMiniCard(g, pDndCard, rDndCard, "\uE708", "Enfoque", dndOn, PurpleCol, hoverPart == 8);
            DrawMiniCard(g, pDispCard, rDispCard, "\uE7F4", "Pantallas", false, BlueCol, hoverPart == 9);

            // 4) brillo
            DrawCard(g, pBrightCard, false);
            g.DrawString(isDesktop ? "Pantalla (Monitor)" : "Pantalla", fTitle, fgB, rBrightCard.X + 12 * s, rBrightCard.Y + 8 * s);
            g.DrawString((int)Math.Round(brightness * 100) + "%", fSub, subB, rBrightCard.Right - 42 * s, rBrightCard.Y + 9 * s);
            DrawPillSlider(g, rBrightTrack, pBrightTrack, brightness, "\uE706");

            // 5) sonido
            DrawCard(g, pSoundCard, false);
            g.DrawString("Sonido", fTitle, fgB, rSoundCard.X + 12 * s, rSoundCard.Y + 8 * s);
            g.DrawString(muted ? "Silenciado" : ((int)Math.Round(volume * 100) + "%"), fSub, subB, rSoundCard.Right - (muted ? 68 * s : 42 * s), rSoundCard.Y + 9 * s);
            string vGlyph = (muted || volume <= 0.01f) ? "\uE74F" : (volume < 0.45f ? "\uE993" : "\uE767");
            DrawPillSlider(g, rSoundTrack, pSoundTrack, muted ? 0f : volume, vGlyph);
            bool outputActive = connectionPressed == 10 || (audioDrawer != null && expandedDrawer == audioDrawer);
            g.FillEllipse(B(outputActive ? BlueCol : OffCol), rAudioOutBtn);
            if (hoverPart == 10 && !outputActive) g.FillEllipse(B(HoverCol), rAudioOutBtn);
            g.DrawString("\uE767", fIcon, outputActive ? Brushes.White : fgB, rAudioOutBtn, sfCenter);

            // 6) ahora suena
            DrawCard(g, pMediaCard, false);
            if (art != null)
            {
                var stArt = g.Save();
                g.SetClip(pMediaIcon);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(art, rMediaIcon);
                g.Restore(stArt);
            }
            else
            {
                g.FillPath(B(mediaPlaying ? Color.FromArgb(255, 55, 95) : OffCol), pMediaIcon);
                g.DrawString("\uEC4F", fIcon, mediaPlaying ? Brushes.White : fgB, rMediaIcon, sfCenter);
            }
            float tx = rMediaIcon.Right + 10 * s, maxTw = Math.Max(40 * s, rPrevBtn.X - tx - 6 * s);
            g.DrawString(mediaTitle, fTitle, fgB, new RectangleF(tx, rMediaIcon.Y + 2 * s, maxTw, 18 * s), sfEllipsis);
            g.DrawString(mediaApp, fSub, subB, new RectangleF(tx, rMediaIcon.Y + 19 * s, maxTw, 16 * s), sfEllipsis);
            DrawCircleIconBtn(g, rPrevBtn, "\uE892", hoverPart == 4);
            DrawCircleIconBtn(g, rPlayBtn, mediaPlaying ? "\uE769" : "\uE768", hoverPart == 5);
            DrawCircleIconBtn(g, rNextBtn, "\uE893", hoverPart == 6);

            // 7) pie
            if (isDesktop)
            {
                g.DrawString("CPU " + cpuPct + "% · RAM " + ramUsedGb.ToString("0.0") + "/" + ramTotalGb.ToString("0") + " GB", fSub, subB, 14 * s, rFootSnip.Y + 5 * s);
                DrawPillButton(g, pFootPower, rFootPower, highPerfPlan ? "⚡ Turbo ON" : "Equilibrado",
                               highPerfPlan ? GreenCol : CardBg, CardBorder, highPerfPlan ? B(TurboInk) : fgB, fSub, hoverPart == 11);
            }
            else
            {
                string batTxt = hasBattery ? ("Batería " + (int)Math.Round(batteryPct * 100) + "% · " + (charging ? "Cargando" : "Batería")) : "Modo Laptop";
                g.DrawString(batTxt, fSub, subB, 14 * s, rFootSnip.Y + 5 * s);
                DrawPillButton(g, pFootPower, rFootPower, "Win + A", CardBg, CardBorder, fgB, fSub, hoverPart == 11);
            }
            DrawPillButton(g, pFootSnip, rFootSnip, "Captura", CardBg, CardBorder, fgB, fSub, hoverPart == 12);
            if (hoverPart == 10 && connectionPressed == 0 && (audioDrawer == null || expandedDrawer != audioDrawer))
            {
                g.FillRectangle(B(CardBg), audioHint);
                g.DrawRectangle(P(CardBorder), audioHint.X, audioHint.Y, audioHint.Width, audioHint.Height);
                g.DrawString("Elegir salida de audio", fSub, fgB, audioHint, sfCenter);
            }
        }

        void SetSliderFromMouse(int which, int mx)
        {
            var tr = which == 1 ? rBrightTrack : rSoundTrack;
            float v = (mx - tr.X) / tr.Width;
            if (capsules != null)
            {
                capsuleInput |= which;
                float left = CapsuleSliderStart(tr);
                v = (mx - left) / Math.Max(1f, tr.Right - 4 * s - left);
            }
            v = Math.Max(0f, Math.Min(1f, v));
            if (which == 1)
            {
                brightness = Math.Max(0.10f, v);
                DisplayBrightness.Set(brightness, capsules != null);
            }
            else
            {
                volume = v;
                muted = v <= 0.005f;
                AudioSessions.SetMasterVolume(volume, muted);
            }
            if (capsules == null) Invalidate();
            else SetCapsuleLevels(false);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (editingPieces) { BeginEditorDrag(e.Location); return; }
            if (capsules != null)
            {
                int piece = CapsuleAt(e.Location);
                if (piece == MusicPiece)
                {
                    pressedTransport = rPrevBtn.Contains(e.Location) ? 4 : rPlayBtn.Contains(e.Location) ? 5 :
                        rNextBtn.Contains(e.Location) ? 6 : 0;
                    InvalidateCapsulePart(pressedTransport);
                }
                else if (piece >= 0 && piece < ScreenPiece) { pressedPiece = piece; InvalidateCapsule(piece); }
            }
            connectionPressed = rAudioOutBtn.Contains(e.Location) ? 10 : wifiChevron.Contains(e.Location) ? 13 : btChevron.Contains(e.Location) ? 14 : 0;
            if (connectionPressed != 0)
            {
                if (capsules == null) Invalidate(); else InvalidateCapsulePart(connectionPressed);
                return;
            }
            if (rMuteBtn.Contains(e.Location))
            {
                muted = !muted;
                AudioSessions.SetMasterVolume(volume, muted);
                if (capsules == null) Invalidate();
                else { capsuleInput |= 2; SetCapsuleLevels(true); InvalidateCapsule(SoundPiece); }
                return;
            }
            if (rBrightTrack.Contains(e.Location)) { dragSlider = 1; Capture = true; SetSliderFromMouse(1, e.X); if (capsules != null) InvalidateCapsule(ScreenPiece); return; }
            if (rSoundTrack.Contains(e.Location)) { dragSlider = 2; Capture = true; SetSliderFromMouse(2, e.X); if (capsules != null) InvalidateCapsule(SoundPiece); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (editingPieces) { MoveEditorDrag(e.Location); if (movingPiece < 0) Cursor = Cursors.Hand; return; }
            if (dragSlider != 0) { SetSliderFromMouse(dragSlider, e.X); return; }
            int capsule = capsules == null ? -1 : CapsuleAt(e.Location);
            if (capsule != capsuleHover)
            {
                InvalidateCapsule(capsuleHover);
                capsuleHover = capsule;
                InvalidateCapsule(capsule);
            }
            int hp = wifiChevron.Contains(e.Location) ? 13 : btChevron.Contains(e.Location) ? 14 : rWifiRow.Contains(e.Location) ? 1 : rBtRow.Contains(e.Location) ? 2 : rShareRow.Contains(e.Location) ? 3
                   : rPrevBtn.Contains(e.Location) ? 4 : rPlayBtn.Contains(e.Location) ? 5 : rNextBtn.Contains(e.Location) ? 6
                   : rDarkCard.Contains(e.Location) ? 7 : (dndAvailable && rDndCard.Contains(e.Location)) ? 8
                   : rDispCard.Contains(e.Location) ? 9 : rAudioOutBtn.Contains(e.Location) ? 10
                   : rFootPower.Contains(e.Location) ? 11 : rFootSnip.Contains(e.Location) ? 12 : 0;
            if (hp == 1 && !(wifiState >= 0 || isEthernet)) hp = 0;
            if (hp == 2 && btState < 0) hp = 0;
            if (hp == 3 && !shareAvailable) hp = 0;
            if (hp != hoverPart)
            {
                int previous = hoverPart; hoverPart = hp;
                if (capsules == null) Invalidate();
                else { InvalidateCapsulePart(previous); InvalidateCapsulePart(hp); }
            }
            bool hand = hp > 0 || rDarkCard.Contains(e.Location) || (dndAvailable && rDndCard.Contains(e.Location)) || rDispCard.Contains(e.Location)
                     || rBrightTrack.Contains(e.Location) || rSoundTrack.Contains(e.Location) || rAudioOutBtn.Contains(e.Location)
                     || rFootPower.Contains(e.Location) || rFootSnip.Contains(e.Location) ||
                capsule >= 0 && capsule != MusicPiece && capsule != ScreenPiece && capsule != SoundPiece;
            Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                if (capsules != null && dragSlider != 0) InvalidateCapsule(dragSlider == 1 ? ScreenPiece : SoundPiece);
                dragSlider = 0;
                if (movingPiece >= 0) { movingPiece = -1; Invalidate(); }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (editingPieces && e.Button == MouseButtons.Left) { EndEditorDrag(e.Location); return; }
            if (pressedPiece >= 0) { InvalidateCapsule(pressedPiece); pressedPiece = -1; }
            if (pressedTransport != 0) { InvalidateCapsulePart(pressedTransport); pressedTransport = 0; }
            if (connectionPressed != 0)
            {
                if (capsules == null) Invalidate(); else InvalidateCapsulePart(connectionPressed);
                connectionPressed = 0;
            }
            if (dragSlider != 0)
            {
                if (capsules != null) InvalidateCapsule(dragSlider == 1 ? ScreenPiece : SoundPiece);
                dragSlider = 0; Capture = false; return;
            }
            if (e.Button != MouseButtons.Left) return;
            try
            {
                if (capsules != null && ClickCapsule(e.Location)) return;
                if (wifiChevron.Contains(e.Location)) ToggleConnections(false);
                else if (btChevron.Contains(e.Location)) ToggleBluetoothDrawer();
                else if (rWifiRow.Contains(e.Location))
                {
                    if (wifiState >= 0) ToggleRadio(SysToggles.WiFi);
                    else if (wifiState == -1) { Close(); Process.Start(isEthernet ? "ms-settings:network-ethernet" : "ms-settings:network-wifi"); }
                }
                else if (rBtRow.Contains(e.Location))
                {
                    if (btState >= 0) ToggleRadio(SysToggles.Bluetooth);
                    else if (btState == -1) { Close(); Process.Start("ms-settings:bluetooth"); }
                }
                else if (rShareRow.Contains(e.Location))
                {
                    if (shareAvailable)
                    {
                        bool want = !shareOn;
                        shareOn = want; Invalidate();   // respuesta visual inmediata
                        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                        {
                            bool ok = SysToggles.SetNearShare(want);
                            try { BeginInvoke(new Action(() => { if (!IsDisposed) { shareAvailable = ok ? shareAvailable : SysToggles.NearShareAvailable; Invalidate(); } })); } catch { }
                        });
                    }
                }
                else if (rDarkCard.Contains(e.Location))
                    SwitchCenterTheme();
                else if (dndAvailable && rDndCard.Contains(e.Location))
                {
                    bool want = !dndOn;
                    dndOn = want; Invalidate();   // respuesta visual inmediata
                    System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                    {
                        bool ok = SysToggles.SetDnd(want);
                        try { BeginInvoke(new Action(() => { if (!IsDisposed) { if (!ok) { dndAvailable = SysToggles.DndAvailable; if (!dndAvailable) LayoutCards(); } Invalidate(); } })); } catch { }
                    });
                }
                else if (rDispCard.Contains(e.Location))
                {
                    Close();
                    try { Process.Start("DisplaySwitch.exe"); } catch { Process.Start("ms-settings:display"); }
                }
                else if (rAudioOutBtn.Contains(e.Location))
                {
                    ToggleConnections(true);
                }
                else if (rPrevBtn.Contains(e.Location)) { MediaControl.PrevTrack(); MediaMonitor.RefreshSoon(); }
                else if (rPlayBtn.Contains(e.Location)) { MediaControl.PlayPause(); MediaMonitor.RefreshSoon(); }
                else if (rNextBtn.Contains(e.Location)) { MediaControl.NextTrack(); MediaMonitor.RefreshSoon(); }
                else if (rFootPower.Contains(e.Location))
                {
                    if (isDesktop)
                    {
                        bool want = !highPerfPlan;
                        highPerfPlan = want; Invalidate();   // respuesta visual inmediata
                        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                        {
                            bool now = SystemStats.ToggleHighPerformancePlan();   // devuelve el estado nuevo
                            try { BeginInvoke(new Action(() => { if (!IsDisposed) { highPerfPlan = now; Invalidate(); } })); } catch { }
                        });
                    }
                    else { Close(); N.PressKeys(0x5B, 0x41); }
                }
                else if (rFootSnip.Contains(e.Location))
                    Snip();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (capsules != null)
            {
                InvalidateCapsule(capsuleHover);
                InvalidateCapsule(pressedPiece);
                InvalidateCapsulePart(hoverPart);
                InvalidateCapsulePart(connectionPressed);
                InvalidateCapsulePart(pressedTransport);
            }
            hoverPart = connectionPressed = 0;
            capsuleHover = -1;
            pressedPiece = -1;
            pressedTransport = 0;
            if (capsules == null) Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float step = (e.Delta > 0 ? 0.05f : -0.05f);
            if (rBrightCard.Contains(e.Location))
            {
                brightness = Math.Max(0.10f, Math.Min(1f, brightness + step));
                DisplayBrightness.Set(brightness, capsules != null);
                if (capsules == null) Invalidate(); else { capsuleInput |= 1; SetCapsuleLevels(true); }
            }
            else if (rSoundCard.Contains(e.Location))
            {
                volume = Math.Max(0f, Math.Min(1f, volume + step));
                muted = volume <= 0.005f;
                AudioSessions.SetMasterVolume(volume, muted);
                if (capsules == null) Invalidate(); else { capsuleInput |= 2; SetCapsuleLevels(true); }
            }
        }
    }
}
