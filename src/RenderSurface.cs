using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace MacDock
{
    sealed class RenderSurface : IDisposable
    {
        IntPtr dc, dib, previous;
        readonly bool direct;
        Bitmap image;
        Graphics drawing;

        internal RenderSurface(bool direct = false) { this.direct = direct; }

        internal Graphics Prepare(int width, int height)
        {
            if (drawing != null && image.Width == width && image.Height == height) return drawing;
            if (!PrepareImage(width, height, 32)) return null;
            try { return drawing ?? (drawing = Graphics.FromImage(image)); }
            catch { Dispose(); throw; }
        }

        internal IntPtr PrepareCapture(Size size, out Bitmap bitmap, ushort bits = 24)
        {
            bitmap = direct && PrepareImage(size.Width, size.Height, bits) ? image : null;
            return bitmap == null ? IntPtr.Zero : dc;
        }

        bool PrepareImage(int width, int height, ushort bits)
        {
            if (image != null && image.Width == width && image.Height == height && Image.GetPixelFormatSize(image.PixelFormat) == bits)
                return true;
            Dispose();
            if (width <= 0 || height <= 0) return false;
            try
            {
                if (!direct)
                {
                    // UpdateLayeredWindow con AC_SRC_ALPHA exige alfa premultiplicado.
                    image = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                    return true;
                }
                dc = N.CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) return false;
                var info = new N.BITMAPINFOHEADER {
                    biSize = 40, biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = bits
                };
                IntPtr pixels;
                dib = N.CreateDIBSection(dc, ref info, 0, out pixels, IntPtr.Zero, 0);
                if (dib != IntPtr.Zero && pixels != IntPtr.Zero)
                {
                    previous = N.SelectObject(dc, dib);
                    if (ValidObject(previous))
                    {
                        int stride = checked((width * bits + 31) / 32 * 4);
                        image = new Bitmap(width, height, stride,
                            bits == 24 ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppPArgb, pixels);
                        return true;
                    }
                }
            }
            catch { Dispose(); throw; }
            Dispose();
            return false;
        }

        internal bool Present(Control window, int x, int y, byte alpha)
        {
            if (drawing == null || window.IsDisposed || !window.IsHandleCreated) return false;
            var size = new N.SIZE { cx = image.Width, cy = image.Height };
            var src = new N.POINT();
            var dst = new N.POINT { x = x, y = y };
            var blend = new N.BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = 1 };
            if (direct)
            {
                drawing.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
                return N.UpdateLayeredWindow(window.Handle, IntPtr.Zero, ref dst, ref size, dc, ref src, 0, ref blend, 2);
            }
            IntPtr screen = N.GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            IntPtr memory = IntPtr.Zero, frame = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                memory = N.CreateCompatibleDC(screen);
                if (memory == IntPtr.Zero) return false;
                frame = image.GetHbitmap(Color.FromArgb(0));
                if (frame == IntPtr.Zero) return false;
                old = N.SelectObject(memory, frame);
                return ValidObject(old) && N.UpdateLayeredWindow(window.Handle, screen, ref dst, ref size, memory, ref src, 0, ref blend, 2);
            }
            finally
            {
                if (ValidObject(old)) N.SelectObject(memory, old);
                if (memory != IntPtr.Zero) N.DeleteDC(memory);
                if (frame != IntPtr.Zero) N.DeleteObject(frame);
                N.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        // Copia una columna de bytes tal cual en una banda del lienzo: GDI+ redondearia
        // al recomponer (1 nivel por canal) y el fondo debe quedar identico.
        internal bool TileColumn(Bitmap column, int x, int width, int height)
        {
            if (image == null || column == null || width <= 0 || x < 0) return false;
            if (x + width > image.Width || height <= 0 || height > image.Height) return false;
            BitmapData src = null, dst = null;
            try
            {
                dst = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                src = column.LockBits(new Rectangle(0, 0, 1, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                int ds = Math.Abs(dst.Stride), ss = Math.Abs(src.Stride);
                var line = new byte[ss * height];
                System.Runtime.InteropServices.Marshal.Copy(src.Scan0, line, 0, line.Length);
                // La columna es de 1 px: cada fila repite el mismo pixel; se rellena por duplicado.
                var row = new byte[width * 4];
                for (int y = 0; y < height; y++)
                {
                    int b = y * ss;
                    row[0] = line[b]; row[1] = line[b + 1]; row[2] = line[b + 2]; row[3] = line[b + 3];
                    for (int filled = 1; filled < width; )
                    {
                        int n = Math.Min(filled, width - filled);
                        Array.Copy(row, 0, row, filled * 4, n * 4);
                        filled += n;
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, (IntPtr)((long)dst.Scan0 + y * ds + x * 4), row.Length);
                }
                return true;
            }
            finally
            {
                if (src != null) column.UnlockBits(src);
                if (dst != null) image.UnlockBits(dst);
            }
        }

        internal void DrawUnscaled(Graphics target, Point at)
        {
            if (image != null) target.DrawImageUnscaled(image, at.X, at.Y);
        }

        [System.Runtime.InteropServices.DllImport("msimg32.dll")]
        static extern bool AlphaBlend(IntPtr destination, int x, int y, int width, int height,
            IntPtr source, int sx, int sy, int sw, int sh, N.BLENDFUNCTION blend);

        internal bool CopyFrom(RenderSurface source)
        {
            if (source.image == null) return false;
            var g = Prepare(source.image.Width, source.image.Height);
            if (g == null) return false;
            source.drawing.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawImageUnscaled(source.image, Point.Empty);
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
            return true;
        }

        internal void BlendOnto(RenderSurface destination, Rectangle bounds, byte opacity)
        {
            if (image != null) BlendOnto(destination, bounds, new Rectangle(Point.Empty, image.Size), opacity);
        }

        internal void BlendOnto(RenderSurface destination, Rectangle bounds, Rectangle source, byte opacity)
        {
            if (dc == IntPtr.Zero || opacity == 0) return;
            drawing.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
            AlphaBlend(destination.dc, bounds.X, bounds.Y, bounds.Width, bounds.Height, dc, source.X, source.Y,
                source.Width, source.Height, new N.BLENDFUNCTION { SourceConstantAlpha = opacity, AlphaFormat = 1 });
        }

        static bool ValidObject(IntPtr handle) { return handle != IntPtr.Zero && handle != new IntPtr(-1); }

        public void Dispose()
        {
            if (drawing != null) { drawing.Dispose(); drawing = null; }
            if (image != null) { image.Dispose(); image = null; }
            if (dc != IntPtr.Zero)
            {
                if (ValidObject(previous)) N.SelectObject(dc, previous);
                N.DeleteDC(dc);
            }
            if (dib != IntPtr.Zero) N.DeleteObject(dib);
            dc = dib = previous = IntPtr.Zero;
        }
    }
}
