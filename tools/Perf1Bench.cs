using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // PERF1: banco de fotograma del Dock. Solo se compila con PERF_TEST.
    partial class DockForm
    {
        const BindingFlags PerfHidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static FieldInfo PerfImage = typeof(RenderSurface).GetField("image", PerfHidden);

        internal static void RunPerf1(string mode, string output)
        {
            if (mode == "png") { PerfPng(output); return; }
            if (mode == "compare") { PerfCompare(output); return; }
            if (mode == "icons") { Perf4Icons(output); return; }
            if (mode == "diag") { Perf4Diag(output); return; }
            PerfBench(output);
        }

        // PERF4: por que los iconos cuestan lo que cuestan. Reposo = lupa quieta (sin ruta
        // rapida); movimiento = barrido de la lupa.
        static double P4Percent(double[] src, int n, double p)
        {
            if (n <= 0) return 0;
            var copy = new double[n];
            Array.Copy(src, copy, n);
            Array.Sort(copy);
            int i = (int)Math.Round((n - 1) * p);
            return copy[Math.Max(0, Math.Min(n - 1, i))];
        }

        static string P4Stats(double[] src, int n)
        {
            return string.Format("p50={0:F3} p95={1:F3} max={2:F3} n={3}",
                P4Percent(src, n, 0.50), P4Percent(src, n, 0.95), P4Percent(src, n, 1.0), n);
        }

        static void Perf4Icons(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var dock = new DockForm())
            {
                PerfSetup(dock);
                IntPtr handle = dock.Handle;
                report.WriteLine("cfg: fase dibujados/frame hits misses exactos escalados formato paso bytes p50/p95/max*n");
                object[][] configs =
                {
                    new object[] { 1.8f, 1.0f, 20, "m18_100_20" },
                    new object[] { 1.8f, 1.25f, 20, "m18_125_20" },
                    new object[] { 2.5f, 1.25f, 20, "m25_125_20" },
                    new object[] { 1.8f, 1.5f, 20, "m18_150_20" }
                };
                foreach (var cfg in configs)
                {
                    dock.cfg.Magnification = (float)cfg[0];
                    dock.s = (float)cfg[1];
                    PerfSeed(dock, (int)cfg[2]);
                    DockItem last = dock.all[dock.all.Count - 1];
                    dock.mag = 0f; dock.magX = 0f; dock.wasInside = false; dock.hoverIdx = -1;
                    dock.DoLayout(0f, 0f);
                    dock.Relayout();
                    float pad = dock.PadX + 4;
                    float from = Math.Max(2f, dock.all[0].X - pad), to = Math.Min(dock.W - 2f, last.X + last.W + pad);
                    dock.P4Reset();
                    long f0 = dock.p1Frames;
                    for (int f = 0; f < 180; f++)
                    {
                        double phase = (f % 180) / 179.0;
                        float tri = (float)(phase < 0.5 ? phase * 2 : (1 - phase) * 2);
                        float mx = from + (to - from) * tri;
                        dock.mag = 1f; dock.magX = mx; dock.wasInside = true;
                        dock.hoverIdx = dock.HitIndex(mx);
                        dock.DoLayout(mx, 1f);
                        dock.Render();
                        Thread.Sleep(15);
                    }
                    long frames = dock.p1Frames - f0;
                    string move = string.Format("{0:F1}/f {1} {2} {3:P0} {4:P0} {5} {6} {7} {8}",
                        dock.p4Draws / (double)Math.Max(1, frames), dock.p4Hits, dock.p4Misses,
                        dock.p4Exact / (double)Math.Max(1, dock.p4Draws), dock.p4Scaled / (double)Math.Max(1, dock.p4Draws),
                        (PixelFormat)dock.p4Fmt, dock.p4Step, dock.p4Bytes, P4Stats(dock.p4MoveTimes, dock.p4MoveN));
                    dock.P4Reset();
                    long f1 = dock.p1Frames;
                    for (int f = 0; f < 60; f++)
                    {
                        float mx = (from + to) / 2f;
                        dock.mag = 1f; dock.magX = mx; dock.wasInside = true;
                        dock.hoverIdx = -1;
                        dock.DoLayout(mx, 1f);
                        dock.Render();
                        Thread.Sleep(15);
                    }
                    long restFrames = dock.p1Frames - f1;
                    string rest = string.Format("{0:F1}/f {1} {2} {3:P0} {4:P0} {5}",
                        dock.p4Draws / (double)Math.Max(1, restFrames), dock.p4Hits, dock.p4Misses,
                        dock.p4Exact / (double)Math.Max(1, dock.p4Draws), dock.p4Scaled / (double)Math.Max(1, dock.p4Draws),
                        P4Stats(dock.p4RestTimes, dock.p4RestN));
                    report.WriteLine("{0}", cfg[3]);
                    report.WriteLine("  movimiento: " + move);
                    report.WriteLine("  reposo:     " + rest);
                    double movAvg = dock.p4MoveN > 0 ? Sum(dock.p4MoveTimes, dock.p4MoveN) / dock.p4MoveN : 0;
                    double restAvg = dock.p4RestN > 0 ? Sum(dock.p4RestTimes, dock.p4RestN) / dock.p4RestN : 0;
                    report.WriteLine("  media por icono: reposo {0:F3} ms, movimiento {1:F3} ms", restAvg, movAvg);
                }

            // Micro-banco: coste de una copia de icono en un lienzo del tamano real, por variante.
            using (var dst = new Bitmap(1200, 140, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(dst))
            using (var src = new Bitmap(56, 56, PixelFormat.Format32bppArgb))
            using (var psrc = new Bitmap(56, 56, PixelFormat.Format32bppPArgb))
            using (var gi = Graphics.FromImage(src))
            using (var pi = Graphics.FromImage(psrc))
            {
                var rnd = new Random(7);
                for (int i = 0; i < 60; i++)
                {
                    int a = rnd.Next(1, 255);
                    using (var b = new SolidBrush(Color.FromArgb(a, rnd.Next(256), rnd.Next(256), rnd.Next(256))))
                    { gi.FillRectangle(b, 8, 8, 40, 40); pi.FillRectangle(b, 8, 8, 40, 40); }
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Func<Bitmap, bool, bool, double> run = (bmp, perCallModes, unscaled) =>
                {
                    int n = 500;
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < n; i++)
                    {
                        var r = new RectangleF(20 + (i % 7) * 0.37f, 20 + (i % 5) * 0.41f, 56, 56);
                        if (perCallModes)
                        {
                            g.InterpolationMode = InterpolationMode.Bilinear;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.CompositingQuality = CompositingQuality.Default;
                        }
                        if (unscaled) g.DrawImageUnscaled(bmp, 20, 20);
                        else g.DrawImage(bmp, r);
                    }
                    sw.Stop();
                    return sw.Elapsed.TotalMilliseconds / n;
                };
                report.WriteLine("micro: DrawImage actual {0:F4} ms/icono; sin cambiar modos {1:F4}; 1:1 {2:F4}; PArgb {3:F4}",
                    run(src, true, false), run(src, false, false), run(src, false, true), run(psrc, true, false));
            }
            }
        }

        static double Sum(double[] src, int n)
        {
            double total = 0; for (int i = 0; i < n; i++) total += src[i]; return total;
        }

        // PERF4: el anillo de Diagnostico no debe costar nada con la bandera apagada.
        static void Perf4Diag(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var dock = new DockForm())
            {
                PerfSetup(dock);
                IntPtr handle = dock.Handle;
                dock.cfg.Magnification = 1.8f; dock.s = 1.25f;
                PerfSeed(dock, 20);
                dock.mag = 0f; dock.magX = 0f; dock.wasInside = false; dock.hoverIdx = -1;
                dock.DoLayout(0f, 0f);
                dock.Relayout();
                Func<bool, double[]> measure = diag =>
                {
                    dock.cfg.Diagnostico = diag;
                    for (int i = 0; i < 30; i++) dock.Render();
                    var samples = new double[300];
                    for (int i = 0; i < samples.Length; i++)
                    {
                        long t = Stopwatch.GetTimestamp();
                        dock.Render();
                        samples[i] = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;
                    }
                    Array.Sort(samples);
                    samples[0] = dock.DiagSamples;   // se reutiliza el hueco: muestras del anillo
                    return samples;
                };
                var off1 = measure(false); int offN1 = (int)off1[0];
                var on1 = measure(true); int onN1 = (int)on1[0];
                var off2 = measure(false); int offN2 = (int)off2[0];
                var on2 = measure(true); int onN2 = (int)on2[0];
                dock.DiagFlush("prueba");
                int after = dock.DiagSamples;
                report.WriteLine("diag: apagado p50={0:F3}/{1:F3} p95={2:F3}/{3:F3} (anillo {4}, {5}); encendido p50={6:F3}/{7:F3} p95={8:F3}/{9:F3} (anillo {10}, {11}); tras volcar {12}",
                    off1[150], off2[150], off1[285], off2[285], offN1, offN2,
                    on1[150], on2[150], on1[285], on2[285], onN1, onN2, after);
            }
        }

        static Bitmap PerfIcon(int seed)
        {
            var bmp = new Bitmap(128, 128, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                for (int y = 0; y < 128; y++)
                    for (int x = 0; x < 128; x++)
                    {
                        int r = (x * 2 + seed * 40) & 255, gg = (y * 2 + seed * 70) & 255, b = ((x + y) * 2 + seed * 90) & 255;
                        bmp.SetPixel(x, y, Color.FromArgb(255, r, gg, b));
                    }
                using (var p = new Pen(Color.FromArgb(255, 250, 250, 250), 6))
                    g.DrawRectangle(p, 3, 3, 121, 121);
            }
            return bmp;
        }

        static void PerfSeed(DockForm dock, int count)
        {
            var list = new List<DockItem>();
            for (int i = 0; i < count - 2; i++)
                list.Add(new DockItem { Kind = Kind.App, Name = "Aplicacion " + (i + 1), Icon = PerfIcon(i) });
            list.Add(new DockItem { Kind = Kind.Clock, Name = "Reloj" });
            dock.peripheralState.Clear();
            // Cuatro dispositivos: tres anillos y el resumen +N entran en el fotograma.
            for (int i = 0; i < 4; i++)
                dock.peripheralState.Entries.Add(new PeripheralEntry
                {
                    Id = "hid-" + i, Name = "Auriculares " + (i + 1), Type = "audio", Percent = 72 - i * 15,
                    Charging = false, Connected = true, LastSeen = DateTime.Now
                });
            list.Add(new DockItem { Kind = Kind.Peripheral, Name = "Perifericos" });
            dock.all = list;
            dock.RefreshPeripheralVisible();
        }

        static void PerfSetup(DockForm dock)
        {
            dock.cfg.AutoHide = false; dock.cfg.ReserveSpace = false; dock.cfg.HotCorners = false;
            dock.cfg.MenuBar = false; dock.cfg.Isla = false; dock.cfg.Magnify = true;
            dock.cfg.BarraMinima = false; dock.cfg.BatteryHub = true; dock.cfg.PerifericosDock = true;
            dock.light = false;
        }

        static void PerfBench(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            using (var dock = new DockForm())
            {
                PerfSetup(dock);
                IntPtr handle = dock.Handle;   // ventana creada sin mostrar: Present medible
                report.WriteLine("fases: total clear fondo iconos reloj perifericos texto medida presentar mb");
                object[][] configs =
                {
                    new object[] { 1.8f, 1.0f, 12, "m18_100_12" },
                    new object[] { 1.8f, 1.0f, 20, "m18_100_20" },
                    new object[] { 1.8f, 1.25f, 12, "m18_125_12" },
                    new object[] { 1.8f, 1.25f, 20, "m18_125_20" },
                    new object[] { 1.8f, 1.5f, 12, "m18_150_12" },
                    new object[] { 1.8f, 1.5f, 20, "m18_150_20" },
                    new object[] { 2.5f, 1.0f, 20, "m25_100_20" },
                    new object[] { 2.5f, 1.25f, 20, "m25_125_20" }
                };
                if (Environment.GetEnvironmentVariable("MACDOCK_PERF1_QUICK") == "1")
                    configs = new object[][]
                    {
                        new object[] { 1.8f, 1.0f, 20, "m18_100_20" },
                        new object[] { 1.8f, 1.25f, 20, "m18_125_20" },
                        new object[] { 1.8f, 1.5f, 20, "m18_150_20" },
                        new object[] { 2.5f, 1.25f, 20, "m25_125_20" }
                    };
                foreach (var cfg in configs)
                {
                    float magValue = (float)cfg[0], scale = (float)cfg[1];
                    int count = (int)cfg[2];
                    dock.cfg.Magnification = magValue;
                    dock.s = scale;
                    PerfSeed(dock, count);
                    DockItem first = dock.all[0], last = dock.all[dock.all.Count - 1];
                    dock.mag = 0f; dock.magX = 0f; dock.wasInside = false; dock.hoverIdx = -1;
                    dock.DoLayout(0f, 0f);
                    dock.Relayout();
                    float pad = dock.PadX + 4;
                    float from = Math.Max(2f, dock.all[0].X - pad), to = Math.Min(dock.W - 2f, last.X + last.W + pad);
                    if (to <= from + 8) { report.WriteLine("{0}: demasiado estrecho", cfg[3]); continue; }

                    long f0 = dock.p1Frames, c0 = dock.p1Clear, b0 = dock.p1Bg, i0 = dock.p1Icons, k0 = dock.p1Clock, e0 = dock.p1Periph, t0 = dock.p1Tip, m0 = dock.p1Measure, u0 = dock.p1Push;
                    int gen0 = GC.CollectionCount(0);
                    var frames = new List<double>();
                    var clock = Stopwatch.StartNew();
                    TimeSpan cpu0 = process.TotalProcessorTime;
                    int sweepFrames = 180;   // ~3 s a 60 Hz
                    for (int f = 0; f < sweepFrames + 60; f++)
                    {
                        long t = Stopwatch.GetTimestamp();
                        float mx;
                        if (f < sweepFrames)
                        {
                            double phase = (f % 180) / 179.0;
                            float tri = (float)(phase < 0.5 ? phase * 2 : (1 - phase) * 2);
                            mx = from + (to - from) * tri;
                        }
                        else mx = (from + to) / 2f;   // hover fijo
                        dock.mag = 1f; dock.magX = mx; dock.wasInside = true;
                        dock.hoverIdx = dock.HitIndex(mx);
                        dock.DoLayout(mx, 1f);
                        dock.Render();
                        frames.Add((Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency);
                        Thread.Sleep(15);
                    }
                    clock.Stop(); process.Refresh();
                    var motion = frames.GetRange(0, sweepFrames); motion.Sort();
                    var sorted = frames.ToArray(); Array.Sort(sorted);
                    double n = Math.Max(1, dock.p1Frames - f0);
                    Func<long, double> ms = ticks => ticks * 1000.0 / Stopwatch.Frequency / n;
                    double total = 0; foreach (double v in frames) total += v; total /= Math.Max(1, frames.Count);
                    double elapsed = Math.Max(0.001, clock.Elapsed.TotalSeconds);
                    report.WriteLine("{0}: p50={1:F2} p95={2:F2} p95mov={3:F2} max={4:F2} fps={5:F1} | total={6:F2} clear={7:F2} fondo={8:F2} iconos={9:F2} reloj={10:F2} perifericos={11:F2} texto={12:F2} medida={13:F2} presentar={14:F2} | copia={15:F2} MB/fotograma={16:F3} gen0/s={17:F2} cpu1={18:F1}%",
                        cfg[3], sorted[sorted.Length / 2], sorted[(int)(sorted.Length * 0.95)],
                        motion[(int)(motion.Count * 0.95)], sorted[sorted.Length - 1],
                        sorted.Length / elapsed, total,
                        ms(dock.p1Clear - c0), ms(dock.p1Bg - b0),
                        ms(dock.p1Icons - i0) - ms(dock.p1Clock - k0) - ms(dock.p1Periph - e0),
                        ms(dock.p1Clock - k0), ms(dock.p1Periph - e0), ms(dock.p1Tip - t0), ms(dock.p1Measure - m0), ms(dock.p1Push - u0),
                        dock.W * dock.H * 4 / 1048576.0, dock.W * dock.H * 4 / 1048576.0 * sorted.Length / elapsed,
                        (GC.CollectionCount(0) - gen0) / elapsed,
                        100 * (process.TotalProcessorTime - cpu0).TotalSeconds / elapsed);
                }
            }
        }

        static void PerfCompare(string output)
        {
            var parts = output.Split('|');
            var files = Directory.GetFiles(parts[0], "*.png");
            Array.Sort(files);
            int frames = 0, max = 0, total = 0;
            var lines = new List<string>();
            foreach (var fa in files)
            {
                string fb = Path.Combine(parts[1], Path.GetFileName(fa));
                if (!File.Exists(fb)) { lines.Add(Path.GetFileName(fa) + ": falta"); continue; }
                using (var a = new Bitmap(fa))
                using (var b = new Bitmap(fb))
                {
                    int n = 0, m = 0;
                    for (int y = 0; y < a.Height; y++)
                        for (int x = 0; x < a.Width; x++)
                        {
                            var pa = a.GetPixel(x, y); var pb = b.GetPixel(x, y);
                            if (pa.ToArgb() == pb.ToArgb()) continue;
                            n++;
                            int d = Math.Max(Math.Abs(pa.R - pb.R), Math.Max(Math.Abs(pa.G - pb.G), Math.Max(Math.Abs(pa.B - pb.B), Math.Abs(pa.A - pb.A))));
                            if (d > m) m = d;
                        }
                    frames++; total += n; if (m > max) max = m;
                    if (n != 0) lines.Add(string.Format("{0}: {1} px, delta {2}", Path.GetFileName(fa), n, m));
                }
            }
            var rep = new List<string>();
            rep.Add("Fotogramas comparados: " + frames);
            rep.Add("Pixeles distintos: " + total);
            rep.Add("Delta maximo por canal: " + max);
            rep.AddRange(lines);
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "perf-compare.txt"), rep);
            foreach (var s in rep) Console.WriteLine(s);
        }
        static void PerfPng(string output)
        {
            Directory.CreateDirectory(output);
            using (var dock = new DockForm())
            {
                PerfSetup(dock);
                foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                    foreach (bool light in new[] { false, true })
                    {
                        dock.s = scale; dock.light = light;
                        dock.cfg.Magnification = 1.8f;
                        PerfSeed(dock, 20);
                        dock.mag = 0f; dock.magX = 0f; dock.wasInside = false; dock.hoverIdx = -1;
                        dock.DoLayout(0f, 0f);
                        dock.Relayout();
                        string tag = (scale == 1f ? "100" : scale == 1.25f ? "125" : "150") + (light ? "-claro" : "-oscuro");
                        for (int state = 0; state < 3; state++)
                        {
                            float mx = state == 0 ? 0f : dock.W / 2f;
                            dock.mag = state == 0 ? 0f : 1f;
                            dock.magX = mx; dock.wasInside = state != 0;
                            dock.hoverIdx = state == 2 ? dock.HitIndex(mx) : -1;
                            dock.DoLayout(mx, state == 0 ? 0f : 1f);
                            dock.paintedMagX = dock.magX; dock.paintedMag = dock.mag;   // captura a calidad completa
                            dock.Render();
                            PerfSave(dock, Path.Combine(output, "dock-" + tag + "-" + (state == 0 ? "reposo" : state == 1 ? "lupa" : "tooltip") + ".png"));
                        }
                        // Un fotograma en movimiento con la calidad barata, para medir su diferencia.
                        float mmx = dock.W / 2f;
                        dock.mag = 1f; dock.magX = mmx; dock.wasInside = true; dock.hoverIdx = -1;
                        dock.DoLayout(mmx, 1f);
                        dock.paintedMagX = mmx - 8f; dock.paintedMag = 1f;   // fuerza la ruta rapida
                        dock.Render();
                        PerfSave(dock, Path.Combine(output, "dock-" + tag + "-movimiento.png"));
                    }
            }
            File.WriteAllText(Path.Combine(output, "png.ok"), "ok");
        }

        static void PerfSave(DockForm dock, string path)
        {
            var image = (Bitmap)PerfImage.GetValue(dock.surface);
            if (image == null) return;
            using (var copy = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(copy))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(image, 0, 0);
                }
                copy.Save(path, ImageFormat.Png);
            }
        }
    }
}
