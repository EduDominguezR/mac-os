using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    partial class ControlCenter
    {
        internal static Func<bool> UseCapsules;
        internal static Func<bool> ReadGlass;
        internal static Func<int> ReadGlassIntensity;
        internal static Func<int> ReadGlassBlur;
        internal static Func<int> ReadPieces;
        internal static Func<string> ReadPieceOrder, ReadPieceSizes;
        internal static Action<int, string, string> SavePieces;
        internal const string DefaultPieceOrder = "0213456789", DefaultPieceSizes = "0000000011";

        const int WifiPiece = 0, BluetoothPiece = 1, MusicPiece = 2, DevicesPiece = 3,
            ProjectPiece = 4, ThemePiece = 5, SnipPiece = 6, FocusPiece = 7, ScreenPiece = 8, SoundPiece = 9;
        static readonly string[] PieceNames = { "Wi-Fi", "Bluetooth", "Música", "Dispositivos", "Proyectar",
            "Tema", "Captura", "Concentración", "Pantalla", "Sonido" };
        RectangleF[] capsules;
        GraphicsPath[] capsulePaths;
        GraphicsPath editPath;
        RectangleF editPieces;
        int pieces, pressedPiece = -1, capsuleHover = -1, pressedTransport;
        bool editingPieces, capsuleBrightness;
        ContextMenuStrip pieceMenu;
        System.Windows.Forms.Timer capsuleMotion;
        long capsuleStarted, levelsStarted;
        float shownBrightness, shownVolume, startBrightness, startVolume;
        bool glassEnabled;
        const int DefaultGlassBlur = 35;
        int glassIntensity, glassBlurAmount, capsuleInput;
        Bitmap glassSharp, glassBlur;
        Point glassOrigin;
        const int NormalGlass = 0, ActiveGlass = 1, DisabledGlass = 2, SliderGlass = 3;
        LinearGradientBrush[,] glassTints;
        LinearGradientBrush glassReflection, glassHover;
        Dictionary<GraphicsPath, Pen> glassRims;
        RectangleF[] sampledGlassAreas;
        int footerTone = 1;
        int[] glassTones;
        GraphicsPath sliderThumb;
        Point capsuleAnchor;
        string pieceOrder, pieceSizes;
        RectangleF addPieces;
        GraphicsPath addPath;
        int movingPiece = -1;
        bool resizingPiece, draggedPiece;
        Point dragOrigin, dragPoint;
        RectangleF[] slideFrom;
        System.Windows.Forms.Timer slide;
        long slideStarted;
        float slideAmount;

        internal static int ClampGlassIntensity(int value) { return Math.Max(0, Math.Min(100, value)); }

        internal static string ValidatePieceOrder(string value)
        {
            if (value == null || value.Length != 10) return DefaultPieceOrder;
            int seen = 0;
            foreach (char c in value)
            {
                int id = c - '0';
                if (id < 0 || id > 9 || (seen & (1 << id)) != 0) return DefaultPieceOrder;
                seen |= 1 << id;
            }
            return value;
        }

        internal static string ValidatePieceSizes(string value)
        {
            if (value == null || value.Length != 10) return DefaultPieceSizes;
            for (int i = 0; i < value.Length; i++)
                if (i >= ScreenPiece ? value[i] != '1' : value[i] != '0' && value[i] != '1')
                    return DefaultPieceSizes;
            return value;
        }

        void EnableCapsules(Point anchor, bool glass, int intensity, int blur)
        {
            capsules = new RectangleF[PieceNames.Length];
            capsulePaths = new GraphicsPath[capsules.Length];
            glassRims = new Dictionary<GraphicsPath, Pen>(capsules.Length + 2);
            capsuleAnchor = anchor;
            pieces = ReadPieces == null ? 1023 : ReadPieces();
            pieceOrder = ValidatePieceOrder(ReadPieceOrder == null ? null : ReadPieceOrder());
            pieceSizes = ValidatePieceSizes(ReadPieceSizes == null ? null : ReadPieceSizes());
            glassEnabled = glass;
            glassIntensity = ClampGlassIntensity(intensity);
            glassBlurAmount = ClampGlassIntensity(blur);
            shownBrightness = brightness;
            shownVolume = muted ? 0 : volume;
            sliderThumb = Ui.RoundPath(new RectangleF(-5 * s, -7 * s, 10 * s, 14 * s), 5 * s);
            PrepareGlassMaterial();
            LayoutCapsules();
        }

        Rectangle CapsuleCaptureBounds()
        {
            int height = baseBounds.Height;
            if (DrawerRoom >= (int)(66 * s))
                height += DrawerRoom + DrawerOrigin.X;
            return Rectangle.Intersect(DrawerWindowBounds(height), monitorBounds);
        }

        void CaptureCapsuleBackdrop()
        {
            if (!glassEnabled || Visible || Width <= 0 || Height <= 0) return;
            var bounds = CapsuleCaptureBounds();
            if (bounds.IsEmpty) return;
            try
            {
                glassOrigin = bounds.Location;
                glassSharp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(glassSharp))
                    g.CopyFromScreen(glassOrigin, Point.Empty, glassSharp.Size);
                BlurCapsuleBackdrop();
            }
            catch (ExternalException) { ReleaseCapsuleBackdrop(); }
            catch (ArgumentException) { ReleaseCapsuleBackdrop(); }
            catch (OutOfMemoryException) { ReleaseCapsuleBackdrop(); }
        }

        void SampleCapsuleBackdrop()
        {
            if (!glassEnabled) return;
            glassOrigin = Location;
            glassSharp = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(glassSharp))
            using (var sky = new LinearGradientBrush(ClientRectangle, Color.FromArgb(16, 46, 80),
                Color.FromArgb(128, 230, 211), 35f))
            {
                g.FillRectangle(sky, ClientRectangle);
                g.FillEllipse(B(Color.FromArgb(106, 251, 222, 168)), -Width / 2, Height / 4, Width * 3 / 2, Height);
                for (int y = 12; y < Height; y += 11)
                    g.FillRectangle(B(Color.FromArgb(70, Color.White)), y % 5 * 9, y, Width * (8 + y % 7) / 16, 2);
            }
            BlurCapsuleBackdrop();
        }

        void BlurCapsuleBackdrop()
        {
            int w = glassSharp.Width, h = glassSharp.Height;
            if (glassBlur != null) glassBlur.Dispose();
            glassBlur = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            BlurGlassInto(glassSharp, glassBlur, glassBlurAmount);
            sampledGlassAreas = null;
            glassTones = null;
            UpdateGlassTones();
            PrepareGlassMaterial();
        }

        static readonly ColorMatrix GlassVibrance = new ColorMatrix(new[] {
            new[] { 1.067f, -.013f, -.013f, 0, 0 }, new[] { -.043f, 1.037f, -.043f, 0, 0 },
            new[] { -.004f, -.004f, 1.076f, 0, 0 }, new[] { 0f, 0, 0, 1, 0 },
            new[] { .008f, .008f, .008f, 0, 1 } });

        internal static void BlurGlassInto(Bitmap sharp, Bitmap result, int blur)
        {
            int w = sharp.Width, h = sharp.Height;
            double amount = ClampGlassIntensity(blur) / 100.0;
            double factor = 1 + 7 * amount * amount;
            using (var small = new Bitmap(Math.Max(1, (int)(w / factor)), Math.Max(1, (int)(h / factor)), PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(small))
                using (var edge = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    edge.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(sharp, new Rectangle(0, 0, small.Width, small.Height), 0, 0, w, h, GraphicsUnit.Pixel, edge);
                }
                using (var g = Graphics.FromImage(result))
                using (var edge = new ImageAttributes())
                {
                    edge.SetWrapMode(WrapMode.TileFlipXY);
                    edge.SetColorMatrix(GlassVibrance);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(small, new Rectangle(0, 0, w, h), 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, edge);
                }
            }
        }

        void SetGlassMaterial(int intensity, int blur)
        {
            if (capsules == null) return;
            intensity = ClampGlassIntensity(intensity);
            blur = ClampGlassIntensity(blur);
            bool reblur = glassBlurAmount != blur && glassSharp != null;
            bool retint = glassIntensity != intensity;
            glassIntensity = intensity;
            glassBlurAmount = blur;
            if (reblur) BlurCapsuleBackdrop();
            else if (retint) PrepareGlassMaterial();
            if (reblur || retint) Invalidate();
        }

        void ReleaseCapsuleBackdrop()
        {
            if (glassSharp != null) { glassSharp.Dispose(); glassSharp = null; }
            if (glassBlur != null) { glassBlur.Dispose(); glassBlur = null; }
            sampledGlassAreas = null;
            glassTones = null;
            footerTone = 1;
        }

        Rectangle BackdropBounds
        {
            get { return new Rectangle(glassOrigin.X - Left, glassOrigin.Y - Top, glassSharp.Width, glassSharp.Height); }
        }

        void UpdateGlassTones()
        {
            if (glassBlur == null) return;
            if (glassTones == null)
            {
                glassTones = new int[capsules.Length];
                sampledGlassAreas = new RectangleF[capsules.Length];
            }
            Rectangle bounds = BackdropBounds;
            for (int i = 0; i < capsules.Length; i++)
            {
                var area = RectangleF.Intersect(capsules[i], bounds);
                area.Offset(-bounds.X, -bounds.Y);
                if (area == sampledGlassAreas[i]) continue;
                sampledGlassAreas[i] = area;
                glassTones[i] = GlassTone(glassBlur, area);
            }
            var foot = RectangleF.Intersect(editPieces, bounds);
            foot.Offset(-bounds.X, -bounds.Y);
            footerTone = GlassTone(glassBlur, foot);
        }

        internal static int GlassTone(Bitmap image, RectangleF area)
        {
            if (area.Width <= 0 || area.Height <= 0) return 1;
            double luminance = 0;
            for (int y = 1; y <= 3; y++)
                for (int x = 1; x <= 3; x++)
                {
                    var color = image.GetPixel((int)(area.X + area.Width * x / 4), (int)(area.Y + area.Height * y / 4));
                    luminance += .2126 * LinearChannel(color.R) + .7152 * LinearChannel(color.G) + .0722 * LinearChannel(color.B);
                }
            return luminance < 9 * .16 ? 0 : luminance > 9 * .42 ? 2 : 1;
        }

        static double LinearChannel(byte value)
        {
            double n = value / 255.0;
            return n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4);
        }

        static LinearGradientBrush GlassGradient(Color top, Color bottom)
        {
            return new LinearGradientBrush(new RectangleF(0, 0, 1, 1), top, bottom, LinearGradientMode.Vertical);
        }

        void PrepareGlassMaterial()
        {
            DisposeGlassMaterial();
            glassTints = new LinearGradientBrush[4, 3];
            for (int tone = 0; tone < 3; tone++)
            {
                if (glassBlur != null)
                {
                    for (int material = 0; material < 4; material++)
                    {
                        int veil = GlassVeil(tone, glassIntensity);
                        glassTints[material, tone] = GlassGradient(Color.FromArgb(veil + 4, Color.White),
                            Color.FromArgb(veil - 4, Color.White));
                    }
                    continue;
                }
                // Neutro: el estilo sigue el tema claro/oscuro, no el acento del sistema.
                int a = light ? 174 + glassIntensity * 40 / 100 + (2 - tone) * 8 :
                    199 + glassIntensity * 32 / 100 + tone * 8;
                glassTints[NormalGlass, tone] = GlassGradient(
                    Color.FromArgb(a, light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(26, 26, 28)),
                    Color.FromArgb(a, light ? Color.FromArgb(241, 241, 244) : Color.FromArgb(14, 14, 16)));
                glassTints[ActiveGlass, tone] = GlassGradient(
                    Color.FromArgb(a, light ? Color.FromArgb(252, 252, 253) : Color.FromArgb(36, 36, 39)),
                    Color.FromArgb(a, light ? Color.FromArgb(236, 236, 239) : Color.FromArgb(24, 24, 27)));
                glassTints[DisabledGlass, tone] = GlassGradient(
                    Color.FromArgb(a, light ? Color.FromArgb(248, 248, 250) : Color.FromArgb(34, 34, 37)),
                    Color.FromArgb(a, light ? Color.FromArgb(238, 238, 241) : Color.FromArgb(28, 28, 31)));
                glassTints[SliderGlass, tone] = GlassGradient(
                    Color.FromArgb(a, light ? Color.FromArgb(247, 247, 249) : Color.FromArgb(32, 32, 35)),
                    Color.FromArgb(a, light ? Color.FromArgb(234, 234, 237) : Color.FromArgb(21, 21, 24)));
            }
            Color shine = Color.FromArgb(255, 255, 255);
            glassReflection = GlassGradient(Color.FromArgb(7 + glassIntensity * 17 / 100, shine), Color.FromArgb(0, shine));
            glassHover = GlassGradient(Color.FromArgb(glassBlur == null ? (light ? 26 : 25) : 14 + glassIntensity * 17 / 100, shine),
                Color.FromArgb(0, shine));
            var fade = new Blend { Positions = new[] { 0f, .29f, 1f }, Factors = new[] { 0f, 1f, 1f } };
            glassReflection.Blend = fade;
            glassHover.Blend = fade;
            if (editPath != null) PrepareGlassRims();
        }

        internal static int GlassVeil(int tone, int intensity)
        {
            return tone == 0 ? 7 + intensity * 31 / 100 : 17 + intensity * 56 / 100;
        }

        void DisposeGlassMaterial()
        {
            if (glassTints == null) return;
            foreach (var tint in glassTints) tint.Dispose();
            glassTints = null;
            glassReflection.Dispose();
            glassHover.Dispose();
            ClearGlassRims();
        }

        void ClearGlassRims()
        {
            foreach (var rim in glassRims.Values) rim.Dispose();
            glassRims.Clear();
        }

        void PrepareGlassRims()
        {
            ClearGlassRims();
            for (int i = 0; i < capsules.Length; i++)
                if (capsulePaths[i] != null) CacheGlassRim(capsulePaths[i], capsules[i]);
            CacheGlassRim(editPath, editPieces);
            if (addPath != null) CacheGlassRim(addPath, addPieces);
        }

        void CacheGlassRim(GraphicsPath path, RectangleF area)
        {
            glassRims.Add(path, MakeGlassRim(area));
        }

        Pen MakeGlassRim(RectangleF area)
        {
            area.Inflate(1, 1);
            using (var edge = new LinearGradientBrush(area,
                glassBlur != null ? Color.FromArgb(66 + glassIntensity * 55 / 100, Color.White) :
                    Color.FromArgb((light ? 112 : 92) + glassIntensity * 45 / 100,
                        light ? Color.FromArgb(118, 118, 126) : Color.FromArgb(255, 255, 255)),
                glassBlur != null ? Color.FromArgb(22 + glassIntensity / 5, Color.White) :
                    Color.FromArgb((light ? 36 : 28) + glassIntensity / 5,
                        light ? Color.FromArgb(154, 154, 162) : Color.FromArgb(255, 255, 255)), LinearGradientMode.Vertical))
            {
                return new Pen(edge, Math.Max(1, .85f * s));
            }
        }

        void LayoutCapsules()
        {
            DisposePaths();
            for (int i = 0; i < capsulePaths.Length; i++)
            {
                if (capsulePaths[i] != null) capsulePaths[i].Dispose();
                capsulePaths[i] = null;
                capsules[i] = RectangleF.Empty;
            }
            if (editPath != null) editPath.Dispose();
            float pad = 10 * s, gap = 8 * s, row = 57 * s;
            int width = Math.Min(monitorBounds.Width, (int)Math.Round(290 * s));
            float col = (width - 2 * pad - gap) / 2;
            int[] occupied = new int[12];
            int rows = 0;
            int slot = 0;
            foreach (char digit in pieceOrder)
            {
                int i = digit - '0';
                if ((pieces & (1 << i)) == 0) continue;
                bool wide = pieceSizes[i] == '1';
                int depth = i == MusicPiece ? 2 : 1;
                for (int cell = slot; cell < (occupied.Length - 1) * 2; cell++)
                {
                    int r = cell / 2, c = cell % 2, mask = wide ? 3 : 1 << c;
                    if ((wide && c != 0) || (occupied[r] & mask) != 0 || depth == 2 && (occupied[r+1] & mask) != 0) continue;
                    occupied[r] |= mask;
                    if (depth == 2) occupied[r + 1] |= mask;
                    capsules[i] = new RectangleF(pad + c * (col + gap), pad + r * (row + gap),
                        wide ? 2 * col + gap : col, depth == 2 ? 2 * row + gap : row);
                    slot = cell + (wide ? 2 : 1);
                    rows = Math.Max(rows, r + depth);
                    break;
                }
            }
            for (int i = 0; i < capsules.Length; i++)
                if (!capsules[i].IsEmpty)
                {
                    int r = (int)Math.Round((capsules[i].Y - pad) / (row + gap));
                    if (i != MusicPiece && occupied[r] != 3)
                        capsules[i] = new RectangleF(pad, capsules[i].Y, width - 2 * pad, row);
                    capsulePaths[i] = Ui.RoundPath(capsules[i], 16 * s);
                }
            float foot = pad + rows * (row + gap);
            if (addPath != null) { addPath.Dispose(); addPath = null; }
            float footWidth = editingPieces ? 90 * s : 143 * s;
            editPieces = new RectangleF(editingPieces ? pad : (width - footWidth) / 2, foot, footWidth, 25 * s);
            if (editingPieces)
            {
                addPieces = new RectangleF(editPieces.Right + gap, foot, width - pad - editPieces.Right - gap, editPieces.Height);
                addPath = Ui.RoundPath(addPieces, 13 * s);
            }
            editPath = Ui.RoundPath(editPieces, 13 * s);
            int height = (int)Math.Ceiling(editPieces.Bottom + pad);
            int left = fromMenuBar ? capsuleAnchor.X - width : capsuleAnchor.X - width / 2;
            int top = fromMenuBar ? capsuleAnchor.Y : capsuleAnchor.Y - height - (int)gap;
            baseBounds = originalBounds = new Rectangle(
                Math.Max(monitorBounds.Left, Math.Min(monitorBounds.Right - width, left)),
                Math.Max(monitorBounds.Top, Math.Min(monitorBounds.Bottom - height, top)), width, height);
            if (expandedDrawer != null) ResizeDrawer(expandedDrawer, false);
            else ApplyDrawerHeight(height);

            wifiChevron = capsules[WifiPiece]; btChevron = capsules[BluetoothPiece];
            rWifiRow = rBtRow = rShareRow = rDarkCard = rDispCard = rDndCard = rFootPower = rFootSnip = RectangleF.Empty;
            rBrightCard = capsuleBrightness ? capsules[ScreenPiece] : RectangleF.Empty;
            rSoundCard = capsules[SoundPiece];
            rBrightTrack = CapsuleTrack(rBrightCard, 0);
            rSoundTrack = CapsuleTrack(rSoundCard, 34 * s);
            if (!rBrightTrack.IsEmpty) pBrightTrack = CapsuleSliderPath(rBrightTrack);
            if (!rSoundTrack.IsEmpty) pSoundTrack = CapsuleSliderPath(rSoundTrack);
            rMuteBtn = rSoundTrack.IsEmpty ? RectangleF.Empty : new RectangleF(rSoundTrack.X, rSoundTrack.Y, 26 * s, rSoundTrack.Height);
            rAudioOutBtn = rSoundCard.IsEmpty ? RectangleF.Empty : new RectangleF(rSoundCard.Right - 34 * s, rSoundTrack.Y, 24 * s, 24 * s);
            var music = capsules[MusicPiece];
            rMediaCard = music;
            float d = Math.Min(43 * s, music.Width - 16 * s);
            rMediaIcon = music.IsEmpty ? RectangleF.Empty : new RectangleF(music.X + 8 * s, music.Top + 8 * s, d, d);
            if (!rMediaIcon.IsEmpty) pMediaIcon = Ui.RoundPath(rMediaIcon, 8 * s);
            float mid = music.X + music.Width / 2, y = music.Bottom - 31 * s;
            rPrevBtn = music.IsEmpty ? RectangleF.Empty : new RectangleF(mid - 43 * s, y, 27 * s, 27 * s);
            rPlayBtn = music.IsEmpty ? RectangleF.Empty : new RectangleF(mid - 13 * s, y, 27 * s, 27 * s);
            rNextBtn = music.IsEmpty ? RectangleF.Empty : new RectangleF(mid + 17 * s, y, 27 * s, 27 * s);
            PrepareGlassRims();
            UpdateGlassTones();
            Invalidate();
        }

        RectangleF CapsuleTrack(RectangleF card, float extra)
        {
            return card.IsEmpty ? RectangleF.Empty : new RectangleF(card.X + 10 * s, card.Y + 26 * s, card.Width - 20 * s - extra, 24 * s);
        }

        void PaintCapsules(Graphics g, Rectangle clip)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            for (int i = 0; i < capsules.Length; i++)
            {
                if (capsulePaths[i] == null) continue;
                var r = capsules[i];
                float tx = slideFrom == null || slideFrom[i].IsEmpty ? 0 : (slideFrom[i].X - r.X) * slideAmount;
                float ty = slideFrom == null || slideFrom[i].IsEmpty ? 0 : (slideFrom[i].Y - r.Y) * slideAmount;
                if (draggedPiece && movingPiece == i && !resizingPiece) { tx += dragPoint.X - dragOrigin.X; ty += dragPoint.Y - dragOrigin.Y; }
                var dirty = r;
                dirty.Offset(tx, ty);
                dirty.Inflate(3 * s, 3 * s);
                if (!dirty.IntersectsWith(clip)) continue;
                bool pressed = pressedPiece == i || dragSlider == 1 && i == ScreenPiece || dragSlider == 2 && i == SoundPiece;
                float zoom = pressedPiece == i && Ui.ClientAreaAnimation ? .97f : 1f;
                tx += (r.Left + r.Width / 2) * (1 - zoom);
                ty += (r.Top + r.Height / 2) * (1 - zoom);
                g.TranslateTransform(tx, ty);
                g.ScaleTransform(zoom, zoom);
                bool disabled = i == ScreenPiece && !capsuleBrightness || i == WifiPiece && wifiState == -1 ||
                    i == BluetoothPiece && btState == -1;
                int material = disabled ? DisabledGlass : i >= ScreenPiece ? SliderGlass :
                    CapsuleActive(i) ? ActiveGlass : NormalGlass;
                var tint = glassTints[material, glassTones == null ? 1 : glassTones[i]];
                DrawGlass(g, capsulePaths[i], r, tint, i == capsuleHover && !editingPieces && !disabled, pressed, tx, ty, zoom);
                PaintPiece(g, i, r);
                if (editingPieces) PaintEditorHandles(g, i, r);
                g.ScaleTransform(1 / zoom, 1 / zoom);
                g.TranslateTransform(-tx, -ty);
            }
            DrawGlassPill(g, clip, editPath, editPieces, editingPieces ? "Listo" : "Editar controles");
            if (addPath != null) DrawGlassPill(g, clip, addPath, addPieces, "Añadir un control");
        }

        void DrawGlassPill(Graphics g, Rectangle clip, GraphicsPath path, RectangleF r, string label)
        {
            var dirty = r;
            dirty.Inflate(3 * s, 3 * s);
            if (!dirty.IntersectsWith(clip)) return;
            DrawGlass(g, path, r, glassTints[glassBlur == null ? ActiveGlass : NormalGlass, footerTone], false, false, 0, 0, 1);
            GlassLabel(g, label, fSub, GlassInk, r, sfCenter, footerTone);
        }

        void DrawGlass(Graphics g, GraphicsPath path, RectangleF r, LinearGradientBrush tint, bool hover,
            bool pressed, float tx, float ty, float zoom, Pen rim = null, Brush scrim = null)
        {
            g.TranslateTransform(0, 2 * s);
            g.FillPath(B(Color.FromArgb(light ? 20 : 38, Color.Black)), path);
            g.TranslateTransform(0, -2 * s);
            if (glassBlur != null)
            {
                var b = BackdropBounds;
                var dest = new RectangleF((b.X - tx) / zoom, (b.Y - ty) / zoom, b.Width / zoom, b.Height / zoom);
                var patch = RectangleF.Intersect(dest, r);
                if (patch.Width > 0 && patch.Height > 0)
                {
                    var state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImage(glassBlur, patch, new RectangleF((patch.X - dest.X) * zoom, (patch.Y - dest.Y) * zoom,
                        patch.Width * zoom, patch.Height * zoom), GraphicsUnit.Pixel);
                    g.Restore(state);
                }
            }
            FillGlassGradient(g, path, r, tint);
            if (scrim != null) g.FillPath(scrim, path);
            FillGlassGradient(g, path, r, hover ? glassHover : glassReflection);
            if (pressed) g.FillPath(B(Color.FromArgb(light ? 14 : 30, Color.Black)), path);
            g.DrawPath(rim ?? glassRims[path], path);
        }

        internal void DrawDeviceGlass(Graphics g, DeviceDrawer drawer, GraphicsPath path, Rectangle clip)
        {
            g.FillRectangle(B(BackColor), clip);
            var area = new RectangleF(0, 0, drawer.Width - 1, drawer.Height - 1);
            int tone = 1;
            if (glassSharp != null)
            {
                var bounds = BackdropBounds;
                int x = bounds.X - drawer.Left, y = bounds.Y - drawer.Top;
                g.DrawImageUnscaled(glassSharp, x, y);
                tone = GlassTone(glassBlur, RectangleF.Intersect(new RectangleF(-x, -y, area.Width, area.Height),
                    new RectangleF(0, 0, bounds.Width, bounds.Height)));
            }
            using (var rim = MakeGlassRim(area))
                DrawGlass(g, path, area, glassTints[NormalGlass, tone], false, false,
                    drawer.Left, drawer.Top, 1, rim, B(Color.FromArgb(light ? 218 : 226, light ?
                        Color.FromArgb(250, 250, 252) : Color.FromArgb(24, 24, 27))));
        }

        internal void DrawDeviceChip(Graphics g, GraphicsPath path, RectangleF r, bool active, bool hover)
        {
            g.FillPath(B(active ? Color.FromArgb(light ? 32 : 51,
                light ? Color.FromArgb(24, 24, 27) : Color.FromArgb(244, 244, 247)) :
                light ? Color.FromArgb(13, 20, 20, 23) : Color.FromArgb(17, Color.White)), path);
            FillGlassGradient(g, path, r, hover ? glassHover : glassReflection);
            g.DrawPath(P(light ? Color.FromArgb(40, 44, 44, 48) : Color.FromArgb(53, 255, 255, 255)), path);
        }

        static void FillGlassGradient(Graphics g, GraphicsPath path, RectangleF r, LinearGradientBrush brush)
        {
            brush.ResetTransform();
            brush.TranslateTransform(r.X, r.Y);
            brush.ScaleTransform(r.Width, r.Height);
            g.FillPath(brush, path);
        }

        bool CapsuleActive(int i) { return i == WifiPiece && wifiState == 1 || i == BluetoothPiece && btState == 1; }
        Color GlassInk { get { return light ? Color.FromArgb(24, 24, 28) : Color.FromArgb(242, 242, 246); } }
        Color GlassSub { get { return light ? Color.FromArgb(92, 92, 100) : Color.FromArgb(178, 178, 186); } }
        // Estado activo sin color: relleno invertido respecto al tema.
        Color InvertedFill { get { return light ? Color.FromArgb(30, 30, 34) : Color.FromArgb(238, 238, 242); } }
        Color InvertedInk { get { return light ? Color.White : Color.FromArgb(20, 20, 22); } }
        // Glyphs sit on a faint disc, so they follow the backdrop tone, not the theme.
        Color GlassGlyph(int tone)
        {
            return glassBlur == null ? GlassInk : tone == 2 ? Color.FromArgb(16, 17, 19) : Color.White;
        }

        void GlassLabel(Graphics g, string text, Font font, Color fallback, RectangleF bounds, StringFormat format, int tone)
        {
            if (glassBlur == null)
            {
                if (format == null) g.DrawString(text, font, B(fallback), bounds.Location);
                else g.DrawString(text, font, B(fallback), bounds, format);
                return;
            }
            Color ink = tone == 0 ? Color.White : Color.FromArgb(16, 17, 19);
            Brush halo = tone == 0 ? B(Color.FromArgb(214, 0, 0, 0)) : B(Color.FromArgb(224, 255, 255, 255));
            // Keep contrast local to the letters with a single subtle shadow pass.
            var at = bounds;
            at.Offset(0, .7f * s);
            if (format == null) g.DrawString(text, font, halo, at);
            else g.DrawString(text, font, halo, at, format);
            if (format == null) g.DrawString(text, font, B(ink), bounds);
            else g.DrawString(text, font, B(ink), bounds, format);
        }

        void PaintPiece(Graphics g, int i, RectangleF r)
        {
            int tone = glassTones == null ? 1 : glassTones[i];
            switch (i)
            {
                case MusicPiece:
                    if (art != null)
                    {
                        var state = g.Save();
                        g.SetClip(pMediaIcon, CombineMode.Intersect);
                        g.DrawImage(art, rMediaIcon);
                        g.Restore(state);
                    }
                    else
                    {
                        g.FillPath(B(OffCol), pMediaIcon);
                        g.DrawString("\uEC4F", fIcon, B(GlassInk), rMediaIcon, sfCenter);
                    }
                    g.DrawPath(P(Color.FromArgb(70, light ? Color.FromArgb(0, 0, 0) : Color.FromArgb(255, 255, 255))), pMediaIcon);
                    GlassLabel(g, string.IsNullOrWhiteSpace(mediaTitle) ? "No se reproduce" : mediaTitle, fTitle, GlassInk,
                        new RectangleF(r.X + 8 * s, rMediaIcon.Bottom + 4 * s, r.Width - 16 * s, 17 * s), sfEllipsis, tone);
                    if (!string.IsNullOrWhiteSpace(mediaApp) && (art != null || mediaPlaying || mediaApp != "Ahora suena"))
                        GlassLabel(g, mediaApp, fSub, GlassSub,
                            new RectangleF(r.X + 8 * s, rMediaIcon.Bottom + 21 * s, r.Width - 16 * s, 15 * s), sfEllipsis, tone);
                    DrawGlassIcon(g, rPrevBtn, "\uE892", 4, false, tone);
                    DrawGlassIcon(g, rPlayBtn, mediaPlaying ? "\uE769" : "\uE768", 5, mediaPlaying, tone);
                    DrawGlassIcon(g, rNextBtn, "\uE893", 6, false, tone);
                    return;
                case ScreenPiece:
                case SoundPiece:
                    bool available = i == SoundPiece || capsuleBrightness;
                    GlassLabel(g, PieceNames[i], fTitle, GlassInk,
                        new RectangleF(r.X + 12 * s, r.Y + 6 * s, 100 * s, 18 * s), null, tone);
                    if (available)
                    {
                        float value = i == ScreenPiece ? brightness : volume;
                        GlassLabel(g, i == SoundPiece && muted ? "Silenciado" : ((int)Math.Round(value * 100)) + "%",
                            fSub, GlassInk, new RectangleF(r.Right - (i == SoundPiece && muted ? 65 * s : 42 * s),
                            r.Y + 7 * s, 65 * s, 18 * s), null, tone);
                    }
                    if (i == ScreenPiece && !capsuleBrightness)
                        GlassLabel(g, "No disponible", fSub, GlassSub,
                            new RectangleF(r.X + 12 * s, r.Y + 28 * s, 100 * s, 17 * s), null, tone);
                    else if (i == ScreenPiece) DrawCapsuleSlider(g, rBrightTrack, pBrightTrack, shownBrightness, "\uE706", tone);
                    else
                    {
                        DrawCapsuleSlider(g, rSoundTrack, pSoundTrack, shownVolume, muted ? "\uE74F" : "\uE767", tone);
                        DrawGlassIcon(g, rAudioOutBtn, "\uE767", 10, expandedDrawer != null && expandedDrawer == audioDrawer, tone);
                    }
                    return;
            }
            string glyph = i == WifiPiece ? "\uE701" : i == BluetoothPiece ? "\uE702" : i == DevicesPiece ? "\uE772" :
                i == ProjectPiece ? "\uE7F4" : i == ThemePiece ? "\uE706" : i == SnipPiece ? "\uE722" : "\uE708";
            string detail = i == WifiPiece ? (wifiState == 1 ? wifiName ?? "Activado" : RadioLabel(wifiState)) :
                i == BluetoothPiece ? RadioLabel(btState) : i == DevicesPiece ?
                (peripherals != null && peripherals.Count > 0 ? "Batería y audio" : "Salidas de audio") :
                i == ThemePiece ? (light ? "Cambiar a oscuro" : "Cambiar a claro") :
                i == FocusPiece ? "Abrir ajustes" : null;
            float d = 27 * s, x = r.X + 8 * s, y = r.Y + (r.Height - d) / 2;
            bool active = CapsuleActive(i);
            Color disc = active ? InvertedFill :
                glassBlur != null ? Color.FromArgb(tone == 2 ? 22 : 35,
                tone == 2 ? Color.FromArgb(18, 26, 33) : Color.White) :
                light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(85, 255, 255, 255);
            g.FillEllipse(B(disc), x, y, d, d);
            g.DrawString(glyph, fIcon, active ? B(InvertedInk) : B(GlassGlyph(tone)), new RectangleF(x, y, d, d), sfCenter);
            x += d + 6 * s;
            GlassLabel(g, PieceNames[i], fTitle, GlassInk,
                new RectangleF(x, y + (detail == null ? 6 * s : -2 * s), r.Right - x - 5 * s, 17 * s), sfEllipsis, tone);
            if (detail != null)
                GlassLabel(g, detail, fSub, GlassSub, new RectangleF(x, y + 13 * s, r.Right - x - 5 * s, 16 * s), sfEllipsis, tone);
        }

        void DrawGlassIcon(Graphics g, RectangleF r, string glyph, int part, bool active, int tone)
        {
            bool down = part == 10 ? connectionPressed == 10 : pressedTransport == part;
            r = DrawGlassIconDisc(g, r, active, down, hoverPart == part, glassBlur != null && tone == 2);
            g.DrawString(glyph, fIcon, active ? B(InvertedInk) : B(GlassGlyph(tone)), r, sfCenter);
        }

        internal RectangleF DrawGlassIconDisc(Graphics g, RectangleF r, bool active, bool down, bool hover, bool darkGlyph)
        {
            var back = down ? Color.FromArgb(80, Color.Black) : active ? InvertedFill :
                darkGlyph ? Color.FromArgb(hover ? 70 : 30, 18, 18, 21) :
                    Color.FromArgb(hover ? 95 : 44, 245, 245, 248);
            if (down) r.Inflate(-s, -s);
            g.FillEllipse(B(back), r);
            g.DrawEllipse(P(Color.FromArgb(60, GlassGlyph(darkGlyph ? 2 : 0))), r);
            return r;
        }

        float CapsuleSliderStart(RectangleF r) { return Math.Min(r.Right - 4 * s, r.X + 28 * s); }

        GraphicsPath CapsuleSliderPath(RectangleF r)
        {
            float x = CapsuleSliderStart(r);
            return Ui.RoundPath(new RectangleF(x - 4 * s, r.Top + r.Height / 2 - 4 * s, r.Right - x, 8 * s), 4 * s);
        }

        void DrawCapsuleSlider(Graphics g, RectangleF r, GraphicsPath track, float value, string glyph, int tone)
        {
            float x = CapsuleSliderStart(r), end = r.Right - 4 * s, y = r.Top + r.Height / 2;
            float level = x + (end - x) * Math.Max(0, Math.Min(1, value));
            g.DrawString(glyph, fIcon, B(GlassGlyph(tone)), new RectangleF(r.X, r.Top, 24 * s, r.Height), sfCenter);
            g.FillPath(B(light ? Color.FromArgb(52, Color.Black) : Color.FromArgb(56, Color.White)), track);
            if (value > 0)
            {
                var state = g.Save();
                g.SetClip(track, CombineMode.Intersect);
                g.FillRectangle(B(light ? Color.FromArgb(38, 38, 42) : Color.FromArgb(236, 236, 240)),
                    x - 4 * s, y - 4 * s, level - x + 4 * s, 8 * s);
                g.DrawLine(P(light ? Color.FromArgb(90, Color.White) : Color.FromArgb(70, Color.Black)),
                    x, y - 2 * s, level, y - 2 * s);
                g.Restore(state);
            }
            g.TranslateTransform(level, y + s);
            g.FillPath(B(light ? Color.FromArgb(70, Color.Black) : Color.FromArgb(70, Color.White)), sliderThumb);
            g.TranslateTransform(0, -s);
            g.FillPath(light ? Brushes.White : B(Color.FromArgb(24, 24, 28)), sliderThumb);
            g.TranslateTransform(-level, -y);
        }

        void InvalidateCapsule(int i)
        {
            if (i < 0 || capsules[i].IsEmpty) return;
            var dirty = capsules[i];
            dirty.Inflate(3 * s, 3 * s);
            Invalidate(Rectangle.Ceiling(dirty));
        }

        void InvalidateCapsulePart(int part)
        {
            InvalidateCapsule(part == 10 ? SoundPiece : part == 13 ? WifiPiece : part == 14 ? BluetoothPiece :
                part >= 4 && part <= 6 ? MusicPiece : -1);
        }

        static string RadioLabel(int state)
        {
            return state == 1 ? "Activado" : state == 0 ? "Desactivado" : state == -2 ? "Consultando…" : "No disponible";
        }

        int CapsuleAt(Point p)
        {
            for (int i = 0; i < capsules.Length; i++) if (capsules[i].Contains(p)) return i;
            return -1;
        }

        bool ClickCapsule(Point location)
        {
            if (editPieces.Contains(location)) { EditCapsules(); return true; }
            if (editingPieces)
            {
                if (addPieces.Contains(location)) ShowPieceGallery();
                return true;
            }
            switch (CapsuleAt(location))
            {
                case WifiPiece: ToggleConnections(false); return true;
                case BluetoothPiece: ToggleBluetoothDrawer(); return true;
                case DevicesPiece:
                    if (peripherals != null && peripherals.Count > 0) TogglePeripheralDrawer();
                    else ToggleConnections(true);
                    return true;
                case ThemePiece: SwitchCenterTheme(); return true;
                case SnipPiece: Snip(); return true;
                case ProjectPiece: Close(); N.PressKeys(0x5B, 0x50); return true;
                case FocusPiece: Close(); Process.Start("ms-settings:quietmomentshome"); return true;
                default: return false;
            }
        }

        void EditCapsules()
        {
            if (expandedDrawer != null) ToggleDrawer(expandedDrawer, false);
            editingPieces = !editingPieces;
            LayoutCapsules();
        }

        void ShowPieceGallery()
        {
            if (pieceMenu != null || !IsHandleCreated) return;
            var menu = pieceMenu = MenuStyle.New(light);
            for (int i = 0; i < PieceNames.Length; i++)
            {
                int bit = 1 << i;
                if ((pieces & bit) != 0) continue;
                var item = new ToolStripMenuItem("Añadir " + PieceNames[i]);
                item.Click += (o, e) => { pieces |= bit; SaveEditor(); };
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("Todos los controles están visibles") { Enabled = false });
            menu.Closed += (o, e) =>
            {
                pieceMenu = null;
                BeginInvoke(new Action(menu.Dispose));
            };
            menu.Show(this, new Point((int)addPieces.X, (int)addPieces.Bottom));
        }

        void SaveEditor()
        {
            if (SavePieces != null) SavePieces(pieces, pieceOrder, pieceSizes);
            LayoutCapsules();
        }

        RectangleF EditorHandle(RectangleF r, bool size)
        {
            float d = 23 * s;
            return size ? new RectangleF(r.Right - d - 1, r.Bottom - d - 1, d, d) :
                new RectangleF(r.Left + 1, r.Top + 1, d, d);
        }

        void PaintEditorHandles(Graphics g, int i, RectangleF r)
        {
            var remove = EditorHandle(r, false);
            g.FillEllipse(B(CardBg), remove);
            g.DrawEllipse(P(CardBorder), remove);
            g.DrawString("−", fTitle, B(FgCol), remove, sfCenter);
            if (i >= ScreenPiece) return;
            var handle = EditorHandle(r, true);
            g.FillEllipse(B(CardBg), handle);
            g.DrawEllipse(P(CardBorder), handle);
            g.DrawLine(P(FgCol), handle.X + 8*s, handle.Bottom - 7*s, handle.Right - 7*s, handle.Y + 8*s);
        }

        void BeginEditorDrag(Point point)
        {
            int id = CapsuleAt(point);
            if (id < 0) return;
            StopEditorSlide();
            movingPiece = id;
            resizingPiece = id < ScreenPiece && EditorHandle(capsules[id], true).Contains(point);
            draggedPiece = false;
            dragOrigin = dragPoint = point;
            Capture = true;
        }

        void MoveEditorDrag(Point point)
        {
            if (movingPiece < 0) return;
            dragPoint = point;
            draggedPiece |= Math.Abs(point.X - dragOrigin.X) + Math.Abs(point.Y - dragOrigin.Y) >= 5 * s;
            if (draggedPiece && resizingPiece)
                Cursor = point.X < dragOrigin.X ? Cursors.PanWest : Cursors.PanEast;
            Invalidate();
        }

        void EndEditorDrag(Point point)
        {
            int id = movingPiece;
            movingPiece = -1;
            Capture = false;
            if (id < 0) { ClickCapsule(point); return; }
            if (resizingPiece)
            {
                var sizes = pieceSizes.ToCharArray();
                sizes[id] = draggedPiece ? (point.X > dragOrigin.X ? '1' : '0') : sizes[id] == '0' ? '1' : '0';
                pieceSizes = new string(sizes);
                SaveEditor();
            }
            else if (!draggedPiece && EditorHandle(capsules[id], false).Contains(point))
            {
                pieces &= ~(1 << id);
                SaveEditor();
            }
            else if (draggedPiece)
            {
                int to = CapsuleAt(point);
                var old = (RectangleF[])capsules.Clone();
                old[id].Offset(point.X - dragOrigin.X, point.Y - dragOrigin.Y);
                if (to >= 0 && to != id)
                {
                    char key = (char)('0' + id);
                    int insert = pieceOrder.IndexOf((char)('0' + to));
                    pieceOrder = pieceOrder.Remove(pieceOrder.IndexOf(key), 1).Insert(insert, key.ToString());
                    SaveEditor();
                }
                if (Ui.ClientAreaAnimation)
                {
                    slideFrom = old;
                    slideAmount = 1;
                    slideStarted = Stopwatch.GetTimestamp();
                    slide = new System.Windows.Forms.Timer { Interval = 24 };
                    slide.Tick += EditorSlideTick;
                    slide.Start();
                }
            }
            Cursor = Cursors.Default;
            Invalidate();
        }

        void EditorSlideTick(object sender, EventArgs e)
        {
            double t = (Stopwatch.GetTimestamp() - slideStarted) / (Stopwatch.Frequency * .22);
            if (t >= 1) StopEditorSlide();
            else slideAmount = (float)(Math.Exp(-6*t) * Math.Cos(8*t));
            Invalidate();
        }

        void StopEditorSlide()
        {
            if (slide != null) { slide.Dispose(); slide = null; }
            slideFrom = null;
        }

        void SwitchCenterTheme()
        {
            if (onToggleTheme != null) onToggleTheme();
            light = !light;
            BackColor = light ? Color.FromArgb(236, 236, 242) : Color.FromArgb(30, 30, 36);
            ResetColors();
            if (capsules != null) PrepareGlassMaterial();
            ApplyDwmTheme();
            Invalidate();
        }

        void Snip()
        {
            Hide();
            var snipTimer = new System.Windows.Forms.Timer { Interval = 180 };
            snipTimer.Tick += (sender, e) => { snipTimer.Dispose(); Close(); N.PressKeys(0x5B, 0x10, 0x53); };
            snipTimer.Start();
        }

        void AnimateCapsules()
        {
            if (Opacity == 1) return;
            capsuleStarted = Stopwatch.GetTimestamp();
            StartCapsuleMotion();
        }

        void StartCapsuleMotion()
        {
            if (capsuleMotion == null)
            {
                capsuleMotion = new System.Windows.Forms.Timer { Interval = 24 };
                capsuleMotion.Tick += CapsuleTick;
            }
            capsuleMotion.Start();
        }

        void SetCapsuleLevels(bool animate)
        {
            float targetVolume = muted ? 0 : volume;
            if (animate && Visible && Ui.ClientAreaAnimation && (shownBrightness != brightness || shownVolume != targetVolume))
            {
                startBrightness = shownBrightness; startVolume = shownVolume;
                levelsStarted = Stopwatch.GetTimestamp();
                StartCapsuleMotion();
            }
            else
            {
                levelsStarted = 0;
                SetShownCapsuleLevels(brightness, targetVolume);
            }
        }

        void SetShownCapsuleLevels(float bright, float sound)
        {
            if (shownBrightness != bright) { shownBrightness = bright; InvalidateCapsule(ScreenPiece); }
            if (shownVolume != sound) { shownVolume = sound; InvalidateCapsule(SoundPiece); }
        }

        void CapsuleTick(object sender, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            if (capsuleStarted != 0)
            {
                float t = Math.Min(1, (now - capsuleStarted) / (Stopwatch.Frequency * .16f));
                Opacity = .38 + .62 * AnimationShape.EaseOut(t);
                if (t >= 1) { Opacity = 1; capsuleStarted = 0; }
            }
            if (levelsStarted != 0)
            {
                float t = Math.Min(1, (now - levelsStarted) / (Stopwatch.Frequency * .14f));
                float u = AnimationShape.EaseOut(t), v = muted ? 0 : volume;
                if (t >= 1)
                {
                    SetShownCapsuleLevels(brightness, v);
                    levelsStarted = 0;
                }
                else SetShownCapsuleLevels(startBrightness + (brightness - startBrightness) * u, startVolume + (v - startVolume) * u);
            }
            if (capsuleStarted == 0 && levelsStarted == 0) capsuleMotion.Stop();
        }

        void DisposeCapsules()
        {
            StopCapsuleMotion();
            StopEditorSlide();
            ReleaseCapsuleBackdrop();
            DisposeGlassMaterial();
            if (sliderThumb != null) { sliderThumb.Dispose(); sliderThumb = null; }
            if (pieceMenu != null)
            {
                var menu = pieceMenu;
                pieceMenu = null;
                menu.Dispose();
            }
            if (capsulePaths == null) return;
            foreach (var path in capsulePaths) if (path != null) path.Dispose();
            if (editPath != null) editPath.Dispose();
            if (addPath != null) addPath.Dispose();
        }

        void StopCapsuleMotion()
        {
            if (capsuleMotion != null) { capsuleMotion.Dispose(); capsuleMotion = null; }
            capsuleStarted = levelsStarted = 0;
        }
    }
}
