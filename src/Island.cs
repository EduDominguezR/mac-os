using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MacDock
{
    struct IslandStyle
    {
        internal int Size, Eyes, Mode, Width, NoticeSeconds, Animations, Position, Separation;
        internal int AutoContractSeconds, HoverMilliseconds;
        internal bool Blink, Media, Lyrics, MediaFirst, Clock, NoShine, NoCoverGlow, ForgetPanel, Light;
        internal bool AutoContract, HoverExpand, EventExpand;
        internal bool Movable;
        internal bool Today, SystemPanel;
        internal bool Glass;
        internal Point Offset;
        internal float DpiScale;
    }

    // Aviso sin sondeo: cualquier ajuste de la isla pide a la vista previa de Ajustes que se redibuje.
    static class IslandOptions
    {
        internal static event Action Changed;
        internal static void Notify() { var changed = Changed; if (changed != null) changed(); }
    }

    sealed class IslandArt : IDisposable
    {
        readonly SolidBrush fill = new SolidBrush(Color.FromArgb(245, 7, 7, 9));
        readonly SolidBrush eye = new SolidBrush(Color.White);
        readonly Pen edge = new Pen(Ui.WhiteEdge);
        readonly SolidBrush text = new SolidBrush(Color.White);
        readonly SolidBrush muted = new SolidBrush(Color.Gainsboro);
        readonly SolidBrush track = new SolidBrush(Color.DimGray);
        readonly SolidBrush weather = new SolidBrush(Color.Gainsboro);
        readonly Pen weatherEdge = new Pen(Color.Gainsboro);
        readonly StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap };
        Font clockFont, weatherFont;
        int clockHeight, weatherHeight;
        TextureBrush material;
        bool materialLight, materialShine;

        internal Brush Text { get { return text; } }
        internal Brush Muted { get { return muted; } }
        internal Brush Track { get { return track; } }

        internal void SetLook(IslandStyle style)
        {
            bool light = style.Light;
            fill.Color = light ? Color.FromArgb(245, 250, 250, 252) : Color.FromArgb(245, 7, 7, 9);
            edge.Color = light ? Color.FromArgb(34, 40, 40, 48) : Ui.WhiteEdge;
            text.Color = light ? Ui.LightInk : Color.White;
            muted.Color = light ? Color.FromArgb(78, 78, 88) : Color.Gainsboro;
            track.Color = light ? Color.FromArgb(196, 196, 204) : Color.DimGray;
            weather.Color = muted.Color;
            weatherEdge.Color = muted.Color;
            bool shine = !style.NoShine;
            if (material != null && style.Glass && materialLight == light && materialShine == shine) return;
            if (material != null) { material.Dispose(); material = null; }
            if (!style.Glass) return;
            materialLight = light; materialShine = shine;
            // La tira se escala al alto actual; no hay una textura por fotograma de resorte.
            material = Ui.GlassStrip(light, shine);
        }
        readonly GraphicsPath body = new GraphicsPath();
        Rectangle geometry;
        float geometryRadius;
        internal Rectangle LastBody { get { return geometry; } }

        static Color EyeColor(int index)
        {
            switch (index)
            {
                case 1: return Color.FromArgb(91, 227, 125);
                case 2: return Color.FromArgb(111, 182, 255);
                case 3: return Color.FromArgb(255, 194, 75);
                default: return Color.FromArgb(244, 246, 250);
            }
        }

        internal static Size Dimensions(IslandStyle style, float scale)
        {
            int index = Math.Max(0, Math.Min(2, style.Size));
            int width = style.Width == 0 ? 124 : style.Width == 2 ? 150 : 136;
            return new Size(Math.Max(1, (int)Math.Round(width * scale)),
                Math.Max(1, (int)Math.Round((28 + 2 * index) * scale)));
        }

        internal void DrawBody(Graphics g, Rectangle bounds, float radius = float.MaxValue)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            radius = Math.Min(radius, (Math.Min(bounds.Width, bounds.Height) - 1f) / 2f);
            if (geometry != bounds || geometryRadius != radius)
            {
                geometry = bounds;
                geometryRadius = radius;
                Ui.RoundPath(body, new RectangleF(bounds.X + .5f, bounds.Y + .5f, bounds.Width - 1f,
                    bounds.Height - 1f), radius);
            }
            g.FillPath(Palette(bounds), body);
        }

        internal void Draw(Graphics g, Rectangle bounds, IslandStyle style, IslandEyes eyes, float radius = float.MaxValue)
        {
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            DrawOutline(g, bounds, !style.NoShine, radius);
            DrawEyes(g, bounds, style, eyes);
        }

        internal void DrawOutline(Graphics g, Rectangle bounds, bool shine, float radius = float.MaxValue)
        {
            DrawBody(g, bounds, radius);
            if (shine) g.DrawPath(edge, body);
        }

        Brush Palette(Rectangle bounds)
        {
            if (material == null || bounds.Height <= 0) return fill;
            material.ResetTransform();
            material.ScaleTransform(1, bounds.Height / (float)Ui.GlassStripHeight);
            material.TranslateTransform(0, bounds.Y, MatrixOrder.Append);
            return material;
        }

        internal void ClearBars(Graphics g, Rectangle bounds, Rectangle capsule)
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.FillRectangle(Palette(capsule), bounds);
            g.CompositingMode = CompositingMode.SourceOver;
        }

        internal void DrawClock(Graphics g, Rectangle bounds, string time, string percent, int level, bool charging)
        {
            if (clockFont == null || clockHeight != bounds.Height)
            {
                if (clockFont != null) clockFont.Dispose();
                clockHeight = bounds.Height;
                clockFont = new Font(UiFont.Semi, bounds.Height * .37f, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            g.DrawString(time, clockFont, text, bounds, center);
            if (level < 0) return;
            float h = bounds.Height, x = bounds.Right - h * 1.47f;
            if (bounds.X + (bounds.Width + g.MeasureString(time, clockFont).Width) / 2 + 2 > x) return;
            DrawBattery(g, x, bounds.Y + h * .38f, h * .76f, level, charging);
            g.DrawString(percent, clockFont, text,
                new RectangleF(x + h * .46f, bounds.Y, h * .82f, h), center);
        }

        internal void DrawBattery(Graphics g, float x, float y, float h, int level, bool charging, float fill = 1f)
        {
            g.DrawRectangle(weatherEdge, x, y, h * .51f, h * .30f);
            g.FillRectangle(muted, x + h * .54f, y + h * .09f, h * .05f, h * .12f);
            if (level > 0 && fill > 0)
                g.FillRectangle(charging ? Brushes.MediumSeaGreen : text,
                    x + h * .05f, y + h * .05f, h * .41f * level / 100 * fill, h * .20f);
        }

        internal void DrawWeather(Graphics g, Rectangle bounds, int temp, int code)
        {
            float h = bounds.Height;
            if (weatherFont == null || weatherHeight != bounds.Height)
            {
                if (weatherFont != null) weatherFont.Dispose();
                weatherHeight = bounds.Height;
                weatherFont = new Font(UiFont.Semi, h * .30f, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            string value = temp + "\u00B0";
            var size = g.MeasureString(value, weatherFont);
            float x = bounds.X + (bounds.Width - size.Width) / 2 + h * .15f;
            double cx = x - h * .24f, cy = bounds.Y + h * .5f, r = h * .11f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (code >= 51 && code <= 82 || code >= 95)
            {
                g.FillEllipse(muted, (float)(cx - r * 1.5), (float)(cy - r * .7), (float)(r * 2.2), (float)(r * 1.6));
                g.FillEllipse(muted, (float)(cx - r * .6), (float)(cy - r * 1.3), (float)(r * 1.9), (float)(r * 1.7));
                if (code >= 71 && code <= 77)
                    for (int i = 0; i < 3; i++) g.FillEllipse(text, (float)(cx - r + i * r * .9), (float)(cy + r * .9), 1.6f, 1.6f);
                else
                    for (int i = 0; i < 3; i++) g.DrawLine(weatherEdge, (float)(cx - r + i * r * .9), (float)(cy + r * .7),
                        (float)(cx - r * .8 + i * r * .9), (float)(cy + r * 1.5));
            }
            else if (code == 45 || code == 48)
            {
                for (int i = 0; i < 3; i++) g.DrawLine(weatherEdge, (float)(cx - r * 1.6), (float)(cy - r * .8 + i * r * .8),
                    (float)(cx + r * 1.6), (float)(cy - r * .8 + i * r * .8));
            }
            else
            {
                g.FillEllipse(text, (float)(cx - r), (float)(cy - r), (float)(r * 2), (float)(r * 2));
                for (int i = 0; i < 4; i++)
                {
                    double a = i * Math.PI / 2 + Math.PI / 4;
                    g.DrawLine(weatherEdge, (float)(cx + Math.Cos(a) * r * 1.25), (float)(cy + Math.Sin(a) * r * 1.25),
                        (float)(cx + Math.Cos(a) * r * 1.7), (float)(cy + Math.Sin(a) * r * 1.7));
                }
            }
            g.DrawString(value, weatherFont, weather, new RectangleF(x, bounds.Y + (h - size.Height) / 2f,
                size.Width + h * .2f, size.Height), StringFormat.GenericTypographic);
        }

        internal void DrawEyes(Graphics g, Rectangle bounds, IslandStyle style, IslandEyes eyes)
        {
            float eyeWidth = bounds.Height / 6f, eyeHeight = bounds.Height * (.30f + .12f * eyes.Wide);
            float gap = bounds.Height * .22f, centerX = bounds.X + bounds.Width / 2f + bounds.Height * .12f * eyes.Look;
            float centerY = bounds.Y + bounds.Height / 2f;
            var color = EyeColor(style.Eyes);
            if (style.Light && style.Eyes == 0) color = Color.FromArgb(38, 38, 44);
            if (eye.Color != color) eye.Color = color;
            if (eyes.Happy)
            {
                if (eyeArc == null) eyeArc = new Pen(color);
                eyeArc.Color = color;
                eyeArc.Width = Math.Max(1f, bounds.Height * .065f);
                g.DrawArc(eyeArc, centerX - gap - eyeWidth / 2f, centerY - eyeHeight / 2f, eyeWidth, eyeHeight, 195, 150);
                g.DrawArc(eyeArc, centerX + gap - eyeWidth / 2f, centerY - eyeHeight / 2f, eyeWidth, eyeHeight, 195, 150);
                return;
            }
            DrawLid(g, centerX - gap, centerY, eyeWidth, eyeHeight, eyes.Left);
            DrawLid(g, centerX + gap, centerY, eyeWidth, eyeHeight, eyes.Right);
        }

        Pen eyeArc;

        void DrawLid(Graphics g, float x, float y, float width, float height, float closed)
        {
            height = Math.Max(1f, height * (1 - .82f * closed));
            if (closed >= .92f) g.FillRectangle(eye, x - width / 2, y - height / 2, width, height);
            else g.FillEllipse(eye, x - width / 2, y - height / 2, width, height);
        }

        public void Dispose()
        {
            body.Dispose();
            if (clockFont != null) clockFont.Dispose();
            if (weatherFont != null) weatherFont.Dispose();
            fill.Dispose(); eye.Dispose(); edge.Dispose(); center.Dispose();
            if (eyeArc != null) eyeArc.Dispose();
            if (material != null) material.Dispose();
            text.Dispose(); muted.Dispose(); track.Dispose(); weather.Dispose(); weatherEdge.Dispose();
        }
    }

    struct IslandEyes
    {
        internal float Look, Left, Right, Wide;
        internal bool Happy;
    }

    sealed class IslandBlink : IDisposable
    {
        internal enum Gesture { Look, Blink, Wink, Surprise }

        readonly Action update;
        readonly Random random = new Random();
        Timer timer;
        bool idle, allowBlink;
        Gesture gesture;
        long started;
        int direction;

        internal IslandBlink(Action update) { this.update = update; }
        internal IslandEyes Eyes { get; private set; }
        internal bool Active { get { return started != 0; } }

        internal void Enable(bool visible, bool atRest, bool blink)
        {
            idle = atRest;
            allowBlink = blink;
            if (!visible || !idle && (!Active || gesture == Gesture.Look || gesture == Gesture.Blink))
            {
                Dispose();
                return;
            }
            if (idle && timer == null) Arm(4000 + random.Next(5001));
        }

        void Arm(int interval)
        {
            if (timer == null)
            {
                timer = new Timer();
                timer.Tick += Tick;
            }
            timer.Stop();
            timer.Interval = interval;
            timer.Start();
        }

        internal void Start(Gesture value)
        {
            gesture = value;
            direction = random.Next(2) == 0 ? -1 : 1;
            started = Stopwatch.GetTimestamp();
            Arm(16);
        }

        void Tick(object sender, EventArgs e)
        {
            if (!Ui.ClientAreaAnimation) { Dispose(); update(); return; }
            if (!Active) { Start(allowBlink && random.Next(2) == 0 ? Gesture.Blink : Gesture.Look); return; }
            float duration = gesture == Gesture.Look ? 300 : gesture == Gesture.Surprise ? 200 : 150;
            double t = (Stopwatch.GetTimestamp() - started) * (1000.0 / Stopwatch.Frequency) / duration;
            if (t >= 1)
            {
                started = 0;
                Eyes = default(IslandEyes);
                if (idle) Arm(4000 + random.Next(5001)); else Dispose();
            }
            else
            {
                float bend = (float)Math.Sin(Math.PI * t);
                Eyes = gesture == Gesture.Look ? new IslandEyes { Look = direction * bend } :
                    gesture == Gesture.Surprise ? new IslandEyes { Wide = bend } :
                    new IslandEyes { Left = bend, Right = gesture == Gesture.Blink ? bend : 0 };
            }
            update();
        }

        public void Dispose()
        {
            idle = false;
            started = 0;
            Eyes = default(IslandEyes);
            if (timer != null) { timer.Dispose(); timer = null; }
        }
    }

    // Capsula flotante bajo la barra: dos ojos dibujados una vez en dos mapas de bits (abiertos y cerrados).
    sealed partial class Island : Form
    {
        readonly IslandArt art = new IslandArt();
        readonly StringFormat textFormat = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        readonly CharacterRange[] wordRange = new CharacterRange[1];
        SolidBrush accent;
        Font captionFont;
        int captionHeight;
        GraphicsPath coverClip;
        RectangleF coverBounds;
        Bitmap coloredCover;
        string coverKey;
        SolidBrush coverGlow;
        Font musicTitle, musicArtist, speakerFont;
        float musicFontScale;
        RectangleF volumeBar, previous, play, next;
        GraphicsPath triangle;
        bool draggingVolume, readingVolume;
        float volume = -1;
        readonly RenderSurface openFrame = new RenderSurface(true);
        readonly RenderSurface blinkFrame = new RenderSurface(true);
        readonly IslandBlink blink;
        IslandStyle style;
        float scale;
        bool hiddenFull;
        bool hiddenBar;
        int barHeightPx;
        long clockMinute = -1;
        string clock, percent;
        int charge = -1;
        bool charging;
        bool expanded;
        enum IslandPanel { Music, Devices, Today, System }
        IslandPanel panel;
        static readonly string[] panelTitles = { "Música", "Dispositivos", "Hoy", "Sistema" };
        SystemStats.CpuSample panelCpu = new SystemStats.CpuSample { Last = -1 };
        string todayTime, todayDate, cpuText, ramText, batteryText;
        DateTime todayDay;
        Font panelValueFont;
        float panelFontScale;
        IList<PeripheralEntry> peripherals;
        string[] deviceIds;
        int devicePage;
        int peripheralShape, peripheralColor;
        bool peripheralPercent = true;
        RectangleF leftPanel, rightPanel, pageButton;
        int hotArrow, pressedArrow;
        int hotButton, pressedButton;
        readonly SolidBrush panelFeedback = new SolidBrush(Color.Transparent);
        readonly Pen panelArrow = new Pen(Color.White, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        internal Action<bool> PanelChanged;
        internal Action<Point> PositionChanged;
        Rectangle compactBounds, expandedBounds, motionBounds;
        Point offsetPx, pressAt, dragOrigin, lastClickAt;
        Rectangle dragArea;
        bool dragPending, dragging, discardRelease, resetting;
        long lastClick;
        float resetX, resetY, resetVX, resetVY;
        Timer motion;
        Timer autoTimer;
        bool eventContract;
        long lastFrame;
        long gelAt;
        float pressSize = 100, pressSpeed;
        long fadeStart;
        bool compactMotion;
        bool dropping, leaving;
        RenderSurface compactTarget, fadeFrom, compactMotionFrame;
        RenderSurface panelFade;
        Timer panelFadeMotion;
        long panelFadeAt;
        int panelDirection, queuedPanel;
        long mediaAt;
        bool changedPlayback;
        RenderSurface animatedCover, sharpCover;
        SolidBrush playFade;
        float x, y, w, h, radius, vx, vy, vw, vh, vr;
        RenderSurface expandedFrame;
        bool mediaAttached;
        MediaMonitor.Track track, latest;
        RenderSurface mediaFrame;
        Timer equalizer;
        AudioSessions.PeakMeter meter;
        readonly float[] bars = new float[5], barVelocity = new float[5];
        long lastBeat;
        Graphics barCanvas;
        RenderSurface barFrame;
        Point barOrigin;
        Rectangle barBody;
        float barX, barY, barScale;
        DeviceBattery battery;
        bool batteryPreview;
        RenderSurface batteryFrame;
        DateTime batteryUntil;
        bool batteryLow;
        string batteryStatus;
        Timer pulse;
        long pulseAt;
        float pulseAlpha, pulseProgress = 1;
        SolidBrush pulseBrush;
        bool hovering, minimalRest, inSync;
        bool weatherValid;
        int weatherTemp, weatherCode;
        string weatherLabel;
        DateTime restUntil = DateTime.MinValue;
        string lyricsKey;
        Lyrics.Line[] lyrics;
        volatile int lyricsVersion;
        Timer lyricsTimer;
        Lyrics.Line paintedLyric;
        int paintedWord;
        float paintedSlide;

        internal Island(float scale, IslandStyle style)
        {
            this.scale = scale;
            this.style = style;
            art.SetLook(style);
            Text = "MacDockIsland";
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(0, 0, 1, 1);
            AccessibleName = "Isla dinámica";
            blink = new IslandBlink(ShowEyeFrame);
            Place();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        internal bool ContainsPointer(Point at)
        {
            return Visible && N.WindowFromPoint(new N.POINT { x = at.X, y = at.Y }) == Handle;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; }
            if (style.Movable && (m.Msg == 0x0201 || m.Msg == 0x0203))
            {
                long at = m.LParam.ToInt64();
                var point = new Point((short)at, (short)(at >> 16));
                if (Visible && !hiddenFull && !IsPanelControl(point))
                {
                    OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            short delta = (short)(m.WParam.ToInt64() >> 16);
            if (m.Msg == 0x020A && PanelCount > 1 && delta != 0)
            {
                long at = m.LParam.ToInt64();
                if (ContainsPointer(new Point((short)at, (short)(at >> 16))))
                {
                    SwitchPanel(delta < 0 ? 1 : -1);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (pressedButton != 0) { pressedButton = 0; ShowFrame(); }
            if (dragging)
            {
                MoveDrag(PointToScreen(e.Location));
                var offset = Point.Round(new PointF(offsetPx.X / style.DpiScale, offsetPx.Y / style.DpiScale));
                EndDrag(false);
                SaveOffset(offset);
                return;
            }
            if (discardRelease) { discardRelease = false; return; }
            bool bodyClick = dragPending;
            dragPending = false;
            if (pressedArrow != 0)
            {
                int arrow = pressedArrow;
                pressedArrow = 0;
                hotArrow = ArrowAt(e.Location);
                if (arrow == hotArrow) SwitchPanel(arrow);
                else ShowFrame();
                return;
            }
            if (draggingVolume)
            {
                ChangeVolume(e.X);
                draggingVolume = false;
                Capture = false;
                return;
            }
            if (motion == null && panelDirection == 0 && HasPanels)
            {
                if (ShowingDevices && PageCount > 1 && pageButton.Contains(e.Location))
                {
                    devicePage = (devicePage + 1) % PageCount;
                    UpdateDevicePage();
                    ShowFrame();
                    return;
                }
            }
            if (bodyClick && IsDoubleClick(PointToScreen(e.Location)))
            {
                ResetPosition();
                return;
            }
            if (ShowingMusic && motion == null && panelDirection == 0)
            {
                if (previous.Contains(e.Location)) MediaControl.PrevTrack();
                else if (play.Contains(e.Location)) MediaControl.PlayPause();
                else if (next.Contains(e.Location)) MediaControl.NextTrack();
                else { ToggleExpansion(Ui.ClientAreaAnimation); return; }
                MediaMonitor.RefreshSoon();
                return;
            }
            ToggleExpansion(Ui.ClientAreaAnimation);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            if (ShowingDevices && PageCount > 1)
            {
                devicePage = (devicePage + (e.Delta > 0 ? -1 : 1) + PageCount) % PageCount;
                UpdateDevicePage();
                ShowFrame();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            CancelAutoTimers();
            if (e.Button != MouseButtons.Left) return;
            discardRelease = false;
            pressedButton = PanelButtonAt(e.Location);
            if (pressedButton != 0) { hotButton = pressedButton; ShowFrame(); }
            pressedArrow = ArrowAt(e.Location);
            if (style.Animations == 2 && !style.Clock && EyeMotion && !expanded && !IsPanelControl(e.Location))
                blink.Start(IslandBlink.Gesture.Wink);
            if (!IsPanelControl(e.Location)) StartPress();
            if (pressedArrow != 0)
            {
                lastClick = 0;
                hotArrow = pressedArrow;
                ShowFrame();
            }
            else if (ShowingMusic && motion == null && panelDirection == 0 && volume >= 0 && volumeBar.Contains(e.Location))
            {
                lastClick = 0;
                draggingVolume = true;
                Capture = true;
                ChangeVolume(e.X);
            }
            else if (style.Movable && Visible && !hiddenFull && !IsPanelControl(e.Location))
            {
                pressAt = PointToScreen(e.Location);
                dragPending = true;
            }
            else lastClick = 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (draggingVolume) { ChangeVolume(e.X); return; }
            if (!dragPending && !dragging)
            {
                int arrow = ArrowAt(e.Location);
                int button = PanelButtonAt(e.Location);
                if (arrow != hotArrow || button != hotButton) { hotArrow = arrow; hotButton = button; ShowFrame(); }
            }
            if (!dragPending && !dragging) return;
            var at = PointToScreen(e.Location);
            if (dragPending)
            {
                int dx = at.X - pressAt.X, dy = at.Y - pressAt.Y;
                float threshold = 5 * style.DpiScale;
                if ((long)dx * dx + (long)dy * dy < threshold * threshold) return;
                lastClick = 0;
                dragPending = false;
                dragging = true;
                CancelAutoTimers();
                dragOrigin = offsetPx;
                dragArea = Screen.FromPoint(pressAt).WorkingArea;
                StopPanelFade();
                if (motion != null) { SnapShape(); ShowFrame(); }
                Capture = true;
                if (!Capture) { EndDrag(true); return; }
                Cursor = Cursors.SizeAll;
            }
            MoveDrag(at);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                draggingVolume = false;
                EndDrag(true);
                if (pressedArrow != 0) { pressedArrow = 0; discardRelease = true; ShowFrame(); }
                if (pressedButton != 0) { pressedButton = 0; ShowFrame(); }
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (hovering) return;
            hovering = true;
            CancelAutoTimers();
            if (dragging) return;
            Cursor = Cursors.Hand;
            if (style.Mode == 1) SyncVisibility();
            if (expanded) ShowFrame();
            else if (style.HoverExpand) ArmHover();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!hovering) return;
            hovering = false;
            CancelAutoTimers();
            if (dragging) return;
            Cursor = Cursors.Default;
            hotArrow = 0;
            hotButton = pressedButton = 0;
            EndDrag(true);
            if (style.Mode == 1) SyncVisibility();
            if (expanded) ShowFrame();
            if (expanded && (style.AutoContract || eventContract)) ArmContract();
        }

        bool IsPanelControl(Point point)
        {
            return expanded && motion == null &&
                (leftPanel.Contains(point) || rightPanel.Contains(point) ||
                 (ShowingDevices ? pageButton.Contains(point) : ShowingMusic &&
                  (previous.Contains(point) || play.Contains(point) || next.Contains(point) || volumeBar.Contains(point))));
        }

        int ArrowAt(Point point)
        {
            if (!expanded || motion != null) return 0;
            return leftPanel.Contains(point) ? -1 : rightPanel.Contains(point) ? 1 : 0;
        }

        int PanelButtonAt(Point point)
        {
            if (!expanded || motion != null) return 0;
            if (ShowingDevices) return pageButton.Contains(point) ? 4 : 0;
            if (!ShowingMusic) return 0;
            return previous.Contains(point) ? 1 : play.Contains(point) ? 2 : next.Contains(point) ? 3 : 0;
        }

        void DrawPanelFeedback(Graphics g, RectangleF bounds, int button)
        {
            if (hotButton != button) return;
            panelFeedback.Color = Color.FromArgb(pressedButton == button ? 58 : 33,
                style.Light ? Color.Black : Color.White);
            bounds.Inflate(-(pressedButton == button ? 4 : 2) * scale, -(pressedButton == button ? 4 : 2) * scale);
            if (bounds.Width > 0 && bounds.Height > 0)
                FillVolume(g, panelFeedback, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        bool IsDoubleClick(Point at)
        {
            long now = Stopwatch.GetTimestamp();
            var size = SystemInformation.DoubleClickSize;
            bool matched = lastClick != 0 && (now - lastClick) * 1000 / Stopwatch.Frequency <= SystemInformation.DoubleClickTime &&
                Math.Abs(at.X - lastClickAt.X) * 2 <= size.Width && Math.Abs(at.Y - lastClickAt.Y) * 2 <= size.Height;
            lastClick = matched ? 0 : now;
            lastClickAt = at;
            return matched;
        }

        void MoveDrag(Point at)
        {
            var nextOffset = ClipOffset(new Point(dragOrigin.X + at.X - pressAt.X, dragOrigin.Y + at.Y - pressAt.Y), dragArea);
            var oldOffset = offsetPx;
            MoveOffset(nextOffset);
            if (oldOffset != offsetPx)
                N.SetWindowPos(Handle, IntPtr.Zero, Left + offsetPx.X - oldOffset.X, Top + offsetPx.Y - oldOffset.Y,
                    0, 0, 0x15);
        }

        void EndDrag(bool cancel)
        {
            if (!dragPending && !dragging) return;
            bool moved = dragging;
            dragPending = dragging = false;
            discardRelease = cancel;
            if (moved)
            {
                Capture = false;
                Cursor = hovering ? Cursors.Hand : Cursors.Default;
                if (cancel && Visible && IsHandleCreated) Place();
            }
            if (cancel) lastClick = 0;
        }

        void SaveOffset(Point offset)
        {
            offset.X = BoundOffset(offset.X);
            offset.Y = BoundOffset(offset.Y);
            if (style.Offset == offset) return;
            style.Offset = offset;
            if (PositionChanged != null) PositionChanged(offset);
        }

        internal static int BoundOffset(int value) { return Math.Max(-16384, Math.Min(16384, value)); }

        internal void ResetPosition()
        {
            EndDrag(true);
            if (style.Offset.IsEmpty) return;
            SaveOffset(Point.Empty);
            if (!Visible || !Animate || offsetPx.IsEmpty) { Place(); return; }
            resetting = true;
            resetX = offsetPx.X; resetY = offsetPx.Y;
            resetVX = resetVY = 0;
            if (!expanded && motion == null) compactMotion = true;
            StartMotion();
        }

        void ChangeVolume(int mouseX)
        {
            volume = Math.Max(0, Math.Min(1, (mouseX - volumeBar.Left) / volumeBar.Width));
            AudioSessions.SetMasterVolume(volume, false);
            ShowFrame();
        }

        void ReadVolume()
        {
            if (readingVolume) return;
            readingVolume = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool muted;
                float level = AudioSessions.GetMasterVolume(out muted);
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        readingVolume = false;
                        if (!ShowingMusic || !Visible || draggingVolume) return;
                        volume = muted ? 0 : level;
                        ShowFrame();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        void ToggleExpansion(bool animate)
        {
            if (!expanded && !HasPanels) return;
            CancelAutoTimers();
            eventContract = false;
            expanded = !expanded;
            if (expanded && style.ForgetPanel) panel = IslandPanel.Music;
            UpdateExpansion(animate);
        }

        [DllImport("shell32.dll")]
        static extern int SHQueryUserNotificationState(out int state);

        static bool FullscreenBusy()
        {
            int state;
            const int busy = 2, fullscreen = 3, presentation = 4;
            return SHQueryUserNotificationState(out state) == 0 &&
                (state == busy || state == fullscreen || state == presentation);
        }

        bool AutoBlocked
        {
            get { return !Visible || hiddenFull || leaving || dragPending || dragging || draggingVolume ||
                Disposing || IsDisposed || MenuStyle.MenuOpen ||
                ContextMenuStrip != null && ContextMenuStrip.Visible || DockForm.HasActiveMenu(); }
        }

        void CancelAutoTimers()
        {
            if (autoTimer == null) return;
            MenuStyle.MenuOpened -= CancelAutoTimers;
            autoTimer.Dispose();
            autoTimer = null;
        }

        void ArmAutoTimer(int milliseconds, Action fire)
        {
            CancelAutoTimers();
            var timer = new Timer { Interval = milliseconds };
            autoTimer = timer;
            MenuStyle.MenuOpened += CancelAutoTimers;
            timer.Tick += (o, e) =>
            {
                if (autoTimer != timer) return;
                CancelAutoTimers();
                fire();
            };
            timer.Start();
        }

        void ArmContract()
        {
            if (AutoBlocked || hovering || !expanded || !HasPanels) return;
            ArmAutoTimer(style.AutoContractSeconds * 1000, () =>
            {
                if (AutoBlocked || hovering || !expanded || !HasPanels) return;
                ToggleExpansion(true);
            });
        }

        bool CanAutoExpand()
        {
            return !expanded && HasPanels && !AutoBlocked &&
                Control.MouseButtons == MouseButtons.None && !FullscreenBusy();
        }

        void ArmHover()
        {
            if (!CanAutoExpand()) return;
            ArmAutoTimer(style.HoverMilliseconds, () =>
            {
                if (hovering && CanAutoExpand()) ToggleExpansion(true);
            });
        }

        void ExpandForEvent()
        {
            if (!style.EventExpand || !CanAutoExpand()) return;
            ToggleExpansion(true);
            eventContract = true;
            ArmContract();
        }

        void UpdateExpansion(bool animate)
        {
            StopCompactMotion();
            StopPanelFade();
            hotButton = pressedButton = 0;
            if (expanded)
            {
                if (CurrentPanel == IslandPanel.Today) ReadToday();
                TickClock();
                if (ShowingMusic) ReadVolume();
            }
            else
            {
                panelCpu = new SystemStats.CpuSample { Last = -1 };
                if (style.Mode == 2) restUntil = DateTime.UtcNow.AddSeconds(NoticeSeconds);
            }
            SyncLyrics(latest);
            SyncPlayback(Ui.ClientAreaAnimation);
            if (!animate || !Animate) { SnapShape(); ShowFrame(); return; }
            StartGel(expanded ? expandedBounds.Width : compactBounds.Width);
            StartMotion();
        }

        bool Animate { get { return style.Animations != 0 && Ui.ClientAreaAnimation; } }

        void StartPress()
        {
            if (style.Animations != 2 || !Animate || !Visible || expanded || motion != null) return;
            pressSize = 97;
            pressSpeed = 0;
            compactMotion = true;
            StartMotion();
        }

        void StartGel(int targetWidth)
        {
            if (style.Animations == 2 && Math.Abs(w - targetWidth) >= 3) gelAt = Stopwatch.GetTimestamp();
        }

        float GelMilliseconds(long now)
        {
            return (now - gelAt) * (1000f / Stopwatch.Frequency);
        }

        Rectangle MotionShape(Rectangle box)
        {
            float flash = 0;
            if (gelAt != 0)
            {
                float t = (GelMilliseconds(Stopwatch.GetTimestamp()) - 90) / 190;
                if (t > 0 && t < 1) flash = (float)Math.Sin(Math.PI * t);
            }
            float targetWidth = expanded ? expandedBounds.Width : compactBounds.Width;
            float width = box.Width * (1 + .05f * flash);
            if (box.Width <= targetWidth * 1.06f) width = Math.Min(width, targetWidth * 1.06f);
            int newWidth = Math.Max(2, (int)Math.Round(width * pressSize / 100));
            int newHeight = Math.Max(2, (int)Math.Round(box.Height * (1 - .03f * flash) * pressSize / 100));
            return new Rectangle(box.X + (box.Width - newWidth) / 2, box.Y + (box.Height - newHeight) / 2, newWidth, newHeight);
        }

        void StartMotion()
        {
            if (compactMotion)
            {
                if (compactMotionFrame == null) compactMotionFrame = new RenderSurface(true);
                compactMotionFrame.Prepare(motionBounds.Width, compactBounds.Height * 3);
            }
            else
            {
                if (expandedFrame == null) expandedFrame = new RenderSurface(true);
                expandedFrame.Prepare(motionBounds.Width, motionBounds.Height);
            }
            if (motion != null) return;
            lastFrame = Stopwatch.GetTimestamp();
            motion = new Timer { Interval = 16 };
            motion.Tick += AdvanceShape;
            motion.Start();
        }

        void Reveal()
        {
            if (style.Mode == 0 || !Animate) return;
            var target = compactBounds;
            x = target.X;
            y = TravelTop;
            w = target.Width;
            h = target.Height;
            radius = (target.Height - 1) / 2f;
            vx = vy = vw = vh = vr = 0;
            compactMotion = dropping = true;
            StartMotion();
        }

        int TravelTop { get { return compactBounds.Top - compactBounds.Height - (int)Math.Ceiling(10 * scale); } }

        bool HasDevices { get { return peripherals != null && peripherals.Count != 0; } }
        int PanelCount { get { return (HasMusic ? 1 : 0) + (HasDevices ? 1 : 0) + (style.Today ? 1 : 0) + (style.SystemPanel ? 1 : 0); } }
        bool HasPanels { get { return PanelCount != 0; } }
        bool ShowingDevices { get { return expanded && HasDevices && CurrentPanel == IslandPanel.Devices; } }
        bool ShowingMusic { get { return expanded && HasMusic && CurrentPanel == IslandPanel.Music; } }

        bool PanelAvailable(IslandPanel value)
        {
            switch (value)
            {
                case IslandPanel.Music: return HasMusic;
                case IslandPanel.Devices: return HasDevices;
                case IslandPanel.Today: return style.Today;
                default: return style.SystemPanel;
            }
        }

        IslandPanel CurrentPanel
        {
            get
            {
                if (PanelAvailable(panel)) return panel;
                for (int i = 0; i < panelTitles.Length; i++)
                    if (PanelAvailable((IslandPanel)i)) return (IslandPanel)i;
                return IslandPanel.Music;
            }
        }

        internal void RestorePanel(bool devices) { panel = devices && !style.ForgetPanel ? IslandPanel.Devices : IslandPanel.Music; }

        internal void SetDevices(DeviceBattery[] devices, Func<string, string> name)
        {
            var list = new List<PeripheralEntry>();
            if (devices != null)
                foreach (var d in devices)
                {
                    if (d == null) continue;
                    string display = name == null ? null : name(d.Id);
                    list.Add(new PeripheralEntry { Id = d.Id,
                        Name = display ?? d.Nombre ?? "Periférico", Type = d.Tipo,
                        Glyph = PeripheralState.GlyphFor(d.Tipo, d.Nombre), Percent = d.Porcentaje,
                        Charging = d.EstaCargando, LastSeen = DateTime.Now, Connected = true });
                }
            SetPeripherals(list, 0, 0, true);
        }

        internal void SetPeripherals(IList<PeripheralEntry> entries, int shape, int color, bool percent)
        {
            var before = deviceIds;
            bool wasMusic = ShowingMusic;
            var oldPanel = CurrentPanel;
            bool connected = false;
            peripheralShape = shape; peripheralColor = color; peripheralPercent = percent;
            int count = entries == null ? 0 : entries.Count;
            peripherals = count == 0 ? null : entries;
            deviceIds = style.EventExpand && count != 0 ? new string[count] : null;
            for (int i = 0; i < count; i++)
            {
                if (deviceIds == null) break;
                deviceIds[i] = entries[i].Id;
                connected |= before == null || Array.IndexOf(before, entries[i].Id) < 0;
            }
            devicePage = 0;
            UpdateDevicePage();
            if (expanded && CurrentPanel != oldPanel) CancelAutoTimers();
            if (connected) ExpandForEvent();
            if (!expanded) return;
            if (!HasPanels) { ToggleExpansion(Ui.ClientAreaAnimation); return; }
            if (!wasMusic && ShowingMusic) ReadVolume();
            SyncPlayback(Ui.ClientAreaAnimation);
            ShowFrame();
        }

        void SwitchPanel(int direction)
        {
            if (PanelCount < 2) return;
            if (panelDirection != 0) { queuedPanel = direction; return; }
            CancelAutoTimers();
            int index = (int)CurrentPanel;
            int count = panelTitles.Length;
            for (int i = 0; i < count; i++)
            {
                index = (index + direction + count) % count;
                if (!PanelAvailable((IslandPanel)index)) continue;
                if ((IslandPanel)index != CurrentPanel) BeginPanelFade(direction);
                panel = (IslandPanel)index;
                break;
            }
            if (!style.ForgetPanel && PanelChanged != null && (panel == IslandPanel.Music || panel == IslandPanel.Devices))
                PanelChanged(panel == IslandPanel.Devices);
            panelCpu = new SystemStats.CpuSample { Last = -1 };
            cpuText = ramText = batteryText = null;
            if (!expanded)
            {
                expanded = true;
                UpdateExpansion(Ui.ClientAreaAnimation);
                return;
            }
            if (ShowingMusic) ReadVolume();
            else if (panel == IslandPanel.Today) ReadToday();
            hotButton = pressedButton = 0;
            SyncPlayback(Ui.ClientAreaAnimation);
            ShowFrame();
        }

        void UpdateDevicePage()
        {
            int pages = PageCount;
            if (pages != 0 && devicePage >= pages) devicePage = 0;
        }

        int PageCount { get { return peripherals == null ? 0 : (peripherals.Count + 3) / 4; } }

        internal static bool Spring(ref float value, ref float velocity, float target, float dt, float damping = 31f)
        {
            velocity += ((target - value) * 520f - velocity * damping) * dt;
            value += velocity * dt;
            if (Math.Abs(value - target) > .12f || Math.Abs(velocity) > 3f) return false;
            value = target;
            velocity = 0;
            return true;
        }

        void AdvanceShape(object sender, EventArgs e)
        {
            if (!Animate)
            {
                if (resetting) MoveOffset(Point.Empty);
                if (leaving) HideIsland();
                else { SnapShape(); ShowFrame(); }
                return;
            }
            long now = Stopwatch.GetTimestamp();
            // Subpasos de 8 ms: el resorte mantiene el tiempo real aunque un tick llegue tarde.
            float elapsed = Math.Min(.064f, (now - lastFrame) / (float)Stopwatch.Frequency);
            lastFrame = now;
            int steps = Math.Max(1, Math.Min(8, (int)Math.Ceiling(elapsed / .008f)));
            float dt = elapsed / steps;
            if (resetting)
            {
                for (int i = 0; i < steps; i++)
                    resetting = !(Spring(ref resetX, ref resetVX, 0, dt) & Spring(ref resetY, ref resetVY, 0, dt));
                MoveOffset(resetting ? Point.Round(new PointF(resetX, resetY)) : Point.Empty);
            }
            var target = expanded ? expandedBounds : compactBounds;
            int targetY = leaving ? TravelTop : target.Y;
            float targetRadius = expanded ? 26 * scale : (target.Height - 1) / 2f;
            bool done = false;
            for (int i = 0; i < steps; i++)
                done = Spring(ref x, ref vx, target.X, dt) &
                    Spring(ref y, ref vy, targetY, dt, dropping ? 29f : 31f) &
                    Spring(ref w, ref vw, target.Width, dt) & Spring(ref h, ref vh, target.Height, dt) &
                    Spring(ref radius, ref vr, targetRadius, dt) & Spring(ref pressSize, ref pressSpeed, 100, dt);
            float delay = gelAt != 0 ? 60 : 0;
            float fade = fadeStart == 0 ? 1f : Math.Max(0f, Math.Min(1f,
                ((now - fadeStart) * (1000f / Stopwatch.Frequency) - delay) / 180f));
            if (gelAt != 0 && GelMilliseconds(now) < 280) done = false;
            if (done && fade >= 1f && !resetting)
            {
                if (leaving) { HideIsland(); return; }
                SnapShape();
                if (!expanded && expandedFrame != null) { expandedFrame.Dispose(); expandedFrame = null; }
            }
            if (compactMotion && compactTarget != null)
            {
                if (mediaAt != 0 && track != null && HasMusic && !BatteryInFront && lyricsTimer == null) PresentMedia();
                PresentCompactMotion(fade);
            }
            else ShowFrame();
        }

        void SnapShape()
        {
            if (motion != null) { motion.Dispose(); motion = null; }
            gelAt = 0;
            pressSize = 100; pressSpeed = 0;
            resetting = false;
            StopCompactMotion();
            StopPanelFade();
            var target = expanded ? expandedBounds : compactBounds;
            x = target.X; y = target.Y; w = target.Width; h = target.Height;
            radius = expanded ? 26 * scale : (target.Height - 1) / 2f;
            vx = vy = vw = vh = vr = 0;
        }

        void StopCompactMotion()
        {
            compactMotion = false;
            dropping = leaving = false;
            fadeStart = 0;
            if (fadeFrom != null) { fadeFrom.Dispose(); fadeFrom = null; }
            if (compactMotionFrame != null) { compactMotionFrame.Dispose(); compactMotionFrame = null; }
        }

        void BeginCompactFade()
        {
            if (!Visible || expanded || compactTarget == null || !Animate || (motion != null && !compactMotion)) return;
            if (fadeFrom == null) fadeFrom = new RenderSurface(true);
            if (!fadeFrom.CopyFrom(compactTarget)) return;
            fadeStart = Stopwatch.GetTimestamp();
            compactMotion = true;
            StartMotion();
        }

        void BeginPanelFade(int direction = 0)
        {
            if (!expanded || !Visible || !Animate || dragging || draggingVolume || motion != null || expandedFrame == null) return;
            if (panelFade == null) panelFade = new RenderSurface(true);
            if (!panelFade.CopyFrom(expandedFrame)) { StopPanelFade(); return; }
            panelFadeAt = Stopwatch.GetTimestamp();
            panelDirection = direction;
            ArmPanelFade();
        }

        void ArmPanelFade()
        {
            int interval = 16;
            if (panelFadeMotion != null)
            {
                if (panelFadeMotion.Interval != interval) panelFadeMotion.Interval = interval;
                return;
            }
            panelFadeMotion = new Timer { Interval = interval };
            panelFadeMotion.Tick += AdvancePanelFade;
            panelFadeMotion.Start();
        }

        void AdvancePanelFade(object sender, EventArgs e)
        {
            if (!Animate || !Visible || !expanded)
            {
                StopPanelFade();
                ShowFrame();
                return;
            }
            int nextPanel = 0;
            if (panelFade != null && PanelFadeProgress >= 1)
            {
                panelFade.Dispose(); panelFade = null;
                panelDirection = 0;
                nextPanel = queuedPanel;
                queuedPanel = 0;
            }
            if (mediaAt != 0 && MediaProgress >= 1) StopMediaEffect();
            if (panelFade == null && mediaAt == 0)
            {
                panelFadeMotion.Dispose(); panelFadeMotion = null;
            }
            else ArmPanelFade();
            ShowFrame();
            if (nextPanel != 0) SwitchPanel(nextPanel);
        }

        static float Progress(long start, float seconds)
        {
            return start == 0 ? 1 : Math.Min(1f, (Stopwatch.GetTimestamp() - start) / (Stopwatch.Frequency * seconds));
        }

        float PanelFadeProgress { get { return Progress(panelFadeAt, .24f); } }
        float MediaProgress { get { return Progress(mediaAt, .20f); } }

        void StopPanelFade()
        {
            if (panelFadeMotion != null) { panelFadeMotion.Dispose(); panelFadeMotion = null; }
            if (panelFade != null) { panelFade.Dispose(); panelFade = null; }
            panelDirection = queuedPanel = 0;
            StopMediaEffect();
        }

        void PresentCompactMotion(float fade)
        {
            if (compactMotionFrame == null) compactMotionFrame = new RenderSurface(true);
            int top = TravelTop - 2;
            var canvas = compactMotionFrame.Prepare(motionBounds.Width, compactBounds.Height * 3);
            if (canvas == null) return;
            canvas.Clear(Color.Transparent);
            canvas.Flush(FlushIntention.Sync);
            var box = MotionShape(new Rectangle((int)Math.Round(x) - motionBounds.X, (int)Math.Round(y) - top,
                Math.Max(2, (int)Math.Round(w)), Math.Max(2, (int)Math.Round(h))));
            if ((leaving || fade < 1f) && fadeFrom != null) fadeFrom.BlendOnto(compactMotionFrame, box, 255);
            if (!leaving || fadeFrom == null) compactTarget.BlendOnto(compactMotionFrame, box, (byte)(fade * 255));
            compactMotionFrame.Present(this, motionBounds.X, top, 255);
        }

        void PresentExpanded()
        {
            if (expandedFrame == null) expandedFrame = new RenderSurface(true);
            var g = expandedFrame.Prepare(motionBounds.Width, motionBounds.Height);
            if (g == null) return;
            g.Clear(Color.Transparent);
            var box = MotionShape(new Rectangle((int)Math.Round(x) - motionBounds.X, (int)Math.Round(y) - motionBounds.Y,
                Math.Max(2, (int)Math.Round(w)), Math.Max(2, (int)Math.Round(h))));
            art.DrawOutline(g, box, !style.NoShine, radius);
            var header = new Rectangle(box.X, box.Y, box.Width, Math.Min(box.Height, (int)Math.Round(26 * scale)));
            leftPanel = rightPanel = pageButton = RectangleF.Empty;
            if (motion != null)
            {
                if (track != null && ShowingMusic)
                    DrawBars(g, header.Left + header.Height * .65f, header.Top + header.Height / 2f, header.Height / 40f);
                else art.DrawEyes(g, header, style, blink.Eyes);
            }
            else if (box.Height >= 106 * scale && HasPanels)
            {
                bool navigation = PanelCount > 1;
                bool sideArrows = navigation && box.Width >= 280 * scale;
                DrawPanelHeader(g, header, sideArrows);
                var content = new Rectangle(box.X, header.Bottom, box.Width, box.Bottom - header.Bottom);
                int gutter = (int)Math.Round(26 * scale);
                if (sideArrows)
                {
                    int height = Math.Min(content.Height, (int)Math.Round(36 * scale));
                    int top = content.Top + (content.Height - height) / 2;
                    leftPanel = new Rectangle(box.Left, top, gutter, height);
                    rightPanel = new Rectangle(box.Right - gutter, top, gutter, height);
                    content.Inflate(-gutter, 0);
                }
                else if (navigation)
                {
                    rightPanel = new RectangleF(header.Right - 29 * scale, header.Y, 26 * scale, header.Height);
                    leftPanel = new RectangleF(header.Left + 5 * scale, header.Y, 26 * scale, header.Height);
                }
                float progress = AnimationShape.EaseInOut(PanelFadeProgress);
                int shift = panelDirection == 0 ? 0 : (int)Math.Round(content.Width * (1 - progress));
                bool scaleIn = panelFade != null && panelDirection == 0;
                if (shift != 0 || scaleIn)
                {
                    g.SetClip(content);
                    if (shift != 0) g.TranslateTransform(panelDirection * shift, 0);
                    if (scaleIn)
                    {
                        float cx = content.X + content.Width / 2f, cy = content.Y + content.Height / 2f;
                        float k = .985f + .015f * progress;
                        g.TranslateTransform(cx, cy);
                        g.ScaleTransform(k, k);
                        g.TranslateTransform(-cx, -cy);
                    }
                }
                try
                {
                    switch (CurrentPanel)
                    {
                        case IslandPanel.Music: DrawMusicPanel(g, content); break;
                        case IslandPanel.Devices: DrawDevices(g, content); break;
                        default: DrawStatusPanel(g, content); break;
                    }
                }
                finally
                {
                    if (shift != 0 || scaleIn) { g.ResetTransform(); g.ResetClip(); }
                }
                if (panelFade != null)
                {
                    g.Flush(FlushIntention.Sync);
                    if (panelDirection == 0)
                        panelFade.BlendOnto(expandedFrame, content, content, (byte)(255 * (1 - progress)));
                    else if (shift > 0)
                    {
                        var from = new Rectangle(panelDirection > 0 ? content.Right - shift : content.Left, content.Y, shift, content.Height);
                        var into = new Rectangle(panelDirection > 0 ? content.Left : content.Right - shift, content.Y, shift, content.Height);
                        panelFade.BlendOnto(expandedFrame, into, from, 255);
                    }
                }
                if (!leftPanel.IsEmpty) DrawPanelArrow(g, leftPanel, -1);
                if (!rightPanel.IsEmpty) DrawPanelArrow(g, rightPanel, 1);
            }
            else if (style.Clock && clock != null)
                art.DrawClock(g, header, clock, percent, charge, charging);
            else
            {
                art.DrawEyes(g, header, style, blink.Eyes);
            }
            if (motion == null && panelDirection == 0 && ShowingMusic && barCanvas == g)
            {
                barFrame = expandedFrame;
                barOrigin = motionBounds.Location;
            }
            expandedFrame.Present(this, motionBounds.X, motionBounds.Y, 255);
        }

        internal void Open()
        {
            SyncVisibility();
        }

        internal void Configure(IslandStyle value, float newScale)
        {
            EndDrag(true);
            CancelAutoTimers();
            eventContract = false;
            style = value; scale = newScale;
            SnapShape();
            StopPulse();
            art.SetLook(style);
            if (style.ForgetPanel) panel = IslandPanel.Music;
            if (!HasPanels) expanded = false;
            if (!expanded) panelCpu = new SystemStats.CpuSample { Last = -1 };
            clockMinute = -1;
            paintedLyric = null;
            Place();
            SyncVisibility();
        }

        internal void SetFull(bool full)
        {
            if (full == hiddenFull) return;
            hiddenFull = full;
            SyncVisibility();
        }

        internal void SetBarHidden(bool hidden)
        {
            if (hiddenBar == hidden) return;
            hiddenBar = hidden;
            if (style.Position == 1 && Visible) Place();
            SyncVisibility();
        }

        internal void SetBarHeight(int px)
        {
            if (barHeightPx == px) return;
            barHeightPx = px;
            if (style.Position == 1 && Visible) Place();
        }

        void HideIsland()
        {
            if (Visible) Hide();
            CancelAutoTimers();
            eventContract = false;
            EndDrag(true);
            lastClick = 0;
            hotArrow = pressedArrow = 0;
            hotButton = pressedButton = 0;
            expanded = false;
            panelCpu = new SystemStats.CpuSample { Last = -1 };
            StopPulse();
            SnapShape();
            if (expandedFrame != null) { expandedFrame.Dispose(); expandedFrame = null; }
            compactTarget = null;
            SyncMedia();
        }

        void SyncVisibility()
        {
            if (inSync) return;
            inSync = true;
            try
            {
                bool blocked = hiddenFull || hiddenBar && style.Mode == 0;
                bool music = style.Media && track != null;
                bool eventNow = battery != null || expanded || style.Mode == 2 && restUntil > DateTime.UtcNow;
                bool show = !blocked;
                bool minimal = false;
                if (!blocked)
                {
                    if (style.Mode == 2) show = eventNow || music;
                    else if (style.Mode == 1) minimal = !eventNow && !music && !hovering;
                }
                if (!show)
                {
                    if (!blocked && Visible && !expanded && compactTarget != null && Animate)
                    {
                        if (!leaving && fadeFrom == null) BeginCompactFade();
                        fadeStart = 0;
                        leaving = compactMotion = true;
                        StopPulse();
                        StartMotion();
                    }
                    else HideIsland();
                    return;
                }
                leaving = false;
                bool wasVisible = Visible;
                if (!wasVisible)
                {
                    minimalRest = minimal;
                    Place();
                    Reveal();
                    Show(); clockMinute = -1;
                }
                if (minimal != minimalRest)
                {
                    minimalRest = minimal;
                    Place(true);
                    dropping = compactMotion;
                }
                TickClock();
                SyncMedia();
            }
            finally { inSync = false; }
        }

        internal void TickClock()
        {
            if ((!style.Clock && !style.Media && !expanded) || !Visible) return;
            var now = DateTime.Now;
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (clockMinute == minute) return;
            clockMinute = minute;
            clock = Program.TimeText(now, true);
            if (style.Clock) DrawFrame(openFrame, false);
            ShowFrame();
        }

        internal void SetClockPower(float fraction, BatteryChargeStatus status)
        {
            if (!style.Clock || !Visible) return;
            bool valid = fraction >= 0 && fraction <= 1 && (status & BatteryChargeStatus.NoSystemBattery) == 0;
            int level = valid ? (int)Math.Round(fraction * 100) : -1;
            bool plugged = valid && (status & BatteryChargeStatus.Charging) != 0;
            if (level == charge && plugged == charging) return;
            charge = level; charging = plugged; percent = level < 0 ? null : level + "%";
            DrawFrame(openFrame, false);
            ShowFrame();
        }

        internal void TickPanel(PowerStatus power, float fraction)
        {
            if (!Visible || hiddenFull || !expanded || motion != null) return;
            switch (CurrentPanel)
            {
                case IslandPanel.Today:
                    ReadToday();
                    break;
                case IslandPanel.System:
                    int cpu, ram;
                    float used, total;
                    string cpuBefore = cpuText, ramBefore = ramText, batteryBefore = batteryText;
                    SystemStats.SampleCpuAndRam(ref panelCpu, out cpu, out ram, out used, out total);
                    cpuText = cpu < 0 ? null : cpu + "%";
                    ramText = ram + "%";
                    batteryText = fraction >= 0 && fraction <= 1 && (power.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0
                        ? (int)Math.Round(fraction * 100) + "%" : null;
                    if (cpuText == cpuBefore && ramText == ramBefore && batteryText == batteryBefore) return;
                    break;
                default: return;
            }
            ShowFrame();
        }

        void ReadToday()
        {
            var now = DateTime.Now;
            todayTime = now.ToString(Program.Clock12 ? "h:mm:ss tt" : "HH:mm:ss");
            if (todayDay != now.Date)
            {
                todayDay = now.Date;
                todayDate = now.ToString("D");
            }
        }

        internal void OnDisplayChanged(float dpiScale = 0)
        {
            EndDrag(true);
            if (dpiScale > 0 && style.DpiScale > 0 && style.DpiScale != dpiScale)
            {
                scale *= dpiScale / style.DpiScale;
                style.DpiScale = dpiScale;
                clockMinute = -1;
            }
            paintedLyric = null;
            Place();
            SyncMedia();
        }

        bool EyeMotion { get { return Visible && !hiddenFull && !leaving && !Disposing && Animate; } }

        bool EyesAtRest
        {
            get { return !style.Clock && track == null && lyricsTimer == null && battery == null &&
                !expanded && motion == null && !dragging; }
        }

        int NoticeSeconds { get { return style.NoticeSeconds >= 2 && style.NoticeSeconds <= 10 ? style.NoticeSeconds : 4; } }

        internal void PreviewBattery()
        {
            ShowBattery(new DeviceBattery("isla-prueba", "Batería de prueba", "Prueba",
                35, null, null, "prueba"), false);
            batteryPreview = true;
            SyncPlayback(Ui.ClientAreaAnimation);
            ShowFrame();
        }

        internal void ShowBattery(DeviceBattery reading, bool low)
        {
            if (reading == null && battery == null) return;
            if (BatteryInFront || reading != null && (!style.MediaFirst || track == null)) BeginCompactFade();
            battery = reading;
            batteryPreview = false;
            batteryLow = low;
            if (reading != null)
            {
                string level = reading.Porcentaje.HasValue ? reading.Porcentaje.Value + "%" : reading.Nivel ?? "Sin lectura";
                batteryStatus = low ? "Batería baja · " + level :
                    reading.EstaCargando.HasValue ? (reading.EstaCargando.Value ? "Conectada · " : "Desconectada · ") + level : level;
            }
            else batteryStatus = null;
            batteryUntil = DateTime.UtcNow.AddSeconds(NoticeSeconds);
            if (style.Mode == 2) restUntil = reading == null ? DateTime.MinValue : batteryUntil;
            if (reading == null)
            {
                StopPulse();
                if (batteryFrame != null) { batteryFrame.Dispose(); batteryFrame = null; }
            }
            Place(true);
            SyncVisibility();
            if (reading != null && Visible) StartPulse();
            if (reading != null && style.Animations == 2 && EyeMotion) blink.Start(IslandBlink.Gesture.Surprise);
            ApplyMedia(latest);
            ShowFrame();
        }

        internal void ExpireBattery()
        {
            if (battery != null && DateTime.UtcNow >= batteryUntil) ShowBattery(null, false);
        }

        internal void ExpireRest()
        {
            if (style.Mode != 2 || restUntil == DateTime.MinValue || DateTime.UtcNow < restUntil) return;
            restUntil = DateTime.MinValue;
            if ((!style.Media || track == null) && battery == null && !expanded) SyncVisibility();
        }

        void StartPulse()
        {
            StopPulse();
            if (!Animate) return;
            pulseAlpha = 1f;
            pulseProgress = 0;
            pulseAt = Stopwatch.GetTimestamp();
            if (pulseBrush == null) pulseBrush = new SolidBrush(Color.Transparent);
            pulse = new Timer { Interval = style.Animations == 2 ? 16 : 33 };
            pulse.Tick += AdvancePulse;
            pulse.Start();
        }

        void AdvancePulse(object sender, EventArgs e)
        {
            if (!Visible || battery == null) { StopPulse(); return; }
            pulseProgress = Math.Min(1f, (Stopwatch.GetTimestamp() - pulseAt) / (.33f * Stopwatch.Frequency));
            if (!Animate || pulseProgress >= 1) StopPulse();
            else pulseAlpha = 1 - pulseProgress;
            BuildBatteryFrame();
            ShowFrame();
        }

        void StopPulse()
        {
            if (pulse != null) { pulse.Dispose(); pulse = null; }
            pulseAlpha = 0;
            pulseProgress = 1;
        }

        internal void SetWeather(bool valid, int temp, int code)
        {
            if (weatherValid == valid && weatherTemp == temp && weatherCode == code) return;
            if (style.Clock && !minimalRest && battery == null && track == null && (valid || weatherValid)) BeginCompactFade();
            weatherValid = valid;
            weatherTemp = temp;
            weatherCode = code;
            weatherLabel = valid ? temp + " °C · " + WeatherCondition(code) : null;
            if (!Visible) return;
            if (expanded)
            {
                if (CurrentPanel == IslandPanel.Today) ShowFrame();
                return;
            }
            DrawFrame(openFrame, false);
            ShowFrame();
        }

        void BuildBatteryFrame()
        {
            if (batteryFrame == null) batteryFrame = new RenderSurface(true);
            var size = RestSize();
            var g = batteryFrame.Prepare(size.Width, size.Height);
            if (g == null) return;
            g.Clear(Color.Transparent);
            var box = new Rectangle(Point.Empty, size);
            float h = size.Height, x = h * 1.10f;
            art.DrawOutline(g, box, !style.NoShine);
            if (pulseAlpha > 0)
            {
                pulseBrush.Color = Color.FromArgb((int)(40 * pulseAlpha), 255, 194, 75);
                g.FillEllipse(pulseBrush, h * .22f, h * .16f, h, h * .68f);
            }
            bool plugged = battery.EstaCargando == true;
            float shake = style.Animations == 2 && batteryLow && pulseProgress < 1 ?
                (float)Math.Sin(pulseProgress * 4 * Math.PI) * (1 - pulseProgress) * 2 * scale : 0;
            float fill = style.Animations == 2 && plugged ? AnimationShape.EaseOut(pulseProgress) : 1;
            art.DrawBattery(g, h * .42f + shake, h * .35f, h, battery.Porcentaje ?? -1, plugged, fill);
            var font = CaptionFont(size.Height);
            g.DrawString(battery.Nombre ?? "Periférico", font, art.Text,
                new RectangleF(x, h * .12f, size.Width - 2 * x, h * .39f), textFormat);
            g.DrawString(batteryStatus, font, batteryLow ? AccentBrush() : art.Muted,
                new RectangleF(x, h * .51f, size.Width - 2 * x, h * .39f), textFormat);
            if (style.Animations == 2 && Animate)
            {
                var eyes = blink.Eyes;
                if (batteryLow && eyes.Wide == 0) eyes.Left = eyes.Right = .55f;
                int d = Math.Max(1, (int)(h * .72f));
                art.DrawEyes(g, new Rectangle(size.Width - d - 2, (size.Height - d) / 2, d, d), style, eyes);
            }
        }

        Font CaptionFont(int height)
        {
            if (captionFont == null || captionHeight != height)
            {
                if (captionFont != null) captionFont.Dispose();
                captionFont = new Font(UiFont.Semi, height * .26f, FontStyle.Regular, GraphicsUnit.Pixel);
                captionHeight = height;
            }
            return captionFont;
        }

        Brush AccentBrush()
        {
            var color = style.Light ? Color.FromArgb(148, 94, 0) : Color.FromArgb(255, 194, 75);
            if (accent == null) accent = new SolidBrush(color);
            else accent.Color = color;
            return accent;
        }

        void SyncMedia()
        {
            bool attach = (style.Media || style.Lyrics) && (Visible || style.Mode == 2) &&
                !hiddenFull && (!hiddenBar || style.Mode != 0);
            if (attach != mediaAttached)
            {
                mediaAttached = attach;
                if (attach) MediaMonitor.Attach(ApplyMedia, true);
                else MediaMonitor.Detach(ApplyMedia, true);
            }
            ApplyMedia(attach ? latest : null);
        }

        void ApplyMedia(MediaMonitor.Track value)
        {
            var oldTrack = latest;
            bool hadMusic = HasMusic;
            var oldPanel = CurrentPanel;
            bool wasPlaying = track != null;
            bool newCover = hadMusic && value != null && !ReferenceEquals(latest.Art, value.Art);
            bool newTitle = value != null && (oldTrack == null || oldTrack.Key != value.Key ||
                oldTrack.Title != value.Title || oldTrack.Artist != value.Artist);
            bool playChanged = oldTrack != null && value != null && oldTrack.Playing != value.Playing;
            if (style.Media && (battery == null || style.MediaFirst && !batteryPreview) &&
                (wasPlaying != (value != null && value.Playing) || newCover && wasPlaying && value.Playing))
                BeginCompactFade();
            if (newCover && ShowingMusic && panelDirection == 0) BeginPanelFade();
            latest = value;
            track = value != null && value.Playing ? value : null;
            if (value != null && style.Media && style.Animations == 2 && Animate && Visible && (newTitle || newCover || playChanged))
                BeginMediaEffect(newTitle || newCover, playChanged);
            if (Visible && !expanded && (wasPlaying != (track != null) || hadMusic != HasMusic)) Place(true);
            if (style.Mode == 2 && wasPlaying && track == null)
                restUntil = DateTime.UtcNow.AddSeconds(NoticeSeconds);
            if (expanded && !HasPanels) ToggleExpansion(Ui.ClientAreaAnimation);
            if (!hadMusic && ShowingMusic) ReadVolume();
            UpdateCoverColor();
            SyncLyrics(value);
            SyncPlayback(Ui.ClientAreaAnimation);
            if (expanded && CurrentPanel != oldPanel) CancelAutoTimers();
            if (style.EventExpand && oldTrack != null && value != null && value.Playing &&
                (oldTrack.Key != value.Key || oldTrack.Title != value.Title || oldTrack.Artist != value.Artist))
                ExpandForEvent();
            if ((track == null || !style.Media && lyricsTimer == null) && mediaFrame != null)
            {
                paintedLyric = null;
                mediaFrame.Dispose(); mediaFrame = null;
            }
            ShowFrame();
            if (style.Mode != 0 && !inSync && wasPlaying != (track != null)) SyncVisibility();
        }

        bool HasMusic
        {
            get { return style.Media && latest != null && !string.IsNullOrEmpty(latest.Title); }
        }

        void SyncPlayback(bool animation)
        {
            bool inView = expanded ? ShowingMusic : lyricsTimer == null && !BatteryInFront;
            bool animate = style.Media && Visible && HasMusic && track != null && inView && animation && style.Animations != 0;
            if (animate && equalizer == null)
            {
                if (meter == null) meter = new AudioSessions.PeakMeter();
                meter.Start();
                lastBeat = Stopwatch.GetTimestamp();
                equalizer = new Timer { Interval = 33 };
                equalizer.Tick += AdvanceBars;
                equalizer.Start();
            }
            else if (!animate) StopPlayback();
        }

        void AdvanceBars(object sender, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            float dt = Math.Min(.04f, (now - lastBeat) / (float)Stopwatch.Frequency) / 4;
            lastBeat = now;
            float level = (float)Math.Sqrt(meter.Peak);
            bool changed = false;
            for (int i = 0; i < bars.Length; i++)
            {
                float target = level * 14 * (1f - Math.Abs(i - 2) * .18f);
                float before = bars[i];
                for (int step = 0; step < 4; step++) Spring(ref bars[i], ref barVelocity[i], target, dt);
                changed |= before != bars[i];
            }
            if (changed && motion == null) PresentBars();
        }

        void PresentBars()
        {
            if (barFrame == null || !Visible || IsDisposed) return;
            float height = 20 * barScale;
            art.ClearBars(barCanvas, Rectangle.FromLTRB((int)Math.Floor(barX), (int)Math.Floor(barY - height / 2),
                (int)Math.Ceiling(barX + 24 * barScale), (int)Math.Ceiling(barY + height / 2)), barBody);
            DrawBars(barCanvas, barX, barY, barScale);
            barFrame.Present(this, barOrigin.X, barOrigin.Y, 255);
        }

        void StopPlayback()
        {
            if (equalizer == null) return;
            equalizer.Dispose(); equalizer = null;
            meter.Stop();
            Array.Clear(bars, 0, bars.Length);
            Array.Clear(barVelocity, 0, barVelocity.Length);
        }

        void SyncLyrics(MediaMonitor.Track value)
        {
            string key = style.Lyrics && Visible && !hiddenFull && value != null &&
                !string.IsNullOrWhiteSpace(value.Title) && !string.IsNullOrWhiteSpace(value.Artist) &&
                value.Position >= 0 ? value.Key : null;
            if (lyricsKey != key)
            {
                lyricsKey = key; lyrics = null;
                int version = ++lyricsVersion;
                if (key != null && value.Playing)
                {
                    var ui = System.Threading.SynchronizationContext.Current;
                    System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                    {
                        var lines = Lyrics.Load(value.Title, value.Artist, () => version != lyricsVersion);
                        if (version != lyricsVersion) return;
                        try
                        {
                            ui.Post(result =>
                            {
                                if (version != lyricsVersion) return;
                                lyrics = lines;
                                ApplyMedia(latest);
                            }, null);
                        }
                        catch (InvalidOperationException) { }
                    });
                }
                else if (key != null) lyricsKey = null;
            }
            bool show = !expanded && track != null && track.Position >= 0 && !BatteryInFront && lyrics != null && lyrics.Length > 0;
            if (show && lyricsTimer == null)
            {
                lyricsTimer = new Timer { Interval = 80 };
                lyricsTimer.Tick += (o, e) => ShowFrame();
                lyricsTimer.Start();
            }
            else if (!show && lyricsTimer != null)
            {
                lyricsTimer.Dispose(); lyricsTimer = null;
            }
        }

        bool PresentLyrics()
        {
            double seconds = track.Position + (System.Diagnostics.Stopwatch.GetTimestamp() - track.PositionStamp) /
                (double)System.Diagnostics.Stopwatch.Frequency;
            int index = 0, end = lyrics.Length;
            while (index < end)
            {
                int mid = (index + end) / 2;
                if (lyrics[mid].At <= seconds) index = mid + 1;
                else end = mid;
            }
            if (index == 0 || string.IsNullOrEmpty(lyrics[index - 1].Text)) { paintedLyric = null; return false; }
            var active = lyrics[index - 1];
            int word = active.Words == null ? -1 : active.Words.Length - 1;
            while (word >= 0 && active.Words[word].At > seconds) word--;
            var size = RestSize();
            float h = size.Height, x = h * .35f, width = size.Width - 2 * x;
            float slide = Animate && index > 1 ?
                (float)Math.Max(0, 1 - (seconds - active.At) / .24) * h * .38f : 0f;
            if (paintedLyric == active && paintedWord == word && paintedSlide == slide) return true;
            if (mediaFrame == null) mediaFrame = new RenderSurface(true);
            var g = mediaFrame.Prepare(size.Width, size.Height);
            if (g == null) return false;
            g.Clear(Color.Transparent);
            art.DrawOutline(g, new Rectangle(Point.Empty, size), !style.NoShine);
            var viewport = new RectangleF(x, h * .10f, width, h * .8f);
            g.SetClip(viewport);
            var font = CaptionFont(size.Height);
            try
            {
                if (slide > 0) g.DrawString(lyrics[index - 2].Text, font, art.Muted,
                    new RectangleF(x, h * .13f + slide - h * .38f, width, h * .38f), textFormat);
                var lineBounds = new RectangleF(x, h * .13f + slide, width, h * .38f);
                g.DrawString(active.Text, font, art.Text, lineBounds, textFormat);
                if (word >= 0)
                {
                    int start = active.Words[word].Start;
                    int stop = word + 1 < active.Words.Length ? active.Words[word + 1].Start : active.Text.Length;
                    if (stop > start)
                    {
                        wordRange[0] = new CharacterRange(start, stop - start);
                        textFormat.SetMeasurableCharacterRanges(wordRange);
                        using (var region = g.MeasureCharacterRanges(active.Text, font, lineBounds, textFormat)[0])
                        {
                            g.SetClip(region, CombineMode.Intersect);
                            g.DrawString(active.Text, font, AccentBrush(), lineBounds, textFormat);
                            g.SetClip(viewport);
                        }
                    }
                }
                if (index < lyrics.Length) g.DrawString(lyrics[index].Text, font, art.Muted,
                    new RectangleF(x, h * .51f + slide, width, h * .38f), textFormat);
            }
            finally { g.ResetClip(); }
            if (PresentCompact(mediaFrame))
            {
                paintedLyric = active;
                paintedWord = word;
                paintedSlide = slide;
            }
            return true;
        }

        void UpdateCoverColor()
        {
            var image = HasMusic ? latest.Art : null;
            if (image == null)
            {
                if (!HasMusic || coverKey != latest.Key) { coloredCover = null; coverKey = null; }
                return;
            }
            if (style.NoCoverGlow || ReferenceEquals(image, coloredCover) && coverKey == latest.Key) return;
            using (var reduced = new Bitmap(8, 8))
            {
                using (var g = Graphics.FromImage(reduced))
                    g.DrawImage(image, 0, 0, 8, 8);
                int red = 0, green = 0, blue = 0, total = 0;
                for (int row = 0; row < 8; row++)
                    for (int col = 0; col < 8; col++)
                    {
                        var c = reduced.GetPixel(col, row);
                        int weight = c.A * (32 + Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)));
                        red += c.R * weight; green += c.G * weight; blue += c.B * weight; total += weight;
                    }
                var glow = total == 0 ? Color.Transparent : Color.FromArgb(45, red / total, green / total, blue / total);
                if (coverGlow == null) coverGlow = new SolidBrush(glow); else coverGlow.Color = glow;
            }
            coloredCover = image; coverKey = latest.Key;
        }

        void DrawCover(Graphics g, RectangleF cover, float corner, bool glow)
        {
            if (latest.Art == null) return;
            if (glow && !style.NoCoverGlow && coverGlow != null)
            {
                g.FillEllipse(coverGlow, RectangleF.Inflate(cover, corner * 1.6f, corner));
                g.FillEllipse(coverGlow, RectangleF.Inflate(cover, corner * .85f, corner * .55f));
            }
            if (animatedCover != null && panelDirection == 0 && MediaProgress < 1)
            {
                float progress = AnimationShape.EaseInOut(MediaProgress);
                var scaled = Rectangle.Round(RectangleF.Inflate(cover, -cover.Width * .075f * (1 - progress),
                    -cover.Height * .075f * (1 - progress)));
                g.Flush(FlushIntention.Sync);
                var target = glow ? mediaFrame : expandedFrame;
                // Cruce de la version reducida con la nitida; ambas ya estan calculadas.
                animatedCover.BlendOnto(target, scaled, 255);
                if (sharpCover != null) sharpCover.BlendOnto(target, scaled, (byte)(progress * 255));
                return;
            }
            if (coverClip == null) coverClip = new GraphicsPath();
            if (coverBounds != cover)
            {
                coverBounds = cover;
                Ui.RoundPath(coverClip, cover, corner);
            }
            g.SetClip(coverClip);
            try { g.DrawImage(latest.Art, cover); }
            finally { g.ResetClip(); }
        }

        void BeginMediaEffect(bool cover, bool playback)
        {
            if (!expanded && track == null || expanded && (!ShowingMusic || motion != null)) return;
            StopMediaEffect();
            mediaAt = Stopwatch.GetTimestamp();
            changedPlayback = playback;
            if (playback && playFade == null) playFade = new SolidBrush(Color.Transparent);
            if (cover && latest.Art != null)
            {
                animatedCover = CoverSurface(64, 8);
                sharpCover = CoverSurface(96, 12);
            }
            if (expanded) ArmPanelFade();
            else if (!compactMotion) BeginCompactFade();
            if (!expanded && motion == null) StopMediaEffect();
        }

        RenderSurface CoverSurface(int size, float corner)
        {
            var surface = new RenderSurface(true);
            var g = surface.Prepare(size, size);
            if (g == null) { surface.Dispose(); return null; }
            g.Clear(Color.Transparent);
            if (coverClip == null) coverClip = new GraphicsPath();
            coverBounds = RectangleF.Empty;
            Ui.RoundPath(coverClip, new RectangleF(0, 0, size, size), corner);
            g.SetClip(coverClip);
            g.DrawImage(latest.Art, 0, 0, size, size);
            g.ResetClip();
            return surface;
        }

        void StopMediaEffect()
        {
            mediaAt = 0;
            changedPlayback = false;
            if (animatedCover != null) { animatedCover.Dispose(); animatedCover = null; }
            if (sharpCover != null) { sharpCover.Dispose(); sharpCover = null; }
        }

        void DrawBars(Graphics g, float x, float y, float s)
        {
            for (int i = 0; i < bars.Length; i++)
            {
                float bar = (2.5f + Math.Max(0, bars[i])) * s;
                g.FillRectangle(art.Text, x + i * 5 * s, y - bar / 2, 2.7f * s, bar);
            }
        }

        void PaintBars(Graphics g, float x, float y, float s)
        {
            barCanvas = g;
            barBody = art.LastBody;
            barX = x; barY = y; barScale = s;
            DrawBars(g, x, y, s);
        }

        void DrawCompactMusic(Graphics g, Rectangle box)
        {
            float height = box.Height, cover = height * .70f;
            PaintBars(g, box.Left + height * .65f, box.Top + height / 2, height / 40);
            if (style.Clock && clock != null) art.DrawClock(g, box, clock, null, -1, false);
            else if (style.Animations == 2 && Animate) art.DrawEyes(g, box, style, new IslandEyes { Happy = true });
            DrawCover(g, new RectangleF(box.Right - height * .58f - cover, box.Top + (height - cover) / 2, cover, cover), height * .14f, true);
        }

        readonly StringFormat panelCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        readonly StringFormat panelRight = new StringFormat { Alignment = StringAlignment.Far };

        void DrawPanelHeader(Graphics g, Rectangle header, bool sideArrows)
        {
            var font = CaptionFont(compactBounds.Height);
            var current = CurrentPanel;
            string title = panelTitles[(int)current];
            if (sideArrows)
            {
                var titleArea = new RectangleF(header.Left, header.Top, header.Width, header.Height);
                g.DrawString(title, font, art.Text, titleArea, panelCenter);
                var timeArea = new Rectangle(header.X + header.Width * 3 / 4, header.Y, header.Width / 4, header.Height);
                if (current != IslandPanel.Today) art.DrawClock(g, timeArea, clock ?? "", null, -1, false);
            }
            else
            {
                if (current != IslandPanel.Today) art.DrawClock(g, header, clock ?? "", null, -1, false);
                g.DrawString(title, font, art.Muted,
                    new RectangleF(header.X + 32 * scale, header.Y + 7 * scale, header.Width / 3, 17 * scale), textFormat);
            }
        }

        void DrawStatusPanel(Graphics g, Rectangle content)
        {
            if (panelValueFont == null || panelFontScale != scale)
            {
                if (panelValueFont != null) panelValueFont.Dispose();
                panelFontScale = scale;
                panelValueFont = new Font(UiFont.Semi, 28 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            var font = CaptionFont(compactBounds.Height);
            if (CurrentPanel == IslandPanel.Today)
            {
                if (todayTime == null) ReadToday();
                g.DrawString(todayTime, panelValueFont, art.Text, new RectangleF(content.X, content.Top + 6 * scale,
                    content.Width, 41 * scale), panelCenter);
                g.DrawString(todayDate, font, art.Muted, new RectangleF(content.X, content.Top + 48 * scale,
                    content.Width, 21 * scale), panelCenter);
                if (weatherValid)
                    g.DrawString(weatherLabel, font, art.Muted,
                        new RectangleF(content.X, content.Top + 71 * scale, content.Width, 21 * scale), panelCenter);
                return;
            }
            float column = content.Width / 3f;
            DrawSystemValue(g, content.X, content.Top, column, "CPU", cpuText, font);
            DrawSystemValue(g, content.X + column, content.Top, column, "Memoria", ramText, font);
            DrawSystemValue(g, content.X + 2 * column, content.Top, column, "Batería", batteryText, font);
        }

        void DrawSystemValue(Graphics g, float x, float y, float width, string label, string value, Font font)
        {
            g.DrawString(label, font, art.Muted, new RectangleF(x, y + 16 * scale, width, 21 * scale), panelCenter);
            g.DrawString(value ?? "—", panelValueFont, art.Text, new RectangleF(x, y + 39 * scale, width, 40 * scale), panelCenter);
        }

        static string WeatherCondition(int code)
        {
            if (code == 0) return "Despejado";
            if (code <= 3) return code == 3 ? "Nublado" : "Parcialmente nublado";
            if (code == 45 || code == 48) return "Niebla";
            if (code < 60) return "Llovizna";
            if (code < 70) return "Lluvia";
            if (code <= 77 || code == 85 || code == 86) return "Nieve";
            if (code <= 82) return "Chubascos";
            if (code >= 95) return "Tormenta";
            return "Condición no disponible";
        }

        void DrawPanelArrow(Graphics g, RectangleF area, int direction)
        {
            int alpha = hotArrow == direction ? (pressedArrow == direction ? 180 : 255) : 140;
            panelArrow.Color = Color.FromArgb(alpha, style.Light ? Color.Black : Color.White);
            panelArrow.Width = 1.35f * scale;
            float px = area.X + area.Width / 2, py = area.Y + area.Height / 2;
            if (style.Animations == 2 && Animate)
                px += direction * 2 * scale * (pressedArrow == direction ? 1 : panelDirection == direction ? 1 - PanelFadeProgress : 0);
            float dx = direction * 2.5f * scale, dy = 4.5f * scale;
            g.DrawLine(panelArrow, px - dx, py - dy, px + dx, py);
            g.DrawLine(panelArrow, px + dx, py, px - dx, py + dy);
        }

        void DrawDevices(Graphics g, Rectangle box)
        {
            var font = CaptionFont(compactBounds.Height);
            pageButton = RectangleF.Empty;
            if (peripherals == null || peripherals.Count == 0) return;
            int pages = PageCount;
            if (devicePage >= pages) devicePage = 0;
            int columns = 4;
            var now = DateTime.Now;
            float margin = 14 * scale;
            float buttonWidth = pages > 1 ? 18 * scale : 0;
            float width = Math.Max(1, box.Width - margin * 2 - buttonWidth);
            float cell = width / columns;
            float ring = Math.Min(cell - 4 * scale, box.Height - (peripheralPercent ? 22 * scale : 8 * scale));
            if (ring < 18 * scale) ring = 18 * scale;
            float block = ring + (peripheralPercent ? 17 * scale : 0);
            float top = box.Y + Math.Max(0, (box.Height - block) / 2);
            for (int i = 0; i < columns; i++)
            {
                int index = devicePage * columns + i;
                if (index >= peripherals.Count) break;
                var entry = peripherals[index];
                bool stale = entry.Stale(now);
                float x = box.X + margin + i * cell;
                var r = new RectangleF(x + (cell - ring) / 2, top, ring, ring);
                PeripheralRing.Paint(g, r, entry, now, style.Light, peripheralShape, peripheralColor, stale);
                if (!peripheralPercent) continue;
                int? pct = entry.DisplayPercent(now);
                string level = pct.HasValue ? pct.Value + "%" : "\u2014";
                g.DrawString(level, font, stale ? art.Muted : art.Text,
                    new RectangleF(x, r.Bottom + 1 * scale, cell, 16 * scale), panelCenter);
            }
            if (pages <= 1) return;
            pageButton = new RectangleF(box.Right - margin - buttonWidth,
                box.Y + Math.Max(0, (box.Height - 32 * scale) / 2), buttonWidth, 32 * scale);
            DrawPanelFeedback(g, pageButton, 4);
            g.DrawString("\u203a", font, art.Text, pageButton, panelCenter);
        }

        void DrawMusicPanel(Graphics g, Rectangle box)
        {
            float s = Math.Min(box.Width / 350f, box.Height / 106f);
            float ox = box.X + (box.Width - 350 * s) / 2, oy = box.Y + (box.Height - 106 * s) / 2;
            if (musicTitle == null || musicFontScale != scale)
            {
                if (musicTitle != null) { musicTitle.Dispose(); musicArtist.Dispose(); speakerFont.Dispose(); }
                musicFontScale = scale;
                musicTitle = new Font(UiFont.Semi, 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
                musicArtist = new Font(UiFont.Reg, 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
                speakerFont = new Font("Segoe MDL2 Assets", 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            DrawCover(g, new RectangleF(ox + 17 * s, oy + 8 * s, 84 * s, 84 * s), 10 * s, false);
            PaintBars(g, ox + 306 * s, oy + 15 * s, s);
            DrawMusicLabel(g, latest.Title, musicTitle, art.Text,
                new RectangleF(ox + 114 * s, oy + 1 * s, 188 * s, 23 * s));
            if (latest.Artist != null)
                DrawMusicLabel(g, latest.Artist, musicArtist, art.Muted,
                    new RectangleF(ox + 114 * s, oy + 23 * s, 220 * s, 19 * s));
            previous = new RectangleF(ox + 114 * s, oy + 42 * s, 63 * s, 33 * s);
            play = new RectangleF(ox + 186 * s, oy + 42 * s, 76 * s, 33 * s);
            next = new RectangleF(ox + 270 * s, oy + 42 * s, 64 * s, 33 * s);
            DrawPanelFeedback(g, previous, 1);
            DrawPanelFeedback(g, play, 2);
            DrawPanelFeedback(g, next, 3);
            float cy = oy + 59 * s;
            DrawTriangle(g, ox + 142 * s, cy, -7 * s, 8 * s);
            DrawTriangle(g, ox + 153 * s, cy, -7 * s, 8 * s);
            DrawTriangle(g, ox + 298 * s, cy, 7 * s, 8 * s);
            DrawTriangle(g, ox + 309 * s, cy, 7 * s, 8 * s);
            float fade = changedPlayback ? MediaProgress : 1;
            if (fade < 1)
            {
                Color color = ((SolidBrush)art.Text).Color;
                playFade.Color = Color.FromArgb((int)(255 * (1 - fade)), color);
                DrawPlayGlyph(g, ox, cy, s, !latest.Playing, playFade);
                playFade.Color = Color.FromArgb((int)(255 * fade), color);
                DrawPlayGlyph(g, ox, cy, s, latest.Playing, playFade);
            }
            else DrawPlayGlyph(g, ox, cy, s, latest.Playing, art.Text);
            volumeBar = new RectangleF(ox + 135 * s, oy + 76 * s, 171 * s, 24 * s);
            g.DrawString("\uE992", speakerFont, art.Muted, ox + 113 * s, oy + 81 * s);
            g.DrawString("\uE767", speakerFont, art.Muted, ox + 316 * s, oy + 81 * s);
            float barY = oy + 86 * s;
            FillVolume(g, art.Track, volumeBar.X, barY, volumeBar.Width, 5 * s);
            if (volume > 0) FillVolume(g, art.Text, volumeBar.X, barY, volumeBar.Width * volume, 5 * s);
        }

        void DrawPlayGlyph(Graphics g, float x, float y, float s, bool playing, Brush brush)
        {
            if (!playing) { DrawTriangle(g, x + 224 * s, y, 10 * s, 11 * s, brush); return; }
            g.FillRectangle(brush, x + 216 * s, y - 10 * s, 5 * s, 20 * s);
            g.FillRectangle(brush, x + 227 * s, y - 10 * s, 5 * s, 20 * s);
        }

        void DrawMusicLabel(Graphics g, string text, Font font, Brush brush, RectangleF bounds)
        {
            float intro = mediaAt == 0 ? 0 : (1 - AnimationShape.EaseOut(MediaProgress)) * 5 * scale;
            if (panelDirection != 0 || intro == 0)
            {
                g.DrawString(text, font, brush, bounds, textFormat);
                return;
            }
            g.SetClip(bounds);
            bounds.Y += intro;
            g.DrawString(text, font, brush, bounds, textFormat);
            g.ResetClip();
        }

        static void FillVolume(Graphics g, Brush color, float x, float y, float w, float h)
        {
            float cap = Math.Min(w, h);
            g.FillEllipse(color, x, y, cap, h);
            if (w <= cap) return;
            g.FillRectangle(color, x + cap / 2, y, w - cap, h);
            g.FillEllipse(color, x + w - cap, y, cap, h);
        }

        void DrawTriangle(Graphics g, float x, float y, float halfWidth, float halfHeight, Brush brush = null)
        {
            if (triangle == null) triangle = new GraphicsPath();
            triangle.Reset();
            triangle.AddLine(x - halfWidth, y - halfHeight, x - halfWidth, y + halfHeight);
            triangle.AddLine(x - halfWidth, y + halfHeight, x + halfWidth, y);
            triangle.CloseFigure();
            g.FillPath(brush ?? art.Text, triangle);
        }

        void PresentMedia()
        {
            paintedLyric = null;
            if (mediaFrame == null) mediaFrame = new RenderSurface(true);
            var size = RestSize();
            var g = mediaFrame.Prepare(size.Width, size.Height);
            if (g == null) return;
            g.Clear(Color.Transparent);
            var box = new Rectangle(Point.Empty, size);
            art.DrawOutline(g, box, !style.NoShine);
            DrawCompactMusic(g, box);
            barFrame = mediaFrame;
            barOrigin = compactBounds.Location;
            PresentCompact(mediaFrame);
        }

        void DrawFrame(RenderSurface target, bool blinking)
        {
            var size = RestSize();
            var g = target.Prepare(size.Width, size.Height);
            if (g == null) return;
            g.Clear(Color.Transparent);
            var box = new Rectangle(0, 0, size.Width, size.Height);
            if (!style.Clock) art.Draw(g, box, style, blinking ? blink.Eyes : default(IslandEyes));
            else
            {
                art.DrawOutline(g, box, !style.NoShine);
                if (clock != null)
                    art.DrawClock(g, box, clock, percent, minimalRest ? -1 : charge, charging);
                if (weatherValid && !minimalRest)
                    art.DrawWeather(g, new Rectangle(box.X + 4, box.Y, (int)(38 * scale), box.Height), weatherTemp, weatherCode);
            }
        }

        Size RestSize()
        {
            var size = IslandArt.Dimensions(style, scale);
            if (style.Mode == 1 && minimalRest && battery == null && track == null)
            {
                size.Width = Math.Max(size.Height * 2, (int)Math.Round(size.Height * 2.4f));
            }
            else if (battery != null)
            {
                if (BatteryInFront) return new Size((int)Math.Round(228 * scale), (int)Math.Round(40 * scale));
            }
            if (track != null && (style.Media || style.Lyrics))
            {
                size.Width = (int)Math.Round((style.Width == 0 ? 212 : style.Width == 2 ? 246 : 228) * scale);
                size.Height = (int)Math.Round((38 + 2 * Math.Max(0, Math.Min(2, style.Size))) * scale);
            }
            return size;
        }

        void Place() { Place(false); }

        void Place(bool animate)
        {
            bool interruptedReset = resetting;
            var screen = Screen.PrimaryScreen;
            var work = screen.Bounds;
            var size = RestSize();
            int top;
            if (style.Position == 1)
                top = work.Top + (hiddenBar ? 0 : barHeightPx) + (int)Math.Round(Math.Max(4, Math.Min(16, style.Separation)) * scale);
            else
                top = work.Top + (int)Math.Round((style.Mode == 1 && minimalRest ? 1 : 4) * scale);
            compactBounds = new Rectangle(work.Left + (work.Width - size.Width) / 2,
                top, size.Width, size.Height);
            int width = Math.Min(work.Width, (int)Math.Round(350 * scale));
            int etop = compactBounds.Top + (int)Math.Round(4 * scale);
            expandedBounds = new Rectangle(work.Left + (work.Width - width) / 2, etop, width,
                Math.Max(2, Math.Min(work.Bottom - etop, (int)Math.Round(132 * scale))));
            motionBounds = Rectangle.Inflate(Rectangle.Union(compactBounds, expandedBounds),
                (int)Math.Ceiling(20 * scale), (int)Math.Ceiling(12 * scale));
            var desired = dragging ? offsetPx : style.Movable ?
                Point.Round(new PointF(style.Offset.X * style.DpiScale, style.Offset.Y * style.DpiScale)) : Point.Empty;
            offsetPx = Point.Empty;
            if (!desired.IsEmpty)
            {
                var offset = ClipOffset(desired, dragging ? dragArea : screen.WorkingArea);
                TranslateBounds(offset.X, offset.Y);
                offsetPx = offset;
            }
            paintedLyric = null;
            if (battery != null) BuildBatteryFrame();
            DrawFrame(openFrame, false);
            if (!style.Clock && Animate) DrawFrame(blinkFrame, true);
            else blinkFrame.Dispose();
            if (!Visible) { SnapShape(); Bounds = compactBounds; return; }
            if (interruptedReset || (!animate && fadeStart == 0) || !Animate) { SnapShape(); ShowFrame(); return; }
            StartGel(expanded ? expandedBounds.Width : compactBounds.Width);
            if (!expanded) compactMotion = true;
            StartMotion();
        }

        Point ClipOffset(Point desired, Rectangle area)
        {
            return new Point(ClipAxis(desired.X, offsetPx.X, area.Left, area.Right,
                    compactBounds.Left, compactBounds.Width, expandedBounds.Left, expandedBounds.Width),
                ClipAxis(desired.Y, offsetPx.Y, area.Top, area.Bottom,
                    compactBounds.Top, compactBounds.Height, expandedBounds.Top, expandedBounds.Height));
        }

        static int ClipAxis(int desired, int applied, int low, int high, int a, int sizeA, int b, int sizeB)
        {
            int min = Math.Max(low - a - 2 * sizeA / 3, low - b - 2 * sizeB / 3) + applied;
            int max = Math.Min(high - a - (sizeA + 2) / 3, high - b - (sizeB + 2) / 3) + applied;
            if (min > max) return min + (max - min) / 2;
            return Math.Max(min, Math.Min(max, desired));
        }

        void TranslateBounds(int dx, int dy)
        {
            compactBounds.Offset(dx, dy);
            expandedBounds.Offset(dx, dy);
            motionBounds.Offset(dx, dy);
        }

        void MoveOffset(Point target)
        {
            int dx = target.X - offsetPx.X, dy = target.Y - offsetPx.Y;
            TranslateBounds(dx, dy);
            x += dx; y += dy;
            barOrigin.Offset(dx, dy);
            offsetPx = target;
        }

        bool BatteryInFront
        {
            get { return battery != null && (batteryPreview || !style.MediaFirst || track == null ||
                (!style.Media && (lyrics == null || lyrics.Length == 0))); }
        }

        void ShowEyeFrame()
        {
            if (battery != null && Visible && !expanded) BuildBatteryFrame();
            ShowFrame();
        }

        void ShowFrame()
        {
            if (!Visible || IsDisposed) return;
            bool eyeMotion = EyeMotion;
            blink.Enable(eyeMotion, eyeMotion && EyesAtRest, style.Blink);
            barFrame = null;
            barCanvas = null;
            if (expanded || motion != null && !compactMotion)
            {
                compactTarget = null;
                paintedLyric = null;
                PresentExpanded(); return;
            }
            if (batteryFrame != null && BatteryInFront) { paintedLyric = null; PresentCompact(batteryFrame); return; }
            if (lyricsTimer != null && PresentLyrics()) return;
            if (HasMusic && track != null) { PresentMedia(); return; }
            if (batteryFrame != null) { paintedLyric = null; PresentCompact(batteryFrame); return; }
            var frame = blink.Active ? blinkFrame : openFrame;
            if (blink.Active) DrawFrame(blinkFrame, true);
            PresentCompact(frame);
        }

        bool PresentCompact(RenderSurface frame)
        {
            compactTarget = frame;
            if (compactMotion) return true;
            leftPanel = RectangleF.Empty;
            rightPanel = RectangleF.Empty;
            return frame.Present(this, compactBounds.X, compactBounds.Y, 255);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                dragPending = dragging = false;
                CancelAutoTimers();
                if (IsHandleCreated && Capture) Capture = false;
                if (mediaAttached) { mediaAttached = false; MediaMonitor.Detach(ApplyMedia, true); }
                lyricsVersion++;
                if (lyricsTimer != null) { lyricsTimer.Dispose(); lyricsTimer = null; }
                StopPlayback();
                StopPulse();
                panelArrow.Dispose();
                StopCompactMotion();
                StopPanelFade();
                panelFeedback.Dispose();
                if (triangle != null) triangle.Dispose();
                if (pulseBrush != null) { pulseBrush.Dispose(); pulseBrush = null; }
                if (motion != null) { motion.Dispose(); motion = null; }
                if (expandedFrame != null) { expandedFrame.Dispose(); expandedFrame = null; }
                if (mediaFrame != null) { mediaFrame.Dispose(); mediaFrame = null; }
                if (batteryFrame != null) { batteryFrame.Dispose(); batteryFrame = null; }
                blink.Dispose();
                openFrame.Dispose();
                blinkFrame.Dispose();
                art.Dispose(); textFormat.Dispose(); panelCenter.Dispose(); panelRight.Dispose();
                if (accent != null) { accent.Dispose(); accent = null; }
                if (playFade != null) { playFade.Dispose(); playFade = null; }
                if (captionFont != null) { captionFont.Dispose(); captionFont = null; }
                if (panelValueFont != null) { panelValueFont.Dispose(); panelValueFont = null; }
                if (coverClip != null) { coverClip.Dispose(); coverClip = null; }
                if (coverGlow != null) { coverGlow.Dispose(); coverGlow = null; }
                if (musicTitle != null)
                {
                    musicTitle.Dispose(); musicArtist.Dispose(); speakerFont.Dispose();
                    musicTitle = musicArtist = speakerFont = null;
                }
            }
            base.Dispose(disposing);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible)
            {
                if (blink != null) blink.Dispose();
                StopPulse();
                StopPanelFade();
                CancelAutoTimers();
                hovering = eventContract = false;
                EndDrag(true);
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            CancelAutoTimers();
            dragPending = dragging = false;
            lastClick = 0;
            if (Capture) Capture = false;
            base.OnHandleDestroyed(e);
        }
    }

    // Muestra de Ajustes: misma geometría y mismo parpadeo, sin crear la ventana real.
    sealed class IslandPreview : Control
    {
        readonly IslandArt art = new IslandArt();
        readonly Func<IslandStyle> read;
        readonly IslandBlink blink;
        IslandStyle style;

        internal IslandPreview(Func<IslandStyle> read)
        {
            this.read = read;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            AccessibleName = "Vista previa de la isla";
            blink = new IslandBlink(Invalidate);
            IslandOptions.Changed += RefreshStyle;
            RefreshStyle();
        }

        void RefreshStyle()
        {
            style = read();
            art.SetLook(style);
            bool animatedEyes = Visible && !style.Clock && style.Animations != 0 && Ui.ClientAreaAnimation;
            blink.Enable(animatedEyes, animatedEyes, style.Blink);
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (blink != null) RefreshStyle();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var size = IslandArt.Dimensions(style, 1.5f);
            if (size.Width > Width || size.Height > Height)
                size = IslandArt.Dimensions(style, Math.Min(Width / (float)size.Width, Height / (float)size.Height) * 1.5f);
            int x = (Width - size.Width) / 2, y = (Height - size.Height) / 2;
            e.Graphics.Clear(BackColor);
            var box = new Rectangle(x, y, size.Width, size.Height);
            if (!style.Clock) art.Draw(e.Graphics, box, style, blink.Eyes);
            else
            {
                art.DrawOutline(e.Graphics, box, !style.NoShine);
                art.DrawClock(e.Graphics, box, Program.TimeText(DateTime.Now, true), null, -1, false);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                IslandOptions.Changed -= RefreshStyle;
                blink.Dispose();
                art.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
