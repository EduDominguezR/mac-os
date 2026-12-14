using Microsoft.Win32;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System;

namespace MacDock
{
    partial class Ajustes
    {
        static void DispatchSB(Control target, string handler, EventArgs args)
        {
            target.GetType().GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, new object[] { args });
        }

        static IEnumerable<Control> DescendantsSB(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var descendant in DescendantsSB(child)) yield return descendant;
            }
        }

        internal static void RunControlsSB(string config, TextWriter report)
        {
            var values = new Dictionary<string, int>();
            var options = new List<DockSetting>();
            foreach (var key in new[] { "Toggle", "DesktopIcons", "Slider", "Radios", "Popup", "Botón" })
            {
                string name = key;
                values.Add(name, 0);
                options.Add(new DockSetting { Key = name, Title = name, Section = "General", Read = () => values[name],
                    Apply = v => values[name] = v, Slider = name == "Slider", SliderStep = 5, ButtonText = name == "Botón" ? "Ejecutar" : null,
                    Choices = name == "Radios" ? new[] { "Uno", "Dos" } : name == "Popup" ? new[] { "Uno", "Dos", "Tres", "Cuatro", "Cinco" } : null });
            }
            options.Last().Apply = v => values["Botón"]++;
            int theme = 0;
            options.Add(new DockSetting { Key = "IslaTema", Title = "Tema de la isla", Section = "Isla dinámica",
                Choices = new[] { "Oscuro", "Claro", "Automático" }, Read = () => theme, Apply = v => theme = v });
            using (var form = new Ajustes(options, true, config))
            {
                form.Show();
                Application.DoEvents();
                foreach (var name in new[] { "Toggle", "DesktopIcons" })
                {
                    var check = form.rows.Controls.OfType<SettingsToggle>().Single(c => c.AccessibleName == name);
                    DispatchSB(check, "OnKeyDown", new KeyEventArgs(Keys.Space));
                    DispatchSB(check, "OnKeyUp", new KeyEventArgs(Keys.Space));
                    RequireSA(values[name] == 1, name + ": Espacio no guardó");
                }
                var slider = form.rows.Controls.OfType<SettingsSlider>().Single();
                DispatchSB(slider, "OnKeyDown", new KeyEventArgs(Keys.Right));
                RequireSA(values["Slider"] == 5, "Slider: flecha no guardó");
                var radios = form.rows.Controls.OfType<SettingsRadios>().Single();
                DispatchSB(radios.Controls[1], "OnClick", EventArgs.Empty);
                RequireSA(values["Radios"] == 1, "Radio: clic no guardó");
                form.rows.Controls.OfType<ChoiceButton>().Single(c => c.AccessibleName == "Popup").PerformClick();
                RequireSA(form.choiceMenu != null, "Popup: clic no abrió");
                DispatchSB(form.choiceMenu, "OnKeyDown", new KeyEventArgs(Keys.Down));
                DispatchSB(form.choiceMenu, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                RequireSA(values["Popup"] == 1 && form.choiceMenu == null, "Popup: flecha y Enter no guardaron");
                form.rows.Controls.OfType<ChoiceButton>().Single(c => c.AccessibleName == "Botón").PerformClick();
                RequireSA(values["Botón"] == 1, "Botón: clic no ejecutó");
                using (var number = new SettingsNumber(form, "Numérico", 100, 90) { Width = 180 })
                {
                    form.Controls.Add(number);
                    number.BringToFront();
                    var edit = number.Controls.OfType<TextBox>().Single();
                    edit.Text = "101";
                    RequireSA(number.Value == 100, "Numérico: máximo");
                    edit.Text = "-1";
                    RequireSA(number.Value == 0, "Numérico: mínimo");
                    number.Controls.OfType<ChoiceButton>().Single(c => c.Text == "+").PerformClick();
                    RequireSA(number.Value == 1, "Numérico: incremento");
                    edit.Text = "inválido";
                    RequireSA(number.Value == 1, "Numérico: entrada inválida");
                }
                report.WriteLine("Controles básicos: OK.");
                form.sections.SelectedItem = "Isla dinámica";
                var tiles = DescendantsSB(form.rows).OfType<SettingsRadio>().ToArray();
                RequireSA(tiles.Length == 3 && tiles.Single(c => c.Text == "Oscuro").Checked, "Miniaturas: selección original");
                DispatchSB(tiles.Single(c => c.Text == "Claro"), "OnClick", EventArgs.Empty);
                RequireSA(theme == 1, "Miniaturas: cambió el identificador del tema");
                report.WriteLine("Miniaturas: OK.");
                var path = Path.Combine(Path.GetDirectoryName(config), "sb-windows");
                var backend = new DryRun.SimulatedWindows(path);
                form.WindowsTuningOverride = new WindowsTuning(path, backend);
                form.sections.SelectedItem = WindowsSection;
                report.WriteLine("Windows y energía: abrió con backend simulado.");
                Func<bool> hasRestore = () => DescendantsSB(form.rows).OfType<ChoiceButton>()
                    .Any(c => c.AccessibleName == "Restaurar Procesador máximo");
                RequireSA(!hasRestore(), "Restaurar apareció sin respaldo");
                var cpu = DescendantsSB(form.rows).OfType<SettingsNumber>().First(c => c.AccessibleName == "Procesador máximo (%)");
                cpu.Controls.OfType<TextBox>().Single().Text = "101";
                DescendantsSB(form.rows).OfType<ChoiceButton>().Single(c => c.AccessibleName == "Aplicar Procesador máximo").PerformClick();
                RequireSA(backend.Read(backend.Plan, WindowsTuning.Cpu, true) == 100 && hasRestore(),
                    "Aplicar no guardó el valor acotado o no apareció Restaurar");
                report.WriteLine("Aplicar y respaldo: OK.");
                var source = DescendantsSB(form.rows).OfType<SettingsRadio>().Single(c => c.Text == "Corriente");
                DispatchSB(source, "OnClick", EventArgs.Empty);
                RequireSA(!form.windowsBattery && !hasRestore(), "El respaldo de batería apareció en corriente");
                form.SetTheme(false);
                RequireSA(DescendantsSB(form.rows).OfType<SettingsNumber>().All(n =>
                    n.Controls.OfType<TextBox>().Single().BackColor == form.choiceFill.Color), "Tema: fondo de numérico sin actualizar");
                RequireSA(form.search.HintColor == form.secondary && form.content.BackColor == form.surface,
                    "Tema: ayuda de búsqueda o superficie sin actualizar");
                form.SetTheme(true);
                form.EndCategoryFade();
                if (Ui.ClientAreaAnimation && !form.highContrast)
                {
                    var fade = form.categoryFade = new CategoryFade(form);
                    RequireSA(fade.Snapshot(form.viewport, true) && fade.Snapshot(form.viewport, false), "No se pudo preparar el fundido");
                    fade.Begin(form.viewport);
                    var clock = Stopwatch.StartNew();
                    while (form.activeMotions != 0 && clock.ElapsedMilliseconds < 600) Application.DoEvents();
                    RequireSA(form.categoryFade == null && form.activeMotions == 0, "El fundido no se liberó al terminar");
                }
                form.Close();
                RequireSA(form.activeMotions == 0, "Quedaron timers de transición tras cerrar");
            }
            report.WriteLine("Delegados y eventos: interruptor, casilla, slider, radio, popup, botón y rango numérico.");
            report.WriteLine("Miniaturas, Batería/Corriente, Aplicar y visibilidad de Restaurar con respaldo simulado.");
        }

        static void PumpAj1(int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
        }

        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

        internal static void RunAj1(IList<DockSetting> options, string config, TextWriter report)
        {
            using (var form = new Ajustes(options, true, config))
            {
                form.Show();
                PumpAj1(400);
                var hover = DescendantsSB(form.rows).Where(c => c is SettingsToggle || c is ChoiceButton).Take(5).ToArray();
                RequireSA(hover.Length == 5, "AJ1: faltan controles para hover");

                Aj1Stats.Reset();
                foreach (var control in hover)
                {
                    DispatchSB(control, "OnMouseEnter", EventArgs.Empty);
                    PumpAj1(30);
                    DispatchSB(control, "OnMouseLeave", EventArgs.Empty);
                    PumpAj1(30);
                }
                PumpAj1(100);
                report.WriteLine("AJ1 hover 5: " + Aj1Stats.Report());
                RequireSA(Aj1Stats.ViewPaint == 0 && Aj1Stats.SidePaint == 0, "AJ1: hover repinta vista o barra");

                Aj1Stats.Reset();
                form.sections.SelectedItem = "Dock";
                PumpAj1(350);
                report.WriteLine("AJ1 categoría: " + Aj1Stats.Report());
                RequireSA(Aj1Stats.Builds == 1, "AJ1: reconstrucciones de página");

                Aj1Stats.Reset();
                var wheel = typeof(SettingsViewport).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic);
                for (int i = 0; i < 3; i++)
                {
                    wheel.Invoke(form.viewport, new object[] { new MouseEventArgs(MouseButtons.None, 0, 1, 1, -120) });
                    PumpAj1(80);
                }
                report.WriteLine("AJ1 scroll 3: " + Aj1Stats.Report());

                Aj1Stats.Reset();
                form.SetTheme(false);
                PumpAj1(120);
                form.SetTheme(true);
                PumpAj1(160);
                report.WriteLine("AJ1 tema: " + Aj1Stats.Report());

                Aj1Stats.Reset();
                for (int i = 0; i < 20; i++)
                {
                    string section = sectionNames[i % sectionNames.Length];
                    if (section == form.activeSection) section = sectionNames[(i + 1) % sectionNames.Length];
                    var previous = form.rows.Controls.Cast<Control>().ToArray();
                    form.sections.SelectedItem = section;
                    PumpAj1(90);
                    RequireSA(previous.All(item => item.IsDisposed), "AJ1: controles huérfanos en " + section);
                }
                PumpAj1(300);
                form.EndCategoryFade();
                report.WriteLine("AJ1 rápido 20 (2 s): " + Aj1Stats.Report());
                RequireSA(form.categoryFade == null && form.activeMotions == 0, "AJ1: transición viva tras cambios rápidos");
                RequireSA(form.rows.Controls.Count > 0 && form.title.Text == form.activeSection, "AJ1: página vacía o huérfana");
                form.Close();
                RequireSA(form.activeMotions == 0, "AJ1: timers vivos al cerrar");
            }
        }

        internal static void RunAj1Cycles(IList<DockSetting> options, string config, TextWriter report, Process process)
        {
            long firstPrivate = 0;
            int firstHandles = 0, firstGdi = 0, firstUser = 0;
            for (int cycle = 0; cycle <= 60; cycle++)
            {
                using (var form = new Ajustes(options, cycle % 2 == 0, config))
                {
                    form.Show();
                    PumpAj1(120);
                    foreach (string section in sectionNames)
                    {
                        form.sections.SelectedItem = section;
                        PumpAj1(35);
                    }
                    form.EndCategoryFade();
                    form.SetTheme(cycle % 2 == 0 ? false : true);
                    PumpAj1(80);
                    form.EndCategoryFade();
                    process.Refresh();
                    if (cycle == 0)
                    {
                        firstPrivate = process.PrivateMemorySize64;
                        firstHandles = process.HandleCount;
                        firstGdi = GetGuiResources(process.Handle, 0);
                        firstUser = GetGuiResources(process.Handle, 1);
                    }
                    if (cycle % 10 == 0)
                        report.WriteLine("AJ1 {0}: Private={1:F2} MiB H={2} GDI/USER={3}/{4}", cycle,
                            process.PrivateMemorySize64 / 1048576d, process.HandleCount,
                            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    form.Close();
                    RequireSA(form.activeMotions == 0, "AJ1: timer vivo al cerrar " + cycle);
                }
                Application.DoEvents();
            }
            process.Refresh();
            report.WriteLine("AJ1 abierto: Private {0:F2}→{1:F2} MiB; H {2}→{3}; GDI/USER {4}/{5}→{6}/{7}.",
                firstPrivate / 1048576d, process.PrivateMemorySize64 / 1048576d, firstHandles, process.HandleCount,
                firstGdi, firstUser, GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
            report.WriteLine("AJ1: 60 aperturas por las 13 secciones con tema alternado.");
        }

        static void RequireSA(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void CheckWidthsSA(Control parent, string section)
        {
            foreach (Control child in parent.Controls)
            {
                if (!child.Visible) continue;
                RequireSA(child.Left >= 0 && child.Right <= parent.ClientSize.Width + 1,
                    section + ": ancho de " + child.GetType().Name + " '" + child.Text + "' " +
                    child.Bounds + " dentro de " + parent.ClientSize);
                if (child is Panel) CheckWidthsSA(child, section);
            }
        }

        void CheckScrollSA()
        {
            if (rows.Height <= viewport.Height) return;
            var wheel = typeof(SettingsViewport).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic);
            wheel.Invoke(viewport, new object[] { new MouseEventArgs(MouseButtons.None, 0, 1, 1, -120) });
            RequireSA(rows.Top < 0, activeSection + ": la rueda no movió el contenido.");
            viewport.ResetScroll();
        }

        internal static void RunCapturesSA(IList<DockSetting> options, string config, string output, System.IO.TextWriter report)
        {
            Directory.CreateDirectory(output);
            int count = 0, scrolled = 0;
            foreach (bool light in new[] { true, false })
            foreach (int dpi in new[] { 96, 120, 144 })
            foreach (var display in new[] { new System.Drawing.Size(1366, 768), new System.Drawing.Size(1920, 1080) })
            using (var form = new Ajustes(options, light, config))
            {
                form.Show();
                Application.DoEvents();
                form.windowDpi = dpi;
                form.LayoutForDpi(new System.Drawing.Rectangle(System.Drawing.Point.Empty, display));
                foreach (var section in sectionNames)
                {
                    form.sections.SelectedItem = section;
                    form.EndCategoryFade();
                    Application.DoEvents();
                    RequireSA(form.windowDpi == dpi && form.Width == Math.Min(display.Width, form.ScalePx(820)) &&
                        form.Height == Math.Min(display.Height, form.ScalePx(580)), section + ": tamaño o DPI no simulado.");
                    RequireSA(form.title.Text == section && form.rows.Controls.Count > 0, section + ": página vacía.");
                    RequireSA(form.Width <= display.Width && form.Height <= display.Height, section + ": ventana fuera del área.");
                    RequireSA(form.rows.Width <= form.viewport.ClientSize.Width, section + ": contenido fuera del visor.");
                    CheckWidthsSA(form.rows, section);
                    var first = DescendantsSB(form.rows).Where(c => c.CanSelect && c.TabStop).ToArray();
                    RequireSA(first.All(c => !string.IsNullOrEmpty(c.AccessibleName) || !string.IsNullOrEmpty(c.Text)),
                        section + ": control de teclado sin nombre");
                    if (first.Length != 0)
                    {
                        var chain = new HashSet<Control>();
                        for (var candidate = form.rows.GetNextControl(null, true); candidate != null; candidate = form.rows.GetNextControl(candidate, true))
                            RequireSA(chain.Add(candidate), section + ": orden Tab circular");
                        RequireSA(first.All(chain.Contains), section + ": control fuera del orden Tab");
                        RequireSA(form.rows.SelectNextControl(null, true, true, true, false), section + ": no se pudo navegar con Tab");
                        form.sections.Focus();
                        form.viewport.ResetScroll();
                    }
                    if (form.rows.Height > form.viewport.Height) { form.CheckScrollSA(); scrolled++; }
                    using (var bitmap = new System.Drawing.Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(System.Drawing.Point.Empty, bitmap.Size));
                        string name = string.Format("{0}-{1}-{2}x{3}-{4}.png", light ? "claro" : "oscuro", 100 * dpi / 96,
                            display.Width, display.Height, section.Replace(' ', '-'));
                        bitmap.Save(Path.Combine(output, name), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    count++;
                }
                form.Close();
            }
            using (var form = new Ajustes(options, true, config))
            {
                form.Show();
                form.sections.SelectedItem = "Dock";
                form.sections.SelectedItem = "Apariencia";
                form.backButton.PerformClick();
                RequireSA(form.title.Text == "Dock", "Atrás no devuelve a Dock.");
                form.forwardButton.PerformClick();
                RequireSA(form.title.Text == "Apariencia", "Adelante no devuelve a Apariencia.");
                form.search.Text = "Lanzador";
                RequireSA(form.sections.Items.Count < sectionNames.Length && form.title.Text == "Resultados", "Filtro de categorías.");
                form.search.Text = "zzqxv-no-existe";
                RequireSA(form.sections.Items.Count == 0 && form.rows.Controls.Cast<Control>().Any(c => c.Text == "Sin resultados"),
                    "Estado de búsqueda vacía.");
                form.search.Clear();
                RequireSA(form.sections.Items.Count == sectionNames.Length, "No se recuperaron las categorías.");
                var close = form.closeButton;
                form.minimizeButton.PerformClick();
                RequireSA(form.WindowState == FormWindowState.Minimized, "Minimizar.");
                form.WindowState = FormWindowState.Normal;
                close.PerformClick();
                RequireSA(form.IsDisposed, "Cerrar.");
            }
            report.WriteLine("{0} PNG, {1} páginas con rueda, búsqueda, atrás/adelante, minimizar y cerrar.", count, scrolled);
        }

        internal static bool CycleSA(IList<DockSetting> options, string config, bool alternate = false, bool light = false)
        {
            using (var form = new Ajustes(options, light, config))
            {
                form.Show();
                form.Activate();
                N.SetForegroundWindow(form.Handle);
                if (alternate && N.GetForegroundWindow() != form.Handle)
                {
                    uint pid;
                    uint own = N.GetWindowThreadProcessId(form.Handle, out pid);
                    uint other = N.GetWindowThreadProcessId(N.GetForegroundWindow(), out pid);
                    if (own != 0 && other != 0 && own != other && N.AttachThreadInput(own, other, true))
                        try { N.SetForegroundWindow(form.Handle); form.Activate(); }
                        finally { N.AttachThreadInput(own, other, false); }
                }
                if (alternate) Application.DoEvents();
                bool foreground = N.GetForegroundWindow() == form.Handle;
                foreach (var section in sectionNames)
                {
                    if (alternate) form.SetTheme(!form.lightTheme);
                    var previous = form.rows.Controls.Cast<Control>().ToArray();
                    string old = form.activeSection;
                    form.sections.SelectedItem = section;
                    if (old != section)
                        RequireSA(previous.All(item => item.IsDisposed), "Quedaron controles de " + old);
                    if (section != "Centro de Control") RequireSA(form.centerRenderer == null, "Quedó una vista previa viva.");
                    if (alternate) foreground &= N.GetForegroundWindow() == form.Handle;
                }
                form.Close();
                Application.DoEvents();
                RequireSA(form.IsDisposed && form.sectionJob == null, "Ajustes o una lectura siguió activa tras cerrar.");
                RequireSA(form.activeMotions == 0, "Quedaron timers de transición tras cerrar.");
                return foreground;
            }
        }
    }

    static class WinTapDryRun
    {
        internal static string Run()
        {
            const int left = 0x5B, right = 0x5C;
            var results = new List<string>();
            Action<string, int[], string, bool> check = (name, sequence, expected, eligible) =>
            {
                var state = new WinTapState();
                var observed = new List<string>();
                for (int i = 0; i < sequence.Length; i += 2)
                {
                    var key = sequence[i];
                    var result = state.Input(Math.Abs(key), key > 0, unchecked((uint)sequence[i + 1]), eligible);
                    if (result != WinTapState.Result.None) observed.Add(result.ToString());
                }
                string actual = string.Join(",", observed);
                if (actual != expected) throw new InvalidOperationException(name + ": " + actual + " != " + expected);
                results.Add(name + ": " + (actual.Length == 0 ? "sin acción" : actual));
            };
            check("Win", new[] { left, 0, -left, 120 }, "Tap", true);
            check("Win+E", new[] { left, 0, 0x45, 40, -0x45, 60, -left, 90 }, "Shortcut", true);
            check("Win mantenida", new[] { left, 0, -left, 501 }, "", true);
            check("Win, Win", new[] { left, 0, -left, 80, right, 170, -right, 250 }, "Tap,Tap", true);
            check("Win+tecla rápida", new[] { right, 0, 0x4C, 1, -right, 5, -0x4C, 6 }, "Shortcut", true);
            check("Autorrepetición", new[] { left, 0, left, 450, left, 490, -left, 510 }, "", true);
            check("Repetición corta", new[] { left, 0, left, 120, -left, 140 }, "Tap", true);
            check("Ambas Win", new[] { left, 0, right, 5, -left, 100, -right, 105 }, "Shortcut", true);
            check("Exclusión", new[] { left, 0, -left, 100 }, "", false);
            check("Desborde del reloj", new[] { right, -100, -right, 10 }, "Tap", true);
            var paused = new MediaMonitor.Track { Key = "sesión", Title = "Prueba", Artist = "Prueba", Position = 8 };
            var next = new MediaMonitor.Track { Key = paused.Key, Title = paused.Title, Artist = paused.Artist,
                Position = paused.Position, PositionStamp = 42 };
            if (!MediaMonitor.SamePausedTrack(paused, next) || MediaMonitor.SamePausedTrack(null, next))
                throw new InvalidOperationException("Entrega inicial o duplicada de multimedia.");
            next.Position++;
            if (MediaMonitor.SamePausedTrack(paused, next)) throw new InvalidOperationException("Se perdió un salto en pausa.");
            next.Position = paused.Position;
            next.Playing = true;
            if (MediaMonitor.SamePausedTrack(paused, next)) throw new InvalidOperationException("Se perdió la reanudación.");
            results.Add("Multimedia: pausa idéntica omitida; primera lectura, salto y reanudación conservados.");
            return string.Join(Environment.NewLine, results);
        }
    }

    partial class DockForm
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetGuiResources(IntPtr process, int flags);
        internal static void RunSettingsSA(string mode, string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var dock = new DockForm())
            using (var process = Process.GetCurrentProcess())
            {
                var opts = dock.SettingsList();
                string config = Path.Combine(Program.DataDir, "config.ini");
                if (mode == "controles") { Ajustes.RunControlsSB(config, report); return; }
                if (mode == "aj1") { Ajustes.RunAj1(opts, config, report); Ajustes.RunAj1Cycles(opts, config, report, process); return; }
                if (mode == "sb-validar") Ajustes.RunControlsSB(config, report);
                if (mode == "capturas" || mode == "sb-validar")
                {
                    Ajustes.RunCapturesSA(opts, config, Environment.GetEnvironmentVariable("MACDOCK_SA_CAPTURES"), report);
                    return;
                }
                int foreground = 0;
                for (int cycle = -4; cycle <= 60; cycle++)
                {
                    if (Ajustes.CycleSA(opts, config, mode == "ciclos-sb", mode == "ciclos-sb" && cycle % 2 == 0) && cycle > 0) foreground++;
                    if (cycle < 0 || cycle % 10 != 0) continue;
                    process.Refresh();
                    report.WriteLine("{0}: Private={1:F2} MiB H={2} GDI/USER={3}/{4}", cycle,
                        process.PrivateMemorySize64 / 1048576d, process.HandleCount, GetGuiResources(process.Handle, 0),
                        GetGuiResources(process.Handle, 1));
                }
                report.WriteLine("Primer plano: {0}/60.", foreground);
            }
        }

        // BH1: bateria de perifericos. Corpus sintetico para el modelo, capturas PNG,
        // ciclos de apertura y de conexion, y reposo de 3x60 s con y sin el grupo.
        internal static void RunBh1(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            {
                Action<bool, string> check = (ok, message) =>
                {
                    if (!ok) throw new InvalidOperationException("BH1: " + message);
                };
                string captures = Path.Combine(Environment.GetEnvironmentVariable("TEMP"), "opencode", "BH1", "capturas");
                Directory.CreateDirectory(captures);
                var clock = DateTime.Now;
                Color fondoClaro = Color.FromArgb(246, 246, 248), fondoOscuro = Color.FromArgb(32, 32, 36);
                Func<string, string, string, int?, bool?, DeviceBattery> dev =
                    (id, name, type, pct, chg) => new DeviceBattery(id, name, type, pct, null, chg, "BH1");
                Func<int, DeviceBattery[]> corpus = n =>
                {
                    var all = new DeviceBattery[]
                    {
                        dev("bh1-mouse", "Logitech MX Master 3S", "Rat\u00f3n", 85, true),
                        dev("bh1-keys", "MX Keys S", "Teclado", 45, false),
                        dev("bh1-audio", "WH-1000XM5", "Auriculares", 20, true),
                        dev("bh1-pad", "Xbox Wireless Controller", "Mando", 10, null),
                        dev("bh1-speaker", "Altavoz Bluetooth", "Altavoz", 0, false),
                        dev("bh1-dev", "Perif\u00e9rico Bluetooth", "Bluetooth", null, null)
                    };
                    var list = new List<DeviceBattery>();
                    for (int i = 0; i < n; i++) list.Add(all[i % all.Length]);
                    return list.ToArray();
                };
                Func<double[], double> median = values =>
                {
                    var copy = (double[])values.Clone();
                    Array.Sort(copy);
                    return copy[copy.Length / 2];
                };

                // ---- modelo ----
                var state = new PeripheralState();
                state.Apply(null, clock);
                check(state.Entries.Count == 0, "corpus de 0 dispositivos");
                foreach (int n in new[] { 1, 2, 3, 4, 6 })
                {
                    state.Clear();
                    state.Apply(corpus(n), clock);
                    check(state.Entries.Count == n, "corpus de " + n + " dispositivos");
                }
                state.Clear();
                string largo = new string('X', 110) + " Auriculares";
                state.Apply(new[] { dev("bh1-long", largo, "Auriculares", 42, null) }, clock);
                check(state.Entries[0].Name == largo && state.Entries[0].Glyph == DeviceGlyph.Headset, "nombre largo");
                state.Clear();
                state.Apply(new[] { dev("isla-sistema", "Bater\u00eda del equipo", "Equipo", 90, null),
                    dev("bh1-x", "MX Keys", "Teclado", 45, null) }, clock);
                check(state.Entries.Count == 1 && state.Entries[0].Id == "bh1-x", "bater\u00eda principal excluida");
                state.Clear();
                state.Apply(new[] { dev("g1", "Rat\u00f3n", "Rat\u00f3n", 10, null), dev("g2", "Teclado", "Teclado", 10, null),
                    dev("g3", "Auriculares", "Auriculares", 10, null), dev("g4", "Mando", "Mando", 10, null),
                    dev("g5", "Altavoz", "Altavoz", 10, null), dev("g6", "Perif\u00e9rico", "Bluetooth", 10, null) }, clock);
                check(state.Entries[0].Glyph == DeviceGlyph.Mouse && state.Entries[1].Glyph == DeviceGlyph.Keyboard &&
                    state.Entries[2].Glyph == DeviceGlyph.Headset && state.Entries[3].Glyph == DeviceGlyph.Gamepad &&
                    state.Entries[4].Glyph == DeviceGlyph.Speaker && state.Entries[5].Glyph == DeviceGlyph.Device, "iconos por tipo");

                check(PeripheralRing.AutoColor(5, true) == PeripheralRing.AutoColor(10, true), "rojo hasta 10 %");
                check(PeripheralRing.AutoColor(11, true) == PeripheralRing.AutoColor(20, true) &&
                    PeripheralRing.AutoColor(11, true) != PeripheralRing.AutoColor(10, true), "\u00e1mbar 11-20 %");
                check(PeripheralRing.AutoColor(21, true) == PeripheralRing.AutoColor(100, true) &&
                    PeripheralRing.AutoColor(21, true) != PeripheralRing.AutoColor(20, true), "verde desde 21 %");
                check(PeripheralRing.AutoColor(null, true) != PeripheralRing.AutoColor(0, true), "desconocido no es 0 %");
                foreach (var color in PeripheralRing.Palette)
                    check(PeripheralRing.Contrast(color, fondoClaro) >= 3.0 && PeripheralRing.Contrast(color, fondoOscuro) >= 3.0,
                        "contraste de color personalizado");
                foreach (bool light in new[] { true, false })
                {
                    var fondo = light ? fondoClaro : fondoOscuro;
                    foreach (int pct in new[] { 0, 10, 11, 20, 21, 100 })
                        check(PeripheralRing.Contrast(PeripheralRing.AutoColor(pct, light), fondo) >= 3.0, "contraste autom\u00e1tico");
                }

                state.Clear();
                state.Apply(new[] { dev("c1", "WH-1000XM5", "Auriculares", 60, true), dev("c2", "MX Keys", "Teclado", 60, false),
                    dev("c3", "Xbox", "Mando", 60, null) }, clock);
                check(state.Entries[0].StatusText(clock, true).Contains("Cargando"), "cargando s\u00ed");
                check(!state.Entries[1].StatusText(clock, true).Contains("Cargando") && !state.Entries[2].StatusText(clock, true).Contains("Cargando"),
                    "cargando no y desconocido");
                check(state.Entries[2].Percent == 60, "cargar desconocido no cambia el porcentaje");
                state.Clear();
                state.Apply(new[] { dev("n1", "MX Keys", "Teclado", null, null) }, clock);
                check(state.Entries[0].DisplayPercent(clock) == null && !state.Entries[0].StatusText(clock, true).Contains("0 %"),
                    "porcentaje desconocido");

                state.Clear();
                state.Apply(new[] { dev("s1", "MX Keys", "Teclado", 45, false) }, clock);
                check(!state.Entries[0].Stale(clock) && state.Entries[0].DisplayPercent(clock) == 45, "lectura actual");
                check(!state.Entries[0].Stale(clock.AddMinutes(4)), "actual hasta 5 min");
                state.Apply(new DeviceBattery[0], clock.AddMinutes(1));
                check(state.Entries[0].Stale(clock.AddMinutes(1)) && state.Entries[0].DisplayPercent(clock.AddMinutes(1)) == 45 &&
                    state.Entries[0].StatusText(clock.AddMinutes(1), true).Contains("ltima lectura hace"), "consulta fallida conserva lectura y la marca obsoleta");
                check(state.Entries[0].StatusText(clock.AddMinutes(10), true).Contains("hace 10 min"), "obsoleto con minutos");
                check(state.Entries[0].DisplayPercent(clock.AddMinutes(31)) == null &&
                    state.Entries[0].StatusText(clock.AddMinutes(31), true) == "Sin lectura", "caducado tras 30 min");
                check(state.NeedsRepaint(clock.AddMinutes(32)), "repintado al caducar");

                // ---- dibujo ----
                var demo = new PeripheralEntry[]
                {
                    new PeripheralEntry { Id = "d1", Name = "MX Master 3S", Glyph = DeviceGlyph.Mouse, Percent = 85, Charging = false, LastSeen = clock, Connected = true },
                    new PeripheralEntry { Id = "d2", Name = "WH-1000XM5", Glyph = DeviceGlyph.Headset, Percent = 60, Charging = true, LastSeen = clock, Connected = true },
                    new PeripheralEntry { Id = "d3", Name = "MX Keys", Glyph = DeviceGlyph.Keyboard, Percent = 45, Charging = null, LastSeen = clock.AddMinutes(-10), Connected = false },
                    new PeripheralEntry { Id = "d4", Name = "Xbox", Glyph = DeviceGlyph.Gamepad, Percent = 20, Charging = null, LastSeen = clock.AddMinutes(-31), Connected = false }
                };
                Func<float, bool, int, Bitmap> rings = (scale, light, shape) =>
                {
                    int size = (int)Math.Round(40 * scale), gap = (int)Math.Round(10 * scale);
                    var bmp = new Bitmap(demo.Length * (size + gap) + gap, size + 2 * gap);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.Clear(light ? fondoClaro : fondoOscuro);
                        for (int i = 0; i < demo.Length; i++)
                            PeripheralRing.Paint(g, new RectangleF(gap + i * (size + gap), gap, size, size), demo[i], clock,
                                light, shape, 0, demo[i].Stale(clock));
                    }
                    return bmp;
                };
                foreach (int dpi in new[] { 100, 125, 150 })
                    foreach (bool light in new[] { true, false })
                        foreach (int shape in new[] { 0, 1 })
                        {
                            string name = "anillos-" + dpi + (light ? "-claro-" : "-oscuro-") + (shape == 0 ? "270" : "360") + ".png";
                            using (var bmp = rings(dpi / 100f, light, shape))
                                bmp.Save(Path.Combine(captures, name), System.Drawing.Imaging.ImageFormat.Png);
                        }

                var glyphs = new[] { DeviceGlyph.Speaker, DeviceGlyph.Headset, DeviceGlyph.Wifi, DeviceGlyph.Keyboard,
                    DeviceGlyph.Mouse, DeviceGlyph.Device, DeviceGlyph.Gamepad };
                Action<bool> glyphStrip = light =>
                {
                    int size = 40, gap = 10;
                    using (var bmp = new Bitmap(glyphs.Length * (size + gap) + gap, size + 2 * gap))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.Clear(light ? fondoClaro : fondoOscuro);
                        for (int i = 0; i < glyphs.Length; i++)
                        {
                            var entry = new PeripheralEntry { Id = "g" + i, Name = "x", Glyph = glyphs[i], Percent = 40 + i * 8,
                                Charging = i == 1, LastSeen = clock, Connected = true };
                            PeripheralRing.Paint(g, new RectangleF(gap + i * (size + gap), gap, size, size), entry, clock, light, 0, 0, false);
                        }
                        bmp.Save(Path.Combine(captures, light ? "iconos-claro.png" : "iconos-oscuro.png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                    }
                };
                glyphStrip(true); glyphStrip(false);

                Action<bool> paletteStrip = light =>
                {
                    int d = 28, gap = 8;
                    var colors = new List<Color> { Color.Empty };
                    colors.AddRange(PeripheralRing.Palette);
                    using (var bmp = new Bitmap(colors.Count * (d + gap) + gap, d + 2 * gap))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.Clear(light ? fondoClaro : fondoOscuro);
                        for (int i = 0; i < colors.Count; i++)
                        {
                            var r = new RectangleF(gap + i * (d + gap), gap, d, d);
                            if (colors[i].IsEmpty)
                            {
                                using (var green = new Pen(PeripheralRing.AutoColor(100, light), 4f))
                                using (var amber = new Pen(PeripheralRing.AutoColor(15, light), 4f))
                                using (var red = new Pen(PeripheralRing.AutoColor(5, light), 4f))
                                {
                                    g.DrawArc(green, r, -90, 120); g.DrawArc(amber, r, 30, 120); g.DrawArc(red, r, 150, 120);
                                }
                            }
                            else using (var fill = new SolidBrush(colors[i])) g.FillEllipse(fill, r);
                        }
                        bmp.Save(Path.Combine(captures, light ? "paleta-claro.png" : "paleta-oscuro.png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                    }
                };
                paletteStrip(true); paletteStrip(false);

                long[] ringTicks = new long[240];
                using (var bmp = new Bitmap(120, 120))
                using (var g = Graphics.FromImage(bmp))
                {
                    var rect = new RectangleF(10, 10, 40, 40);
                    for (int i = 0; i < ringTicks.Length; i++)
                    {
                        long started = Stopwatch.GetTimestamp();
                        PeripheralRing.Paint(g, rect, demo[i % demo.Length], clock, (i & 2) == 0, i & 1, i % 9, false);
                        ringTicks[i] = Stopwatch.GetTimestamp() - started;
                    }
                }
                Array.Sort(ringTicks);
                double ringP95 = 1000.0 * ringTicks[(int)(ringTicks.Length * 0.95)] / Stopwatch.Frequency;
                check(ringP95 <= 2.0, "anillo p95 <= 2 ms");
                report.WriteLine("Modelo: corpus 0/1/2/3/4/6, iconos, umbrales, desconocido, obsoleto y caducado verificados.");
                report.WriteLine("Dibujo: anillo p95={0:F3} ms (l\u00edmite 2 ms).", ringP95);

                // ---- popup: capturas, p95 y 60 aperturas ----
                state.Clear();
                state.Apply(corpus(6), clock);
                var area = Screen.PrimaryScreen.WorkingArea;
                var anchor = new Point(area.Left + area.Width / 2, area.Bottom - 60);
                Func<bool, PeripheralPopup> makePopup = light =>
                    new PeripheralPopup(1.25f, light, anchor, area, state.Entries, 0, 0, true);
                foreach (bool light in new[] { true, false })
                {
                    using (var popup = makePopup(light))
                    {
                        using (var bmp = new Bitmap(Math.Max(8, popup.Width), Math.Max(8, popup.Height)))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            popup.PaintContent(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
                            bmp.Save(Path.Combine(captures, light ? "popup-claro.png" : "popup-oscuro.png"),
                                System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
                long[] coldTicks = new long[60];
                long[] warmTicks = new long[100];
                using (var popup = new PeripheralPopup(1f, true, anchor, area, state.Entries, 0, 0, true))
                using (var bmp = new Bitmap(Math.Max(8, popup.Width), Math.Max(8, popup.Height)))
                using (var g = Graphics.FromImage(bmp))
                {
                    var full = new Rectangle(0, 0, bmp.Width, bmp.Height);
                    for (int i = 0; i < coldTicks.Length; i++)
                    {
                        popup.SetEntries(state.Entries);   // invalida la cache: composicion completa
                        long started = Stopwatch.GetTimestamp();
                        popup.PaintContent(g, full);
                        coldTicks[i] = Stopwatch.GetTimestamp() - started;
                    }
                    for (int i = 0; i < warmTicks.Length; i++)
                    {
                        long started = Stopwatch.GetTimestamp();
                        popup.PaintContent(g, full);
                        warmTicks[i] = Stopwatch.GetTimestamp() - started;
                    }
                }
                Array.Sort(coldTicks);
                Array.Sort(warmTicks);
                double coldP95 = 1000.0 * coldTicks[(int)(coldTicks.Length * 0.95)] / Stopwatch.Frequency;
                double popupP95 = 1000.0 * warmTicks[(int)(warmTicks.Length * 0.95)] / Stopwatch.Frequency;
                report.WriteLine("Dibujo: popup p95={0:F3} ms (composici\u00f3n completa {1:F3} ms, l\u00edmite 8 ms, 6 filas).",
                    popupP95, coldP95);
                check(popupP95 <= 8.0 && coldP95 <= 8.0, "popup p95 <= 8 ms");

                Action<string> snapshot = label =>
                {
                    process.Refresh();
                    report.WriteLine("{0}: Private={1:F2} MiB H={2} GDI/USER={3}/{4}", label,
                        process.PrivateMemorySize64 / 1048576.0, process.HandleCount,
                        GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                };
                var popPriv = new double[7];
                var popHandles = new int[7];
                // El monton de .NET crece hasta su meseta con las primeras ventanas: se
                // calienta con 120 ciclos y luego se miden 60 mas.
                for (int i = 0; i < 120; i++) { using (var popup = makePopup(i % 2 == 0)) { popup.Show(); Application.DoEvents(); popup.Close(); } }
                process.Refresh();
                long privateStart = process.PrivateMemorySize64;
                int handleStart = process.HandleCount;
                int gdiStart = GetGuiResources(process.Handle, 0);
                int userStart = GetGuiResources(process.Handle, 1);
                popPriv[0] = privateStart / 1048576.0; popHandles[0] = handleStart;
                snapshot("Popup 0");
                for (int i = 0; i < 60; i++)
                {
                    using (var popup = makePopup(i % 2 == 0)) { popup.Show(); Application.DoEvents(); popup.Close(); }
                    if (i % 10 != 9) continue;
                    process.Refresh();
                    int k = (i + 1) / 10;
                    popPriv[k] = process.PrivateMemorySize64 / 1048576.0;
                    popHandles[k] = process.HandleCount;
                    snapshot("Popup " + (i + 1));
                }
                process.Refresh();
                // Sube y se estabiliza no es fuga: se exige que el segundo tramo no crezca.
                double popSegunda = popPriv[6] - popPriv[3];
                check(popPriv[6] - popPriv[0] <= 3.0, "popup: Private +3 MiB");
                check(popSegunda <= 1.0, "popup: sin crecimiento lineal");
                check(popHandles[6] - popHandles[0] <= 10, "popup: handles acotados");
                check(popHandles[6] - popHandles[3] <= 4, "popup: handles sin crecimiento lineal");
                check(GetGuiResources(process.Handle, 0) - gdiStart <= 4 && GetGuiResources(process.Handle, 1) - userStart <= 4, "popup: GDI/USER");
                report.WriteLine("Popup: 60 aperturas tras 120 de calentamiento: Private {0:F2} -> {1:F2} MiB; tramo 30-60 {2:+0.00;-0.00} MiB; handles {3} -> {4}.",
                    popPriv[0], popPriv[6], popSegunda, popHandles[0], popHandles[6]);

                // 60 conexiones y desconexiones con el popup abierto.
                state.Clear();
                state.Apply(corpus(4), clock);
                using (var popup = makePopup(true))
                {
                    popup.Show(); Application.DoEvents();
                    process.Refresh();
                    long before = process.PrivateMemorySize64;
                    int handles = process.HandleCount;
                    for (int i = 0; i <= 60; i++)
                    {
                        state.Apply(i % 2 == 0 ? corpus(4) : corpus(3), clock.AddSeconds(i * 10));
                        popup.SetEntries(state.Entries);
                        popup.Invalidate();
                        Application.DoEvents();
                        if (i % 20 == 0) snapshot("Conexiones " + i);
                    }
                    process.Refresh();
                    check(state.Entries.Count == 4, "conexiones: el desconectado se conserva");
                    check(process.PrivateMemorySize64 - before <= 1572864, "conexiones: Private +1,5 MiB");
                    check(process.HandleCount - handles <= 4, "conexiones: handles");
                    popup.Close();
                }

                // ---- grupo en el Dock ----
                int timerFields = typeof(DockForm).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                    .Count(f => typeof(System.Windows.Forms.Timer).IsAssignableFrom(f.FieldType));
                using (var dock = new DockForm())
                {
                    dock.cfg.BatteryHub = true;
                    dock.cfg.PerifericosDock = true;
                    dock.cfg.PerifericosPorcentaje = true;
                    dock.cfg.PerifericosForma = 0;
                    dock.cfg.PerifericosColor = 0;
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(corpus(4), clock);
                    dock.s = 1.25f;
                    dock.light = true;
                    File.WriteAllText(dock.orderFile, "");
                    dock.BuildItems();
                    dock.cfg.PerifericosLado = 0;
                    dock.Compose(); dock.Relayout();
                    check(dock.all[0].Kind == Kind.Peripheral, "grupo a la izquierda");
                    check(dock.peripheralItem.W == dock.PeripheralSlot(), "ancho del grupo");
                    dock.cfg.Magnify = true;
                    dock.DoLayout(dock.all[dock.all.Count - 2].Cx, 1f);
                    check(dock.peripheralItem.Scale == 1f && dock.peripheralItem.W == dock.PeripheralSlot(), "independiente de la lupa");
                    Action<string> strip = name =>
                    {
                        int w = Math.Max(8, (int)Math.Ceiling(dock.PeripheralSlot()));
                        int h = Math.Max(8, (int)Math.Ceiling(dock.BarH));
                        float x = dock.peripheralItem.X;
                        using (var bmp = new Bitmap(w, h))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.Clear(dock.light ? fondoClaro : fondoOscuro);
                            dock.peripheralItem.X = 0;
                            dock.DrawPeripherals(g, dock.peripheralItem, 0);
                            bmp.Save(Path.Combine(captures, name), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        dock.peripheralItem.X = x;
                    };
                    strip("dock-izquierda.png");
                    dock.cfg.PerifericosLado = 1; dock.Compose(); dock.Relayout();
                    check(dock.all[dock.all.Count - 1].Kind == Kind.Peripheral, "grupo a la derecha");
                    strip("dock-derecha.png");
                    dock.cfg.PerifericosForma = 1; strip("dock-360-derecha.png");
                    dock.s = 1.5f; dock.light = false; dock.Relayout(); strip("dock-150-oscuro.png");
                    dock.cfg.PerifericosPorcentaje = false; dock.cfg.PerifericosForma = 0; dock.Relayout(); strip("dock-sin-porcentaje.png");
                    var muchos = new List<DeviceBattery>();
                    for (int i = 0; i < 40; i++) muchos.Add(dev("muchos" + i, "Perif\u00e9rico " + i, "Rat\u00f3n", i, null));
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(muchos, clock);
                    dock.Compose(); dock.Relayout();
                    check(dock.peripheralItem.W <= Screen.PrimaryScreen.Bounds.Width * 0.6f + 2, "grupo acotado al ancho de pantalla");
                    using (var popup = new PeripheralPopup(1f, dock.light, anchor, area, dock.peripheralState.Entries, 0, 0, true))
                        check(popup.Height <= area.Height, "popup con 40 perif\u00e9ricos cabe en pantalla");
                    dock.cfg.PerifericosDock = false; dock.Compose();
                    check(dock.peripheralItem == null && dock.all.Count > 0, "grupo oculto al desactivar");
                    dock.cfg.BatteryHub = false; dock.cfg.PerifericosDock = true; dock.Compose();
                    check(dock.peripheralItem == null, "grupo oculto sin fuente de datos");
                }
                report.WriteLine("Dock: lados, 270/360, 3 DPI, claro/oscuro, sin porcentaje y sin lupa; timers del Dock={0}.", timerFields);                // ---- fuente de datos ----
                var scanClock = Stopwatch.StartNew();
                int readings = 0;
                try
                {
                    foreach (var reading in new PnpBatteryProvider().Scan())
                    {
                        if (reading == null) continue;
                        readings++;
                        report.WriteLine("Fuente: {0} ({1}) {2}", reading.Nombre, reading.Tipo,
                            reading.Porcentaje.HasValue ? reading.Porcentaje.Value + " %" : "sin lectura");
                    }
                }
                catch (Exception ex) { report.WriteLine("Fuente: " + ex.Message); }
                report.WriteLine("Fuente de datos: {0} lecturas reales en {1:F0} ms (sin dibujo).", readings, scanClock.Elapsed.TotalMilliseconds);

                // ---- reposo 3x60 s con y sin perifericos ----
                using (var dock = new DockForm())
                {
                    dock.cfg.AutoHide = false;
                    dock.cfg.ReserveSpace = false;
                    dock.cfg.HotCorners = false;
                    dock.cfg.MenuBar = false;
                    dock.cfg.Diagnostico = false;
                    dock.cfg.Isla = false;
                    dock.cfg.DesktopMenu = false;
                    dock.cfg.SpotlightKey = false;
                    dock.cfg.VolumeHud = false;
                    dock.cfg.QuickLookExplorer = false;
                    dock.cfg.LanzadorTeclaWin = false;
                    dock.cfg.BatteryHub = true;
                    dock.cfg.PerifericosDock = true;
                    dock.cfg.PerifericosPorcentaje = true;
                    dock.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(1500);
                    Application.DoEvents();
                    dock.SetBatteryHub(false);
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(corpus(4), DateTime.Now);
                    dock.Compose(); dock.Relayout(); dock.Render();
                    // Calentamiento de 2 min con el grupo visible: el monton de .NET crece
                    // hasta su meseta y no se confunde con una fuga del grupo.
                    var warm = Stopwatch.StartNew();
                    while (warm.ElapsedMilliseconds < 120000)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(250);
                    }
                    dock.cfg.PerifericosDock = false;
                    dock.Compose(); dock.Relayout(); dock.Render();
                    Func<string, double[]> measure = label =>
                    {
                        int renders = dock.renderCount;
                        var rest = RestWindow(process, report, label, median);
                        report.WriteLine("{0}: composiciones={1} en 3 min.", label, dock.renderCount - renders);
                        return rest;
                    };
                    var off = measure("Reposo sin perif\u00e9ricos");
                    dock.cfg.PerifericosDock = true;
                    dock.Compose(); dock.Relayout(); dock.Render();
                    var on = measure("Reposo con perif\u00e9ricos");
                    report.WriteLine("Reposo (mediana de 3x60 s): con perif\u00e9ricos Private={0:F2} MiB CPU={1:F3} %; sin Private={2:F2} MiB CPU={3:F3} %.",
                        on[1], on[0], off[1], off[0]);
                    report.WriteLine("Reposo: diferencia Private {0:+0.00;-0.00} MiB, CPU {1:+0.000;-0.000} pp (l\u00edmites 1 MiB y 0,1 pp).",
                        on[1] - off[1], on[0] - off[0]);
                    check(on[1] - off[1] <= 1.0, "reposo: Private +1 MiB");
                    check(on[0] - off[0] <= 0.1, "reposo: CPU +0,1 pp");
                    dock.Close();
                }

                report.WriteLine("Capturas: " + captures);
                report.WriteLine("BH1 correcto.");
            }
        }

        // BH1-B: anillos en la isla y en los Centros, con capturas, pintura, ciclos y reposo.
        // BH1-R: cierre de perifericos. Limite de anillos, resumen +N, orden y ocultos.
        internal static void RunBh1R(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            {
                Action<bool, string> check = (ok, message) =>
                {
                    if (!ok) throw new InvalidOperationException("BH1-R: " + message);
                };
                DateTime clock = DateTime.Now;
                Func<string, string, string, int?, bool?, DeviceBattery> dev =
                    (id, name, type, pct, chg) => new DeviceBattery(id, name, type, pct, null, chg, "BH1R");
                using (var dock = new DockForm())
                {
                    dock.cfg.BatteryHub = true;
                    dock.cfg.PerifericosDock = true;
                    dock.s = 1.25f; dock.light = true;
                    File.WriteAllText(dock.orderFile, "");
                    dock.BuildItems();
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(new[]
                    {
                        dev("r-c", "Teclado C", "Teclado", 50, null),
                        dev("r-a", "Rat\u00f3n A", "Rat\u00f3n", 80, null),
                        dev("r-b", "Auriculares B", "Auriculares", 30, null)
                    }, clock);
                    dock.Compose(); dock.Relayout();
                    check(dock.PeripheralCount() == 3 && dock.PeripheralMore == 0, "tres anillos sin resumen");
                    check(dock.peripheralVisible[0].Name == "Auriculares B", "orden por nombre");

                    // un desconectado va despues de los vigentes
                    dock.peripheralState.Apply(new[] { dev("r-b", "Auriculares B", "Auriculares", 30, null) }, clock);
                    dock.Compose();
                    check(dock.peripheralVisible[0].Id == "r-b", "vigente primero");
                    check(dock.peripheralVisible.Count == 3, "desconectados se conservan");

                    var many = new List<DeviceBattery>();
                    for (int i = 0; i < 40; i++)
                        many.Add(dev("r" + i.ToString("00"), "Perif\u00e9rico " + i.ToString("00"), "Rat\u00f3n", i, null));
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(many, clock);
                    dock.Compose(); dock.Relayout();
                    check(dock.PeripheralCount() == 3, "anillos limitados a tres");
                    check(dock.PeripheralMore > 0, "resumen +N con 40");
                    check(dock.peripheralVisible.Count == 40, "el modelo sigue completo");
                    check(dock.peripheralVisible[0].Name == "Perif\u00e9rico 00", "orden por nombre con 40");

                    // ocultar un periferico lo saca del Dock pero no del modelo
                    dock.cfg.SetBatteryName("r00", "");
                    dock.Compose(); dock.Relayout();
                    check(dock.peripheralVisible.Count == 39 && dock.peripheralState.Entries.Count == 40, "oculto fuera de visibles");
                    bool hiddenGone = true;
                    foreach (var e in dock.peripheralVisible) if (e.Id == "r00") hiddenGone = false;
                    check(hiddenGone, "oculto no dibujado");
                    check(dock.cfg.HasHiddenPeripherals, "oculto detectable");
                    dock.cfg.UnhidePeripherals();
                    dock.Compose(); dock.Relayout();
                    check(!dock.cfg.HasHiddenPeripherals && dock.peripheralVisible.Count == 40, "mostrar ocultos restaura");

                    // la seleccion del cuadro sigue al dispositivo cuando cambia el orden
                    using (var popup = new PeripheralPopup(1f, true, new Point(600, 800), new Rectangle(0, 0, 1920, 1080),
                        dock.peripheralVisible, 0, 0, true))
                    {
                        string first = popup.SelectedId;
                        var reordered = new List<PeripheralEntry>(dock.peripheralVisible);
                        reordered.Reverse();
                        popup.SetEntries(reordered);
                        check(first != null && popup.SelectedId == first, "seleccion sigue al dispositivo");
                    }

                    // recursos: 2000 anillos no crean pinceles ni handles GDI nuevos
                    int gdi0 = GetGuiResources(process.Handle, 0);
                    using (var bmp = new Bitmap(64, 64))
                    using (var g = Graphics.FromImage(bmp))
                        for (int i = 0; i < 2000; i++)
                            PeripheralRing.Paint(g, new RectangleF(2, 2, 44, 44), dock.peripheralVisible[0], clock,
                                i % 2 == 0, i % 2, i % 9, i % 3 == 0);
                    check(PeripheralRing.CachedPens <= 40, "pinceles acotados");
                    check(GetGuiResources(process.Handle, 0) - gdi0 <= 4, "anillos sin GDI nuevos");
                }
                report.WriteLine("BH1-R: tres anillos, resumen +N, orden estable y ocultos.");
            }
        }
        // BH1-C: el cuadro con mas filas de las que caben se recorre entero (rueda, flechas,
        // AvPag/RePag, Inicio, Fin) y los anillos con carga no crean pinceles por fotograma.
        internal static void RunBh1C(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            {
                Action<bool, string> check = (ok, message) =>
                {
                    if (!ok) throw new InvalidOperationException("BH1-C: " + message);
                };
                string captures = Path.Combine(Environment.GetEnvironmentVariable("TEMP"), "opencode", "BH1", "capturas");
                Directory.CreateDirectory(captures);
                var clock = DateTime.Now;
                Func<string, string, string, int?, bool?, DeviceBattery> dev =
                    (id, name, type, pct, chg) => new DeviceBattery(id, name, type, pct, null, chg, "BH1C");
                var many = new List<DeviceBattery>();
                for (int i = 0; i < 40; i++)
                    many.Add(dev("c" + i.ToString("00"), "Perif\u00e9rico " + i.ToString("00"),
                        i % 2 == 0 ? "Rat\u00f3n" : "Auriculares", i, i % 3 == 0));
                var state = new PeripheralState();
                state.Apply(many, clock);
                var area = Screen.PrimaryScreen.WorkingArea;
                var anchor = new Point(area.Left + area.Width / 2, area.Bottom - 60);
                var keys = typeof(PeripheralPopup).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                var wheel = typeof(PeripheralPopup).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic);
                check(keys != null && wheel != null, "manejadores del cuadro");
                using (var popup = new PeripheralPopup(1f, true, anchor, area, state.Entries, 0, 0, true))
                {
                    check(popup.Height <= area.Height, "40 filas caben en pantalla");
                    check(popup.VisibleRows < 40 && popup.SelectedId == "c00", "seleccion inicial");
                    keys.Invoke(popup, new object[] { new KeyEventArgs(Keys.End) });
                    check(popup.SelectedId == "c39", "Fin llega al ultimo");
                    check(popup.ScrollTop == 40 - popup.VisibleRows, "Fin desplaza hasta el final");
                    keys.Invoke(popup, new object[] { new KeyEventArgs(Keys.PageUp) });
                    check(popup.SelectedId == "c" + (39 - popup.VisibleRows).ToString("00"), "RePag");
                    keys.Invoke(popup, new object[] { new KeyEventArgs(Keys.Home) });
                    check(popup.SelectedId == "c00" && popup.ScrollTop == 0, "Inicio");
                    popup.SelectEntry("c25");
                    check(popup.SelectedId == "c25" && popup.ScrollTop <= 25 && 25 < popup.ScrollTop + popup.VisibleRows,
                        "seleccionar mantiene la fila visible");
                    int before = popup.ScrollTop;
                    wheel.Invoke(popup, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, 120) });
                    check(popup.ScrollTop == Math.Max(0, before - 1), "rueda arriba");
                    wheel.Invoke(popup, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, -120) });
                    check(popup.ScrollTop == before, "rueda abajo");
                    using (var bmp = new Bitmap(Math.Max(8, popup.Width), Math.Max(8, popup.Height)))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        popup.PaintContent(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
                        bmp.Save(Path.Combine(captures, "popup-desplazado.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    report.WriteLine("Cuadro: 40 filas, {0} visibles, Inicio/Fin/RePag y rueda verificados.", popup.VisibleRows);
                }
                var few = new PeripheralState();
                few.Apply(many.GetRange(0, 3), clock);
                using (var popup = new PeripheralPopup(1f, true, anchor, area, state.Entries, 0, 0, true))
                {
                    popup.SetEntries(few.Entries);
                    check(popup.ScrollTop == 0 && popup.SelectedId == "c00" && popup.Height < area.Height, "menos filas reinician el desplazamiento");
                }

                // 2000 anillos, un tercio con rayo de carga: pinceles y GDI acotados.
                PeripheralRing.BoltAllocations = 0;
                int gdi0 = GetGuiResources(process.Handle, 0);
                using (var bmp = new Bitmap(64, 64))
                using (var g = Graphics.FromImage(bmp))
                    for (int i = 0; i < 2000; i++)
                        PeripheralRing.Paint(g, new RectangleF(2, 2, 44, 44), state.Entries[i % 40], clock,
                            i % 2 == 0, i % 2, i % 9, i % 3 == 0);
                check(GetGuiResources(process.Handle, 0) - gdi0 <= 4, "anillos con carga sin GDI nuevos");
                check(PeripheralRing.CachedPens <= 40, "pinceles acotados");
                check(PeripheralRing.BoltAllocations <= 16, "rayos sin pinceles nuevos por fotograma");
                report.WriteLine("Recursos: 2000 anillos con carga, pinceles cacheados={0}, creaciones del rayo={1}, GDI +{2}.",
                    PeripheralRing.CachedPens, PeripheralRing.BoltAllocations, GetGuiResources(process.Handle, 0) - gdi0);
                report.WriteLine("BH1-C correcto. Capturas: " + captures);
            }
        }

        // PERF4: desglose de Private por componente, con la ventana real y el bucle de mensajes.
        // Reposo: tres ventanas de 60 s. Cada ventana promedia el tiempo de CPU del proceso, asi
        // que la cuantizacion de 15,625 ms queda en 0,026 pp, por debajo del limite de 0,1 pp de
        // la regla de medida. Devuelve { CPU, Private }.
        static double[] RestWindow(Process process, TextWriter report, string label, Func<double[], double> median)
        {
            var cpu = new double[3];
            var priv = new double[3];
            for (int i = 0; i < 3; i++)
            {
                process.Refresh();
                var cpuStart = process.TotalProcessorTime;
                var watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 60000)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(100);
                }
                watch.Stop();
                process.Refresh();
                cpu[i] = 100.0 * (process.TotalProcessorTime - cpuStart).TotalSeconds / Math.Max(0.001, watch.Elapsed.TotalSeconds);
                priv[i] = process.PrivateMemorySize64 / 1048576.0;
                report.WriteLine("{0} {1}: Private={2:F2} MiB CPU={3:F3} %.", label, i + 1, priv[i], cpu[i]);
            }
            return new[] { median(cpu), median(priv) };
        }

        internal static void RunPerf4Mem(string output)
        {
            var boot = Stopwatch.StartNew();
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            using (var dock = new DockForm())
            {
                Func<double[], double> median = values =>
                {
                    var copy = (double[])values.Clone(); Array.Sort(copy); return copy[copy.Length / 2];
                };
                dock.cfg.AutoHide = false; dock.cfg.ReserveSpace = false; dock.cfg.HotCorners = false;
                dock.cfg.MenuBar = false; dock.cfg.Diagnostico = false;
                dock.cfg.Isla = false; dock.cfg.BatteryHub = false;
                dock.cfg.PerifericosDock = false; dock.cfg.PerifericosIsla = false;
                dock.cfg.DesktopMenu = false; dock.cfg.SpotlightKey = false;
                dock.cfg.VolumeHud = false; dock.cfg.QuickLookExplorer = false;
                dock.cfg.LanzadorTeclaWin = false; dock.cfg.VistaPrevia = false;
                dock.Show();
                Application.DoEvents();
                boot.Stop();
                report.WriteLine("Arranque hasta la primera ventana del Dock: {0} ms.", boot.ElapsedMilliseconds);
                System.Threading.Thread.Sleep(1500);
                Application.DoEvents();
                Func<string, double[]> measure = label =>
                {
                    var warm = Stopwatch.StartNew();
                    while (warm.ElapsedMilliseconds < 5000) { Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                    var sample = RestWindow(process, report, label, median);
                    report.WriteLine("{0}: Private={1:F2} MiB WS={2:F2} MiB CPU={3:F3} % (mediana 3x60 s); handles={4} GDI/USER={5}/{6}",
                        label, sample[1], process.WorkingSet64 / 1048576.0, sample[0], process.HandleCount,
                        GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    return new[] { sample[1], sample[0] };
                };

                var rows = new List<string[]>();
                var baseRow = measure("Base (Dock)");
                rows.Add(new[] { "Base (Dock, sin Isla/Centro/Lanzador)", baseRow[0].ToString("F2") });

                dock.cfg.Isla = true;
                dock.SetIsland(true);
                dock.UpdatePeripheralPanel();
                var isla = measure("+Isla");
                rows.Add(new[] { "+Isla", isla[0].ToString("F2") });

                dock.cfg.BatteryHub = true;
                dock.cfg.PerifericosDock = true;
                dock.cfg.PerifericosIsla = true;
                dock.cfg.PerifericosPorcentaje = true;
                dock.SetBatteryHub(true);
                var state = new PeripheralState();
                var corpus = new List<DeviceBattery>();
                for (int i = 0; i < 4; i++)
                    corpus.Add(new DeviceBattery("p4-" + i, "Auriculares " + (i + 1), "audio", 80 - i * 15, null, false, "PERF4"));
                state.Apply(corpus, DateTime.Now);
                dock.peripheralState.Clear();
                dock.peripheralState.Apply(corpus, DateTime.Now);
                dock.UpdatePeripheralPanel();
                dock.Compose(); dock.Relayout(); dock.Render();
                var periph = measure("+Perifericos (Dock/Isla)");
                rows.Add(new[] { "+Perifericos (Dock/Isla)", periph[0].ToString("F2") });

                SystemActions.OpenControlCenter(dock.s, dock.light, new Point(240, 240), Screen.PrimaryScreen.WorkingArea, delegate { });
                Application.DoEvents();
                System.Threading.Thread.Sleep(2500);
                Application.DoEvents();
                if (ControlCenter.Current != null) { ControlCenter.Current.Close(); }
                Application.DoEvents();
                var centro = measure("+Centro (abierto y cerrado)");
                rows.Add(new[] { "+Centro de Control", centro[0].ToString("F2") });

                var openLauncher = typeof(DockForm).GetMethod("OpenLauncher", BindingFlags.Instance | BindingFlags.NonPublic);
                openLauncher.Invoke(dock, new object[] { false });
                Application.DoEvents();
                System.Threading.Thread.Sleep(2500);
                Application.DoEvents();
                var launcherField = typeof(DockForm).GetField("launcher", BindingFlags.Instance | BindingFlags.NonPublic);
                var launcherForm = launcherField.GetValue(dock) as Form;
                if (launcherForm != null) { launcherForm.Close(); Application.DoEvents(); }
                var lanzador = measure("+Lanzador (abierto y cerrado)");
                rows.Add(new[] { "+Lanzador", lanzador[0].ToString("F2") });

                dock.cfg.VistaPrevia = true;
                var previa = measure("+Vista previa (activada)");
                rows.Add(new[] { "+Vista previa (activada, sin instante)", previa[0].ToString("F2") });

                report.WriteLine("resumen componente -> Private acumulado:");
                foreach (var r in rows) report.WriteLine("  {0} -> {1} MiB", r[0], r[1]);
                report.WriteLine("PERF4-MEM correcto.");
                dock.Close();
            }
        }

        // PERF5: CPU del proceso por segundo y atribucion por tarea de SlowTick durante 30 min.
        internal static void RunPerf5Burn(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            using (var dock = new DockForm())
            {
                dock.cfg.AutoHide = false; dock.cfg.ReserveSpace = false; dock.cfg.HotCorners = false;
                dock.cfg.MenuBar = false; dock.cfg.Diagnostico = false;
                dock.cfg.VistaPrevia = false; dock.cfg.AnimVentanas = false;
                dock.cfg.Isla = true; dock.cfg.IslaTamano = 1; dock.cfg.IslaOjos = 0;
                dock.cfg.BatteryHub = true; dock.cfg.PerifericosDock = true; dock.cfg.PerifericosIsla = true;
                dock.cfg.PerifericosPorcentaje = true;
                dock.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(1500);
                Application.DoEvents();
                dock.SetBatteryHub(true);
                var corpus = new List<DeviceBattery>();
                for (int i = 0; i < 4; i++)
                    corpus.Add(new DeviceBattery("p5-" + i, "Auriculares " + (i + 1), "audio", 80 - i * 15, null, false, "PERF5"));
                dock.peripheralState.Clear();
                dock.peripheralState.Apply(corpus, DateTime.Now);
                dock.UpdatePeripheralPanel();
                DockForm.SlowReset();
                report.WriteLine("s cpu_ms g2 tareas");
                var watch = Stopwatch.StartNew();
                var startTicks = Stopwatch.GetTimestamp();
                process.Refresh();
                var lastCpu = process.TotalProcessorTime;
                int lastGen = GC.CollectionCount(2);
                var lastTicks = new long[DockForm.SlowNames.Length];
                int worstSecond = 0; double worst = 0; int over50 = 0; double total = 0;
                for (int sec = 1; sec <= 1800; sec++)
                {
                    long target = startTicks + (long)sec * Stopwatch.Frequency;
                    while (Stopwatch.GetTimestamp() < target)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(40);
                    }
                    process.Refresh();
                    var cpu = process.TotalProcessorTime - lastCpu; lastCpu = process.TotalProcessorTime;
                    double cpuMs = cpu.TotalMilliseconds;
                    total += cpuMs; if (cpuMs > 50) over50++;
                    if (cpuMs > worst) { worst = cpuMs; worstSecond = sec; }
                    int gen = GC.CollectionCount(2) - lastGen; lastGen = GC.CollectionCount(2);
                    var parts = new List<string>();
                    for (int i = 0; i < DockForm.SlowNames.Length; i++)
                    {
                        double d = (DockForm.SlowTicks[i] - lastTicks[i]) * 1000.0 / Stopwatch.Frequency;
                        lastTicks[i] = DockForm.SlowTicks[i];
                        if (d >= 0.5) parts.Add(DockForm.SlowNames[i] + "=" + d.ToString("F1"));
                    }
                    report.WriteLine("{0} {1:F1} {2} {3}", sec, cpuMs, gen, string.Join(" ", parts));
                }
                watch.Stop();
                report.WriteLine("total: {0:F1} ms en 1800 s ({1:F2} % de un nucleo); segundos >50 ms: {2}; peor: {3:F1} ms en s={4}",
                    total, total / (watch.Elapsed.TotalSeconds * 10.0), over50, worst, worstSecond);
                report.WriteLine("PERF5-BURN correcto.");
                dock.Close();
            }
        }

        // PERF6: los siete estados de PART 3, con ventanas de CPU de 180 s (tres por estado)
        // para que el umbral quede por encima de la cuantizacion de 15,625 ms.
        internal static void RunPerf6(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            using (var dock = new DockForm())
            {
                Func<long, long, long, double> cpu = (from, to, ms) => 100.0 * (to - from) / 10000.0 / Math.Max(1.0, ms);
                Func<double[], double> median = values =>
                {
                    var copy = (double[])values.Clone(); Array.Sort(copy); return copy[copy.Length / 2];
                };
                Action warm = () =>
                {
                    var clock = Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 5000) { Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                };
                Action<string, Action> measure = (label, pump) =>
                {
                    int windowMs = 180000;
                    int probe;
                    if (int.TryParse(Environment.GetEnvironmentVariable("MACDOCK_PERF6_SECONDS"), out probe) &&
                        probe >= 1 && probe <= 600) windowMs = probe * 1000;
                    var cpuSamples = new double[3]; var priv = new double[3]; var ws = new double[3];
                    for (int s = 0; s < 3; s++)
                    {
                        process.Refresh();
                        long cpu0 = process.TotalProcessorTime.Ticks;
                        var clock = Stopwatch.StartNew();
                        while (clock.ElapsedMilliseconds < windowMs)
                        {
                            if (pump != null) pump();
                            else { Application.DoEvents(); System.Threading.Thread.Sleep(250); }
                        }
                        clock.Stop();
                        process.Refresh();
                        cpuSamples[s] = cpu(cpu0, process.TotalProcessorTime.Ticks, clock.ElapsedMilliseconds);
                        priv[s] = process.PrivateMemorySize64 / 1048576.0;
                        ws[s] = process.WorkingSet64 / 1048576.0;
                        report.WriteLine("{0} {1}/3: Private={2:F2} WS={3:F2} MiB CPU={4:F4} %; handles={5} GDI/USER={6}/{7}",
                            label, s + 1, priv[s], ws[s], cpuSamples[s], process.HandleCount,
                            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    }
                    report.WriteLine("{0}: Private={1:F2} WS={2:F2} MiB CPU={3:F4} % (mediana de 3x180 s); handles={4} GDI/USER={5}/{6}",
                        label, median(priv), median(ws), median(cpuSamples), process.HandleCount,
                        GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                };

                dock.cfg.AutoHide = false; dock.cfg.ReserveSpace = false; dock.cfg.HotCorners = false;
                dock.cfg.MenuBar = false; dock.cfg.Diagnostico = false;
                dock.cfg.DesktopMenu = false; dock.cfg.SpotlightKey = false;
                dock.cfg.VolumeHud = false; dock.cfg.QuickLookExplorer = false;
                dock.cfg.LanzadorTeclaWin = false; dock.cfg.VistaPrevia = false;
                dock.cfg.Isla = false; dock.cfg.IslaMedia = false; dock.cfg.IslaLetras = false;
                dock.cfg.BatteryHub = false; dock.cfg.PerifericosDock = false; dock.cfg.PerifericosIsla = false;
                dock.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(1500);
                Application.DoEvents();
                report.WriteLine("escala={0:F2}; ventana {1}x{2}; elementos={3}.", dock.s, dock.W, dock.H, dock.all.Count);

                measure("1 Dock reposo", null);

                var covers = new Bitmap(96, 96);
                using (var g = Graphics.FromImage(covers))
                using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new Rectangle(0, 0, 96, 96), Color.FromArgb(52, 120, 200), Color.FromArgb(214, 236, 255), 45f))
                    g.FillRectangle(brush, 0, 0, 96, 96);
                var music = new MediaMonitor.Track { Title = "Titulo de prueba", Artist = "Artista de prueba",
                    Key = "perf6", Playing = true, Art = covers };

                dock.cfg.Isla = true;
                dock.SetIsland(true);
                dock.isla.Perf6Rest(false, music, null);
                warm();
                measure("2 Isla compacta", null);

                dock.isla.Perf6Rest(true, music, null);
                warm();
                measure("3 Isla expandida", null);

                dock.cfg.PerifericosIsla = true;
                dock.cfg.PerifericosDock = true;
                var devices = new List<PeripheralEntry>();
                for (int i = 0; i < 6; i++)
                    devices.Add(new PeripheralEntry { Id = "p6-" + i, Name = "Auricular " + (i + 1), Type = "audio",
                        Glyph = PeripheralState.GlyphFor("audio", "Auricular"), Percent = 80 - i * 10,
                        Charging = false, LastSeen = DateTime.Now, Connected = true });
                dock.peripheralState.Clear();
                dock.peripheralState.Apply(new[]
                {
                    new DeviceBattery("p6-a", "Auriculares 1", "Auriculares", 80, null, false, "PERF6"),
                    new DeviceBattery("p6-b", "Raton 2", "Raton", 60, null, true, "PERF6"),
                    new DeviceBattery("p6-c", "Teclado 3", "Teclado", 40, null, false, "PERF6"),
                    new DeviceBattery("p6-d", "Mando 4", "Mando", 20, null, false, "PERF6")
                }, DateTime.Now);
                dock.isla.SetPeripherals(devices, 0, 0, true);
                dock.UpdatePeripheralPanel();
                warm();
                measure("4 Perifericos (Dock e Isla)", null);

                dock.isla.Perf6Rest(false, music, null);
                SystemActions.OpenControlCenter(dock.s, dock.light, new Point(240, 240), Screen.PrimaryScreen.WorkingArea, delegate { });
                Application.DoEvents();
                System.Threading.Thread.Sleep(1500);
                measure("5 Centro de Control abierto", null);
                if (ControlCenter.Current != null) { ControlCenter.Current.Close(); Application.DoEvents(); }

                var openLauncher = typeof(DockForm).GetMethod("OpenLauncher", BindingFlags.Instance | BindingFlags.NonPublic);
                openLauncher.Invoke(dock, new object[] { false });
                Application.DoEvents();
                System.Threading.Thread.Sleep(1500);
                var launcherForm = typeof(DockForm).GetField("launcher", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(dock) as Form;
                measure("6 Lanzador abierto", null);
                if (launcherForm != null) { launcherForm.Close(); Application.DoEvents(); }

                dock.cfg.Isla = false;
                dock.SetIsland(false);
                dock.cfg.PerifericosIsla = false;
                dock.cfg.PerifericosDock = false;
                dock.cfg.Magnify = true;
                dock.cfg.Magnification = 1.8f;
                PerfSeed(dock, 20);
                dock.mag = 0f; dock.magX = 0f; dock.wasInside = false; dock.hoverIdx = -1;
                dock.DoLayout(0f, 0f);
                dock.Relayout();
                float pad = dock.PadX + 4;
                float sweepFrom = Math.Max(2f, dock.all[0].X - pad);
                float sweepTo = Math.Min(dock.W - 2f, dock.all[dock.all.Count - 1].X + dock.all[dock.all.Count - 1].W + pad);
                int frame = 0;
                var sweep = Stopwatch.StartNew();
                measure("7 Lupa (barrido continuo)", () =>
                {
                    double phase = (sweep.ElapsedMilliseconds % 3000) / 3000.0;
                    float tri = (float)(phase < 0.5 ? phase * 2 : (1 - phase) * 2);
                    float mx = sweepFrom + (sweepTo - sweepFrom) * tri;
                    dock.mag = 1f; dock.magX = mx; dock.wasInside = true;
                    dock.hoverIdx = dock.HitIndex(mx);
                    dock.DoLayout(mx, 1f);
                    dock.Render();
                    frame++;
                    System.Threading.Thread.Sleep(15);
                });
                report.WriteLine("lupa: {0} fotogramas en {1:F1} s; recorrido {2:F0}-{3:F0} px.", frame,
                    sweep.Elapsed.TotalSeconds, sweepFrom, sweepTo);
                covers.Dispose();
                report.WriteLine("PERF6 correcto.");
                dock.Close();
            }
        }

        internal static void RunBh1B(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            {
                Action<bool, string> check = (ok, message) =>
                {
                    if (!ok) throw new InvalidOperationException("BH1-B: " + message);
                };
                string captures = Path.Combine(Environment.GetEnvironmentVariable("TEMP"), "opencode", "BH1", "capturas");
                Directory.CreateDirectory(captures);
                var clock = DateTime.Now;
                Func<string, string, string, int?, bool?, DeviceBattery> dev =
                    (id, name, type, pct, chg) => new DeviceBattery(id, name, type, pct, null, chg, "BH1B");
                Func<int, DeviceBattery[]> corpus = n =>
                {
                    var all = new DeviceBattery[]
                    {
                        dev("bh1-mouse", "Logitech MX Master 3S", "Rat\u00f3n", 85, true),
                        dev("bh1-keys", "MX Keys S", "Teclado", 45, false),
                        dev("bh1-audio", "WH-1000XM5", "Auriculares", 20, true),
                        dev("bh1-pad", "Xbox Wireless Controller", "Mando", 10, null),
                        dev("bh1-speaker", "Altavoz Bluetooth", "Altavoz", 0, false),
                        dev("bh1-dev", "Perif\u00e9rico Bluetooth", "Bluetooth", null, null)
                    };
                    var list = new List<DeviceBattery>();
                    for (int i = 0; i < n; i++) list.Add(all[i % all.Length]);
                    return list.ToArray();
                };
                Func<double[], double> median = values =>
                {
                    var copy = (double[])values.Clone();
                    Array.Sort(copy);
                    return copy[copy.Length / 2];
                };
                var state = new PeripheralState();
                Func<int, IList<PeripheralEntry>> entries = n =>
                {
                    state.Clear();
                    state.Apply(corpus(n), clock);
                    return state.Entries;
                };

                Island.CaptureBh1B(captures, clock, entries, report);
                ControlCenter.CaptureBh1BCenters(captures, clock, entries, report, process);
                check(state.Entries.Count == 6, "entradas del corpus");

                // ---- 60 aperturas y cierres de la isla ----
                using (var dock = new DockForm())
                {
                    dock.cfg.BatteryHub = true;
                    dock.cfg.PerifericosIsla = true;
                    dock.cfg.PerifericosPorcentaje = true;
                    dock.cfg.PerifericosForma = 0;
                    dock.cfg.PerifericosColor = 0;
                    dock.cfg.Isla = true;
                    dock.cfg.MenuBar = false;
                    dock.cfg.AutoHide = false;
                    dock.cfg.ReserveSpace = false;
                    dock.cfg.HotCorners = false;
                    File.WriteAllText(dock.orderFile, "");
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(corpus(6), clock);
                    for (int i = 0; i < 120; i++)
                    {
                        dock.SetIsland(true);
                        Application.DoEvents();
                        dock.SetIsland(false);
                        Application.DoEvents();
                    }
                    process.Refresh();
                    long islandStart = process.PrivateMemorySize64;
                    int islandHandles = process.HandleCount;
                    int islandGdi = GetGuiResources(process.Handle, 0), islandUser = GetGuiResources(process.Handle, 1);
                    var islandPriv = new double[7];
                    var islandHandlesAt = new int[7];
                    islandPriv[0] = islandStart / 1048576.0; islandHandlesAt[0] = islandHandles;
                    for (int i = 0; i < 60; i++)
                    {
                        dock.SetIsland(true);
                        Application.DoEvents();
                        dock.SetIsland(false);
                        Application.DoEvents();
                        if (i % 10 != 9) continue;
                        process.Refresh();
                        int slot = (i + 1) / 10;
                        islandPriv[slot] = process.PrivateMemorySize64 / 1048576.0;
                        islandHandlesAt[slot] = process.HandleCount;
                        report.WriteLine("Isla {0}: Private={1:F2} MiB H={2} GDI/USER={3}/{4}", i + 1,
                            process.PrivateMemorySize64 / 1048576.0, process.HandleCount,
                            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    }
                    process.Refresh();
                    double islandSecond = islandPriv[6] - islandPriv[3];
                    check(islandPriv[6] - islandPriv[0] <= 1.5, "isla: Private +1,5 MiB");
                    check(islandSecond <= 1.0, "isla: sin crecimiento lineal");
                    check(islandHandlesAt[6] - islandHandlesAt[0] <= 10 && islandHandlesAt[6] - islandHandlesAt[3] <= 4, "isla: handles");
                    check(GetGuiResources(process.Handle, 0) - islandGdi <= 6 &&
                        GetGuiResources(process.Handle, 1) - islandUser <= 6, "isla: GDI/USER");
                    report.WriteLine("Isla: 60 aperturas tras 120 de calentamiento: Private {0:F2} -> {1:F2} MiB; tramo 30-60 {2:+0.00;-0.00} MiB; handles {3} -> {4}.",
                        islandPriv[0], islandPriv[6], islandSecond, islandHandlesAt[0], islandHandlesAt[6]);
                }

                // ---- reposo 3x60 s con la isla activa y el Dock con periféricos ----
                using (var dock = new DockForm())
                {
                    dock.cfg.AutoHide = false;
                    dock.cfg.ReserveSpace = false;
                    dock.cfg.HotCorners = false;
                    dock.cfg.MenuBar = false;
                    dock.cfg.Diagnostico = false;
                    dock.cfg.Isla = false;
                    dock.cfg.DesktopMenu = false;
                    dock.cfg.SpotlightKey = false;
                    dock.cfg.VolumeHud = false;
                    dock.cfg.QuickLookExplorer = false;
                    dock.cfg.LanzadorTeclaWin = false;
                    dock.cfg.BatteryHub = true;
                    dock.cfg.PerifericosDock = true;
                    dock.cfg.PerifericosIsla = true;
                    dock.cfg.PerifericosPorcentaje = true;
                    dock.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(1500);
                    Application.DoEvents();
                    dock.SetBatteryHub(false);
                    dock.peripheralState.Clear();
                    dock.peripheralState.Apply(corpus(4), DateTime.Now);
                    dock.Compose(); dock.Relayout(); dock.Render();
                    var warm = Stopwatch.StartNew();
                    while (warm.ElapsedMilliseconds < 60000)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(250);
                    }
                    Func<string, double[]> measure = label => RestWindow(process, report, label, median);
                    var off = measure("Reposo Dock sin isla");
                    dock.cfg.Isla = true;
                    dock.SetIsland(true);
                    dock.UpdatePeripheralPanel();
                    var islandWarm = Stopwatch.StartNew();
                    while (islandWarm.ElapsedMilliseconds < 60000)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(250);
                    }
                    var on = measure("Reposo Dock con isla");
                    report.WriteLine("Reposo (mediana de 3x60 s): isla activa Private={0:F2} MiB CPU={1:F3} %; sin isla Private={2:F2} MiB CPU={3:F3} %.",
                        on[1], on[0], off[1], off[0]);
                    report.WriteLine("BH1-A: Private=40.18 MiB CPU=0.308 %; diferencia Private {0:+0.00;-0.00} MiB, CPU {1:+0.000;-0.000} pp.",
                        on[1] - 40.18, on[0] - 0.308);
                    check(on[1] - off[1] <= 1.0, "reposo: isla +1 MiB");
                    check(on[0] - off[0] <= 0.1, "reposo: isla +0,1 pp");
                    var show = typeof(Island).GetMethod("ToggleExpansion", BindingFlags.Instance | BindingFlags.NonPublic);
                    check(show != null && dock.isla != null, "isla: panel");
                    dock.isla.RestorePanel(true);
                    show.Invoke(dock.isla, new object[] { false });
                    Application.DoEvents();
                    process.Refresh();
                    report.WriteLine("Isla con panel visible: Private={0:F2} MiB (panel anterior: NO VERIFICADO, sin build previo).",
                        process.PrivateMemorySize64 / 1048576.0);
                    dock.Close();
                }
                report.WriteLine("Capturas: " + captures);
                report.WriteLine("BH1-B correcto.");
            }
        }
        IntPtr[] testTrays;
        IntPtr testTrayForeground;
        int testAppBarState;

        static void AssertTaskbar(bool ok, string scenario)
        {
            if (!ok) throw new InvalidOperationException("T1: " + scenario);
        }

        static Form TestTrayWindow(string title)
        {
            return new Form { Text = title, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual, Bounds = new System.Drawing.Rectangle(-3000, -3000, 80, 20) };
        }

        // Perfil de SlowTick: coste real de cada tarea. La ventana se muestra y se mueve fuera de
        // pantalla para que Render trabaje igual sin tapar nada al usuario.
        internal static void RunSlowTickProfile(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var dock = new DockForm())
            {
                dock.cfg.HideTaskbar = false;
                dock.cfg.ReserveSpace = dock.cfg.AutoHide = dock.cfg.HotCorners = false;
                dock.cfg.LanzadorEsquina = 0;
                dock.cfg.Diagnostico = false;
                dock.cfg.Isla = true;
                dock.cfg.IslaBateria = false;
                dock.cfg.IslaMedia = dock.cfg.IslaLetras = dock.cfg.IslaClima = false;
                dock.cfg.IslaModo = 2;   // la isla no se muestra: se mide el reposo, no los avisos
                dock.Show();
                dock.Location = new Point(-20000, 0);
                if (dock.isla == null) dock.SetIsland(true);
                dock.slow.Stop();
                for (int i = 0; i < 120; i++) Application.DoEvents();
                double scale = Stopwatch.Frequency / 1000.0;   // saltos por milisegundo

                // Fase 1: todas las tareas condicionadas en cada tick, 125 muestras por tarea.
                SlowReset();
                long wall = Stopwatch.GetTimestamp();
                for (int i = 0; i < 130; i++)
                {
                    if (i == 5) SlowReset();
                    ForceSlow(dock);
                    dock.SlowTick(null, EventArgs.Empty);
                }
                double elapsed = (Stopwatch.GetTimestamp() - wall) / scale;
                report.WriteLine("Ticks forzados: 125 en {0:F1} ms; {1:F3} ms por tick completo.", elapsed, elapsed / 125);
                report.WriteLine("Tarea                              llamadas   media ms   total ms   cada    ms/s");
                double total = 0;
                for (int i = 0; i < SlowNames.Length; i++)
                {
                    if (SlowCalls[i] == 0) continue;
                    double ms = SlowTicks[i] / scale;
                    double mean = SlowCalls[i] == 0 ? 0 : ms / SlowCalls[i];
                    total += ms;
                    report.WriteLine("{0,-34} {1,7} {2,10:F4} {3,10:F1} {4,6} {5,8:F3}",
                        SlowNames[i], SlowCalls[i], mean, ms, SlowPeriod(i), ms / (elapsed / 1000.0));
                }
                report.WriteLine("Suma de tareas: {0:F1} ms en 125 ticks ({1:F3} ms por tick).", total, total / 125);

                // Fase 2: cadencia real, tres periodos de 60 s para CPU en reposo.
                SlowReset();
                dock.slow.Start();
                using (var process = Process.GetCurrentProcess())
                {
                    for (int period = 1; period <= 3; period++)
                    {
                        Application.DoEvents();
                        process.Refresh();
                        var cpu0 = process.TotalProcessorTime;
                        var clock = Stopwatch.StartNew();
                        while (clock.ElapsedMilliseconds < 60000)
                        {
                            Application.DoEvents();
                            System.Threading.Thread.Sleep(5);
                        }
                        clock.Stop();
                        process.Refresh();
                        double cpu = (process.TotalProcessorTime - cpu0).TotalMilliseconds;
                        report.WriteLine("Reposo {0}/3: CPU {1:F3} % de un nucleo ({2:F0} de {3:F0} ms); Private {4:F2} MiB; handles {5}; GDI/USER {6}/{7}.",
                            period, 100 * cpu / clock.Elapsed.TotalMilliseconds, cpu, clock.Elapsed.TotalMilliseconds,
                            process.PrivateMemorySize64 / 1048576.0, process.HandleCount,
                            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    }
                }
                dock.slow.Stop();
                report.WriteLine("Ticks reales: {0}.", SlowCalls[0]);
                for (int i = 0; i < SlowNames.Length; i++)
                    if (SlowCalls[i] != 0)
                        report.WriteLine("  {0}: {1} llamadas, {2:F3} ms en total.", SlowNames[i], SlowCalls[i],
                            SlowTicks[i] / scale);
                dock.SafeRestore();
                report.WriteLine("PERFIL OK.");
            }
        }

        static string SlowPeriod(int i)
        {
            switch (i)
            {
                case 5: case 10: return "5 s";
                case 6: case 8: return "2-3 s";
                case 7: return "30 s";
                case 14: return "30 s";
                case 1: return "1 s*";
                default: return "1 s";
            }
        }

        static void ForceSlow(DockForm dock)
        {
            dock.refreshCheckAt = DateTime.MinValue;
            dock.napAt = DateTime.MinValue;
            dock.lookAt = DateTime.MinValue;
            dock.fixAt = DateTime.MinValue;
            dock.trashCheckAt = DateTime.MinValue;
            dock.peripheralAgeAt = DateTime.MinValue;
            dock.aumidRetryPending = true;
        }

        internal static void RunTaskbarTest(string output)
        {
            using (var report = new System.IO.StreamWriter(output) { AutoFlush = true })
            using (var process = System.Diagnostics.Process.GetCurrentProcess())
            using (var dock = new DockForm())
            using (var main = TestTrayWindow("Shell_TrayWnd simulado"))
            using (var secondary = TestTrayWindow("Shell_SecondaryTrayWnd simulado"))
            using (var popup = TestTrayWindow("Desbordamiento simulado"))
            {
                var handles = dock.testTrays = new[] { main.Handle, secondary.Handle };
                var owner = dock.Handle;
                dock.cfg.HideTaskbar = true;
                dock.cfg.ReserveSpace = dock.cfg.AutoHide = dock.cfg.HotCorners = false;
                dock.cfg.LanzadorEsquina = 0;
                dock.cfg.Diagnostico = false;
                dock.testTrayForeground = owner;
                dock.testAppBarState = 2;
                N.ShowWindow(handles[0], 8);
                try
                {
                dock.SetupTaskbar();
                AssertTaskbar(dock.testAppBarState == 3 && !N.IsWindowVisible(handles[0]) &&
                    System.IO.File.Exists(dock.TaskbarMarker), "activar auto-ocultamiento y marcador");
                for (int cycle = 0; cycle <= 60; cycle++)
                {
                    foreach (var tray in handles)
                    {
                        N.ShowWindow(tray, 8);
                        dock.OnWinWatch(0x8002, tray);
                        Application.DoEvents();
                        AssertTaskbar(!N.IsWindowVisible(tray), "SHOW sin esperar al sondeo");
                        dock.OnWinWatch(0x8003, tray);
                    }
                    dock.testAppBarState = 2;
                    N.ShowWindow(handles[0], 8);
                    SendMessage(owner, dock.taskbarCreatedMsg, IntPtr.Zero, IntPtr.Zero);
                    Application.DoEvents();
                    AssertTaskbar(dock.testAppBarState == 3 && !N.IsWindowVisible(handles[0]), "TaskbarCreated");

                    dock.ApplyFullscreen(true);
                    N.ShowWindow(handles[0], 8);
                    dock.OnWinWatch(0x8002, handles[0]);
                    Application.DoEvents();
                    AssertTaskbar(N.IsWindowVisible(handles[0]), "respetar pantalla completa");
                    dock.ApplyFullscreen(false);
                    AssertTaskbar(!N.IsWindowVisible(handles[0]), "salida de pantalla completa");
                    dock.fast.Stop();

                    N.ShowWindow(handles[1], 8);
                    dock.RefreshDisplay();
                    AssertTaskbar(!N.IsWindowVisible(handles[1]), "cambio de pantalla");
                    if (cycle % 10 == 0)
                    {
                        process.Refresh();
                        report.WriteLine("{0}: Private={1:F2} MiB H={2} GDI/USER={3}/{4}", cycle,
                            process.PrivateMemorySize64 / 1048576.0, process.HandleCount,
                            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    }
                }
                AssertTaskbar(!dock.slow.Enabled && !dock.edge.Enabled && !dock.fast.Enabled &&
                    dock.trayWait == null && dock.trayPos == null, "temporizadores de simulación");
                string diag = System.IO.Path.Combine(Program.DataDir, "error.log");
                AssertTaskbar(!System.IO.File.Exists(diag) || !System.IO.File.ReadAllText(diag).Contains("Barra visible "),
                    "Diagnostico=0");
                dock.cfg.Diagnostico = true;

                dock.testTrayForeground = handles[0];
                dock.TrayEvent("Win+B");
                dock.trayWaitUntil = System.Diagnostics.Stopwatch.GetTimestamp() + 2 * System.Diagnostics.Stopwatch.Frequency;
                N.ShowWindow(handles[0], 8);
                dock.OnWinWatch(0x8002, handles[0]);
                Application.DoEvents();
                AssertTaskbar(N.IsWindowVisible(handles[0]), "Win+B legítimo protegido");
                N.ShowWindow(popup.Handle, 8);
                dock.StopTrayWatch();
                dock.trayWnd = dock.testTrayForeground = popup.Handle;
                dock.UpdateTrayPolicy();
                AssertTaskbar(N.IsWindowVisible(handles[0]) && dock.trayWnd == popup.Handle &&
                    IsTrayForeground(popup.Handle, "NotifyIconOverflowWindow") &&
                    IsTrayForeground(popup.Handle, "TopLevelWindowForOverflowXamlIsland") &&
                    !IsTrayForeground(popup.Handle, "Windows.UI.Core.CoreWindow"), "desbordamiento y clase genérica");
                dock.testTrayForeground = owner;
                dock.UpdateTrayPolicy();
                AssertTaskbar(!N.IsWindowVisible(handles[0]) && dock.trayWnd == IntPtr.Zero, "liberar al cambiar foco");
                dock.testTrayForeground = handles[0];
                dock.trayWaitUntil = System.Diagnostics.Stopwatch.GetTimestamp() - 1;
                N.ShowWindow(handles[0], 8);
                dock.UpdateTrayPolicy();
                AssertTaskbar(!N.IsWindowVisible(handles[0]) && dock.trayWaitUntil == 0, "límite de espera");

                dock.SafeRestore();
                AssertTaskbar(dock.testAppBarState == 2 && N.IsWindowVisible(handles[0]) && !N.IsWindowVisible(handles[1]) &&
                    !System.IO.File.Exists(dock.TaskbarMarker), "restauración exacta y sin marcador");
                AssertTaskbar(System.Threading.SpinWait.SpinUntil(() =>
                    System.IO.File.Exists(diag) && System.IO.File.ReadAllText(diag).Contains("ocultación_ms="), 1500),
                    "latencia registrada");
                report.WriteLine("SUPERADA: SHOW/HIDE, TaskbarCreated, pantalla completa/pantalla, Win+B/espera/foco, diagnóstico y restauración simulados.");

                string file = System.IO.Path.Combine(Program.DataDir, "config-vidrio.ini");
                var fresh = new Config(file);
                AssertTaskbar(!fresh.LanzadorVidrio, "L5 apagado sin clave");
                fresh.WaitForSave();
                System.IO.File.WriteAllLines(file, new[] {
                    "LanzadorVidrio=1", "LanzadorVidrioIntensidad=27", "LanzadorVidrioDesenfoque=42"
                });
                var settings = new Config(file);
                settings.Save();
                settings.WaitForSave();
                var saved = new Config(file);
                AssertTaskbar(saved.LanzadorVidrio && saved.LanzadorVidrioIntensidad == 27 &&
                    saved.LanzadorVidrioDesenfoque == 42, "valores guardados L5");
                report.WriteLine("SUPERADA: configuración nueva L5 apagada y valores guardados conservados.");
                }
                finally { dock.SafeRestore(); }
            }
        }
    }
}

namespace MacDock
{
    // Compilar solo dentro del MacDock de prueba, fuera del paquete de distribución.
    static class DryRun
    {
        sealed class SimulatedRestore : LegacySettings.IRestore, WindowsTuning.IBackend
        {
            internal readonly List<string> Writes = new List<string>();
            internal readonly Dictionary<string, LegacySettings.Original> Registry = new Dictionary<string, LegacySettings.Original>();
            internal readonly Dictionary<Tuple<Guid, int, bool>, uint?> PowerValues = new Dictionary<Tuple<Guid, int, bool>, uint?>();
            internal Guid Plan = Guid.NewGuid();
            internal string FailName;
            public void RegistryValue(string path, string name, LegacySettings.Original value)
            {
                if (name == FailName) throw new IOException("Fallo simulado.");
                Registry[name] = value;
                Writes.Add("reg|" + name);
            }
            public void RemoveClassicContextMenu() { Writes.Add("context"); }
            public void Power(Guid plan, Guid group, Guid setting, bool battery, uint value)
            {
                Require(plan == Plan && battery && value == 90, "Restauración de energía antigua incorrecta.");
                Writes.Add("power");
            }
            public void Dock(string key, string value) { Writes.Add("dock|" + key + "|" + value); }
            public void Animations(int client, int minmax) { Writes.Add("anim"); }
            public void LockScreen(string original) { Writes.Add("lock"); }
            public Guid ActivePlan() { return Plan; }
            public string Unavailable(int id, bool battery) { return null; }
            public int LidActions(Guid plan) { return 15; }
            public uint? Read(Guid plan, int id, bool battery) { return PowerValues[Tuple.Create(plan, id, battery)]; }
            public void Write(Guid plan, int id, bool battery, uint? value)
            {
                PowerValues[Tuple.Create(plan, id, battery)] = value;
                Writes.Add("native|" + id);
            }
            public void Activate(Guid plan) { Require(plan == Plan, "Se intentó activar otro plan."); Writes.Add("active"); }
        }

        const string Advanced = @"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

        static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("Se aceptó un respaldo inválido.");
        }

        static object Value(string path, string name, object data, string kind)
        {
            return new { id = "reg|" + path + "|" + name, t = "reg", path = path, name = name, existed = kind != null, value = data, kind = kind };
        }

        static string IconXml(string value, string type)
        {
            return "<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\"><Obj RefId=\"0\"><LST>" +
                "<Obj RefId=\"1\"><MS><S N=\"Name\">3</S><B N=\"Exists\">true</B><I32 N=\"Kind\">" + type +
                "</I32><S N=\"Value\">" + System.Security.SecurityElement.Escape(value) + "</S></MS></Obj>" +
                "<Obj RefId=\"2\"><MS><S N=\"Name\">4</S><B N=\"Exists\">false</B>" +
                "<Obj N=\"Kind\" RefId=\"3\"><TNRef RefId=\"1\" /></Obj><Ref N=\"Value\" RefId=\"3\" />" +
                "</MS></Obj></LST></Obj></Objs>";
        }

        public static void Run(string scratch)
        {
            var program = typeof(DryRun).Assembly;
            Require(!program.GetManifestResourceNames().Any(n => n.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)), "Hay scripts incrustados.");
            string data = Path.Combine(scratch, "P1b-simulado");
            Directory.CreateDirectory(data);
            string json = Path.Combine(data, LegacySettings.LegacyBackup);
            var js = new JavaScriptSerializer();
            var fake = new SimulatedRestore();
            var errors = new List<string>();

            var cpu = WindowsTuning.Options[WindowsTuning.Cpu];
            object[] valid = {
                Value(Advanced, "HideFileExt", null, null),
                Value(@"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", new[] { 0, 127, 255 }, "Binary"),
                new { id = "dock|AutoTheme", t = "dock", key = "AutoTheme", value = "0" },
                new { id = "anim", t = "anim", client = 1, minmax = 1 },
                new { id = "power|" + cpu.Group + "|" + cpu.Setting + "|True", t = "power",
                    sub = cpu.Group.ToString("D"), set = cpu.Setting.ToString("D"), dc = true, value = 90 }
            };
            File.WriteAllText(json, js.Serialize(valid), new UTF8Encoding(true));
            var plan = LegacySettings.ReadPlan(data);
            Require(plan.NeedsActivePowerPlan && fake.Writes.Count == 0, "La validación tuvo efectos.");
            plan.PowerPlan = fake.Plan;
            plan.Execute(fake, errors);
            Require(errors.Count == 0 && fake.Writes.SequenceEqual(new[] { "power", "anim", "dock|AutoTheme|0", "reg|AccentPalette", "reg|HideFileExt" }),
                "Falló el orden de restauración inverso.");
            Require(fake.Registry["HideFileExt"] == null && ((byte[])fake.Registry["AccentPalette"].Value)[2] == 255,
                "Se perdió una ausencia o un binario original.");

            fake.Writes.Clear(); fake.FailName = "AccentPalette";
            plan.Execute(fake, errors);
            Require(errors.Count == 1 && fake.Writes.Contains("reg|HideFileExt") && File.Exists(json), "El error parcial descartó el respaldo.");
            errors.Clear();
            foreach (object invalid in new[] {
                Value(@"HKLM:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1, "DWord"),
                Value(Advanced, "NoPertenece", 1, "DWord"),
                Value(Advanced, "HideFileExt", "1", "DWord"),
                Value(@"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", new[] { 256 }, "Binary")
            })
            {
                File.WriteAllText(json, js.Serialize(new[] { valid[0], invalid }));
                Reject<InvalidDataException>(() => LegacySettings.ReadPlan(data));
            }
            File.WriteAllText(json, js.Serialize(new[] { valid[0], valid[0] }));
            Reject<InvalidDataException>(() => LegacySettings.ReadPlan(data));
            string unknown = js.Serialize(new { id = "pin|C:\\Ejemplo", t = "pin", path = "C:\\Ejemplo" });
            File.WriteAllText(json, unknown);
            int count = fake.Writes.Count;
            LegacySettings.ReadPlan(data).Execute(fake, errors);
            Require(errors.Count == 1 && fake.Writes.Count == count && File.ReadAllText(json) == unknown, "Se modificó un favorito no admitido.");
            errors.Clear();

            string config = Path.Combine(data, "config.ini");
            File.WriteAllText(config, "AppNap=1\r\nOtro=á\r\nAutoTheme=1\r\n", new UTF8Encoding(false));
            var nativeFile = new LegacySettings.NativeRestore(data);
            nativeFile.Dock("AutoTheme", "0");
            nativeFile.Dock("AppNap", null);
            Require(File.ReadAllText(config) == "Otro=á\r\nAutoTheme=0\r\n", "Cambió configuración fuera de la lista.");

            var dormant = Guid.NewGuid();
            fake.PowerValues.Add(Tuple.Create(fake.Plan, WindowsTuning.Cpu, true), 99);
            fake.PowerValues.Add(Tuple.Create(dormant, WindowsTuning.Cpu, false), 99);
            fake.PowerValues.Add(Tuple.Create(Guid.Empty, WindowsTuning.Extensions, false), 0);
            string native = Path.Combine(data, WindowsTuning.BackupName);
            string tsv = "MacDock.WindowsTuning/1\n" + fake.Plan.ToString("D") + "\tprocessor\tdc\t90\n" +
                dormant.ToString("D") + "\tprocessor\tac\t100\n" + Guid.Empty.ToString("D") + "\textensions\tuser\t-\n";
            File.WriteAllText(native, tsv);
            fake.Writes.Clear();
            new WindowsTuning(data, fake).PrepareRestore()(errors);
            Require(errors.Count == 0 && fake.Writes.Count(w => w == "active") == 1 &&
                fake.Read(dormant, WindowsTuning.Cpu, false) == 100 && fake.Read(Guid.Empty, WindowsTuning.Extensions, false) == null,
                "La restauración mezcló planes, modos o valores ausentes.");

            string installed = Path.Combine(data, "respaldo");
            Directory.CreateDirectory(installed);
            string reg = Path.Combine(installed, "advanced.reg");
            string header = "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\" + Advanced.Substring(6) + "]\r\n";
            File.WriteAllText(reg, header + "\"TaskbarAl\"=dword:00000000\r\n\"HideFileExt\"=dword:00000001\r\n", Encoding.Unicode);
            fake.Writes.Clear();
            LegacySettings.PrepareInstallerRestore(data).Execute(fake, errors);
            Require(errors.Count == 0 && fake.Writes.Contains("reg|TaskbarAl") && !fake.Writes.Contains("reg|HideFileExt"),
                "Se importó un valor fuera del alcance del instalador.");
            File.AppendAllText(reg, "\r\n[HKEY_LOCAL_MACHINE\\Software\\Something]\r\n", Encoding.Unicode);
            Reject<InvalidDataException>(() => LegacySettings.PrepareInstallerRestore(data));
            File.WriteAllText(reg, header + "\"TaskbarAl\"=dword:00000000\r\n", Encoding.Unicode);

            string xml = Path.Combine(data, ShellIconRecovery.BackupName);
            string sysIcon = Path.Combine(Environment.SystemDirectory, "shell32.dll") + ",-4";
            File.WriteAllText(xml, IconXml(sysIcon, "1"), Encoding.Unicode);
            var iconBackup = ShellIconRecovery.Read(data);
            var applied = new LegacySettings.Original(RegistryValueKind.String, @"C:\Users\Public\MacDock\carpeta-azul.ico,0");
            Require(iconBackup.Values[1] == null && ShellIconRecovery.NeedsRecovery(iconBackup, name => applied, applied),
                "No se reconoció el respaldo de iconos.");
            Require(!ShellIconRecovery.NeedsRecovery(iconBackup, name => name == "3" ? iconBackup.Values[0] : null, applied),
                "Se pediría elevar sin cambios pendientes.");
            Reject<IOException>(() => ShellIconRecovery.NeedsRecovery(iconBackup, name => null, applied));
            File.WriteAllText(xml, IconXml(@"\\servidor\archivo.dll,0", "1"), Encoding.Unicode);
            Reject<InvalidDataException>(() => ShellIconRecovery.Read(data));
            File.WriteAllText(xml, "<!DOCTYPE Objs SYSTEM \"file:///X:/inaccesible\">" + IconXml(sysIcon, "1"), Encoding.Unicode);
            Reject<System.Xml.XmlException>(() => ShellIconRecovery.Read(data));
            File.WriteAllText(xml, IconXml(sysIcon, "1"), Encoding.Unicode);

            string programs = Path.Combine(data, "InicioSimulado");
            Directory.CreateDirectory(programs);
            string link = Path.Combine(programs, "MacDock.lnk");
            string fixture = Path.Combine(data, "MacDock simulado.txt");
            File.WriteAllText(fixture, "Destino de prueba");
            Setup.UpdateLink(link, fixture, "", false);
            Require(!File.Exists(link), "Inicio automático activo sin elegirlo.");
            Setup.UpdateLink(link, fixture, "", true);
            Require(Setup.OwnsLink(link, fixture, ""), "No se creó el acceso directo de Inicio.");
            Setup.UpdateLink(link, fixture, "--finder", false);
            Reject<IOException>(() => Setup.UpdateLink(link, fixture, "--finder", true));
            Require(Setup.OwnsLink(link, fixture, ""), "Se modificó un acceso directo ajeno.");
            Setup.UpdateLink(link, fixture, "", false);
            Require(!File.Exists(link) && File.Exists(json) && File.Exists(xml), "No se conservó el respaldo.");
            LegacySettings.ArchiveRestoredBackups(data);
            Require(!File.Exists(json) && !File.Exists(xml) && !File.Exists(native) && !File.Exists(reg) && File.Exists(config) &&
                Directory.GetFiles(data, "*.restaurado").Length == 3, "No quedaron archivados los respaldos comprobados.");

            Console.WriteLine("B SECO: JSON, TSV por plan, CLIXML realista, .reg limitado, fallos parciales, limpieza y ausencia de scripts incrustados.");
            RunWindowsTuning(scratch);
        }

        internal sealed class SimulatedWindows : WindowsTuning.IBackend
        {
            readonly string backup;
            internal Guid Plan = Guid.NewGuid();
            internal bool BatteryPresent = true, LidPresent = true, FailActivation;
            internal int Writes;
            readonly Dictionary<Tuple<Guid, int, bool>, uint?> values = new Dictionary<Tuple<Guid, int, bool>, uint?>();

            internal SimulatedWindows(string dir) { backup = Path.Combine(dir, "windows-settings-backup.tsv"); }
            public Guid ActivePlan() { return Plan; }
            public string Unavailable(int id, bool battery)
            {
                if (id == WindowsTuning.Extensions) return null;
                if (battery && !BatteryPresent || id == WindowsTuning.Lid && !LidPresent || id == WindowsTuning.Saver && !battery)
                    return "No disponible (simulado).";
                return null;
            }
            public int LidActions(Guid plan) { return 11; }
            public uint? Read(Guid plan, int id, bool battery)
            {
                uint? value;
                if (values.TryGetValue(Tuple.Create(plan, id, battery), out value)) return value;
                if (id == WindowsTuning.Extensions) return null;
                if (id == WindowsTuning.Cpu) return battery ? 90u : 100u;
                if (id == WindowsTuning.Lid) return 1;
                if (id == WindowsTuning.Saver) return 20;
                return battery ? 300u : 600u;
            }
            public void Write(Guid plan, int id, bool battery, uint? value)
            {
                Require(File.Exists(backup), "La escritura se realizó antes del respaldo.");
                Writes++;
                values[Tuple.Create(plan, id, battery)] = value;
            }
            public void Activate(Guid plan)
            {
                Require(plan == Plan, "Se intentó activar un plan distinto.");
                if (FailActivation) { FailActivation = false; throw new IOException("Activación simulada fallida."); }
            }
        }

        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);
        static void Sample(Process process, int cycle)
        {
            process.Refresh();
            Console.WriteLine("{0}: Private={1:F2} MiB WS={2:F2} MiB handles={3} GDI/USER={4}/{5}", cycle,
                process.PrivateMemorySize64 / 1048576.0, process.WorkingSet64 / 1048576.0, process.HandleCount,
                GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
        }

        static void RunWindowsTuning(string scratch)
        {
            string data = Path.Combine(scratch, "P1a-simulado");
            var fake = new SimulatedWindows(data);
            var tuning = new WindowsTuning(data, fake);
            var dc = tuning.Read(true);
            var ac = tuning.Read(false);
            Require(!Directory.Exists(data), "Leer no debe escribir en disco.");
            string path = Path.Combine(data, "windows-settings-backup.tsv");
            tuning.Change(dc[WindowsTuning.Cpu], dc[WindowsTuning.Cpu].Value, false);
            Require(!File.Exists(path), "Un valor idéntico no necesita respaldo.");

            uint[] modified = { 99, 0, 40, 180, 240, 900 };
            for (int id = 0; id < WindowsTuning.Extensions; id++)
            {
                tuning.Change(dc[id], modified[id], false);
                var read = new WindowsTuning(data, fake).Read(true)[id];
                Require(read.Value == modified[id] && read.CanRestore && tuning.Read(false)[id].Value == ac[id].Value, "Se mezclaron AC y DC.");
                tuning.Change(read, null, true);
                Require(tuning.Read(true)[id].Value == dc[id].Value, "No volvió el original de batería.");
                if (id == WindowsTuning.Saver) continue;
                tuning.Change(ac[id], modified[id], false);
                Require(tuning.Read(true)[id].Value == dc[id].Value, "Corriente alteró batería.");
                tuning.Change(tuning.Read(false)[id], null, true);
                Require(tuning.Read(false)[id].Value == ac[id].Value, "No volvió el original de corriente.");
            }
            tuning.Change(dc[WindowsTuning.Extensions], 0, false);
            tuning.Change(tuning.Read(false)[WindowsTuning.Extensions], null, true);
            Require(!tuning.Read(false)[WindowsTuning.Extensions].Value.HasValue, "No se conservó la ausencia original del DWORD.");
            int count = fake.Writes;
            Reject<ArgumentException>(() => tuning.Change(dc[WindowsTuning.Cpu], 101, false));
            Reject<ArgumentException>(() => tuning.Change(dc[WindowsTuning.Lid], 2, false));
            Reject<InvalidOperationException>(() => tuning.Change(ac[WindowsTuning.Saver], 30, false));
            fake.BatteryPresent = false; fake.LidPresent = false;
            Require(tuning.Read(true)[WindowsTuning.Cpu].Unavailable != null && tuning.Read(false)[WindowsTuning.Lid].Unavailable != null,
                "Falta deshabilitar tapa o batería ausentes.");
            Reject<InvalidOperationException>(() => tuning.Change(dc[WindowsTuning.Cpu], 90, false));
            fake.BatteryPresent = true; fake.LidPresent = true;
            var firstPlan = fake.Plan;
            fake.Plan = Guid.NewGuid();
            Reject<InvalidOperationException>(() => tuning.Change(dc[WindowsTuning.Cpu], 99, false));
            Require(!tuning.Read(true)[WindowsTuning.Cpu].CanRestore, "Se heredó un original de otro plan.");
            fake.Plan = firstPlan;
            string originalFile = File.ReadAllText(path);
            File.AppendAllText(path, Guid.NewGuid().ToString("D") + "\tunknown\tdc\t5\n");
            Reject<InvalidDataException>(() => tuning.Change(dc[WindowsTuning.Cpu], 99, false));
            Require(fake.Writes == count, "Una entrada no válida acabó en Windows.");
            File.WriteAllText(path, originalFile);
            fake.FailActivation = true;
            Reject<IOException>(() => tuning.Change(dc[WindowsTuning.Cpu], 99, false));
            Require(fake.Read(firstPlan, WindowsTuning.Cpu, true) == 90 && File.ReadAllText(path) == originalFile,
                "No se revirtió un fallo o se perdió el original.");

            var launched = new List<string>();
            bool direct = Ajustes.OpenWindowsPreference("ms-settings:display-advancedgraphics", uri =>
            {
                launched.Add(uri);
                if (launched.Count == 1) throw new Win32Exception();
            });
            Require(!direct && launched.Count == 2 && launched[1] == "ms-settings:", "No se aplicó el fallback de URI.");
            launched.Clear();
            Ajustes.OpenWindowsPreference("no-permitido", launched.Add);
            Require(launched.Count == 1 && launched[0] == "ms-settings:", "Se lanzó un URI no permitido.");
            Console.WriteLine("SECO: seis ajustes DC, cinco AC, extensiones, respaldo, plan, capacidades, rollback y URI correctos.");

            Application.EnableVisualStyles();
            using (var process = Process.GetCurrentProcess())
            using (var form = new Ajustes(new List<DockSetting>(), true, Path.Combine(data, "config.ini")))
            {
                form.WindowsTuningOverride = tuning;
                var section = (ListBox)typeof(Ajustes).GetField("sections", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                count = fake.Writes;
                for (int i = -8; i <= 60; i++)
                {
                    if (i != 0)
                    {
                        section.SelectedItem = "Windows y energía";
                        section.SelectedItem = "General";
                    }
                    if (i >= 0 && i % 10 == 0) Sample(process, i);
                }
                Require(fake.Writes == count, "Visitar la página escribió en el sistema.");
            }
            Console.WriteLine("60 ciclos de página fuera de pantalla; no son una medida en primer plano.");
        }
    }
}

namespace MacDock
{
    using System;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Windows.Forms;

    // Temporary MacDock.exe: /define:A1_TEST /main:MacDock.WindowAnimationManager.
    static partial class WindowAnimationManager
    {
        static IntPtr _testWindow;
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static bool WaitFor(Func<bool> done, int timeout)
        {
            var clock = Stopwatch.StartNew();
            while (!done() && clock.ElapsedMilliseconds < timeout)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            return done();
        }

        static bool SnapshotReady(IntPtr hwnd)
        {
            lock (_lock) return _snapHwnd == hwnd && _snapBmp != null;
        }

        static void ReadProcess(TextWriter log, string label, Process p)
        {
            p.Refresh();
            log.WriteLine("{0}: Private={1:F2} MiB handles={2} GDI/USER={3}/{4}", label,
                p.PrivateMemorySize64 / 1048576.0, p.HandleCount, GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1));
        }

        static void MeasureCapture(TextWriter log, Process p, Rectangle bounds, bool baseline)
        {
            var size = baseline ? new Size(960, 540) : CaptureSize(bounds.Size);
            using (var surface = new RenderSurface(true))
            using (var legacy = baseline ? new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb) : null)
            {
                Bitmap view;
                IntPtr dc = baseline ? IntPtr.Zero : surface.PrepareCapture(size, out view);
                Action capture = () =>
                {
                    if (!baseline) { Check(CaptureScreen(dc, size, bounds), "Captura directa"); return; }
                    using (var g = Graphics.FromImage(legacy))
                    {
                        var legacyDc = g.GetHdc();
                        try { Check(CaptureScreen(legacyDc, size, bounds), "Captura de referencia"); }
                        finally { g.ReleaseHdc(legacyDc); }
                    }
                };
                capture();
                p.Refresh();
                var cpu = p.TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                for (int j = 0; j < 20; j++)
                {
                    capture();
                    int remaining = (j + 1) * 500 - (int)clock.ElapsedMilliseconds;
                    if (remaining > 0) Thread.Sleep(remaining);
                }
                ReadProcess(log, size.Width + "x" + size.Height, p);
                log.WriteLine("CPU normalizado a 2 Hz: {0:F3} %; {1} bpp",
                    (p.TotalProcessorTime - cpu).TotalSeconds / clock.Elapsed.TotalSeconds * 100 / Environment.ProcessorCount,
                    baseline ? 32 : 24);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length != 1) return 2;
            Program.DataDir = Path.GetDirectoryName(args[0]);
            Application.EnableVisualStyles();
            using (var log = new StreamWriter(args[0]) { AutoFlush = true })
            using (var target = new Form { Text = "MacDock A1: ventana de prueba", BackColor = Color.AliceBlue,
                StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(90, 90, 460, 320) })
            using (var process = Process.GetCurrentProcess())
            try
            {
                target.Controls.Add(new Label { Text = "Prueba de apertura, minimización y cierre", Dock = DockStyle.Top });
                target.Show();
                _testWindow = target.Handle;
                target.Activate();
                N.SetForegroundWindow(_testWindow);
                bool withIcon = false;
                var work = Screen.PrimaryScreen.WorkingArea;
                var fallback = new Point(work.Left + work.Width / 2, work.Bottom - 1);
                Init(target, (hwnd, pid) => withIcon ? (Point?)new Point(200, 380) : null, r => fallback);
                bool windowsEffects = Ui.ClientAreaAnimation;
                log.WriteLine("ClientAreaAnimation real: " + windowsEffects);
                ApplyConfig(new WindowAnimationConfig());
                OnWindowEvent(0x8002, _testWindow);
                Check(_pendingOpen.Count == 0 && _active.Count == 0, "Interruptor apagado");
                ApplyConfig(new WindowAnimationConfig { AnimVentanas = true, ClientAreaAnimation = false, Diagnostico = true });
                OnWindowEvent(0x8002, _testWindow);
                Check(_pendingOpen.Count == 0 && _captureThread == null, "Movimiento reducido");
                ApplyConfig(new WindowAnimationConfig { AnimVentanas = true });
                OnForegroundChanged(IntPtr.Zero);
                target.Hide();
                for (int i = 0; i <= 60; i++)
                {
                    if (i % 10 == 0) ReadProcess(log, "ciclo " + i, process);
                    if (i == 60) break;
                    withIcon = i % 2 == 0;
                    using (var cycle = new Form { Text = "MacDock A1: ciclo " + (i + 1), BackColor = Color.AliceBlue,
                        StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(90, 90, 460, 320) })
                    {
                        var hwnd = _testWindow = cycle.Handle;
                        cycle.Show();
                        OnWindowEvent(0x8002, hwnd);
                        Check(WaitFor(() => AlreadyAnimating(hwnd), 450), "Apertura " + i);
                        Check(WaitFor(() => !AnyOverlayActive(), 600), "Fin apertura");
                        Check(SnapshotReady(hwnd), "Sin captura tras apertura");
                        lock (_lock) _snapAt = Stopwatch.GetTimestamp() - 9 * Stopwatch.Frequency;
                        cycle.WindowState = FormWindowState.Minimized;
                        OnWindowEvent(0x0016, hwnd);
                        Check(_active.Count == 1 && _active[0].GenieFallback == !withIcon &&
                            (withIcon || _active[0].GenieTarget == fallback), "Destino Genie o captura de 9 s");
                        Check(WaitFor(() => !AnyOverlayActive(), 750), "Fin Genie");
                        cycle.WindowState = FormWindowState.Normal;
                        OnWindowEvent(0x0017, hwnd);
                        Check(WaitFor(() => AlreadyAnimating(hwnd), 450), "Restauración");
                        Check(WaitFor(() => !AnyOverlayActive(), 600), "Fin restauración");
                        lock (_lock) _snapAt = Stopwatch.GetTimestamp() - 9 * Stopwatch.Frequency;
                        cycle.Hide();
                        OnWindowEvent(0x8003, hwnd);
                        Check(AlreadyPendingClose(hwnd), "HIDE sin copia válida");
                        Color pixel = _pendingClose[hwnd].Image.GetPixel(20, 60);
                        cycle.Close();
                        OnWindowEvent(0x8001, hwnd);
                        Check(AlreadyAnimating(hwnd), "Confirmación DESTROY");
                        Check(!SnapshotReady(hwnd), "La caché conservó un HWND destruido");
                        Check(_active[0].Snapshot.GetPixel(20, 60) == pixel, "La copia cambió al liberar el DIB");
                        Check(WaitFor(() => !AnyOverlayActive() && _deferredTimers.Count == 0, 750), "Overlay o timer vivo");
                    }
                }
                Shutdown();
                Check(WaitFor(() => { lock (_lock) return _captureWorkers == 0; }, 1000), "Hilo vivo");
                target.Bounds = Rectangle.Inflate(work, -12, -12);
                _testWindow = target.Handle;
                target.Show();
                target.Activate();
                N.SetForegroundWindow(_testWindow);
                var bounds = GetWindowBounds(_testWindow);
                Check(N.GetForegroundWindow() == _testWindow, "Ventana de medida sin primer plano");
                MeasureCapture(log, process, bounds, true);
                MeasureCapture(log, process, bounds, false);
                Check(CaptureSize(new Size(3840, 2160)) == new Size(1920, 1080), "Límite 1080p");
                Check(CaptureSize(new Size(600, 900)) == new Size(600, 900), "Escaló una ventana pequeña");
                log.WriteLine("A1 OK; comienza reposo en primer plano.");
                ApplyConfig(new WindowAnimationConfig { AnimVentanas = true });
                using (var end = new System.Windows.Forms.Timer { Interval = 195000 })
                {
                    end.Tick += (s, e) => target.Close();
                    end.Start();
                    Application.Run(target);
                }
                return 0;
            }
            catch (Exception ex) { log.WriteLine(ex); return 1; }
            finally { Shutdown(); }
        }
    }
}

namespace MacDock
{
    using System;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Windows.Forms;

    // Compile into the temporary MacDock test build, not the distribution.
    partial class ControlCenter
    {
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        bool c4SimulatedWindow;

        static Bitmap CodeBackdrop(Size size, int kind)
        {
            var image = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb);
            var bg = new[] { Color.FromArgb(40, 41, 45), Color.FromArgb(239, 240, 243), Color.FromArgb(27, 67, 83) };
            var ink = new[] { Color.FromArgb(185, 187, 194), Color.FromArgb(67, 69, 80), Color.FromArgb(244, 197, 110) };
            using (var g = Graphics.FromImage(image))
            using (var font = new Font("Consolas", 12, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(ink[kind]))
            {
                g.Clear(bg[kind]);
                for (int y = -4; y < size.Height; y += 12)
                {
                    if (kind == 2 && y % 48 == 8) g.FillRectangle(Brushes.Teal, 0, y, size.Width, 13);
                    g.DrawString(y % 36 == 8 ? "    return colors[index] ?? fallback;" :
                        "var panel = new Rectangle(x, y, w, h);", font, brush, new PointF(2 + (y % 5) * 3, y));
                }
            }
            return image;
        }

        internal static void RunC4(string output)
        {
            string folder = Path.GetDirectoryName(output);
            bool baseline = Environment.GetEnvironmentVariable("MACDOCK_TEST_C4_BASE") == "1";
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
            {
                for (int step = 0; step < 3; step++)
                {
                    float scale = 1 + step * .25f;
                    var area = new Rectangle(0, 0, 1536, 824);
                    var anchor = new Point(1180, area.Bottom - 8);
                    using (var center = new ControlCenter(scale, false, anchor, area, false, null, true, true, 65, 35))
                    using (var reference = CodeBackdrop(area.Size, 2))
                    {
                        if (step == 2)
                        {
                            center.pieces &= ~(1 << MusicPiece);
                            center.LayoutCapsules();
                        }
                        var initial = center.Bounds;
                        center.LoadC4Backdrop(reference, baseline);
                        center.wifiDrawer = center.CreateConnections(false);
                        center.AddDrawer(center.wifiDrawer);
                        center.wifiDrawer.SetRows(C4Rows(8, DeviceGlyph.Wifi), "");
                        center.expandedDrawer = center.wifiDrawer;
                        center.ResizeDrawer(center.wifiDrawer, false);
                        using (var pixels = new Bitmap(center.Width, center.Height))
                        using (var g = Graphics.FromImage(pixels))
                        {
                            center.OnPaintBackground(new PaintEventArgs(g, center.ClientRectangle));
                            long sum = 0;
                            int max = 0, count = 0;
                            for (int y = 0; y < pixels.Height; y++)
                                for (int x = 0; x < (int)(8 * scale); x++)
                                {
                                    Color a = pixels.GetPixel(x, y), b = reference.GetPixel(center.Left + x, center.Top + y);
                                    int r = Math.Abs(a.R - b.R), gr = Math.Abs(a.G - b.G), bl = Math.Abs(a.B - b.B);
                                    sum += r + gr + bl; max = Math.Max(max, Math.Max(r, Math.Max(gr, bl))); count += 3;
                                }
                            report.WriteLine("{0:P0}: delta Y={1} px, error medio={2:F3}, máximo={3}",
                                scale, center.Top - initial.Top, (double)sum / count, max);
                            if (center.Top >= initial.Top || (baseline ? max <= 1 : max > 1))
                                throw new InvalidOperationException("Cobertura de captura al abrir Wi-Fi.");
                        }
                        C4Memory(report, process, "Abierto");
                    }
                }
                foreach (bool light in new[] { true, false })
                using (var center = CreateSettingsPreview(false, light, 1.25f, false, 65, 35))
                using (var drawer = center.CreateConnections(false))
                {
                    drawer.SetRows(C4Rows(12, DeviceGlyph.Wifi), "");
                    drawer.Size = new Size(320, 230);
                    using (var bitmap = new Bitmap(drawer.Width, drawer.Height))
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        g.Clear(center.BackColor);
                        drawer.PaintDrawer(g);
                        string path = Path.Combine(folder, light ? "clasico-claro.png" : "clasico-oscuro.png");
                        bitmap.Save(path, ImageFormat.Png);
                    }
                }
                using (var reference = CodeBackdrop(new Size(1536, 824), 2))
                for (int i = 0; i <= 60; i++)
                {
                    using (var center = new ControlCenter(1, false, new Point(1180, 816),
                        new Rectangle(0, 0, 1536, 824), false, null, true, true, 65, 35))
                    {
                        center.LoadC4Backdrop(reference, baseline);
                        center.wifiDrawer = center.CreateConnections(false);
                        center.AddDrawer(center.wifiDrawer);
                        center.wifiDrawer.SetRows(C4Rows(8, DeviceGlyph.Wifi), "");
                        center.expandedDrawer = center.wifiDrawer;
                        center.ResizeDrawer(center.wifiDrawer, false);
                    }
                    if (i % 10 == 0) C4Memory(report, process, i.ToString());
                }
                if (!baseline) C4Drawers(folder, report, process);
            }
        }

        internal static void RunC4DrawerOnly(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var process = Process.GetCurrentProcess())
                C4Drawers(Path.GetDirectoryName(output), report, process);
        }

        static void C4Drawers(string folder, TextWriter report, Process process)
        {
            string[] names = { "Wi-Fi", "Bluetooth", "Audio" };
            bool classic = Environment.GetEnvironmentVariable("MACDOCK_TEST_C4_DRAWER_BASE") == "1";
            var area = new Rectangle(0, 0, 1536, 824);
            var anchor = new Point(1180, 15);
            foreach (bool light in new[] { true, false })
            for (int bg = 0; bg < 3; bg++)
            using (var reference = CodeBackdrop(area.Size, bg))
            for (int kind = 0; kind < 3; kind++)
            for (int dpi = 0; dpi < 3; dpi++)
            using (var center = new ControlCenter(1 + dpi * .25f, light, anchor, area, true, null, true, true, 65, 35))
            {
                center.pieces &= ~(1 << MusicPiece);
                center.LayoutCapsules();
                center.LoadC4Backdrop(reference, classic);
                using (var drawer = center.C4Drawer(kind, classic))
                {
                    center.AddDrawer(drawer);
                    foreach (int count in new[] { 0, 1, 5, 12 })
                    {
                        var rows = C4Rows(count, kind == 0 ? DeviceGlyph.Wifi : kind == 1 ? DeviceGlyph.Headset : DeviceGlyph.Speaker);
                        drawer.SetRows(rows, kind == 1 ? "Bluetooth desactivado" : "Sin dispositivos");
                        center.ChangeDrawer(drawer, false);
                        if (drawer.Height < 65) throw new InvalidOperationException("Desplegable sin espacio.");
                        if (count > 0)
                        {
                            drawer.Report(rows[0], true, "Consultando…");
                            C4Click(drawer, rows, count, false);
                            drawer.Report(rows[0], false, "No se pudo completar.");
                            C4Click(drawer, rows, count, true);
                        }
                        if (bg == 2 && (count == 0 || count == 12))
                        using (var image = new Bitmap(drawer.Width, drawer.Height))
                        using (var g = Graphics.FromImage(image))
                        {
                            drawer.PaintDrawer(g);
                            image.Save(Path.Combine(folder, string.Format("banco-{0}-{1}-{2}-{3}.png", light, kind, dpi, count)), ImageFormat.Png);
                        }
                        center.ChangeDrawer(drawer, false);
                    }
                }
            }
            report.WriteLine("Banco: 0/1/5/12, estados, clic y rueda, 3 módulos, 2 temas y 3 escalas.");
            using (var reference = CodeBackdrop(area.Size, 2))
            for (int kind = 0; kind < 3; kind++)
            {
                for (int i = 0; i <= 60; i++)
                {
                    var center = new ControlCenter(1, false, anchor, area, true, null, true, true, 65, 35);
                    DeviceDrawer drawer;
                    using (center)
                    {
                        center.LoadC4Backdrop(reference, classic);
                        drawer = center.C4Drawer(kind, classic);
                        center.AddDrawer(drawer);
                        drawer.SetRows(C4Rows(12, DeviceGlyph.Device), "");
                        center.ChangeDrawer(drawer, true);
                        center.FinishDrawerResize();
                        if (i == 60) C4Memory(report, process, names[kind] + " abierto");
                        center.ChangeDrawer(drawer, true);
                        center.FinishDrawerResize();
                    }
                    if (!drawer.IsDisposed || center.glassSharp != null || center.glassBlur != null ||
                        center.drawerAnimation != null || center.drawerRead != null)
                        throw new InvalidOperationException("Recursos de dispositivo vivos.");
                    if (i % 10 == 0) C4Memory(report, process, names[kind] + " " + i);
                }
            }
        }

        internal static void C4Screen(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var scene = new Form { StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
                TopMost = true, Bounds = Screen.FromPoint(Cursor.Position).WorkingArea, Text = "MacDock: fondo C4 simulado" })
            using (var mosaic = new Bitmap(6 * 174, 3 * 475))
            using (var sheet = Graphics.FromImage(mosaic))
            using (var label = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
            {
                sheet.Clear(Color.FromArgb(22, 25, 31));
                scene.Show();
                int tile = 0;
                for (int bg = 0; bg < 3; bg++)
                using (var fixture = CodeBackdrop(scene.ClientSize, bg))
                {
                    using (var g = Graphics.FromImage(fixture))
                        g.FillRectangle(Brushes.Lime, 15, 15, 16, 16);
                    scene.BackgroundImage = fixture;
                    foreach (bool light in new[] { true, false })
                    for (int kind = 0; kind < 3; kind++)
                    {
                        scene.Activate();
                        scene.Refresh();
                        Application.DoEvents();
                        if (DwmFlush() != 0) { report.WriteLine("NO VERIFICADO: DWM."); return; }
                        var area = scene.Bounds;
                        var anchor = new Point(area.Left + area.Width / 2, area.Bottom - 8);
                        using (var center = new ControlCenter(1, light, anchor, area, false, null, true, true, 65, 35))
                        using (var marker = new Bitmap(1, 1))
                        {
                            center.c4SimulatedWindow = true;
                            using (var g = Graphics.FromImage(marker))
                                g.CopyFromScreen(area.X + 20, area.Y + 20, 0, 0, marker.Size);
                            if (marker.GetPixel(0, 0).ToArgb() != Color.Lime.ToArgb())
                            {
                                report.WriteLine("NO VERIFICADO: CopyFromScreen no devolvió el marcador de la ventana simulada.");
                                return;
                            }
                            center.CaptureCapsuleBackdrop();
                            if (center.glassSharp == null)
                            {
                                report.WriteLine("NO VERIFICADO: no se obtuvo la captura real.");
                                return;
                            }
                            var capture = center.CapsuleCaptureBounds();
                            for (int y = 8; y < capture.Height; y += 13)
                                for (int x = 8; x < capture.Width; x += 11)
                                    if (center.glassSharp.GetPixel(x, y).ToArgb() !=
                                        fixture.GetPixel(capture.X - area.X + x, capture.Y - area.Y + y).ToArgb())
                                    {
                                        report.WriteLine("NO VERIFICADO: la captura no coincide con el fondo de prueba.");
                                        return;
                                    }
                            center.Show();
                            center.Activate();
                            N.SetForegroundWindow(center.Handle);
                            var drawer = center.C4Drawer(kind);
                            center.AddDrawer(drawer);
                            drawer.SetRows(C4Rows(5, kind == 0 ? DeviceGlyph.Wifi :
                                kind == 1 ? DeviceGlyph.Headset : DeviceGlyph.Speaker), "");
                            center.ChangeDrawer(drawer, false);
                            center.Refresh();
                            Application.DoEvents();
                            if (DwmFlush() != 0 || !drawer.Visible)
                            {
                                report.WriteLine("NO VERIFICADO: el Centro de prueba no está visible.");
                                return;
                            }
                            using (var frame = new Bitmap(center.Width, center.Height, PixelFormat.Format24bppRgb))
                            using (var g = Graphics.FromImage(frame))
                            {
                                g.CopyFromScreen(center.Location, Point.Empty, frame.Size);
                                var source = new Point(center.Left - area.Left, center.Top - area.Top);
                                if (frame.GetPixel(2, 2).ToArgb() != fixture.GetPixel(source.X + 2, source.Y + 2).ToArgb() ||
                                    frame.GetPixel(drawer.Left + drawer.Width / 2, drawer.Top + 2).ToArgb() ==
                                    fixture.GetPixel(source.X + drawer.Left + drawer.Width / 2, source.Y + drawer.Top + 2).ToArgb())
                                {
                                    report.WriteLine("NO VERIFICADO: el fotograma no muestra el panel sobre el fondo de prueba.");
                                    return;
                                }
                                int height = Math.Min(445, frame.Height * 164 / frame.Width);
                                int x = tile % 6 * 174 + 5, y = tile++ / 6 * 475;
                                sheet.DrawString((light ? "Claro · " : "Oscuro · ") +
                                    (kind == 0 ? "Wi-Fi" : kind == 1 ? "Bluetooth" : "Audio") + " · " +
                                    (bg == 0 ? "fondo oscuro" : bg == 1 ? "fondo claro" : "color"), label, Brushes.White, x, y + 3);
                                sheet.DrawImage(frame, x, y + 23, frame.Width * height / frame.Height, height);
                            }
                            center.Close();
                        }
                    }
                    scene.BackgroundImage = null;
                }
                mosaic.Save(Path.Combine(Path.GetDirectoryName(output), "mosaico-c4.png"), ImageFormat.Png);
                report.WriteLine("Mosaico: 18 capturas verificadas.");
            }
        }

        DeviceDrawer C4Drawer(int kind, bool classic = false)
        {
            if (!classic) return kind == 1 ? CreateBluetoothDrawer() : CreateConnections(kind == 2);
            // Use the same creation path as the classic center, without queries.
            var layout = capsules;
            try { capsules = null; return C4Drawer(kind); }
            finally { capsules = layout; }
        }

        static void C4Click(DeviceDrawer drawer, DeviceRow[] rows, int count, bool enabled)
        {
            int invoked = -1;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                rows[i].Activate = () => invoked = index;
            }
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var list = (Rectangle)typeof(DeviceDrawer).GetField("list", flags).GetValue(drawer);
            var point = new Point(list.Left + 4, list.Top + 4);
            if (count == 12 && enabled)
                typeof(DeviceDrawer).GetMethod("OnMouseWheel", flags).Invoke(drawer,
                    new object[] { new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, -120) });
            var args = new object[] { new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0) };
            typeof(DeviceDrawer).GetMethod("OnMouseDown", flags).Invoke(drawer, args);
            typeof(DeviceDrawer).GetMethod("OnMouseUp", flags).Invoke(drawer, args);
            if (invoked != (!enabled ? -1 : count == 12 ? 1 : 0))
                throw new InvalidOperationException("La fila no conservó su acción u orden.");
        }

        void LoadC4Backdrop(Bitmap reference, bool baseline)
        {
            var capture = baseline ? Bounds : CapsuleCaptureBounds();
            glassOrigin = capture.Location;
            glassSharp = reference.Clone(capture, PixelFormat.Format24bppRgb);
            BlurCapsuleBackdrop();
        }

        static DeviceRow[] C4Rows(int count, DeviceGlyph glyph)
        {
            var rows = new DeviceRow[count];
            for (int i = 0; i < count; i++)
                rows[i] = new DeviceRow { Name = "Simulado " + i + (i == 1 ? new string('W', 70) : ""),
                    Detail = i == 0 ? "Conectado" : "Disponible", Glyph = glyph, Active = i == 0 };
            return rows;
        }

        static int CountNear(Bitmap bitmap, Color target, int tolerance)
        {
            int found = 0;
            for (int y = 0; y < bitmap.Height; y += 3)
                for (int x = 0; x < bitmap.Width; x += 3)
                {
                    var c = bitmap.GetPixel(x, y);
                    if (Math.Abs(c.R - target.R) <= tolerance && Math.Abs(c.G - target.G) <= tolerance &&
                        Math.Abs(c.B - target.B) <= tolerance) found++;
                }
            return found;
        }

        static void ShotCenter(ControlCenter center, bool capsules, string path)
        {
            using (var bitmap = new Bitmap(Math.Max(8, center.Width), Math.Max(8, center.Height)))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(center.BackColor);
                if (capsules) center.OnPaintBackground(new PaintEventArgs(g, center.ClientRectangle));
                center.OnPaint(new PaintEventArgs(g, center.ClientRectangle));
                var drawer = center.expandedDrawer;
                if (drawer != null)
                {
                    // TextAt usa GDI, que ignora la transformacion: se pinta en su propio
                    // lienzo y se pega en la posicion del cajon.
                    using (var part = new Bitmap(Math.Max(1, drawer.Width), Math.Max(1, drawer.Height)))
                    using (var pg = Graphics.FromImage(part))
                    {
                        drawer.PaintDrawer(pg);
                        g.DrawImageUnscaled(part, drawer.Left, drawer.Top);
                    }
                }
                bitmap.Save(path, ImageFormat.Png);
                if (drawer != null)
                    Check2(CountNear(bitmap, PeripheralRing.AutoColor(80, center.light), 22) > 2, "centro: anillos en el cajón");
            }
        }

        static void Check2(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal static void CaptureBh1BCenters(string captures, DateTime clock,
            Func<int, IList<PeripheralEntry>> corpus, TextWriter report, Process process)
        {
            var area = new Rectangle(0, 0, 1536, 824);
            var anchor = new Point(1180, area.Bottom - 8);
            long[] paintTicks = new long[240];
            foreach (bool capsules in new[] { false, true })
                foreach (bool light in new[] { true, false })
                {
                    SetPeripherals(corpus(6), null, null, 0, 0, true);
                    using (var reference = CodeBackdrop(area.Size, 2))
                    using (var center = new ControlCenter(1.25f, light, anchor, area, false, null, capsules, true, 65, 35))
                    {
                        if (capsules) center.LoadC4Backdrop(reference, false);
                        center.UpdatePeripherals();
                        Check2(capsules || center.peripheralButton != null, "centro: sección");
                        center.TogglePeripheralDrawer();
                        center.FinishDrawerResize();
                        Check2(center.peripheralDrawer != null && center.expandedDrawer == center.peripheralDrawer, "centro: cajón");
                        Check2(center.peripheralDrawer.Height >= 66 * 1.25f, "centro: alto del cajón");
                        ShotCenter(center, capsules, Path.Combine(captures, "centro-" +
                            (capsules ? "capsulas" : "clasico") + "-" + (light ? "claro" : "oscuro") + "-con.png"));
                        using (var bitmap = new Bitmap(center.peripheralDrawer.Width, center.peripheralDrawer.Height))
                        using (var g = Graphics.FromImage(bitmap))
                            for (int i = 0; i < paintTicks.Length; i++)
                            {
                                long started = Stopwatch.GetTimestamp();
                                center.peripheralDrawer.PaintDrawer(g);
                                paintTicks[i] = Stopwatch.GetTimestamp() - started;
                            }
                        center.TogglePeripheralDrawer();
                        center.FinishDrawerResize();
                    }
                    SetPeripherals(null, null, null, 0, 0, true);
                    using (var center = new ControlCenter(1.25f, light, anchor, area, false, null, capsules, true, 65, 35))
                    {
                        center.UpdatePeripherals();
                        Check2(center.peripheralButton == null && center.peripheralDrawer == null, "centro: sección oculta");
                        Rectangle baseArea = center.baseBounds;
                        Check2(center.Height == baseArea.Height, "centro: sin hueco");
                        ShotCenter(center, capsules, Path.Combine(captures, "centro-" +
                            (capsules ? "capsulas" : "clasico") + "-" + (light ? "claro" : "oscuro") + "-sin.png"));
                    }
                }
            Array.Sort(paintTicks);
            double p95 = 1000.0 * paintTicks[(int)(paintTicks.Length * 0.95)] / Stopwatch.Frequency;
            Check2(p95 <= 8.0, "centro: pintura p95");
            report.WriteLine("Centros: 8 PNG (clásico/cápsulas, claro/oscuro, con/sin), cajón p95={0:F3} ms (límite 8).", p95);

            SetPeripherals(corpus(6), null, null, 0, 0, true);
            process.Refresh();
            long privateStart = process.PrivateMemorySize64;
            int handleStart = process.HandleCount;
            int gdiStart = GetGuiResources(process.Handle, 0), userStart = GetGuiResources(process.Handle, 1);
            var samples = new double[7];
            var handles = new int[7];
            samples[0] = privateStart / 1048576.0; handles[0] = handleStart;
            for (int i = 0; i <= 120; i++)
            {
                bool capsules = i >= 60;
                using (var center = new ControlCenter(1, false, anchor, area, false, null, capsules, true, 65, 35))
                {
                    center.UpdatePeripherals();
                    center.TogglePeripheralDrawer();
                    center.FinishDrawerResize();
                    Application.DoEvents();
                }
                if (i % 20 == 19 || i == 0)
                {
                    process.Refresh();
                    int slot = Math.Min(6, (i + 1) / 20);
                    samples[slot] = process.PrivateMemorySize64 / 1048576.0;
                    handles[slot] = process.HandleCount;
                    C4Memory(report, process, "Centros " + (i + 1));
                }
            }
            process.Refresh();
            double second = samples[6] - samples[3];
            Check2(samples[6] - samples[0] <= 1.5, "centros: Private +1,5 MiB");
            Check2(second <= 1.0, "centros: sin crecimiento lineal");
            Check2(handles[6] - handles[0] <= 10 && handles[6] - handles[3] <= 4, "centros: handles");
            Check2(GetGuiResources(process.Handle, 0) - gdiStart <= 6 &&
                GetGuiResources(process.Handle, 1) - userStart <= 6, "centros: GDI/USER");
            report.WriteLine("Centros: 60 aperturas clásico + 60 cápsulas: Private {0:F2} -> {1:F2} MiB; tramo final {2:+0.00;-0.00} MiB; handles {3} -> {4}.",
                samples[0], samples[6], second, handles[0], handles[6]);
        }

        static void C4Memory(TextWriter report, Process process, string label)
        {
            process.Refresh();
            report.WriteLine("{0}: Private={1:F2} MiB H={2} GDI/USER={3}/{4}", label,
                process.PrivateMemorySize64 / 1048576.0, process.HandleCount,
                GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
        }

        static double Luminance(Color c)
        {
            return .2126 * LinearChannel(c.R) + .7152 * LinearChannel(c.G) + .0722 * LinearChannel(c.B);
        }

        static double Contrast(Color a, Color b)
        {
            double hi = Math.Max(Luminance(a), Luminance(b)), lo = Math.Min(Luminance(a), Luminance(b));
            return (hi + .05) / (lo + .05);
        }

        static Color Blend(Color top, Color bottom)
        {
            double a = top.A / 255.0;
            return Color.FromArgb((int)Math.Round(top.R * a + bottom.R * (1 - a)),
                (int)Math.Round(top.G * a + bottom.G * (1 - a)), (int)Math.Round(top.B * a + bottom.B * (1 - a)));
        }

        static double Spread(Bitmap bitmap, Rectangle r)
        {
            double sum = 0, squared = 0;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    double l = Luminance(bitmap.GetPixel(x, y));
                    sum += l; squared += l * l;
                }
            int n = r.Width * r.Height;
            return Math.Sqrt(Math.Max(0, squared / n - sum * sum / (n * n)));
        }

        static byte[] CC2Bytes(Bitmap bitmap, out int stride)
        {
            var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            stride = data.Stride;
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            bitmap.UnlockBits(data);
            return bytes;
        }

        static void PrepCC2(ControlCenter center, string state)
        {
            center.wifiState = 1; center.btState = 0; center.mediaTitle = "No se reproduce";
            center.capsuleBrightness = true;
            switch (state)
            {
                case "hover": center.capsuleHover = WifiPiece; break;
                case "pressed": center.pressedPiece = WifiPiece; break;
                case "disabled":
                    center.wifiState = -1; center.btState = -1; center.capsuleBrightness = false;
                    break;
                case "edit": center.editingPieces = true; break;
                case "drawer":
                    center.wifiDrawer = center.CreateConnections(false);
                    center.AddDrawer(center.wifiDrawer);
                    center.wifiDrawer.SetRows(C4Rows(5, DeviceGlyph.Wifi), "");
                    center.expandedDrawer = center.wifiDrawer;
                    center.ResizeDrawer(center.wifiDrawer, false);
                    break;
            }
            center.LayoutCapsules();
        }

        static Bitmap RenderCC2(ControlCenter center)
        {
            var bitmap = new Bitmap(Math.Max(8, center.Width), Math.Max(8, center.Height));
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(center.BackColor);
                center.OnPaintBackground(new PaintEventArgs(g, center.ClientRectangle));
                center.OnPaint(new PaintEventArgs(g, center.ClientRectangle));
                var drawer = center.expandedDrawer;
                if (drawer != null)
                    using (var part = new Bitmap(Math.Max(1, drawer.Width), Math.Max(1, drawer.Height)))
                    using (var pg = Graphics.FromImage(part))
                    {
                        pg.Clear(center.BackColor);
                        drawer.PaintDrawer(pg);
                        g.DrawImageUnscaled(part, drawer.Left, drawer.Top);
                    }
            }
            return bitmap;
        }

        static long CountChroma(ControlCenter center, Bitmap bitmap, out int worst)
        {
            worst = 0; long bad = 0;
            if (center.capsules == null) return 0;
            using (var mask = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppArgb))
            {
                using (var mg = Graphics.FromImage(mask))
                {
                    mg.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var rim = new Pen(Color.White, 3f))
                        for (int i = 0; i < center.capsules.Length; i++)
                        {
                            var path = center.capsulePaths[i];
                            if (path == null) continue;
                            mg.FillPath(Brushes.White, path);
                            mg.DrawPath(rim, path);
                        }
                }
                int ms, ps;
                var mb = CC2Bytes(mask, out ms);
                var pb = CC2Bytes(bitmap, out ps);
                for (int y = 0; y < bitmap.Height; y++)
                    for (int x = 0; x < bitmap.Width; x++)
                    {
                        if (mb[y * ms + x * 4 + 3] < 40) continue;
                        int i = y * ps + x * 4;
                        int diff = Math.Max(Math.Abs(pb[i + 2] - pb[i + 1]),
                            Math.Max(Math.Abs(pb[i + 1] - pb[i]), Math.Abs(pb[i + 2] - pb[i])));
                        worst = Math.Max(worst, diff);
                        if (diff > 12) bad++;
                    }
            }
            return bad;
        }

        static long CountWholeChroma(Bitmap bitmap, out int worst)
        {
            worst = 0; long bad = 0;
            int stride;
            var bytes = CC2Bytes(bitmap, out stride);
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                {
                    int i = y * stride + x * 4;
                    int diff = Math.Max(Math.Abs(bytes[i + 2] - bytes[i + 1]),
                        Math.Max(Math.Abs(bytes[i + 1] - bytes[i]), Math.Abs(bytes[i + 2] - bytes[i])));
                    worst = Math.Max(worst, diff);
                    if (diff > 12) bad++;
                }
            return bad;
        }

        // Contraste entre el píxel más oscuro y el más claro del recorte: en texto mide
        // tinta contra fondo (o contra el halo, en cristal).
        static double CropContrast(Bitmap bitmap, RectangleF area)
        {
            var r = Rectangle.Round(area);
            r.Intersect(new Rectangle(0, 0, bitmap.Width, bitmap.Height));
            if (r.Width <= 0 || r.Height <= 0) return 0;
            double low = double.MaxValue, high = -1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    double l = Luminance(bitmap.GetPixel(x, y));
                    if (l < low) low = l;
                    if (l > high) high = l;
                }
            return (high + .05) / (low + .05);
        }

        static string BitmapHash(Bitmap bitmap)
        {
            if (bitmap == null) return "n/a";
            int stride;
            var bytes = CC2Bytes(bitmap, out stride);
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        internal static void RunCC2(string output)
        {
            bool baseline = Environment.GetEnvironmentVariable("MACDOCK_TEST_CC2_BASE") == "1";
            string folder = Path.GetDirectoryName(output);
            string shots = Path.Combine(folder, "cc2-shots");
            Directory.CreateDirectory(shots);
            var area = new Rectangle(0, 0, 1536, 824);
            var anchor = new Point(1180, area.Bottom - 8);
            string[] states = { "idle", "hover", "pressed", "focus", "disabled", "edit", "drawer" };
            using (var report = new StreamWriter(output) { AutoFlush = true })
            {
                foreach (bool light in new[] { true, false })
                using (var backdrop = CodeBackdrop(area.Size, light ? 1 : 0))
                {
                    long[] bad = new long[2];
                    int[] worst = new int[2];
                    for (int dpi = 0; dpi < 3; dpi++)
                    {
                        float scale = 1 + .25f * dpi;
                        foreach (string state in states)
                            for (int g = 0; g < 2; g++)
                            {
                                bool glass = g == 1;
                                using (var center = new ControlCenter(scale, light, anchor, area, false, null, true, glass, 65, 35))
                                {
                                    PrepCC2(center, state);
                                    if (glass) center.LoadC4Backdrop(backdrop, false);
                                    using (var bmp = RenderCC2(center))
                                    {
                                        bmp.Save(Path.Combine(shots, string.Format("cc2-{0}-{1}-{2}-{3}.png",
                                            light ? "claro" : "oscuro", glass ? "glass" : "plano", dpi, state)), ImageFormat.Png);
                                        int pixelWorst;
                                        long count = CountChroma(center, bmp, out pixelWorst);
                                        bad[g] += count;
                                        worst[g] = Math.Max(worst[g], pixelWorst);
                                    }
                                }
                            }
                    }
                    report.WriteLine("Croma {0}: plano={1} px (max {2}); cristal={3} px (max {4})",
                        light ? "claro" : "oscuro", bad[0], worst[0], bad[1], worst[1]);
                    if (!baseline && bad[0] != 0) throw new InvalidOperationException("Cápsulas con color en modo plano.");
                }

                foreach (bool light in new[] { true, false })
                using (var backdrop = CodeBackdrop(area.Size, light ? 1 : 0))
                for (int g = 0; g < 2; g++)
                {
                    bool glass = g == 1;
                    using (var center = new ControlCenter(1, light, anchor, area, false, null, true, glass, 65, 35))
                    {
                        PrepCC2(center, "idle");
                        if (glass) center.LoadC4Backdrop(backdrop, false);
                        using (var bmp = RenderCC2(center))
                        {
                            float s = center.s;
                            var wifi = center.capsules[WifiPiece];
                            float d = 27 * s, ix = wifi.X + 8 * s, iy = wifi.Y + (wifi.Height - d) / 2;
                            float textX = ix + d + 6 * s;
                            double title = CropContrast(bmp, new RectangleF(textX, iy - 2 * s, wifi.Right - textX - 4 * s, 17 * s));
                            double sub = CropContrast(bmp, new RectangleF(textX, iy + 13 * s, wifi.Right - textX - 4 * s, 16 * s));
                            double icon = CropContrast(bmp, new RectangleF(ix, iy, d, d));
                            var disc = bmp.GetPixel((int)(ix + d / 2), (int)(iy + d / 2));
                            var capFill = bmp.GetPixel((int)(wifi.X + wifi.Width * .72f), (int)(wifi.Bottom - 6 * s));
                            double discContrast = Contrast(disc, capFill);
                            var bright = center.rBrightTrack;
                            float end = bright.Right - 4 * s, start = center.CapsuleSliderStart(bright), y = bright.Top + bright.Height / 2;
                            float level = start + (end - start) * center.brightness;
                            var fill = bmp.GetPixel((int)(start + (level - start) / 2), (int)y);
                            var track = bmp.GetPixel((int)(end - 3 * s), (int)y);
                            var thumb = bmp.GetPixel((int)level, (int)y);
                            double fillTrack = Contrast(fill, track), thumbFill = Contrast(thumb, fill);
                            double tileTitle = CropContrast(bmp, new RectangleF(bright.X + 12 * s, bright.Y + 6 * s, 100 * s, 18 * s));
                            double sliderIcon = CropContrast(bmp, new RectangleF(bright.X, bright.Top, 24 * s, bright.Height));
                            if (glass)
                                report.WriteLine("Capa de cristal {0}: sharp={1} blur={2}",
                                    light ? "claro" : "oscuro", BitmapHash(center.glassSharp), BitmapHash(center.glassBlur));
                            report.WriteLine("{0}/{1}: titulo={2:F2} subtitulo={3:F2} icono={4:F2} disco={5:F2} " +
                                "baldosa={6:F2} icono-deslizador={7:F2} relleno/pista={8:F2} pulgar/relleno={9:F2}",
                                light ? "claro" : "oscuro", glass ? "cristal" : "plano", title, sub, icon,
                                discContrast, tileTitle, sliderIcon, fillTrack, thumbFill);
                            if (!baseline && !glass && (title < 4.5 || sub < 4.5 || icon < 3 || discContrast < 3 ||
                                tileTitle < 4.5 || sliderIcon < 3 || fillTrack < 3 || thumbFill < 3))
                                throw new InvalidOperationException("Contraste insuficiente en modo plano.");
                        }
                    }
                }

                foreach (bool light in new[] { true, false })
                for (int g = 0; g < 2; g++)
                using (var preview = CreateSettingsPreview(true, light, 1, g == 1, 65, 35))
                using (var bmp = preview.RenderSettingsPreview(new Size(330, 440), 65, 35))
                {
                    bmp.Save(Path.Combine(shots, string.Format("preview-{0}-{1}.png",
                        light ? "claro" : "oscuro", g == 1 ? "glass" : "plano")), ImageFormat.Png);
                    int worst;
                    long count = CountWholeChroma(bmp, out worst);
                    report.WriteLine("Vista previa {0}/{1}: {2} px con color (max {3})",
                        light ? "claro" : "oscuro", g == 1 ? "cristal" : "plano", count, worst);
                    if (!baseline && g == 0 && count != 0) throw new InvalidOperationException("Vista previa con color.");
                }

                foreach (bool light in new[] { true, false })
                using (var backdrop = CodeBackdrop(area.Size, light ? 1 : 0))
                using (var center = new ControlCenter(1, light, anchor, area, false, null, true, true, 65, 35))
                {
                    center.LoadC4Backdrop(backdrop, false);
                    var devices = new PeripheralEntry[6];
                    for (int i = 0; i < devices.Length; i++)
                        devices[i] = new PeripheralEntry { Id = "p" + i, Name = "Simulado " + i, Type = "Auriculares",
                            Glyph = DeviceGlyph.Headset, Percent = 80 - i * 10, Charging = false,
                            LastSeen = DateTime.Now, Connected = true };
                    SetPeripherals(devices, null, null, 0, 0, true);
                    center.UpdatePeripherals();
                    center.TogglePeripheralDrawer();
                    center.FinishDrawerResize();
                    using (var bmp = new Bitmap(center.peripheralDrawer.Width, center.peripheralDrawer.Height))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        var ticks = new long[240];
                        for (int i = 0; i < ticks.Length; i++)
                        {
                            long started = Stopwatch.GetTimestamp();
                            center.peripheralDrawer.PaintDrawer(g);
                            ticks[i] = Stopwatch.GetTimestamp() - started;
                        }
                        Array.Sort(ticks);
                        report.WriteLine("Cajon {0}: p50={1:F3} p95={2:F3} ms", light ? "claro" : "oscuro",
                            1000.0 * ticks[120] / Stopwatch.Frequency, 1000.0 * ticks[228] / Stopwatch.Frequency);
                    }
                    SetPeripherals(null, null, null, 0, 0, true);
                }
            }
        }

        void MeasureGlass(double[] transmittance, int slot, double[] structure, double[] contrast)
        {            using (var plate = new Bitmap(Width, Height))
            using (var alpha = new Bitmap(Width, Height))
            using (var g = Graphics.FromImage(plate))
            using (var a = Graphics.FromImage(alpha))
            {
                g.DrawImageUnscaled(glassSharp, 0, 0);
                int seen = 0;
                double transparent = 0;
                for (int i = 0; i < capsules.Length; i++)
                {
                    if (capsulePaths[i] == null) continue;
                    var r = capsules[i];
                    int tone = glassTones == null ? 1 : glassTones[i];
                    int material = i >= ScreenPiece ? SliderGlass : CapsuleActive(i) ? ActiveGlass : NormalGlass;
                    var tint = glassTints[material, tone];
                    DrawGlass(g, capsulePaths[i], r, tint, false, false, 0, 0, 1);
                    FillGlassGradient(a, capsulePaths[i], r, tint);
                    FillGlassGradient(a, capsulePaths[i], r, glassReflection);
                    var px = new Point((int)(r.X + r.Width * .5f), (int)(r.Y + r.Height * .5f));
                    transparent += (255 - alpha.GetPixel(px.X, px.Y).A) / 255.0;
                    seen++;
                    var crop = Rectangle.Round(r);
                    crop.Inflate(-10, -8);
                    if (structure != null)
                    {
                        structure[0] = Math.Min(structure[0], Spread(plate, crop) / Spread(glassSharp, crop));
                        // Estimate solid ink against the local halo over the rendered material.
                        Color ink = tone == 0 ? Color.White : Color.FromArgb(16, 17, 19);
                        Color halo = tone == 0 ? Color.FromArgb(214, 0, 0, 0) : Color.FromArgb(224, 255, 255, 255);
                        contrast[0] = Math.Min(contrast[0], Contrast(ink, Blend(halo, plate.GetPixel(px.X, px.Y))));
                    }
                }
                if (seen == 0) throw new InvalidOperationException("Sin cápsulas.");
                transmittance[slot] = transparent / seen;
            }
        }

        public static void RunC3(string mosaicPath)
        {
            int[] intensities = { 0, 65, 100 }, blurs = { 0, 35, 100 };
            const int tileW = 342, tileH = 470;
            using (var mosaic = new Bitmap(tileW * 9, tileH * 6))
            using (var canvas = Graphics.FromImage(mosaic))
            using (var caption = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
            {
                canvas.Clear(Color.FromArgb(15, 16, 19));
                for (int row = 0; row < 6; row++)
                    using (var center = CreateSettingsPreview(true, row < 3, 1, false, 65, 35))
                    {
                        center.glassSharp = CodeBackdrop(center.ClientSize, row % 3);
                        center.glassOrigin = center.Location;
                        center.BlurCapsuleBackdrop();
                        var transmission = new double[3];
                        var structure = new[] { double.PositiveInfinity };
                        var contrast = new[] { double.PositiveInfinity };
                        Console.WriteLine("Tema {0}, fondo {1}", row < 3 ? "claro" : "oscuro", row % 3);
                        for (int blur = 0; blur < 3; blur++)
                            for (int strength = 0; strength < 3; strength++)
                                using (var frame = center.RenderSettingsPreview(new Size(tileW - 12, tileH - 28),
                                    intensities[strength], blurs[blur]))
                                {
                                    int x = (blur * 3 + strength) * tileW, y = row * tileH;
                                    canvas.DrawString(string.Format("{0}/{1} · intensidad {2} · desenfoque {3}",
                                        row < 3 ? "Claro" : "Oscuro", new[] { "gris", "claro", "color" }[row % 3],
                                        intensities[strength], blurs[blur]), caption, Brushes.White, x + 6, y + 3);
                                    canvas.DrawImageUnscaled(frame, x + 6, y + 20);
                                    if (blur == 1) center.MeasureGlass(transmission, strength,
                                        strength == 1 ? structure : null, contrast);
                                }
                        Console.WriteLine("Transmisión del velo 0/65/100: {0:P1} / {1:P1} / {2:P1}",
                            transmission[0], transmission[1], transmission[2]);
                        if (!(transmission[0] > transmission[1] && transmission[1] > transmission[2]))
                            throw new InvalidOperationException("La transmisión no es monótona.");
                        Console.WriteLine("Estructura mínima: {0:P1}; contraste mínimo estimado: {1:F2}:1",
                            structure[0], contrast[0]);
                        if (structure[0] < .25 || contrast[0] < 4.5)
                            throw new InvalidOperationException("Material bajo el umbral.");
                    }
                Directory.CreateDirectory(Path.GetDirectoryName(mosaicPath));
                mosaic.Save(mosaicPath, ImageFormat.Png);
            }
            using (var p = Process.GetCurrentProcess())
                for (int i = -5; i <= 60; i++)
                {
                    var center = CreateSettingsPreview(true, false, 1, true, 65, 35);
                    var blur = center.glassBlur;
                    using (center.RenderSettingsPreview(center.ClientSize, 100, 35)) { }
                    if (!ReferenceEquals(blur, center.glassBlur)) throw new InvalidOperationException("Se recalculó al cambiar intensidad.");
                    center.Dispose();
                    if (center.glassSharp != null || center.glassBlur != null || center.capsuleMotion != null)
                        throw new InvalidOperationException("Recursos del cristal no liberados.");
                    if (i >= 0 && i % 10 == 0)
                    {
                        p.Refresh();
                        Console.WriteLine("C3 {0}: Private={1:F2} MiB handles={2} GDI/USER={3}/{4}", i,
                            p.PrivateMemorySize64 / 1048576.0, p.HandleCount, GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1));
                    }
                }
        }
    }
}

namespace MacDock
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Windows.Forms;

    // Temporary MacDock.exe: /define:E2_TEST /main:MacDock.AdminRestart.
    static partial class AdminRestart
    {
        static string _launchLog, _lastTarget, _lastArgs;
        static bool _fail;
        static readonly List<int> children = new List<int>();

        static Process TestLaunch(string exe, bool toAdmin, string arguments)
        {
            _lastTarget = exe;
            _lastArgs = arguments;
            if (_fail) throw new Win32Exception(1223);   // ERROR_CANCELLED, como un UAC rechazado
            var info = new ProcessStartInfo(exe, "--e2-child " + _launchLog) { UseShellExecute = false };
            var child = Process.Start(info);
            children.Add(child.Id);
            return toAdmin ? child : null;
        }

        // Solo los hijos de esta prueba: nunca una instancia real que este midiendo.
        static void KillChildren()
        {
            foreach (int id in children)
                try { using (var process = Process.GetProcessById(id)) { process.Kill(); process.WaitForExit(3000); } }
                catch { }
            children.Clear();
        }

        static int OtherInstances()
        {
            int id = Process.GetCurrentProcess().Id, count = 0;
            foreach (var process in Process.GetProcessesByName("MacDock")) if (process.Id != id) count++;
            return count;
        }

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static HashSet<int> Shells()
        {
            var set = new HashSet<int>();
            foreach (var name in new[] { "powershell", "pwsh", "cmd" })
                foreach (var process in Process.GetProcessesByName(name)) set.Add(process.Id);
            return set;
        }

        static void WaitForChild()
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 2000)
            {
                foreach (int id in children)
                {
                    try { using (var process = Process.GetProcessById(id)) return; }
                    catch { }
                }
                Thread.Sleep(50);
            }
            throw new InvalidOperationException("La prueba no encontró el proceso hijo");
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--e2-child")
            {
                File.WriteAllText(args[1], "hijo " + Process.GetCurrentProcess().Id);
                Thread.Sleep(6000);
                return 0;
            }
            if (args.Length != 1) return 2;
            using (var log = new StreamWriter(args[0]) { AutoFlush = true })
            try
            {
                if (OtherInstances() > 0)
                {
                    log.WriteLine("Hay otra instancia de MacDock abierta; no se prueba");
                    return 3;
                }
                Program.DataDir = Path.Combine(Path.GetDirectoryName(args[0]), "datos");
                Directory.CreateDirectory(Program.DataDir);
                _launchLog = Path.Combine(Program.DataDir, "hijo.txt");
                string config = Path.Combine(Program.DataDir, "config.ini");
                File.WriteAllText(config, "Prueba=1\r\n");
                var configAt = File.GetLastWriteTimeUtc(config);
                var shells = Shells();

                Check(!Elevated(), "La prueba debe correr sin elevar");
                log.WriteLine("estado=estandar mismoUsuario=" + SameUser());
                string exe = Application.ExecutablePath;
                Check(ValidPath(exe), "La ruta propia debería ser válida");
                Check(!ValidPath("MacDock.exe"), "Aceptó una ruta relativa");
                Check(!ValidPath(Path.Combine(Program.DataDir, "no-existe.exe")), "Aceptó un archivo inexistente");
                Check(!ValidPath(Path.ChangeExtension(exe, ".txt")), "Aceptó una extensión que no es .exe");

                _fail = true;
                string error;
                Check(!RequestRestart(true, out error), "El UAC cancelado devolvió éxito");
                Check(error != null && error.IndexOf("Cancelaste", StringComparison.Ordinal) >= 0, "No informó del cancelado");
                Check(!File.Exists(_launchLog), "El UAC cancelado creó un hijo");
                _fail = false;

                _lastArgs = null;
                Check(RequestRestart(true, out error), "No reinició con privilegios: " + error);
                string adminArgs = _lastArgs;
                WaitForChild();
                log.WriteLine("con privilegios: " + _lastTarget + " " + adminArgs);
                Check(_lastTarget == exe, "No lanzó el propio ejecutable");
                Check(adminArgs != null && adminArgs.StartsWith(Argument + " "), "Falta el argumento fijo");
                Check(adminArgs.Contains("--datos"), "No conservó --datos");
                Check(adminArgs.IndexOf("powershell", StringComparison.OrdinalIgnoreCase) < 0 &&
                      adminArgs.IndexOf("cmd", StringComparison.OrdinalIgnoreCase) < 0, "Usó un intérprete");
                KillChildren();

                File.Delete(_launchLog);
                _lastArgs = null;
                Check(RequestRestart(false, out error), "No reinició sin privilegios: " + error);
                WaitForChild();
                log.WriteLine("sin privilegios: " + _lastTarget + " " + _lastArgs);
                Check(_lastArgs == adminArgs, "Los argumentos cambiaron al bajar privilegios");
                KillChildren();

                Check(File.GetLastWriteTimeUtc(config) == configAt && File.ReadAllText(config) == "Prueba=1\r\n",
                    "El reinicio escribió la configuración");
                var after = Shells();
                after.ExceptWith(shells);
                Check(after.Count == 0, "Aparecieron procesos PowerShell/cmd");
                log.WriteLine("E2 OK: cancelación, estado, ruta, argumentos y sin persistencia");
                return 0;
            }
            catch (Exception ex) { log.WriteLine(ex); return 1; }
            finally { KillChildren(); }
        }
    }
}

#pragma warning disable 1690 // Test runs in the form's own process and UI thread.
namespace MacDock
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Reflection;
    using System.Threading;
    using System.Windows.Forms;

    sealed partial class Island
    {
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static long Pump(int limit, Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done() && clock.ElapsedMilliseconds < limit)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            return clock.ElapsedMilliseconds;
        }

        void SimulateLeave()
        {
            OnMouseEnter(EventArgs.Empty);
            OnMouseLeave(EventArgs.Empty);
        }

        void CheckDelay(TextWriter output, int ms, Func<bool> done)
        {
            Check(autoTimer != null && autoTimer.Interval == ms, "Intervalo incorrecto: " + ms);
            long elapsed = Pump(ms + 700, done);
            Check(done() && autoTimer == null && elapsed >= ms - 35 && elapsed <= ms + 700, "Espera incorrecta: " + elapsed);
            output.WriteLine("{0} ms configurados: {1} ms", ms, elapsed);
        }

        void CheckAnimations(TextWriter output)
        {
            style.HoverMilliseconds = 150;
            foreach (int animation in new[] { 0, 1, 2 })
            {
                style.Animations = animation;
                OnMouseEnter(EventArgs.Empty);
                Pump(850, () => expanded);
                Check(expanded, "Hover con animación " + animation);
                bool animated = animation != 0 && Ui.ClientAreaAnimation;
                Check((motion != null) == animated, "Modo de animación");
                if (animated)
                {
                    Pump(100, () => w > compactBounds.Width + 10);
                    Check(w > compactBounds.Width + 10 && w < expandedBounds.Width, "Punto de inversión");
                }
                var spring = motion;
                float width = w;
                OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0));
                Check(!expanded && (!animated || motion == spring && w == width), "Inversión del resorte");
                Pump(2000, () => motion == null);
                Check(motion == null && w == compactBounds.Width, "Resorte no asentado");
                OnMouseLeave(EventArgs.Empty);
                output.WriteLine("Modo {0}: {1}", animation, animated ? "resorte, inversión en curso" : "cambio inmediato");
            }
        }

        static double Percent(List<double> values, double p)
        {
            var sorted = values.ToArray();
            Array.Sort(sorted);
            return sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * p))];
        }

        static double Median(List<double> values)
        {
            var sorted = values.ToArray();
            Array.Sort(sorted);
            return sorted[sorted.Length / 2];
        }

        // Mide el coste por fotograma de las transiciones. Los timers estan armados pero
        // no se bombea el bucle: cada fotograma se pide a mano para medirlo aislado.
        void CheckMotion(TextWriter output)
        {
            if (mediaAttached) { mediaAttached = false; MediaMonitor.Detach(ApplyMedia, true); }
            Ui.AnimationOverride = true;
            style.Animations = 2;
            style.AutoContract = false;
            style.HoverExpand = false;
            style.EventExpand = false;
            style.Media = true;

            var covers = new List<Bitmap>();
            for (int i = 0; i < 2; i++)
            {
                var bmp = new Bitmap(96, 96);
                using (var g = Graphics.FromImage(bmp))
                using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new Rectangle(0, 0, 96, 96), i == 0 ? Color.FromArgb(52, 120, 200) : Color.FromArgb(200, 84, 52),
                    i == 0 ? Color.FromArgb(214, 236, 255) : Color.FromArgb(255, 222, 198), 45f))
                    g.FillRectangle(brush, 0, 0, 96, 96);
                covers.Add(bmp);
            }
            latest = new MediaMonitor.Track { Title = "Titulo de prueba", Artist = "Artista de prueba", Key = "m1", Playing = true, Art = covers[0] };
            track = latest;

            var names = new[] { "expansion", "contraccion", "panel-derecha", "panel-izquierda", "caratula" };
            var rows = new List<double[]>[names.Length];
            for (int i = 0; i < rows.Length; i++) rows[i] = new List<double[]>();

            // Calentamiento: la primera transicion paga la inicializacion de GDI+.
            Settle(false, IslandPanel.Music);
            ToggleExpansion(true);
            TimeShape(new List<double>());
            Settle(true, IslandPanel.Music);
            ToggleExpansion(true);
            TimeShape(new List<double>());
            Settle(true, IslandPanel.Music);
            SwitchPanel(1);
            TimePanel(new List<double>());
            Settle(true, IslandPanel.Music);
            latest.Art = covers[1];
            BeginMediaEffect(true, false);
            TimePanel(new List<double>());

            for (int series = 0; series < 5; series++)
            {
                var frames = new List<double>();
                Settle(false, IslandPanel.Music);
                ToggleExpansion(true);
                TimeShape(frames);
                rows[0].Add(frames.ToArray());

                frames = new List<double>();
                Settle(true, IslandPanel.Music);
                ToggleExpansion(true);
                TimeShape(frames);
                rows[1].Add(frames.ToArray());

                frames = new List<double>();
                Settle(true, IslandPanel.Music);
                SwitchPanel(1);
                TimePanel(frames);
                rows[2].Add(frames.ToArray());

                frames = new List<double>();
                Settle(true, IslandPanel.Music);
                SwitchPanel(-1);
                TimePanel(frames);
                rows[3].Add(frames.ToArray());

                frames = new List<double>();
                Settle(true, IslandPanel.Music);
                latest.Art = covers[series % 2];
                BeginMediaEffect(true, false);
                TimePanel(frames);
                rows[4].Add(frames.ToArray());
            }

            for (int i = 0; i < names.Length; i++) ReportMotion(output, names[i], rows[i]);

            // Fotogramas intermedios de una transicion, si el banco pide capturas.
            string captures = Environment.GetEnvironmentVariable("MACDOCK_TEST_ISLA_CAPTURES");
            if (!string.IsNullOrEmpty(captures))
            {
                Directory.CreateDirectory(captures);
                Settle(true, IslandPanel.Music);
                SwitchPanel(1);
                CaptureTransition(captures, "panel");
                Settle(true, IslandPanel.Music);
                latest.Art = covers[1];
                BeginMediaEffect(true, false);
                CaptureTransition(captures, "caratula");
            }

            // 60 ciclos de cada tipo, con memoria, handles y CPU cada 10.
            Settle(true, IslandPanel.Music);
            var priv = new double[7];
            var handles = new int[7];
            var gdi = new int[7];
            var user = new int[7];
            var process = Process.GetCurrentProcess();
            TimeSpan cpu;
            var wall = Stopwatch.StartNew();
            // Calentamiento: los primeros ciclos pagan la inicializacion de GDI+.
            for (int i = 0; i < 10; i++)
            {
                ToggleExpansion(true);
                Pump(4000, () => motion == null);
                ToggleExpansion(true);
                Pump(4000, () => motion == null);
            }
            SampleMotion(0, priv, handles, gdi, user);
            process.Refresh(); cpu = process.TotalProcessorTime;
            for (int i = 1; i <= 60; i++)
            {
                ToggleExpansion(true);
                Pump(4000, () => motion == null);
                Check(motion == null, "ciclo: la contraccion no termino");
                ToggleExpansion(true);
                Pump(4000, () => motion == null);
                Check(motion == null, "ciclo: la expansion no termino");
                if (i % 10 == 0) SampleMotion(i / 10, priv, handles, gdi, user);
            }
            wall.Stop(); process.Refresh();
            ReportCycles(output, "Expandir/contraer 60", priv, handles, gdi, user,
                (process.TotalProcessorTime - cpu).TotalMilliseconds, wall.ElapsedMilliseconds);

            wall.Restart();
            SampleMotion(0, priv, handles, gdi, user);
            process.Refresh(); cpu = process.TotalProcessorTime;
            for (int i = 1; i <= 60; i++)
            {
                SwitchPanel(1);
                Pump(1500, () => panelFadeMotion == null);
                Check(panelFadeMotion == null, "panel: no termino");
                if (i % 10 == 0) SampleMotion(i / 10, priv, handles, gdi, user);
            }
            wall.Stop(); process.Refresh();
            ReportCycles(output, "Cambio de panel 60", priv, handles, gdi, user,
                (process.TotalProcessorTime - cpu).TotalMilliseconds, wall.ElapsedMilliseconds);

            wall.Restart();
            SampleMotion(0, priv, handles, gdi, user);
            process.Refresh(); cpu = process.TotalProcessorTime;
            for (int i = 1; i <= 60; i++)
            {
                latest.Art = covers[i % 2];
                BeginMediaEffect(true, false);
                Pump(1500, () => panelFadeMotion == null && mediaAt == 0);
                Check(mediaAt == 0, "caratula: no termino");
                if (i % 10 == 0) SampleMotion(i / 10, priv, handles, gdi, user);
            }
            wall.Stop(); process.Refresh();
            ReportCycles(output, "Cambio de caratula 60", priv, handles, gdi, user,
                (process.TotalProcessorTime - cpu).TotalMilliseconds, wall.ElapsedMilliseconds);

            // Animaciones apagadas: estado final inmediato y sin timers.
            Ui.AnimationOverride = false;
            Settle(true, IslandPanel.Music);
            var previousPanel = CurrentPanel;
            SwitchPanel(1);
            Check(panelFade == null && panelFadeMotion == null, "apagado: el panel se animo");
            Check(CurrentPanel != previousPanel, "apagado: el panel no cambio");
            ToggleExpansion(true);
            Check(motion == null && !expanded, "apagado: la forma se animo");
            ToggleExpansion(true);
            Check(motion == null && expanded, "apagado: la forma no volvio");
            style.Animations = 0;
            SwitchPanel(1);
            Check(panelFade == null && panelFadeMotion == null, "sin animaciones: el panel se animo");
            style.Animations = 2;
            Ui.AnimationOverride = true;
            output.WriteLine("Animaciones apagadas: estado final inmediato, sin timers.");

            style.Media = false;
            StopPlayback();
            track = null; latest = null;
            Settle(false, IslandPanel.Music);
            Thread.Sleep(120);
            Application.DoEvents();
            var active = new List<string>();
            foreach (var field in typeof(Island).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                if (typeof(System.Windows.Forms.Timer).IsAssignableFrom(field.FieldType))
                {
                    var timer = (System.Windows.Forms.Timer)field.GetValue(this);
                    if (timer != null && timer.Enabled) active.Add(field.Name + "=" + timer.Interval);
                }
            output.WriteLine("Timers activos al terminar: {0}.", active.Count == 0 ? "ninguno" : string.Join(", ", active.ToArray()));
            Check(active.Count == 0, "isla: timer activo " + string.Join(", ", active.ToArray()));
            Check(panelFade == null && animatedCover == null, "isla: superficies temporales");
            for (int i = 0; i < covers.Count; i++) covers[i].Dispose();
            Ui.AnimationOverride = null;
            output.WriteLine("Movimiento OK.");
        }

        void CaptureTransition(string dir, string name)
        {
            int guard = 0;
            while (panelFadeMotion != null && guard < 30)
            {
                Thread.Sleep(16);
                AdvancePanelFade(null, EventArgs.Empty);
                DumpExpanded(Path.Combine(dir, name + "-" + guard.ToString("00") + ".png"));
                guard++;
            }
            if (panelFadeMotion != null) { panelFadeMotion.Dispose(); panelFadeMotion = null; }
        }

        void DumpExpanded(string path)
        {
            if (expandedFrame == null) return;
            var field = typeof(RenderSurface).GetField("image", BindingFlags.Instance | BindingFlags.NonPublic);
            var image = field == null ? null : (Bitmap)field.GetValue(expandedFrame);
            if (image != null) image.Save(path, ImageFormat.Png);
        }

        void Settle(bool isExpanded, IslandPanel which)
        {
            if (panelFadeMotion != null) { panelFadeMotion.Dispose(); panelFadeMotion = null; }
            if (motion != null) { motion.Dispose(); motion = null; }
            expanded = isExpanded;
            panel = which;
            SnapShape();
            ShowFrame();
        }

        // PERF6: deja la Isla quieta en un estado concreto para las ventanas del Dock.
        internal void Perf6Rest(bool isExpanded, MediaMonitor.Track music, IList<PeripheralEntry> devices)
        {
            if (music != null) { latest = music; track = music; ApplyMedia(music); }
            if (devices != null) SetPeripherals(devices, 0, 0, true);
            Settle(isExpanded, IslandPanel.Music);
        }

        void TimeShape(List<double> into)
        {
            int guard = 0;
            while (motion != null && guard++ < 45)
            {
                Thread.Sleep(16);
                long started = Stopwatch.GetTimestamp();
                AdvanceShape(null, EventArgs.Empty);
                into.Add(1000.0 * (Stopwatch.GetTimestamp() - started) / Stopwatch.Frequency);
            }
            if (motion != null) { motion.Dispose(); motion = null; }
        }

        void TimePanel(List<double> into)
        {
            int guard = 0;
            while (panelFadeMotion != null && guard++ < 45)
            {
                Thread.Sleep(16);
                long started = Stopwatch.GetTimestamp();
                AdvancePanelFade(null, EventArgs.Empty);
                into.Add(1000.0 * (Stopwatch.GetTimestamp() - started) / Stopwatch.Frequency);
            }
            if (panelFadeMotion != null) { panelFadeMotion.Dispose(); panelFadeMotion = null; }
        }

        static void ReportCycles(TextWriter output, string name, double[] priv, int[] handles, int[] gdi, int[] user,
            double cpuMs, double wallMs)
        {
            var privText = new StringBuilder();
            var handleText = new StringBuilder();
            for (int i = 0; i < 7; i++)
            {
                if (i != 0) { privText.Append(", "); handleText.Append(", "); }
                privText.Append(priv[i].ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                handleText.Append(handles[i]);
            }
            output.WriteLine("{0}: Private {1} MiB; handles {2}; GDI/USER {3}/{4} -> {5}/{6}; CPU {7:F2} % de un nucleo ({8:F0} de {9:F0} ms).",
                name, privText, handleText, gdi[0], user[0], gdi[6], user[6],
                wallMs <= 0 ? 0 : 100 * cpuMs / wallMs, cpuMs, wallMs);
            output.WriteLine("  tramo 30-60: Private {0:+0.00;-0.00} MiB; handles {1:+0;-0}.",
                priv[6] - priv[3], handles[6] - handles[3]);
            Check(priv[6] - priv[0] <= 3.0 && priv[6] - priv[3] <= 1.5, name + ": Private acumulada");
            Check(handles[6] - handles[3] <= 8, name + ": handles acumulados");
            Check(gdi[6] - gdi[0] <= 6 && user[6] - user[0] <= 6, name + ": GDI/USER");
        }

        void SampleMotion(int slot, double[] priv, int[] handles, int[] gdi, int[] user)
        {
            var process = Process.GetCurrentProcess();
            process.Refresh();
            priv[slot] = process.PrivateMemorySize64 / 1048576.0;
            handles[slot] = process.HandleCount;
            gdi[slot] = GetGuiResources(process.Handle, 0);
            user[slot] = GetGuiResources(process.Handle, 1);
        }

        static void ReportMotion(TextWriter output, string name, List<double[]> rows)
        {
            var p50 = new List<double>();
            var p95 = new List<double>();
            var max = new List<double>();
            int frames = 0;
            foreach (var row in rows)
            {
                var values = new List<double>(row);
                if (values.Count == 0) continue;
                frames += values.Count;
                p50.Add(Percent(values, .5));
                p95.Add(Percent(values, .95));
                max.Add(Percent(values, 1));
            }
            if (p95.Count == 0) { output.WriteLine("{0}: sin fotogramas", name); return; }
            var series = new StringBuilder();
            for (int i = 0; i < p95.Count; i++)
            {
                if (i != 0) series.Append(", ");
                series.Append(p95[i].ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            }
            output.WriteLine("{0}: {1} fotogramas; p50={2:F2} p95={3:F2} max={4:F2} ms (mediana de {5} series; p95 por serie: {6}).",
                name, frames, Median(p50), Median(p95), Percent(max, 1), p95.Count, series);
        }


        // PERF6: auditoria de transiciones de la Isla. Cada fotograma se pide a mano y se
        // deja una muestra de geometria y contenido; no escribe PNG ni deja archivos.
        struct AuditFrame
        {
            internal float X, Y, W, H;
            internal int Opaque;
        }

        AuditFrame SnapAudit()
        {
            var frame = new AuditFrame { X = x, Y = y, W = w, H = h };
            frame.Opaque = OpaqueInCapsule();
            return frame;
        }

        int OpaqueInCapsule()
        {
            Bitmap image;
            Rectangle area;
            if (!compactMotion && expandedFrame != null && (expanded || motion != null))
            {
                image = SurfaceImage(expandedFrame);
                area = new Rectangle((int)Math.Round(x) - motionBounds.X, (int)Math.Round(y) - motionBounds.Y,
                    Math.Max(2, (int)Math.Round(w)), Math.Max(2, (int)Math.Round(h)));
            }
            else if (compactMotion && compactMotionFrame != null)
            {
                image = SurfaceImage(compactMotionFrame);
                area = new Rectangle((int)Math.Round(x) - motionBounds.X, (int)Math.Round(y) - (TravelTop - 2),
                    Math.Max(2, (int)Math.Round(w)), Math.Max(2, (int)Math.Round(h)));
            }
            else
            {
                var surface = batteryFrame != null && BatteryInFront ? batteryFrame
                    : HasMusic && track != null && mediaFrame != null ? mediaFrame : openFrame;
                image = SurfaceImage(surface);
                area = image == null ? Rectangle.Empty : new Rectangle(0, 0, image.Width, image.Height);
            }
            return OpaquePixels(image, area);
        }

        static Bitmap SurfaceImage(RenderSurface surface)
        {
            if (surface == null) return null;
            var field = typeof(RenderSurface).GetField("image", BindingFlags.Instance | BindingFlags.NonPublic);
            return field == null ? null : (Bitmap)field.GetValue(surface);
        }

        static int OpaquePixels(Bitmap image, Rectangle area)
        {
            if (image == null) return 0;
            area.Intersect(new Rectangle(0, 0, image.Width, image.Height));
            if (area.Width <= 0 || area.Height <= 0) return 0;
            BitmapData data = null;
            try
            {
                data = image.LockBits(area, ImageLockMode.ReadOnly, image.PixelFormat);
                int count = 0;
                for (int row = 0; row < area.Height; row++)
                {
                    var line = (IntPtr)((long)data.Scan0 + row * data.Stride);
                    for (int column = 0; column < area.Width; column++)
                        if (Marshal.ReadByte(line, column * 4 + 3) > 8) count++;
                }
                return count;
            }
            finally { if (data != null) image.UnlockBits(data); }
        }

        static long SurfaceChecksum(RenderSurface surface)
        {
            var image = SurfaceImage(surface);
            if (image == null) return -1;
            var area = new Rectangle(0, 0, image.Width, image.Height);
            BitmapData data = null;
            try
            {
                data = image.LockBits(area, ImageLockMode.ReadOnly, image.PixelFormat);
                var line = new byte[Math.Abs(data.Stride)];
                long sum = 0;
                for (int row = 0; row < area.Height; row++)
                {
                    Marshal.Copy((IntPtr)((long)data.Scan0 + row * data.Stride), line, 0, line.Length);
                    for (int i = 0; i < line.Length; i += 4)
                        sum = (sum * 31 + line[i] + line[i + 1] * 3L + line[i + 2] * 7L + line[i + 3] * 11L) & 0xFFFFFFFFL;
                }
                return sum;
            }
            finally { if (data != null) image.UnlockBits(data); }
        }

        void StepAudit(List<AuditFrame> rows)
        {
            Thread.Sleep(16);
            AdvanceShape(null, EventArgs.Empty);
            rows.Add(SnapAudit());
        }

        bool ReportShape(TextWriter output, string name, List<AuditFrame> rows)
        {
            float lowW = Math.Min(compactBounds.Width, expandedBounds.Width);
            float highW = Math.Max(compactBounds.Width, expandedBounds.Width);
            float lowH = Math.Min(compactBounds.Height, expandedBounds.Height);
            float highH = Math.Max(compactBounds.Height, expandedBounds.Height);
            float centre = expandedBounds.Left + expandedBounds.Width / 2f;
            float overW = 0, overH = 0, underW = 0, underH = 0, drift = 0, seenLow = float.MaxValue, seenHigh = 0, step = 0;
            int wrong = 0, blank = 0;
            foreach (var frame in rows)
            {
                if (frame.W < 2 || frame.H < 2 || frame.W < lowW - (highW - lowW) * .10f - 3 || frame.W > highW * 1.12f + 3 ||
                    frame.H < lowH - (highH - lowH) * .10f - 3 || frame.H > highH * 1.12f + 3) wrong++;
                if (frame.Opaque < .22f * frame.W * frame.H) blank++;
                overW = Math.Max(overW, frame.W - highW);
                overH = Math.Max(overH, frame.H - highH);
                underW = Math.Max(underW, lowW - frame.W);
                underH = Math.Max(underH, lowH - frame.H);
                drift = Math.Max(drift, Math.Abs(frame.X + frame.W / 2f - centre));
                seenLow = Math.Min(seenLow, frame.W);
                seenHigh = Math.Max(seenHigh, frame.W);
            }
            for (int i = 1; i < rows.Count; i++) step = Math.Max(step, Math.Abs(rows[i].W - rows[i - 1].W));
            float span = Math.Max(1f, highW - lowW);
            bool ok = wrong == 0 && blank == 0 && drift <= 7 * scale &&
                overW <= span * .10f + 3 && underW <= span * .10f + 3 &&
                overH <= (highH - lowH) * .10f + 3 && underH <= (highH - lowH) * .10f + 3;
            output.WriteLine("{0}: {1} fotogramas; ancho {2:F1}-{3:F1} (objetivo {4:F0}-{5:F0}); sobrepaso +{6:F1}/-{7:F1} px ({8:F1} %); centro +-{9:F1} px; salto maximo {10:F1}; tamano fuera={11}; sin contenido={12}.",
                name, rows.Count, seenLow, seenHigh, lowW, highW, overW, underW, 100f * Math.Max(overW, underW) / span, drift, step, wrong, blank);
            return ok;
        }

        // PERF6: recorrido completo de transiciones y mensajes sinteticos. Solo mira
        // estados y pixeles; no envia teclas multimedia ni toca la configuracion.
        void CheckAudit(TextWriter output)
        {
            if (mediaAttached) { mediaAttached = false; MediaMonitor.Detach(ApplyMedia, true); }
            Ui.AnimationOverride = true;
            style.Animations = 2;
            style.AutoContract = false;
            style.HoverExpand = false;
            style.EventExpand = false;
            style.Media = true;
            style.Movable = true;

            var covers = new List<Bitmap>();
            for (int i = 0; i < 2; i++)
            {
                var bmp = new Bitmap(96, 96);
                using (var g = Graphics.FromImage(bmp))
                using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new Rectangle(0, 0, 96, 96), i == 0 ? Color.FromArgb(52, 120, 200) : Color.FromArgb(200, 84, 52),
                    i == 0 ? Color.FromArgb(214, 236, 255) : Color.FromArgb(255, 222, 198), 45f))
                    g.FillRectangle(brush, 0, 0, 96, 96);
                covers.Add(bmp);
            }
            latest = new MediaMonitor.Track { Title = "Titulo A", Artist = "Artista A", Key = "a1", Playing = true, Art = covers[0] };
            track = latest;

            var devices = new List<PeripheralEntry>();
            for (int i = 0; i < 6; i++)
                devices.Add(new PeripheralEntry { Id = "p6-" + i, Name = "Auricular " + (i + 1), Type = "audio",
                    Glyph = PeripheralState.GlyphFor("audio", "Auricular"), Percent = 80 - i * 10,
                    Charging = false, LastSeen = DateTime.Now, Connected = true });
            SetPeripherals(devices, 0, 0, true);

            var failures = new List<string>();
            var rows = new List<AuditFrame>();
            int guard;
            int startPanel;

            // El banco coloca la Isla fuera de pantalla; Place() recalcula los limites con la
            // escena ya cargada (capsula de musica de 228 px) y se vuelve a apartar.
            Place();
            MoveOffset(new Point(-20000, 0));
            Settle(false, IslandPanel.Music);

            // 1. compacto -> expandido
            Settle(false, IslandPanel.Music);
            ToggleExpansion(true);
            rows = new List<AuditFrame>();
            guard = 0;
            while (motion != null && guard++ < 60) StepAudit(rows);
            rows.Add(SnapAudit());
            if (!ReportShape(output, "compacto -> expandido", rows)) failures.Add("compacto -> expandido");
            if (!expanded) failures.Add("compacto -> expandido: no llego");

            // 2. expandido -> compacto
            Settle(true, IslandPanel.Music);
            ToggleExpansion(true);
            rows = new List<AuditFrame>();
            guard = 0;
            while (motion != null && guard++ < 60) StepAudit(rows);
            rows.Add(SnapAudit());
            if (!ReportShape(output, "expandido -> compacto", rows)) failures.Add("expandido -> compacto");
            if (expanded) failures.Add("expandido -> compacto: no llego");

            // 3. expansion interrumpida
            Settle(false, IslandPanel.Music);
            ToggleExpansion(true);
            rows = new List<AuditFrame>();
            for (int i = 0; i < 5 && motion != null; i++) StepAudit(rows);
            ToggleExpansion(true);
            guard = 0;
            while (motion != null && guard++ < 60) StepAudit(rows);
            rows.Add(SnapAudit());
            if (!ReportShape(output, "expansion interrumpida", rows)) failures.Add("expansion interrumpida");
            if (expanded || motion != null) failures.Add("expansion interrumpida: estado final");

            // 4. contracciones rapidas
            Settle(true, IslandPanel.Music);
            rows = new List<AuditFrame>();
            for (int i = 0; i < 4; i++)
            {
                ToggleExpansion(true);
                for (int j = 0; j < 3 && motion != null; j++) StepAudit(rows);
                ToggleExpansion(true);
                for (int j = 0; j < 3 && motion != null; j++) StepAudit(rows);
            }
            if (expanded) ToggleExpansion(true);
            guard = 0;
            while (motion != null && guard++ < 60) StepAudit(rows);
            rows.Add(SnapAudit());
            if (!ReportShape(output, "contracciones rapidas", rows)) failures.Add("contracciones rapidas");
            if (expanded || motion != null) failures.Add("contracciones rapidas: estado final");

            // 5. el contenido cambia durante la expansion
            Settle(false, IslandPanel.Music);
            startPanel = (int)CurrentPanel;
            ToggleExpansion(true);
            rows = new List<AuditFrame>();
            for (int i = 0; i < 4 && motion != null; i++) StepAudit(rows);
            SwitchPanel(1);
            latest.Art = covers[1];
            BeginMediaEffect(true, false);
            guard = 0;
            while ((motion != null || panelFadeMotion != null) && guard++ < 80)
            {
                if (motion != null) { Thread.Sleep(16); AdvanceShape(null, EventArgs.Empty); }
                if (panelFadeMotion != null) { Thread.Sleep(16); AdvancePanelFade(null, EventArgs.Empty); }
                rows.Add(SnapAudit());
            }
            if (!ReportShape(output, "panel durante la expansion", rows)) failures.Add("panel durante la expansion");
            if (!expanded || (int)CurrentPanel == startPanel) failures.Add("panel durante la expansion: no cambio");

            // 6. posicion desplazada (mismo TranslateBounds que aplica un Offset guardado)
            var before = offsetPx;
            MoveOffset(new Point(before.X + 96, before.Y + 32));
            Settle(false, IslandPanel.Music);
            ToggleExpansion(true);
            rows = new List<AuditFrame>();
            guard = 0;
            while (motion != null && guard++ < 60) StepAudit(rows);
            rows.Add(SnapAudit());
            if (!ReportShape(output, "posicion desplazada (+96,+32)", rows)) failures.Add("posicion desplazada");
            if (Math.Abs(compactBounds.Left + compactBounds.Width / 2 - (expandedBounds.Left + expandedBounds.Width / 2)) > 1)
                failures.Add("posicion desplazada: centros distintos");
            MoveOffset(before);
            Settle(false, IslandPanel.Music);

            // 7. ocultar en mitad de la expansion y recuperar
            Settle(false, IslandPanel.Music);
            ToggleExpansion(true);
            for (int i = 0; i < 4 && motion != null; i++) StepAudit(new List<AuditFrame>());
            // Se aparta la musica antes de ocultar: si el monitor real entrega un cambio
            // durante la espera, ApplyMedia reubicaria la capsula y armaria otro movimiento.
            bool hadMedia = style.Media;
            var keptLatest = latest;
            var keptTrack = track;
            style.Media = false;
            latest = null; track = null;
            SetFull(true);
            bool hiddenClean = !Visible && motion == null && !expanded && expandedFrame == null;
            SetFull(false);
            bool recovered = Visible && motion == null && !expanded;
            MoveOffset(before);
            Settle(false, IslandPanel.Music);
            Pump(500, () => false);
            recovered &= Visible && motion == null;
            style.Media = hadMedia;
            latest = keptLatest; track = keptTrack;
            output.WriteLine("ocultar y recuperar: limpio={0}, recuperado={1} (visible={2}, sin movimiento={3}, compacta={4}).",
                hiddenClean, recovered, Visible, motion == null, !expanded);
            if (!hiddenClean || !recovered) failures.Add("ocultar y recuperar");

            // 8. panel: el saliente es una copia congelada, no un segundo panel vivo
            Settle(true, IslandPanel.Music);
            startPanel = (int)CurrentPanel;
            var fadeClock = Stopwatch.StartNew();
            SwitchPanel(1);
            bool incoming = (int)CurrentPanel != startPanel;
            long checksum = panelFade == null ? -1 : SurfaceChecksum(panelFade);
            bool frozen = true;
            int fadeFrames = 0;
            guard = 0;
            while (panelFadeMotion != null && guard++ < 40)
            {
                Thread.Sleep(16);
                AdvancePanelFade(null, EventArgs.Empty);
                if (panelFade != null)
                {
                    fadeFrames++;
                    if (SurfaceChecksum(panelFade) != checksum) frozen = false;
                }
            }
            fadeClock.Stop();
            output.WriteLine("cambio de panel: entrante al iniciar={0}; saliente visible {1} ms en {2} fotogramas; copia congelada={3}.",
                incoming, fadeClock.ElapsedMilliseconds, fadeFrames, frozen);
            if (!incoming || !frozen || fadeClock.ElapsedMilliseconds < 180 || fadeClock.ElapsedMilliseconds > 420)
                failures.Add("cambio de panel");

            // 9. musica: actualizaciones rapidas, caratula, play/pausa y ecualizador
            Settle(true, IslandPanel.Music);
            var burst = Stopwatch.StartNew();
            for (int i = 1; i <= 20; i++)
            {
                ApplyMedia(new MediaMonitor.Track { Title = "Titulo " + i, Artist = i % 2 == 0 ? "Artista A" : "Artista B",
                    Key = "k" + i, Playing = i % 3 != 0, Art = covers[i % 2] });
                Pump(5, () => false);
            }
            burst.Stop();
            ApplyMedia(new MediaMonitor.Track { Title = "Final", Artist = "Artista", Key = "fin", Playing = true, Art = covers[0] });
            bool beating = equalizer != null;
            StopPlayback();
            bool silent = equalizer == null;
            output.WriteLine("musica: 20 actualizaciones en {0} ms; ecualizador al sonar={1}, al parar={2}.",
                burst.ElapsedMilliseconds, beating, silent);
            if (!beating || !silent) failures.Add("musica: ecualizador");

            // 10. mensajes sinteticos e interaccion (sin enviar teclas multimedia reales)
            Settle(true, IslandPanel.Music);
            var playAt = Point.Round(new PointF(play.Left + play.Width / 2f, play.Top + play.Height / 2f));
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, playAt.X, playAt.Y, 0));
            bool pressed = pressedButton != 0 && hotButton != 0;
            OnMouseCaptureChanged(EventArgs.Empty);
            var arrowAt = Point.Round(new PointF(rightPanel.Left + rightPanel.Width / 2f, rightPanel.Top + rightPanel.Height / 2f));
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, arrowAt.X, arrowAt.Y, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, arrowAt.X, arrowAt.Y, 0));
            Pump(1500, () => panelFadeMotion == null && panelDirection == 0);
            bool arrow = panelFadeMotion == null && panelDirection == 0;
            Settle(true, IslandPanel.Devices);
            int page = devicePage;
            OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 0, 0, 120));
            bool wheel = devicePage != page;
            int panelBefore = (int)CurrentPanel;
            var message = Message.Create(Handle, 0x0100, new IntPtr(0x1B), IntPtr.Zero);
            WndProc(ref message);
            bool escape = (int)CurrentPanel == panelBefore && expanded;
            Settle(true, IslandPanel.Music);
            for (int i = 0; i < 8; i++) SwitchPanel(1);
            Pump(2500, () => panelFadeMotion == null && panelDirection == 0);
            bool queued = panelFadeMotion == null && panelDirection == 0 && queuedPanel == 0;
            output.WriteLine("mensajes: pulsado={0}, flecha={1}, rueda={2}, Escape sin efecto={3}, cambio encolado={4}.",
                pressed, arrow, wheel, escape, queued);
            if (!pressed || !arrow || !wheel || !escape || !queued) failures.Add("mensajes sinteticos");

            // 11. arrastre: con la ventana fuera de pantalla Windows no concede captura.
            // Se comprueba que el intento no deja estado y que MoveDrag mueve y recorta.
            Settle(false, IslandPanel.Music);
            var start = offsetPx;
            var body = new Point(compactBounds.Width / 2, compactBounds.Height / 2);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0));
            OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, body.X + 40, body.Y + 30, 0));
            bool captured = dragging;
            bool moved;
            if (captured)
            {
                moved = offsetPx != start;
                OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, body.X + 40, body.Y + 30, 0));
            }
            else
            {
                dragOrigin = offsetPx;
                dragArea = Screen.PrimaryScreen.WorkingArea;
                pressAt = PointToScreen(body);
                var from = pressAt;
                dragging = true;
                MoveDrag(new Point(from.X + 120, from.Y + 40));
                moved = offsetPx != start;
                EndDrag(false);
            }
            bool cleanAfter = !dragging && !dragPending;
            output.WriteLine("arrastre: captura={0}, desplazamiento={1}, estado limpio={2}.",
                captured, moved, cleanAfter);
            if (!captured || !cleanAfter) failures.Add("arrastre");
            style.Offset = Point.Empty;
            MoveOffset(start);
            Settle(false, IslandPanel.Music);

            // 12. movimiento reducido y animaciones apagadas
            Settle(true, IslandPanel.Music);
            Ui.AnimationOverride = false;
            ToggleExpansion(true);
            bool reduced = motion == null && !expanded;
            ToggleExpansion(true);
            reduced &= motion == null && expanded;
            Ui.AnimationOverride = true;
            style.Animations = 0;
            ToggleExpansion(true);
            bool off = motion == null && !expanded;
            ToggleExpansion(true);
            off &= motion == null && expanded;
            style.Animations = 2;
            output.WriteLine("movimiento reducido={0}; animaciones apagadas={1}.", reduced, off);
            if (!reduced || !off) failures.Add("animaciones reducidas o apagadas");

            // Limpieza: sin timers ni superficies temporales.
            Settle(false, IslandPanel.Music);
            style.Media = false;
            StopPlayback();
            track = null; latest = null;
            Settle(false, IslandPanel.Music);
            Thread.Sleep(120);
            Application.DoEvents();
            var active = new List<string>();
            foreach (var field in typeof(Island).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                if (typeof(System.Windows.Forms.Timer).IsAssignableFrom(field.FieldType))
                {
                    var timer = (System.Windows.Forms.Timer)field.GetValue(this);
                    if (timer != null && timer.Enabled) active.Add(field.Name + "=" + timer.Interval);
                }
            bool clean = active.Count == 0 && panelFade == null && animatedCover == null && sharpCover == null;
            output.WriteLine("timers activos al terminar: {0}.", active.Count == 0 ? "ninguno" : string.Join(", ", active.ToArray()));
            if (!clean) failures.Add("timers o superficies al terminar");
            for (int i = 0; i < covers.Count; i++) covers[i].Dispose();
            Ui.AnimationOverride = null;
            if (failures.Count != 0) throw new InvalidOperationException("Auditoria: " + string.Join("; ", failures.ToArray()));
            output.WriteLine("Auditoria de la Isla OK.");
        }

        static bool Near(Color a, Color b, int tolerance)
        {
            return Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;
        }

        static Bitmap ShotBh1B(IList<PeripheralEntry> entries, float scale, bool light, DateTime clock, out int opaque)
        {
            using (var island = new Island(scale, new IslandStyle { Light = light, DpiScale = scale, Animations = 0 }))
            {
                island.SetPeripherals(entries, 0, 0, true);
                island.panel = IslandPanel.Devices;
                island.expanded = true;
                island.Place();
                island.SnapShape();
                island.PresentExpanded();
                Check(island.peripherals == entries && island.PageCount == (entries.Count + 3) / 4, "isla: rejilla");
                var field = typeof(RenderSurface).GetField("image", BindingFlags.Instance | BindingFlags.NonPublic);
                var image = (Bitmap)field.GetValue(island.expandedFrame);
                Check(image != null && image.Width > 100, "isla: fotograma");
                int seen = 0, green = 0, amber = 0;
                for (int y = 0; y < image.Height; y += 2)
                    for (int x = 0; x < image.Width; x += 2)
                    {
                        var c = image.GetPixel(x, y);
                        if (c.A > 0) seen++;
                        if (Near(c, PeripheralRing.AutoColor(80, light), 16)) green++;
                        if (Near(c, PeripheralRing.AutoColor(15, light), 16)) amber++;
                    }
                Check(seen > 200 && green > 3, "isla: anillo visible");
                if (entries.Count >= 3) Check(amber > 1, "isla: color ámbar");
                opaque = seen;
                int pad = (int)Math.Round(48 * scale);
                var result = new Bitmap(image.Width + pad * 2, image.Height + pad);
                using (var g = Graphics.FromImage(result))
                {
                    var all = new Rectangle(0, 0, result.Width, result.Height);
                    using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(all,
                        Color.FromArgb(22, 42, 74), Color.FromArgb(80, 148, 176), 90f)) g.FillRectangle(sky, all);
                    using (var glow = new SolidBrush(Color.FromArgb(70, 255, 236, 200)))
                        g.FillEllipse(glow, -result.Width / 3, result.Height / 2, result.Width, result.Height);
                    using (var window = new SolidBrush(Color.FromArgb(200, 242, 242, 246)))
                        g.FillRectangle(window, result.Width / 7, result.Height / 5, result.Width / 2, result.Height / 3);
                    using (var title = new SolidBrush(Color.FromArgb(200, 96, 104, 118)))
                        g.FillRectangle(title, result.Width / 7, result.Height / 5, result.Width / 2, Math.Max(6, result.Height / 28));
                    g.DrawImage(image, pad, pad / 2);
                }
                return result;
            }
        }

        static internal void CaptureBh1B(string captures, DateTime clock, Func<int, IList<PeripheralEntry>> corpus, TextWriter report)
        {
            foreach (int count in new[] { 1, 2, 4, 6 })
                foreach (int dpi in new[] { 100, 125, 150 })
                    foreach (bool light in new[] { true, false })
                    {
                        int opaque;
                        using (var image = ShotBh1B(corpus(count), dpi / 100f, light, clock, out opaque))
                        {
                            string name = string.Format("isla-{0}-{1}-{2}.png", count, dpi, light ? "claro" : "oscuro");
                            image.Save(Path.Combine(captures, name), ImageFormat.Png);
                        }
                    }
            double p95;
            using (var island = new Island(1.25f, new IslandStyle { Light = false, DpiScale = 1.25f, Animations = 0 }))
            using (var bmp = new Bitmap(460, 160))
            using (var g = Graphics.FromImage(bmp))
            {
                island.SetPeripherals(corpus(6), 0, 0, true);
                island.panel = IslandPanel.Devices;
                island.expanded = true;
                island.Place();
                island.SnapShape();
                var box = new Rectangle(0, 0, (int)Math.Round(350 * 1.25f), (int)Math.Round(106 * 1.25f));
                var ticks = new long[240];
                for (int i = 0; i < ticks.Length; i++)
                {
                    long started = Stopwatch.GetTimestamp();
                    island.DrawDevices(g, box);
                    ticks[i] = Stopwatch.GetTimestamp() - started;
                }
                Array.Sort(ticks);
                p95 = 1000.0 * ticks[(int)(ticks.Length * 0.95)] / Stopwatch.Frequency;
                Check(p95 <= 8.0, "isla: pintura p95");
            }
            report.WriteLine("Isla: 24 PNG (1/2/4/6, 100/125/150, claro/oscuro), pintura p95={0:F3} ms (límite 8).", p95);
        }

        static internal int MotionTest(string output) { return Main(new[] { output, "--motion" }); }

        static internal int AuditTest(string output) { return Main(new[] { output, "--audit" }); }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length != 1 && (args.Length != 2 || (args[1] != "--anim" && args[1] != "--motion" && args[1] != "--audit"))) return 2;
            Application.EnableVisualStyles();
            using (var output = new StreamWriter(args[0]) { AutoFlush = true })
            try
            {
                using (var island = new Island(1, new IslandStyle { Today = true, SystemPanel = true,
                    DpiScale = 1, AutoContract = true, AutoContractSeconds = 1, HoverExpand = true, HoverMilliseconds = 150 }))
                using (var process = Process.GetCurrentProcess())
                {
                    island.MoveOffset(new Point(-20000, 0));
                    island.SnapShape();
                    island.Bounds = island.compactBounds;
                    island.Show();
                    island.ShowFrame();
                    if (args.Length == 2)
                    {
                        if (args[1] == "--anim") island.CheckAnimations(output);
                        else if (args[1] == "--audit") island.CheckAudit(output);
                        else island.CheckMotion(output);
                        return 0;
                    }
                    foreach (int seconds in new[] { 1, 5, 60 })
                    {
                        island.style.AutoContractSeconds = seconds;
                        island.ToggleExpansion(true);
                        island.SimulateLeave();
                        island.CheckDelay(output, seconds * 1000, () => !island.expanded);
                    }
                    island.style.AutoContractSeconds = 1;
                    island.ToggleExpansion(true);
                    island.SimulateLeave();
                    island.OnMouseEnter(EventArgs.Empty);
                    Check(island.autoTimer == null && island.expanded, "Reentrada");
                    island.SimulateLeave();
                    island.SwitchPanel(1);
                    Check(island.autoTimer == null && island.expanded, "Cambio de panel");
                    island.dragging = true;
                    island.SimulateLeave();
                    Check(island.autoTimer == null && island.expanded, "Arrastre");
                    island.dragging = false;
                    island.draggingVolume = true;
                    island.SimulateLeave();
                    Check(island.autoTimer == null && island.expanded, "Volumen");
                    island.draggingVolume = false;
                    island.ToggleExpansion(true);
                    island.OnMouseEnter(EventArgs.Empty);
                    island.OnMouseLeave(EventArgs.Empty);
                    Check(island.autoTimer == null && !island.expanded, "Salida temprana");
                    foreach (int ms in new[] { 150, 350, 1500 })
                    {
                        island.style.HoverMilliseconds = ms;
                        island.OnMouseEnter(EventArgs.Empty);
                        island.CheckDelay(output, ms, () => island.expanded);
                        island.ToggleExpansion(true);
                        island.OnMouseLeave(EventArgs.Empty);
                    }
                    island.CheckAnimations(output);
                    island.style.Animations = 0;
                    island.style.AutoContract = false;
                    island.style.EventExpand = true;
                    var device = new DeviceBattery("i8-test", "Prueba", "Prueba", 40, null, null, "prueba");
                    island.SetDevices(new[] { device }, null);
                    island.CheckDelay(output, 1000, () => !island.expanded);
                    island.SetDevices(new[] { device }, null);
                    Check(!island.expanded, "Lectura repetida");
                    island.latest = new MediaMonitor.Track { Title = "A", Key = "A" };
                    island.track = island.latest;
                    island.style.Media = true;
                    island.ApplyMedia(new MediaMonitor.Track { Title = "B", Key = "B", Playing = true });
                    island.CheckDelay(output, 1000, () => !island.expanded);
                    island.style.Media = false;
                    island.track = island.latest = null;

                    island.style.AutoContract = true;
                    island.style.HoverMilliseconds = 150;
                    for (int i = 0; i <= 60; i++)
                    {
                        if (i % 10 == 0)
                        {
                            process.Refresh();
                            output.WriteLine("I8 {0}: Private={1:F2} MiB handles={2} GDI/USER={3}/{4}", i,
                                process.PrivateMemorySize64 / 1048576.0, process.HandleCount,
                                GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                        }
                        if (i == 60) break;
                        island.OnMouseEnter(EventArgs.Empty);
                        Pump(850, () => island.expanded);
                        Check(island.expanded, "Ciclo: no expandió");
                        island.OnMouseLeave(EventArgs.Empty);
                        Pump(1700, () => !island.expanded);
                        Check(!island.expanded && island.autoTimer == null && island.motion == null, "Ciclo: no contrajo o dejó temporizador");
                    }
                    island.OnMouseEnter(EventArgs.Empty);
                    island.Hide();
                    Check(island.autoTimer == null, "Ocultar no canceló la espera");
                    island.ExpandForEvent();
                    Check(!island.expanded, "Evento con isla oculta");
                    output.WriteLine("I8 OK; animaciones de Windows: " + Ui.ClientAreaAnimation);
                    output.WriteLine("Reposo aislado: comienza medición externa.");
                    Pump(195000, () => false);
                }
                return 0;
            }
            catch (Exception ex) { output.WriteLine(ex); return 1; }
        }
    }
}
#pragma warning restore 1690

namespace MacDock
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Windows.Forms;

    static class En1DryRun
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

#if !EN1_BASE
        sealed class FakePower : IPowerBackend
        {
            internal int Locks, Suspends, Restarts, Shutdowns, Logoffs;
            internal bool Sleep = true, Fail;
            internal void Clear()
            {
                Locks = Suspends = Restarts = Shutdowns = Logoffs = 0;
                Sleep = true; Fail = false;
            }
            public bool Lock() { Locks++; return !Fail; }
            public bool Suspend() { Suspends++; return !Fail; }
            public bool Restart() { Restarts++; return !Fail; }
            public bool Shutdown() { Shutdowns++; return !Fail; }
            public bool Logoff() { Logoffs++; return !Fail; }
            public bool SleepSupported { get { return Sleep; } }
        }
#endif

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static bool WaitFor(Func<bool> ready, int timeout = 5000)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.ElapsedMilliseconds < timeout)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(15);
            }
            return ready();
        }

        static LauncherSurface Surface(Launcher form)
        {
            return (LauncherSurface)typeof(Launcher).GetField("surface", Hidden).GetValue(form);
        }

        internal static int Run(string output)
        {
            bool baseline = Environment.GetEnvironmentVariable("MACDOCK_TEST_EN1_BASE") == "1";
            using (var report = new StreamWriter(output) { AutoFlush = true })
            {
#if !EN1_BASE
                Startup(report);
                Power(report);
                Prompt();
#endif
                LayeredSurface(report, baseline);
                LauncherEdge(report, baseline);
                Strip(report, baseline);
                if (!baseline) report.WriteLine("EN1 correcto.");
            }
            return 0;
        }

#if !EN1_BASE
        static void Startup(TextWriter report)
        {
            string dir = Environment.GetEnvironmentVariable("MACDOCK_TEST_STARTUP_DIR");
            Check(!string.IsNullOrEmpty(dir), "Falta MACDOCK_TEST_STARTUP_DIR");
            Directory.CreateDirectory(dir);
            string link = Path.Combine(dir, "MacDock.lnk");
            string other = Path.Combine(dir, "Otro programa.lnk");
            Shell.CreateLnkArgs(other, Path.Combine(Environment.SystemDirectory, "notepad.exe"), "");
            try
            {
                if (File.Exists(link)) File.Delete(link);
                Check(Setup.AutoStartStatus() == Setup.AutoStartState.Disabled, "Debe empezar desactivado");
                Setup.SetAutoStart(true);
                Check(File.Exists(link), "No se creó MacDock.lnk");
                string target, args, working;
                Check(Shell.TryReadLnk(link, out target, out args, out working), "No se pudo releer el acceso directo");
                Check(string.Equals(target, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase), "Destino distinto del ejecutable");
                Check(args.Length == 0, "El acceso directo no debe llevar argumentos");
                Check(string.Equals(Path.GetFullPath(working), Path.GetFullPath(Path.GetDirectoryName(Application.ExecutablePath)),
                    StringComparison.OrdinalIgnoreCase), "Carpeta de trabajo distinta");
                Check(Setup.AutoStartStatus() == Setup.AutoStartState.Enabled, "Estado activo no detectado");
                Setup.SetAutoStart(false);
                Check(!File.Exists(link) && File.Exists(other), "Desactivar debe borrar solo MacDock.lnk");

                Shell.CreateLnkArgs(link, Path.Combine(Environment.SystemDirectory, "notepad.exe"), "");
                Check(Setup.AutoStartStatus() == Setup.AutoStartState.Stale, "Ruta distinta no detectada");
                Check(string.Equals(Setup.AutoStartTarget(), Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                    StringComparison.OrdinalIgnoreCase), "Ruta distinta mal leída");
                Setup.RepairAutoStart();
                Check(Setup.AutoStartStatus() == Setup.AutoStartState.Enabled, "Reparar no apuntó a esta copia");
                Setup.RemoveAutoStart();
                Check(!File.Exists(link), "Quitar no eliminó MacDock.lnk");

                string saved = Environment.GetEnvironmentVariable("MACDOCK_TEST_STARTUP_DIR");
                Environment.SetEnvironmentVariable("MACDOCK_TEST_STARTUP_DIR", null);
                bool refused = false;
                try { Setup.SetAutoStart(true); }
                catch (InvalidOperationException ex) { refused = ex.Message.Contains("--datos"); }
                Environment.SetEnvironmentVariable("MACDOCK_TEST_STARTUP_DIR", saved);
                Check(refused, "Con --datos debe rechazar y explicar por qué");
                Check(!File.Exists(link), "Con --datos no debe escribir");

                using (var process = Process.GetCurrentProcess())
                {
                    int handles = 0, gdi = 0, user = 0;
                    long priv = 0;
                    for (int i = 0; i <= 60; i++)
                    {
                        Setup.SetAutoStart(true);
                        Setup.SetAutoStart(false);
                        if (i == 0 || i == 30 || i == 60)
                        {
                            process.Refresh();
                            if (i == 0) { handles = process.HandleCount; gdi = GetGuiResources(process.Handle, 0);
                                user = GetGuiResources(process.Handle, 1); priv = process.PrivateMemorySize64; }
                            report.WriteLine("Inicio {0}: H={1} GDI/USER={2}/{3} Private={4:F2} MiB", i,
                                process.HandleCount, GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1),
                                process.PrivateMemorySize64 / 1048576.0);
                        }
                    }
                    process.Refresh();
                    Check(process.HandleCount - handles <= 4, "Handles del inicio con Windows");
                    Check(GetGuiResources(process.Handle, 0) - gdi <= 2 && GetGuiResources(process.Handle, 1) - user <= 2,
                        "GDI/USER del inicio con Windows");
                    long beforeGc = process.PrivateMemorySize64;
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    process.Refresh();
                    report.WriteLine("Inicio tras GC: Private={0:F2} MiB (antes {1:F2}); H={2}.",
                        process.PrivateMemorySize64 / 1048576.0, beforeGc / 1048576.0, process.HandleCount);
                    Check(process.PrivateMemorySize64 - priv <= 3L * 1024 * 1024, "Private del inicio con Windows");
                }
                report.WriteLine("Inicio: .lnk, destino, carpeta, Ruta distinta, Reparar, Quitar, rechazo --datos y 60 ciclos.");
            }
            finally { if (File.Exists(other)) File.Delete(other); }
        }

        static void Install(FakePower fake, Func<string, bool> confirm, Action<string> message)
        {
            PowerActions.ResetForTest();
            fake.Clear();
            PowerActions.Backend = fake;
            PowerActions.Confirm = confirm;
            PowerActions.Message = message;
        }

        static void Power(TextWriter report)
        {
            var fake = new FakePower();
            int messages = 0, closed = 0;
            Action<string> message = text => messages++;

            Install(fake, label => { throw new InvalidOperationException("Bloquear no confirma"); }, message);
            PowerActions.Request(PowerKind.Lock, () => closed++);
            Check(fake.Locks == 1 && closed == 1, "Bloquear");

            Install(fake, label => { throw new InvalidOperationException("Suspender no confirma"); }, message);
            PowerActions.Request(PowerKind.Suspend, () => closed++);
            Check(fake.Suspends == 1, "Suspender");

            Install(fake, label => false, message);
            PowerActions.Request(PowerKind.Restart, () => closed++);
            Check(fake.Restarts == 0, "Cancelar no debe reiniciar");
            Install(fake, label => true, message);
            PowerActions.Request(PowerKind.Restart, () => closed++);
            Check(fake.Restarts == 1, "Reiniciar confirmado");

            Install(fake, label => true, message);
            PowerActions.Request(PowerKind.Shutdown, () => closed++);
            Check(fake.Shutdowns == 1, "Apagar confirmado");

            Install(fake, label => true, message);
            PowerActions.Request(PowerKind.Logoff, () => closed++);
            Check(fake.Logoffs == 1, "Cerrar sesión confirmado");

            int before = messages;
            Install(fake, label => true, message);
            fake.Fail = true;
            PowerActions.Request(PowerKind.Restart, null);
            Check(fake.Restarts == 1 && messages == before + 1, "Fallo de privilegios debe avisar sin caer");
            fake.Fail = false;

            before = messages;
            Install(fake, label => true, message);
            fake.Sleep = false;
            closed = 0;
            PowerActions.Request(PowerKind.Suspend, () => closed++);
            Check(fake.Suspends == 0 && messages == before + 1 && closed == 0, "Sin S3 no debe suspender ni cerrar");
            fake.Sleep = true;

            Install(fake, label => true, message);
            PowerActions.Request(PowerKind.Restart, null);
            PowerActions.Request(PowerKind.Restart, null);
            Check(fake.Restarts == 1, "Doble activación debe ejecutar una vez");

            Install(fake, label => false, message);
            PowerActions.Request(PowerKind.Restart, null);
            PowerActions.Request(PowerKind.Restart, null);
            Check(fake.Restarts == 0, "Cancelar repetido no debe ejecutar");

            Install(fake, label => true, message);
            SystemActions.Lock();
            SystemActions.Restart();
            SystemActions.Shutdown();
            SystemActions.SignOut();
            Check(fake.Locks == 1 && fake.Restarts == 1 && fake.Shutdowns == 1 && fake.Logoffs == 1,
                "Acciones del menú del sistema");

            string root = Path.Combine(Program.DataDir, "EN1-Inicio");
            string recent = Path.Combine(Program.DataDir, "EN1-Recent");
            Directory.CreateDirectory(root); Directory.CreateDirectory(recent);
            Shell.CreateLnk(Path.Combine(root, "Alfa.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));

            Install(fake, label => true, message);
            using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
            {
                form.Show();
                var surface = Surface(form);
                WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                surface.Cells.Single(cell => cell.Style == LauncherSurface.Style.Lock).Run();
                Check(fake.Locks == 1, "El pie del lanzador no bloqueó");
                Check(WaitFor(() => form.IsDisposed), "El lanzador no se cerró al bloquear");
            }

            Install(fake, label => true, message);
            using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
            {
                form.Show();
                var surface = Surface(form);
                WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                surface.Cells.Single(cell => cell.Style == LauncherSurface.Style.Power).Run();
                Check(surface.MenuCount == 4, "El menú de energía debe tener 4 entradas");
                surface.Navigate(Keys.Down, false);
                surface.Navigate(Keys.Down, false);
                surface.Navigate(Keys.Enter, false);
                Check(fake.Restarts == 1, "Reiniciar desde el menú de energía");
            }

            Install(fake, label => true, message);
            using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
            {
                form.Show();
                var surface = Surface(form);
                WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                surface.Cells.Single(cell => cell.Style == LauncherSurface.Style.Power).Run();
                surface.Navigate(Keys.Escape, false);
                Check(surface.MenuCount == 0, "Escape cierra el menú de energía");
            }

            Install(fake, label => true, message);
            using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
            {
                form.Show();
                WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                typeof(Launcher).GetMethod("OpenEntry", Hidden).Invoke(form,
                    new object[] { new LauncherEntry("Reiniciar", LauncherPower.Restart), false });
                Check(fake.Restarts == 1, "La entrada de búsqueda no reinició");
            }

            Install(fake, label => true, message);
            fake.Sleep = false;
            using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
            {
                form.Show();
                var surface = Surface(form);
                WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                surface.Cells.Single(cell => cell.Style == LauncherSurface.Style.Power).Run();
                Check(surface.MenuCount == 3 && !surface.MenuText(0).StartsWith("Suspender"),
                    "Sin S3 se oculta Suspender");
                surface.Navigate(Keys.Escape, false);
            }
            fake.Sleep = true;
            Check(messages >= 2, "Faltan avisos de error o capacidad");

            PowerActions.ResetForTest();
            report.WriteLine("Energía: 5 acciones, confirmación, cancelar, doble activación, fallo y sin S3; " +
                "pie, menú, búsqueda y menú del sistema con backend falso.");
        }

        static void Prompt()
        {
            var type = typeof(PowerActions).GetNestedType("PowerPrompt", BindingFlags.NonPublic);
            Check(type != null, "Falta el diálogo de confirmación");
            using (var form = (Form)Activator.CreateInstance(type,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new object[] { "Reiniciar el equipo", "Texto", "Reiniciar", false }, null))
            {
                Check(form.AcceptButton != null && ((Button)form.AcceptButton).Text == "Cancelar", "Cancelar no es el botón por defecto");
                Check(form.CancelButton == form.AcceptButton, "Escape no cancela");
                Check(form.AcceptButton.DialogResult == DialogResult.Cancel, "Cancelar no devuelve Cancel");
            }
        }
#endif

        static int PremultipliedViolations(Bitmap bitmap)
        {
            var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, bitmap.PixelFormat);
            var bytes = new byte[data.Stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            bitmap.UnlockBits(data);
            int bad = 0;
            for (int i = 0; i < bytes.Length; i += 4)
            {
                int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2], a = bytes[i + 3];
                if (Math.Max(r, Math.Max(g, b)) > a + 1) bad++;
            }
            return bad;
        }

        static void LayeredSurface(TextWriter report, bool baseline)
        {
            int directBad, layeredBad;
            using (var direct = new RenderSurface(true))
            {
                using (var g = direct.Prepare(320, 180)) PaintTest(g);
                directBad = PremultipliedViolations((Bitmap)typeof(RenderSurface).GetField("image", Hidden).GetValue(direct));
            }
            using (var layered = new RenderSurface())
            {
                using (var g = layered.Prepare(320, 180)) PaintTest(g);
                var image = (Bitmap)typeof(RenderSurface).GetField("image", Hidden).GetValue(layered);
                layeredBad = PremultipliedViolations(image);
            }
            report.WriteLine("Capa ULW: directa={0} px no premultiplicados; diferida={1} px de {2}.", directBad, layeredBad, 320 * 180);
            if (!baseline) Check(directBad == 0 && layeredBad == 0, "Capa ULW sin premultiplicar");
        }

        static void PaintTest(Graphics g)
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Color.FromArgb(128, 255, 255, 255))) g.FillEllipse(b, 8, 8, 304, 164);
            using (var b = new SolidBrush(Color.FromArgb(96, 40, 120, 255))) g.FillRectangle(b, 40, 40, 200, 80);
        }

        static int CountExact(Bitmap bitmap, Color color)
        {
            int found = 0;
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                    if (bitmap.GetPixel(x, y).ToArgb() == color.ToArgb()) found++;
            return found;
        }

        static void LauncherEdge(TextWriter report, bool baseline)
        {
            string root = Path.Combine(Program.DataDir, "EN1-Edge");
            string recent = Path.Combine(Program.DataDir, "EN1-Edge-Recent");
            Directory.CreateDirectory(root); Directory.CreateDirectory(recent);
            Shell.CreateLnk(Path.Combine(root, "Alfa.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));
            var work = Screen.PrimaryScreen.WorkingArea;
            int cases = 0, unpainted = 0, outside = 0, framing = 0, stale = 0;
            Color sentinel = Color.FromArgb(255, 255, 0, 255);
            foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                foreach (bool light in new[] { true, false })
                    foreach (bool glass in new[] { false, true })
                        foreach (string text in new[] { "", "a" })
                            foreach (bool bottom in new[] { false, true })
                            {
                                using (var form = new Launcher(light, 1, new[] { root }, recent, includePackaged: false,
                                    webEngine: 3, glassIntensity: glass ? 65 : -1, simulatedScale: scale))
                                {
                                    if (bottom)
                                    {
                                        var box = form.Bounds;
                                        box.Y = work.Bottom - box.Height - 2;
                                        form.Bounds = box;
                                    }
                                    form.Show();
                                    WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                                    if (text.Length != 0)
                                    {
                                        var search = (TextBox)typeof(Launcher).GetField("search", Hidden).GetValue(form);
                                        search.Text = text;
                                        Application.DoEvents();
                                        System.Threading.Thread.Sleep(150);
                                        Application.DoEvents();
                                    }
                                    DwmFlush();
                                    using (var bitmap = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb))
                                    {
                                        using (var g = Graphics.FromImage(bitmap)) g.Clear(sentinel);
                                        form.DrawToBitmap(bitmap, form.ClientRectangle);
                                        unpainted += CountExact(bitmap, sentinel);
                                        if (!baseline && scale == 1f && !bottom && text.Length == 0)
                                        {
                                            string shots = Path.Combine(Environment.GetEnvironmentVariable("TEMP"), "opencode", "EN1", "shots");
                                            Directory.CreateDirectory(shots);
                                            bitmap.Save(Path.Combine(shots, "lanzador-" + (glass ? "glass" : "plano") +
                                                "-" + (light ? "claro" : "oscuro") + ".png"), ImageFormat.Png);
                                        }
                                    }
                                    var region = form.Region;
                                    Check(region != null, "Lanzador sin Region");
                                    var corners = new[] { new Point(0, 0), new Point(form.Width - 1, 0),
                                        new Point(0, form.Height - 1), new Point(form.Width - 1, form.Height - 1) };
                                    foreach (var point in corners) if (region.IsVisible(point)) outside++;
                                    if (!region.IsVisible(new Point(form.Width / 2, form.Height - 1))) outside++;
                                    if (!Screen.FromControl(form).Bounds.Contains(form.Bounds)) framing++;
                                    cases++;
                                    form.Close();
                                    WaitFor(() => form.IsDisposed);
                                }
                            }
            report.WriteLine("Lanzador: {0} casos; sentinela sin pintar={1} px; fuera de Region={2}; marco fuera={3}.",
                cases, unpainted, outside, framing);
            if (!baseline) Check(unpainted == 0 && outside == 0 && framing == 0, "Borde del lanzador");

            using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
            {
                form.Show();
                WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                using (var bitmap = new Bitmap(8, 8)) using (var g = Graphics.FromImage(bitmap))
                {
                    int before = (int)form.Region.GetBounds(g).Height;
                    form.Height += 30;
                    Application.DoEvents();
                    int after = (int)form.Region.GetBounds(g).Height;
                    if (Math.Abs(after - form.ClientSize.Height) > 1 || after == before) stale++;
                    report.WriteLine("Region tras cambio de alto: {0} -> {1} px (ClientHeight {2}).", before, after, form.ClientSize.Height);
                }
                form.Close();
            }
            if (!baseline) Check(stale == 0, "La Region no sigue al tamaño del lanzador");
        }

        static Bitmap Grab(Rectangle area)
        {
            var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bitmap)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return bitmap;
        }

        static int Diff(Bitmap a, Bitmap b, int tolerance)
        {
            int count = 0;
            for (int y = 0; y < a.Height; y++)
                for (int x = 0; x < a.Width; x++)
                {
                    Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                    if (Math.Abs(p.R - q.R) > tolerance || Math.Abs(p.G - q.G) > tolerance || Math.Abs(p.B - q.B) > tolerance) count++;
                }
            return count;
        }

        static void Strip(TextWriter report, bool baseline)
        {
            string root = Path.Combine(Program.DataDir, "EN1-Strip");
            string recent = Path.Combine(Program.DataDir, "EN1-Strip-Recent");
            Directory.CreateDirectory(root); Directory.CreateDirectory(recent);
            Shell.CreateLnk(Path.Combine(root, "Alfa.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));
            var work = Screen.PrimaryScreen.WorkingArea;
            using (var back = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Bounds = work, BackColor = Color.Magenta, ShowInTaskbar = false
            })
            {
                back.Paint += (sender, e) =>
                {
                    e.Graphics.FillRectangle(Brushes.White, 30, 30, 90, 18);
                    e.Graphics.FillEllipse(Brushes.Blue, 60, 80, 70, 70);
                    e.Graphics.FillRectangle(Brushes.LightBlue, 200, 40, 120, 26);
                };
                back.Show();
                Application.DoEvents();
                DwmFlush();
                foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                {
                    using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false,
                        webEngine: 3, glassIntensity: 65, simulatedScale: scale))
                    {
                        var box = form.Bounds;
                        box.Y = work.Bottom - box.Height - 20;
                        form.Bounds = box;
                        var strip = new Rectangle(form.Left + 20, form.Bottom + 2, form.Width - 40, 15);
                        if (strip.Bottom > work.Bottom) strip.Height = work.Bottom - strip.Top;
                        using (var before = Grab(strip))
                        {
                            form.TopMost = true;
                            form.Show();
                            WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form));
                            DwmFlush();
                            using (var after = Grab(strip))
                            {
                                int changed = Diff(before, after, 2);
                                report.WriteLine("Franja bajo el lanzador a {0:P0}: {1} px distintos.", scale, changed);
                                if (!baseline) Check(changed == 0, "Ruido bajo el borde del lanzador");
                            }
                            form.Close();
                            WaitFor(() => form.IsDisposed);
                        }
                    }
                }
                back.Close();
            }
        }
    }

    static class LauncherDryRun
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr p, int kind);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h,
            IntPtr src, int sx, int sy, uint operation);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int info, IntPtr buffer, int size, out int used);
        [DllImport("ntdll.dll")] static extern int NtQueryObject(IntPtr handle, int info, IntPtr buffer, int size, out int used);

        static string HandleTypes(IntPtr process, Dictionary<int, string> names)
        {
            const int size = 262144, entrySize = 40;
            var buffer = Marshal.AllocHGlobal(size);
            var type = Marshal.AllocHGlobal(4096);
            try
            {
                int used;
                if (NtQueryInformationProcess(process, 51, buffer, size, out used) != 0) return "no disponible";
                long count = Marshal.ReadInt64(buffer);
                if (count < 0 || count > (size - 16) / entrySize) return "no disponible";
                var histogram = new SortedDictionary<string, int>(StringComparer.Ordinal);
                for (int row = 0; row < count; row++)
                {
                    int offset = 16 + row * entrySize;
                    int index = Marshal.ReadInt32(buffer, offset + 28);
                    string name;
                    if (!names.TryGetValue(index, out name))
                    {
                        var handle = Marshal.ReadIntPtr(buffer, offset);
                        if (NtQueryObject(handle, 2, type, 4096, out used) == 0)
                        {
                            name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(type, 8), (ushort)Marshal.ReadInt16(type) / 2);
                            if (!string.IsNullOrEmpty(name)) names[index] = name;
                        }
                        if (string.IsNullOrEmpty(name)) name = "Tipo" + index;
                    }
                    int n;
                    histogram.TryGetValue(name, out n);
                    histogram[name] = n + 1;
                }
                return string.Join(", ", histogram.Select(pair => pair.Key + "=" + pair.Value));
            }
            finally { Marshal.FreeHGlobal(type); Marshal.FreeHGlobal(buffer); }
        }

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static bool WaitFor(Func<bool> ready)
        {
            var time = Stopwatch.StartNew();
            while (!ready() && time.ElapsedMilliseconds < 5000) { Application.DoEvents(); Thread.Sleep(15); }
            return ready();
        }

        static LauncherEntry[] Entries(LauncherSurface surface)
        {
            return surface.Cells.Where(cell => cell.Entry != null).Select(cell => cell.Entry).ToArray();
        }

        static LauncherSurface Surface(Launcher form)
        {
            return (LauncherSurface)typeof(Launcher).GetField("surface", Hidden).GetValue(form);
        }

        static void RunLN1(string output)
        {
            string root = Path.Combine(Program.DataDir, "LN1-Inicio");
            string programs = Path.Combine(root, "Programs");
            string utils = Path.Combine(programs, "Utilidades"), zeta = Path.Combine(programs, "Zeta");
            string admin = Path.Combine(programs, "Herramientas administrativas");
            string german = Path.Combine(programs, "Zubehör");
            string recent = Path.Combine(Program.DataDir, "LN1-Recent"), apps = Path.Combine(Program.DataDir, "LN1-Apps");
            foreach (string folder in new[] { utils, zeta, admin, german, recent, apps }) Directory.CreateDirectory(folder);
            foreach (string name in new[] { "Alfa", "Beta" })
                Shell.CreateLnk(Path.Combine(utils, name + ".lnk"), Path.Combine(apps, name + ".exe"));
            Shell.CreateLnk(Path.Combine(zeta, "Zeta.lnk"), Path.Combine(apps, "Zeta.exe"));
            Shell.CreateLnk(Path.Combine(utils, "Acceso remoto.lnk"), Path.Combine(Environment.SystemDirectory, "mstsc.exe"));
            var hidden = new[] {
                new[] { "Administración de equipos", "compmgmt.msc" }, new[] { "Narrador", "narrator.exe" },
                new[] { "Visor de eventos", "eventvwr.msc" }, new[] { "Monitor de rendimiento", "perfmon.msc" },
                new[] { "Zeta Herramienta", "herramienta-inexistente.exe" } };
            foreach (var link in hidden)
                Shell.CreateLnk(Path.Combine(admin, link[0] + ".lnk"), Path.Combine(Environment.SystemDirectory, link[1]));
            Shell.CreateLnk(Path.Combine(german, "Editor.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));
            string adminPath = Path.Combine(admin, "Administración de equipos.lnk");
            LauncherData.Write(LauncherData.Pins, new[] { adminPath });
            LauncherData.Write(LauncherData.Recent, new[] { adminPath });

            int duplicates, hiddenCount;
            var all = LauncherCatalog.Read(new[] { root }, () => false, out duplicates, out hiddenCount);
            Check(all.Count == 10 && all.Count(entry => entry.SystemTool) == 7, "Clasificación del corpus LN1");
            Check(all.Single(entry => entry.Name == "Administración de equipos").SystemTool &&
                all.Single(entry => entry.Name == "Editor").SystemTool &&
                all.Single(entry => entry.Name == "Acceso remoto").SystemTool &&
                !all.Single(entry => entry.Name == "Alfa").SystemTool, "Sistema por carpeta, destino y otro idioma");

            string prefs = Path.Combine(Program.DataDir, "ln1-config.ini");
            File.WriteAllText(prefs, "LanzadorAtajo=1");
            var defaults = new Config(prefs);
            Check(!defaults.LanzadorHerramientas, "La clave ausente debe ocultar");
            defaults.Save();
            defaults.WaitForSave();
            Check(File.ReadAllText(prefs).Contains("LanzadorHerramientas=0"), "Clave por defecto guardada");
            File.WriteAllText(prefs, "LanzadorHerramientas=1");
            Check(new Config(prefs).LanzadorHerramientas, "Clave explícita respetada");

            using (var report = new StreamWriter(output) { AutoFlush = true })
            {
                using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
                {
                    var surface = Surface(form);
                    form.Show();
                    Check(WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form)), "Catálogo LN1 no cargado");
                    var tiles = surface.Cells.Where(cell => cell.Style == LauncherSurface.Style.Tile && !cell.Pin).ToArray();
                    Check(tiles.Length == 3 && tiles.All(cell => !cell.Entry.SystemTool) &&
                        tiles.Select(cell => cell.Entry.Name).OrderBy(name => name).SequenceEqual(new[] { "Alfa", "Beta", "Zeta" }),
                        "La lista general oculta las herramientas de Windows");
                    Check(!surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Chip && cell.Text == "Herramientas administrativas"),
                        "Los chips no cuentan entradas de sistema");
                    Check(!surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Index && cell.Text == "N"),
                        "El índice no muestra letras solo de sistema");
                    Check(surface.Cells.Any(cell => cell.Pin && cell.Entry.SystemTool) &&
                        surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Pill && cell.Entry.SystemTool),
                        "Anclados y recientes conservan la entrada de sistema");

                    var search = (TextBox)typeof(Launcher).GetField("search", Hidden).GetValue(form);
                    search.Text = "administracion";
                    Check(WaitFor(() => surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Result && cell.Entry != null &&
                        cell.Entry.Name == "Administración de equipos")), "La búsqueda encuentra el sistema sin tildes");
                    search.Text = "visór";
                    Check(WaitFor(() => surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Result && cell.Entry != null &&
                        cell.Entry.Name == "Visor de eventos")), "La búsqueda encuentra el sistema con tildes");
                    search.Text = "zeta";
                    Check(WaitFor(() => surface.Cells.Count(cell => cell.Style == LauncherSurface.Style.Result &&
                        cell.Entry != null && cell.Entry.Name.StartsWith("Zeta")) == 2), "La búsqueda devuelve propias y de sistema");
                    form.Close();
                    Check(form.IsDisposed, "El lanzador LN1 no se liberó");
                }

                string solo = Path.Combine(Program.DataDir, "LN1-SoloSistema");
                string soloAdmin = Path.Combine(solo, "Programs", "Administrative Tools");
                Directory.CreateDirectory(soloAdmin);
                Shell.CreateLnk(Path.Combine(soloAdmin, "Solo sistema.lnk"), Path.Combine(Environment.SystemDirectory, "perfmon.msc"));
                using (var form = new Launcher(false, 1, new[] { solo }, recent, includePackaged: false, webEngine: 3))
                {
                    var surface = Surface(form);
                    form.Show();
                    Check(WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form)), "Estado vacío LN1 no cargado");
                    Check(surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Note && cell.Text == "No hay aplicaciones disponibles.") &&
                        !surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Tile && !cell.Pin) &&
                        !surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Group), "Estado vacío sin aplicaciones");
                    form.Close();
                }

                using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3,
                    showSystemTools: true))
                {
                    var surface = Surface(form);
                    form.Show();
                    Check(WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form)), "Catálogo visible LN1 no cargado");
                    Check(surface.Cells.Count(cell => cell.Style == LauncherSurface.Style.Tile && !cell.Pin) == 10 &&
                        surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Chip && cell.Text == "Herramientas administrativas") &&
                        surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Index && cell.Text == "N"),
                        "El interruptor devuelve las herramientas a la lista, chips e índice");
                    form.Close();
                }

                using (var process = Process.GetCurrentProcess())
                {
                    long first = 0;
                    var starts = new List<long>();
                    int firstHandles = 0, firstGdi = 0, firstUser = 0;
                    for (int cycle = 0; cycle <= 60; cycle++)
                    {
                        using (var form = new Launcher(false, 1, new[] { root }, recent, includePackaged: false, webEngine: 3))
                        {
                            form.Show();
                            var surface = Surface(form);
                            Check(WaitFor(() => (bool)typeof(Launcher).GetField("loaded", Hidden).GetValue(form)), "Ciclo LN1 no cargado");
                            process.Refresh();
                            if (cycle == 0)
                            {
                                first = process.PrivateMemorySize64;
                                firstHandles = process.HandleCount;
                                firstGdi = GetGuiResources(process.Handle, 0);
                                firstUser = GetGuiResources(process.Handle, 1);
                            }
                            if (cycle % 10 == 0)
                                report.WriteLine("LN1 {0}: Private abierto={1:F2} MiB H={2} GDI/USER={3}/{4}", cycle,
                                    process.PrivateMemorySize64 / 1048576d, process.HandleCount,
                                    GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                            starts.Add(process.PrivateMemorySize64);
                            form.Close();
                            Check(WaitFor(() => form.IsDisposed), "Cierre LN1 " + cycle);
                        }
                        Application.DoEvents();
                    }
                    process.Refresh();
                    report.WriteLine("LN1 abierto: Private {0:F2}→{1:F2} MiB; H {2}→{3}; GDI/USER {4}/{5}→{6}/{7}.",
                        first / 1048576d, starts[starts.Count - 1] / 1048576d, firstHandles, process.HandleCount,
                        firstGdi, firstUser, GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
                    report.WriteLine("LN1: 10 entradas (3 propias, 7 de sistema); búsqueda, chips, índice, anclados, recientes y estado vacío verificados.");
                }
            }
        }



        static void Mouse(LauncherSurface surface, string method, MouseButtons button, System.Drawing.Point at, int delta = 0)
        {
            typeof(LauncherSurface).GetMethod(method, Hidden).Invoke(surface,
                new object[] { new MouseEventArgs(button, 1, at.X, at.Y, delta) });
        }

        static System.Drawing.Point Center(LauncherSurface surface, LauncherSurface.Cell cell)
        {
            var box = (System.Drawing.Rectangle)typeof(LauncherSurface).GetMethod("Position", Hidden).Invoke(surface, new object[] { cell });
            return new System.Drawing.Point(box.X + box.Width / 2, box.Y + box.Height / 2);
        }

        static void Capture(Launcher form, string output, string name)
        {
            Application.DoEvents();
            using (var full = new System.Drawing.Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(full, form.ClientRectangle);
                using (var half = new System.Drawing.Bitmap(full, full.Width / 2, full.Height / 2))
                    half.Save(Path.Combine(Path.GetDirectoryName(output), name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        static void GlassCopyDiagnosis(string output)
        {
            using (var report = new StreamWriter(output) { AutoFlush = true })
            using (var window = new Form { Text = "MacDock: sonda de copia", BackColor = System.Drawing.Color.SteelBlue,
                ClientSize = new System.Drawing.Size(820, 640), StartPosition = FormStartPosition.CenterScreen })
            {
                window.Show();
                Application.DoEvents();
                var size = window.ClientSize;
                using (var sample = new System.Drawing.Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                using (var target = new System.Drawing.Bitmap(size.Width, size.Height))
                using (var dst = System.Drawing.Graphics.FromImage(target))
                using (var shape = new System.Drawing.Drawing2D.GraphicsPath())
                using (var direct = new RenderSurface(true))
                {
                    using (var capture = System.Drawing.Graphics.FromImage(sample))
                    {
                        capture.CopyFromScreen(window.PointToScreen(System.Drawing.Point.Empty), System.Drawing.Point.Empty, size);
                    }
                    var full = new System.Drawing.Rectangle(System.Drawing.Point.Empty, size);
                    var dirty = new System.Drawing.Rectangle(32, 70, 96, 108);
                    System.Drawing.Bitmap native;
                    var dc = direct.PrepareCapture(size, out native);
                    Check(dc != IntPtr.Zero, "DIB de sonda");
                    using (var g = System.Drawing.Graphics.FromImage(native)) g.DrawImageUnscaled(sample, 0, 0);
                    foreach (var format in new[] { System.Drawing.Imaging.PixelFormat.Format32bppArgb,
                        System.Drawing.Imaging.PixelFormat.Format32bppPArgb, System.Drawing.Imaging.PixelFormat.Format24bppRgb })
                    using (var source = sample.Clone(full, format))
                    {
                        var cases = format == System.Drawing.Imaging.PixelFormat.Format24bppRgb ? 7 : 1;
                        for (int variant = 0; variant < cases; variant++)
                        {
                            var name = variant == 0 ? format.ToString() : new[] { "", "Escalado 2×", "SourceCopy",
                                "Calidad alta", "Bicúbico", "Recorte redondeado por cuadro", "BitBlt" }[variant];
                            dst.CompositingMode = variant == 2 ? System.Drawing.Drawing2D.CompositingMode.SourceCopy :
                                System.Drawing.Drawing2D.CompositingMode.SourceOver;
                            dst.CompositingQuality = variant == 3 ? System.Drawing.Drawing2D.CompositingQuality.HighQuality :
                                System.Drawing.Drawing2D.CompositingQuality.Default;
                            dst.InterpolationMode = variant == 4 ? System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic :
                                System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                            report.Write(name);
                            foreach (var clip in new[] { full, dirty })
                            {
                                dst.SetClip(clip);
                                Action draw = () =>
                                {
                                    if (variant == 5)
                                    {
                                        Ui.RoundPath(shape, full, 28);
                                        dst.SetClip(clip);
                                        dst.SetClip(shape, System.Drawing.Drawing2D.CombineMode.Intersect);
                                    }
                                    if (variant == 6)
                                    {
                                        var handle = dst.GetHdc();
                                        try { Check(BitBlt(handle, clip.X, clip.Y, clip.Width, clip.Height, dc, clip.X, clip.Y, 0xCC0020)
                                                    && GdiFlush(), "BitBlt"); }
                                        finally { dst.ReleaseHdc(handle); }
                                    }
                                    else if (variant == 1 || variant == 4)
                                        dst.DrawImage(source, full, 0, 0, full.Width / 2, full.Height / 2, System.Drawing.GraphicsUnit.Pixel);
                                    else dst.DrawImage(source, clip, clip, System.Drawing.GraphicsUnit.Pixel);
                                };
                                draw();
                                var watch = Stopwatch.StartNew();
                                for (int i = 0; i < 120; i++) draw();
                                dst.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
                                report.Write(" | {0:F3} ms", watch.Elapsed.TotalMilliseconds / 120);
                            }
                            report.WriteLine();
                        }
                    }
                }
                window.Close();
            }
        }

        static double ProbePaint(LauncherSurface surface, System.Drawing.Rectangle area, bool pace, out double p95)
        {
            var samples = new double[120];
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
            {
                long before = Stopwatch.GetTimestamp();
                surface.Invalidate(area);
                surface.Update();
                samples[i] = 1000.0 * (Stopwatch.GetTimestamp() - before) / Stopwatch.Frequency;
                if (pace)
                {
                    int wait = (i + 1) * 1000 / 60 - (int)clock.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep(wait);
                }
            }
            Array.Sort(samples);
            p95 = samples[113];
            return samples.Average();
        }

        static void GlassScenarios(string output, string root, string docs, TextWriter report, Process process)
        {
            using (var back = new Form { StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None, TopMost = true,
                Bounds = Screen.FromPoint(Cursor.Position).WorkingArea, Text = "MacDock: fondos propios" })
            using (var mosaic = new System.Drawing.Bitmap(1440, 720))
            using (var canvas = System.Drawing.Graphics.FromImage(mosaic))
            {
                int scheme = 0;
                var marks = new[] { System.Drawing.Color.Red, System.Drawing.Color.Lime, System.Drawing.Color.Blue, System.Drawing.Color.Magenta };
                back.Paint += (sender, e) =>
                {
                    var rect = back.ClientRectangle;
                    if (scheme == 2)
                    {
                        using (var gradient = new System.Drawing.Drawing2D.LinearGradientBrush(rect, System.Drawing.Color.Navy,
                            System.Drawing.Color.OrangeRed, 35f)) e.Graphics.FillRectangle(gradient, rect);
                        e.Graphics.FillEllipse(System.Drawing.Brushes.MediumSpringGreen, rect.Width / 4, 100, rect.Width / 2, rect.Height / 2);
                    }
                    if (scheme == 3)
                        for (int y = 6; y < rect.Height; y += 15)
                            for (int x = 8; x < rect.Width; x += 390)
                                e.Graphics.DrawString("for (int x = 0; x < count; ++x) { Visit(items[x]); }",
                                    System.Drawing.SystemFonts.DefaultFont, System.Drawing.Brushes.Black, x, y);
                    using (var marker = new System.Drawing.SolidBrush(marks[scheme]))
                        e.Graphics.FillRectangle(marker, rect.Width / 2 - 5, rect.Height / 2 - 5, 10, 10);
                };
                back.Show();
                var colors = new[] { System.Drawing.Color.FromArgb(21, 25, 37), System.Drawing.Color.WhiteSmoke,
                    System.Drawing.Color.Navy, System.Drawing.Color.Silver };
                for (int row = 0; row < 4; row++)
                {
                    scheme = row;
                    back.BackColor = colors[row];
                    for (int col = 0; col < 6; col++)
                    {
                        back.Activate();
                        N.SetForegroundWindow(back.Handle);
                        back.Invalidate();
                        back.Update();
                        Application.DoEvents();
                        DwmFlush();
                        using (var pixel = new System.Drawing.Bitmap(1, 1, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                        {
                            using (var grab = System.Drawing.Graphics.FromImage(pixel))
                                grab.CopyFromScreen(back.PointToScreen(new System.Drawing.Point(back.ClientSize.Width / 2, back.ClientSize.Height / 2)),
                                    System.Drawing.Point.Empty, pixel.Size);
                            Check(pixel.GetPixel(0, 0).ToArgb() == marks[row].ToArgb(), "Captura del escritorio no coincide con el fondo propio");
                        }
                        int strength = col % 3 == 0 ? 0 : col % 3 == 1 ? 65 : 100;
                        float dpi = new[] { 1f, 1.25f, 1.5f }[(row + col) % 3];
                        bool interaction = col == 1 && row == 3;
                        using (var launcher = new Launcher(col < 3, 1, new[] { root }, docs, animate: interaction,
                            includePackaged: interaction, glassIntensity: strength, simulatedScale: dpi))
                        {
                            launcher.TopMost = true;
                            launcher.Show();
                            var surface = Surface(launcher);
                            Check(surface.HasGlass && WaitFor(() => Entries(surface).Any()), "Captura real para mosaico");
                            using (var picture = new System.Drawing.Bitmap(launcher.ClientSize.Width, launcher.ClientSize.Height))
                            {
                                launcher.DrawToBitmap(picture, launcher.ClientRectangle);
                                canvas.DrawImage(picture, col * 240, row * 180, 240, 180);
                            }
                            if (interaction) ProbeInteraction(surface, process, report);
                            launcher.Close();
                            Check(!surface.HasGlass, "Fondo vivo tras cerrar el escenario");
                        }
                    }
                }
                mosaic.Save(Path.Combine(Path.GetDirectoryName(output), "mosaico-l5.png"), System.Drawing.Imaging.ImageFormat.Png);
                back.Close();
            }
        }

        static void ProbeInteraction(LauncherSurface surface, Process process, TextWriter report)
        {
            var tiles = surface.Cells.Where(cell => cell.Style == LauncherSurface.Style.Tile && surface.IsVisible(cell))
                .Select(cell => Center(surface, cell)).ToArray();
            Check(tiles.Length > 0, "Fichas para recorrido");
            var timings = new double[180];
            var watch = Stopwatch.StartNew();
            TimeSpan beforeCpu = process.TotalProcessorTime;
            for (int i = 0; i < timings.Length; i++)
            {
                long frame = Stopwatch.GetTimestamp();
                var at = tiles[(i / 5) % tiles.Length];
                Mouse(surface, "OnMouseMove", MouseButtons.None, at);
                if (i >= 150 && i % 8 == 0) Mouse(surface, "OnMouseWheel", MouseButtons.None, at, -120);
                Application.DoEvents();
                surface.Update();
                timings[i] = 1000.0 * (Stopwatch.GetTimestamp() - frame) / Stopwatch.Frequency;
                int wait = (i + 1) * 1000 / 60 - (int)watch.ElapsedMilliseconds;
                if (wait > 0) Thread.Sleep(wait);
            }
            double cpu = 100 * (process.TotalProcessorTime - beforeCpu).TotalSeconds / watch.Elapsed.TotalSeconds;
            Array.Sort(timings);
            report.WriteLine("Recorrido 3 s (ratón de banco + rueda): CPU={0:F2}% de un núcleo, p95={1:F3} ms.", cpu, timings[170]);
        }

        internal static int Run(string output)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_EN1") == "1")
                {
                    try { return En1DryRun.Run(output); }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                string sa = Environment.GetEnvironmentVariable("MACDOCK_TEST_SA");
                if (sa == "capturas" || sa == "ciclos" || sa == "ciclos-sb" || sa == "controles" || sa == "sb-validar" || sa == "aj1")
                {
                    try { DockForm.RunSettingsSA(sa, output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_W1") == "1")
                {
                    File.WriteAllText(output, WinTapDryRun.Run());
                    return 0;
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_PERF5") == "1")
                {
                    try { DockForm.RunPerf5Burn(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_PERF6") == "1")
                {
                    try { DockForm.RunPerf6(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_PERF4MEM") == "1")
                {
                    try { DockForm.RunPerf4Mem(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_T1") == "1")
                {
                    try { DockForm.RunTaskbarTest(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_C4_DRAWERS") == "1")
                {
                    ControlCenter.RunC4DrawerOnly(output);
                    return 0;
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_C4_SCREEN") == "1")
                {
                    ControlCenter.C4Screen(output);
                    return 0;
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_C4") == "1")
                {
                    ControlCenter.RunC4(output);
                    return 0;
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_CC2") == "1")
                {
                    try { ControlCenter.RunCC2(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_GLASS_DIAG") == "1")
                {
                    GlassCopyDiagnosis(output);
                    return 0;
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_LN1") == "1")
                {
                    try { LauncherDryRun.RunLN1(output); return 0; }
                    catch (Exception ex) { File.WriteAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_PERF1") == "1")
                {
                    try { DockForm.RunPerf1(Environment.GetEnvironmentVariable("MACDOCK_TEST_PERF1_MODE") ?? "bench", output); return 0; }
                    catch (Exception ex) { File.WriteAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_BH1") == "1")
                {
                    try { DockForm.RunBh1(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_BH1R") == "1")
                {
                    try { DockForm.RunBh1R(output); return 0; }
                    catch (Exception ex) { File.WriteAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_BH1C") == "1")
                {
                    try { DockForm.RunBh1C(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_BH1B") == "1")
                {
                    try { DockForm.RunBh1B(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_SLOWTICK") == "1")
                {
                    try { DockForm.RunSlowTickProfile(output); return 0; }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_ISLA_MOTION") == "1")
                {
                    try { return Island.MotionTest(output); }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                if (Environment.GetEnvironmentVariable("MACDOCK_TEST_ISLA_AUDIT") == "1")
                {
                    try { return Island.AuditTest(output); }
                    catch (Exception ex) { File.AppendAllText(output, ex.ToString()); return 1; }
                }
                string root = Path.Combine(Program.DataDir, "Inicio"), nested = Path.Combine(root, "Utilidades");
                Directory.CreateDirectory(nested);
                string first = Path.Combine(root, "Alfa.lnk"), second = Path.Combine(nested, "Beta.lnk");
                string recentFolder = Path.Combine(Program.DataDir, "Recent");
                Directory.CreateDirectory(recentFolder);
                string notes = Path.Combine(Program.DataDir, "Álgebra.txt");
                File.WriteAllText(notes, "datos propios");
                Shell.CreateLnk(Path.Combine(recentFolder, "documento.lnk"), notes);
                string target = Path.Combine(Environment.SystemDirectory, "notepad.exe");
                Shell.CreateLnk(first, target);
                Shell.CreateLnk(second, target);
                File.WriteAllText(Path.Combine(root, "no indexar.txt"), "fixture");
                Shell.CreateLnk(Path.Combine(root, "Ayuda.lnk"), notes);
                var common = Path.Combine(Program.DataDir, "Inicio-Común");
                Directory.CreateDirectory(common);
                Shell.CreateLnk(Path.Combine(common, "ALFA.lnk"), target);
                int duplicates, hidden;
                Check(LauncherCatalog.Read(new[] { root, common, root }, () => false, out duplicates, out hidden)
                    .Select(app => app.Path).SequenceEqual(new[] { first, second }) && duplicates == 1 && hidden == 2,
                    "Debe preferir Inicio de usuario y ocultar documentos directos y enlazados");
                Check(!LauncherData.AppPath(@"\\equipo\share\remote.lnk") && !LauncherData.AppPath("relativo.lnk"), "Rutas no válidas");
                ScreenLayoutDryRun.Run();
                Check(Launcher.CategoryLabel("Windows Accessories") == "Accesorios" &&
                    LauncherData.SeedPins(new List<LauncherEntry> {
                        new LauncherEntry(@"C:\Windows\notepad.exe", "Bloc de notas", false) })
                        .SequenceEqual(new[] { @"C:\Windows\notepad.exe" }), "Categorías traducidas y anclados conocidos");
                string prefs = Path.Combine(Program.DataDir, "entradas-prueba.ini");
                File.WriteAllText(prefs, "LanzadorAtajo=1");
                var fresh = new Config(prefs);
                Check(fresh.LanzadorEnDock && fresh.LanzadorEsquina == 0 && !fresh.QuickLookExplorer && !fresh.DesktopMenu,
                    "Valores con clave ausente");
                File.WriteAllLines(prefs, new[] { "LanzadorEnDock=0", "LanzadorAtajo=3", "LanzadorEsquina=4",
                    "QuickLookExplorer=1", "DesktopMenu=1", "LanzadorVidrio=1", "LanzadorVidrioIntensidad=160", "LanzadorVidrioDesenfoque=-1" });
                var saved = new Config(prefs);
                Check(!saved.LanzadorEnDock && saved.LanzadorAtajo == 3 && saved.LanzadorEsquina == 4 &&
                    saved.QuickLookExplorer && saved.DesktopMenu, "Valores explícitos conservados");
                Check(!fresh.LanzadorVidrio && saved.LanzadorVidrio && saved.LanzadorVidrioIntensidad == 100 &&
                    saved.LanzadorVidrioDesenfoque == 0, "Cristal optativo y límites");
                var screen = new System.Drawing.Rectangle(-1024, -768, 1024, 768);
                Check(HotCorners.PhysicalCorner(new System.Drawing.Point(-1024, -768), screen) == 1 &&
                    HotCorners.PhysicalCorner(new System.Drawing.Point(-1, -1), screen) == 4 &&
                    HotCorners.PhysicalCorner(new System.Drawing.Point(0, 0), screen) == 0, "Esquinas y coordenadas negativas");
                Check(MenuBar.LauncherSlot(1.25f, 33, false).IsEmpty &&
                    MenuBar.LauncherSlot(1.25f, 33, true).Contains(10, 10), "Entrada optativa sin espacio reservado al apagarla");
                ProcessStartInfo admin = null;
                Check(LauncherActions.Open(first, true, info => admin = info) && admin.FileName == first &&
                    admin.UseShellExecute && admin.Verb == "runas", "Verbo y argumentos de administrador");
                Check(!LauncherActions.Open(first, true, info => { throw new Win32Exception(1223); }), "Cancelación UAC");
                LauncherData.RecordNow(first);
                LauncherData.RecordNow(second);
                LauncherData.RecordNow(first);
                Check(LauncherData.Read(LauncherData.Recent, LauncherData.RecentLimit).SequenceEqual(new[] { first, second }),
                    "Recientes propios en orden cronológico");
                LauncherData.Write(LauncherData.Pins, new[] { first, second });
                Shell.CreateLnk(Path.Combine(nested, "Gamma.lnk"), target);
                Shell.CreateLnk(Path.Combine(nested, "Nombre largo de prueba con áéíóú y signos ＆ paréntesis (prueba).lnk"), target);

                for (int cycle = 0; cycle < 2; cycle++)
                using (var form = new Launcher(cycle == 1, 1, new[] { root }, recentFolder, includePackaged: false, webEngine: 3,
                    simulatedScale: 1.25f, showSystemTools: true))
                {
                    var surface = Surface(form);
                    var icons = (Dictionary<string, System.Drawing.Bitmap>)typeof(Launcher).GetField("icons", Hidden).GetValue(form);
                    form.Show();
                    Check(form.FormBorderStyle == FormBorderStyle.None && !form.ShowInTaskbar && form.Region != null,
                        "Panel redondeado sin marco ni botón en la barra de tareas");
                    Check(WaitFor(() => Entries(surface).Length == 8 && icons.Values.Count(image => image != null) >= 2),
                        "Carga de catálogo e iconos visibles");
                    Check(surface.Cells.Count(cell => cell.Style == LauncherSurface.Style.Group) == 4 &&
                        surface.Cells.Any(cell => cell.Text == "Recientes"), "Grupos alfabéticos y sección de recientes");
                    Check(surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Profile && cell.Initials.Length > 0) &&
                        surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Lock) &&
                        surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Power) &&
                        surface.Cells.Any(cell => cell.Fixed && cell.Text == "Descargas" && cell.Selectable), "Acciones fijas del pie");
                    Check(surface.Cells.Where(cell => cell.Fixed).All(cell => surface.ClientRectangle.Contains(cell.Box)),
                        "Pie y accesos dentro de la superficie");
                    Check(surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Index && cell.Text == "B"),
                        "Índice alfabético disponible");
                    Check(surface.AccessibilityObject.GetChildCount() > surface.Cells.Count, "La superficie expone sus elementos y el buscador");
                    var chip = surface.Cells.Single(cell => cell.Style == LauncherSurface.Style.Chip && cell.Text == "Utilidades");
                    chip.Run();
                    Check(surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Chip && cell.Text == "Utilidades" && cell.Active) &&
                        Entries(surface).Length == 7 && surface.Cells.Count(cell => cell.Pin) == 2, "Chip filtra solo el catálogo");
                    surface.Cells.Single(cell => cell.Style == LauncherSurface.Style.Chip && cell.Text == "Todas").Run();
                    if (cycle == 0)
                    {
                        var pinned = surface.Cells.Where(cell => cell.Pin).ToArray();
                        var from = Center(surface, pinned[1]);
                        var to = Center(surface, pinned[0]);
                        Mouse(surface, "OnMouseDown", MouseButtons.Left, from);
                        Mouse(surface, "OnMouseMove", MouseButtons.Left, to);
                        Mouse(surface, "OnMouseUp", MouseButtons.Left, to);
                        Check(surface.Cells.First(cell => cell.Pin).Entry.Name == "Beta", "Arrastre con captura de ratón");
                        int height = form.Height;
                        form.Height = surface.Px(340);
                        Mouse(surface, "OnMouseWheel", MouseButtons.None, to, -120);
                        Check(surface.TimerRunning && WaitFor(() => !surface.TimerRunning), "El timer de desplazamiento se libera");
                        Mouse(surface, "OnMouseWheel", MouseButtons.None, to, 120);
                        Check(WaitFor(() => !surface.TimerRunning), "El desplazamiento termina al volver arriba");
                        form.Height = height;
                         surface.Cells.Single(cell => cell.Fixed && cell.Text == "…").Run();
                         surface.Navigate(Keys.Down, false);
                         surface.Navigate(Keys.Enter, false);
                         Check(surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Row), "Opciones → lista");
                         Capture(form, output, "oscuro");
                         surface.Cells.Single(cell => cell.Fixed && cell.Text == "…").Run();
                         surface.Navigate(Keys.Down, false);
                         surface.Navigate(Keys.Enter, false);
                         Check(surface.Cells.Any(cell => cell.Style == LauncherSurface.Style.Group), "Opciones → cuadrícula");
                         var search = (TextBox)typeof(Launcher).GetField("search", Hidden).GetValue(form);
                        search.Text = "alfa";
                        search.Text = "beta";
                         Check(WaitFor(() => Entries(surface).Length == 1 && Entries(surface)[0].Name == "Beta"), "Debounce y búsqueda de accesos");
                        var down = typeof(Launcher).GetMethod("SearchKey", Hidden);
                        down.Invoke(form, new object[] { search, new KeyEventArgs(Keys.Down) });
                         Check(surface.Selection != null && surface.Selection.Name == "Beta", "Flecha desde el buscador");
                         form.ShowItemMenu(surface.Selection, System.Drawing.Point.Empty);
                         Check(surface.MenuCount == 5 && surface.MenuText(1) == "Ejecutar como administrador", "Menú contextual");
                         Check(surface.Navigate(Keys.Escape, false) && surface.MenuCount == 0, "Cerrar menú por teclado");
                         search.Text = "algebra";
                          Check(WaitFor(() => Entries(surface).Length == 1 && Entries(surface)[0].Name == "Álgebra" &&
                              Entries(surface)[0].Document), "Documento reciente y acentos");
                         search.Text = "configuracion bluetooth";
                          Check(WaitFor(() => Entries(surface).Length == 1 && surface.Selection != null &&
                              surface.Selection.Path == "ms-settings:bluetooth"), "Configuración y selección inicial");
                          Capture(form, output, "busqueda");
                          form.ShowItemMenu(surface.Selection, System.Drawing.Point.Empty);
                          Check(surface.MenuCount == 1, "Configuración no se ancla ni solicita elevación");
                          surface.DismissMenu();
                         search.Text = "descargas";
                          Check(WaitFor(() => Entries(surface).Length == 1 && Entries(surface)[0].Destination &&
                              Path.IsPathRooted(Entries(surface)[0].Path)), "Carpeta conocida");
                         typeof(Launcher).GetMethod("ProcessCmdKey", Hidden).Invoke(form, new object[] { new Message(), Keys.Escape });
                         Check(search.TextLength == 0 && !form.IsDisposed, "Escape borra la búsqueda antes de cerrar");
                    }
                    if (cycle == 0)
                    {
                         Check(surface.Cells.First(cell => cell.Pin).Entry.Name == "Beta", "Reordenamiento de anclados");
                        Check(WaitFor(() => LauncherData.Read(LauncherData.Pins, LauncherData.PinLimit)
                            .SequenceEqual(new[] { second, first })), "Persistencia del orden");
                    }
                    else
                    {
                         Capture(form, output, "claro");
                         Check(surface.Cells.First(cell => cell.Pin).Entry.Name == "Beta", "Orden al reabrir");
                         form.ShowItemMenu(surface.Cells.First(cell => cell.Pin).Entry, System.Drawing.Point.Empty);
                         for (int i = 0; i < 3; i++) surface.Navigate(Keys.Down, false);
                         surface.Navigate(Keys.Enter, false);
                        Check(WaitFor(() => LauncherData.Read(LauncherData.Pins, LauncherData.PinLimit)
                            .SequenceEqual(new[] { first })), "Quitar anclado");
                    }
                    form.Close();
                    Check(form.IsDisposed, "El formulario no se liberó");
                }
                using (var report = new StreamWriter(output) { AutoFlush = true })
                using (var process = Process.GetCurrentProcess())
                {
                    if (Environment.GetEnvironmentVariable("MACDOCK_TEST_GLASS_MOSAIC") == "1")
                    {
                        GlassScenarios(output, root, recentFolder, report, process);
                        return 0;
                    }
                    report.WriteLine("L1a-L1d: catálogo, anclados, búsqueda, menú y geometría verificados.");
                    report.WriteLine("L2, catálogo de prueba: {0} duplicados y {1} entradas no ejecutables ocultas.", duplicates, hidden);
                    var opening = new List<double>();
                    bool glass = Environment.GetEnvironmentVariable("MACDOCK_TEST_GLASS") == "1";
                    report.WriteLine("Modo de fondo: " + (glass ? "cristal" : "simple"));
                    var searches = new List<double>();
                    double firstQuery = 0;
                    var types = new Dictionary<int, string>();
                    int packed = 0;
                    double cold = 0, coldFull = 0;
                    const string calculator = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";
                    Check(LauncherPackaged.ValidPath(calculator) && !LauncherPackaged.ValidPath(calculator + " /extra") &&
                        !LauncherPackaged.ValidPath(calculator + "\n"), "Validación estricta de AUMID");
                    ProcessStartInfo start = null;
                    Check(LauncherActions.Web("a&b", 0).Path == "https://www.bing.com/search?q=a%26b" &&
                        LauncherActions.Web("a&b", 3) == null, "URL fija, codificación y Ninguno");
                    Check(LauncherActions.Open(calculator, false, info => start = info) && start.Arguments == calculator &&
                        Path.GetFileName(start.FileName).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) &&
                        !LauncherActions.Open(calculator, true, info => { throw new InvalidOperationException(); }), "Despacho empaquetado en seco");
                    for (int cycle = 1; cycle <= 65; cycle++)
                    {
                        var watch = Stopwatch.StartNew();
                        using (var form = new Launcher(false, 1, new[] { root }, recentFolder, true,
                            glassIntensity: glass ? 65 : -1, showSystemTools: true))
                        {
                            form.Show();
                            var surface = Surface(form);
                            Check(!glass || surface.HasGlass, "La captura real no produjo un fondo");
                            var query = (TextBox)typeof(Launcher).GetField("search", Hidden).GetValue(form);
                            var ready = typeof(Launcher).GetField("loaded", Hidden);
                            Check(WaitFor(() => (bool)ready.GetValue(form)), "Catálogo no cargado en ciclo " + cycle);
                             if (cycle == 1)
                             {
                                 cold = watch.Elapsed.TotalMilliseconds;
                                 Check(WaitFor(() => Entries(surface).Any(row => row.Packaged)), "Actualización fría de AppsFolder");
                                 coldFull = watch.Elapsed.TotalMilliseconds;
                                 packed = Entries(surface).Count(entry => entry.Packaged);
                                 Check(Entries(surface).Any(entry => entry.Path.Equals(calculator, StringComparison.OrdinalIgnoreCase)),
                                     "No aparece Calculadora en AppsFolder");
                             }
                             Check(Entries(surface).Length > 7, "Catálogo incompleto");
                             if (cycle > 5 && cycle <= 15) opening.Add(watch.Elapsed.TotalMilliseconds);
                             if (cycle == 1)
                             {
                                 double tailFull, tailDirty;
                                 var box = surface.Cells.First(cell => cell.Style == LauncherSurface.Style.Tile).Box;
                                 var center = Center(surface, surface.Cells.First(cell => cell.Style == LauncherSurface.Style.Tile));
                                 box.Location = new System.Drawing.Point(center.X - box.Width / 2, center.Y - box.Height / 2);
                                 process.Refresh();
                                 report.WriteLine("Private abierto: {0:F2} MiB", process.PrivateMemorySize64 / 1048576.0);
                                 double full = ProbePaint(surface, surface.ClientRectangle, true, out tailFull);
                                 double dirty = ProbePaint(surface, box, false, out tailDirty);
                                 report.WriteLine("Panel y ficha (media/p95): {0:F3}/{1:F3} ms | {2:F3}/{3:F3} ms.",
                                     full, tailFull, dirty, tailDirty);
                             }
                             watch.Restart();
                             query.Text = cycle == 1 ? "2+2" : cycle == 2 ? "suspender" : "beta";
                             Check(WaitFor(() => {
                                 var hits = Entries(surface);
                                 return hits.Length > 1 && hits[hits.Length - 1].Path.StartsWith("https://", StringComparison.Ordinal) &&
                                     (cycle == 1 ? hits[0].Calculation && hits[0].Path == "4" :
                                      cycle == 2 ? hits.Any(entry => entry.Power == LauncherPower.Suspend) :
                                      hits.Any(entry => entry.Name == "Beta"));
                             }), "Búsqueda durante ciclo y fila web sin ejecutar");
                             if (cycle == 1) firstQuery = watch.Elapsed.TotalMilliseconds;
                             else if (cycle > 5 && cycle <= 15) searches.Add(watch.Elapsed.TotalMilliseconds);
                             form.Close();
                             Check(WaitFor(() => form.IsDisposed), "El cierre dejó el lanzador vivo");
                             Check(!surface.TimerRunning, "Quedó un timer de desplazamiento");
                             Check(!surface.HasGlass, "Quedó un bitmap de cristal");
                             Check(typeof(Launcher).GetField("fadeTimer", Hidden).GetValue(form) == null,
                                 "Quedó un timer de fundido");
                        }
                        Application.DoEvents();
                        if ((cycle - 5) % 10 != 0 || cycle < 5) continue;
                        process.Refresh();
                         report.WriteLine("{0}: Private={1:F2} H={2} GDI/USER={3}/{4} hilos={5}", cycle - 5,
                            process.PrivateMemorySize64 / 1048576.0, process.HandleCount, GetGuiResources(process.Handle, 0),
                             GetGuiResources(process.Handle, 1), process.Threads.Count);
                         report.WriteLine("Tipos: " + HandleTypes(process.Handle, types));
                    }
                     opening.Sort();
                     searches.Sort();
                     report.WriteLine("Primera búsqueda: {0:F2} ms; siguientes, mediana de 10: {1:F2} ms.", firstQuery, (searches[4] + searches[5]) / 2);
                     report.WriteLine("Apertura caliente del catálogo, mediana de 10: {0:F2} ms", (opening[4] + opening[5]) / 2);
                     report.WriteLine("Apertura fría: primera vista {0:F2} ms; completa {1:F2} ms; {2} empaquetadas con corpus de prueba.",
                         cold, coldFull, packed);
                    var installed = LauncherCatalog.Read(LauncherCatalog.StartFolders(), () => false, out duplicates, out hidden);
                    report.WriteLine("Catálogo del equipo: {0} aplicaciones, {1} duplicados y {2} entradas ocultas.",
                        installed.Count, duplicates, hidden);
                }
                return 0;
            }
            catch (Exception ex) { File.WriteAllText(output, ex.ToString()); return 1; }
        }
    }
}

namespace MacDock
{
    using System;
    using System.Drawing;

    static class ScreenLayoutDryRun
    {
        static void Check(bool pass, string scenario)
        {
            if (!pass) throw new InvalidOperationException("Pantallas simuladas: " + scenario);
        }

        static MonitorGeometry Screen(int x, int y, int width, int height, float scale, bool primary)
        {
            return new MonitorGeometry(new Rectangle(x, y, width, height), new Rectangle(x, y, width, height - 40), scale, primary);
        }

        internal static void Run()
        {
            var size = new Size(760, 560);
            var main = Screen(0, 0, 1920, 1080, 1, true);
            Check(DisplayGeometry.AtCursor(new[] { main }, new Point(1, 1), size) == new Rectangle(580, 240, 760, 560), "un monitor");
            var sides = new[] {
                Screen(-1280, -200, 1280, 1080, 1.5f, false),
                Screen(1920, 0, 2560, 1440, 1.5f, false),
                Screen(0, -900, 1600, 900, 1.5f, false),
                Screen(0, 1080, 1200, 1050, 1.5f, false)
            };
            foreach (var side in sides)
            {
                var pair = new[] { main, side };
                var cursor = new Point(side.Bounds.Left + 16, side.Bounds.Top + 16);
                var placed = DisplayGeometry.AtCursor(pair, cursor, size);
                Check(side.Work.Contains(placed) && placed.Width == 1140 && placed.Height == 840, "lados, coordenadas y DPI 150%");
                var recovered = DisplayGeometry.Recover(new[] { main }, placed);
                Check(main.Work.Contains(recovered) && recovered.Size == placed.Size, "desconexión y conservar tamaño");
                Check(DisplayGeometry.Recover(pair, placed) == placed, "ventana visible no se recoloca");
            }
            var left = sides[0];
            var partly = new Rectangle(-1400, 120, 400, 280);
            var repaired = DisplayGeometry.Recover(new[] { left, main }, partly);
            Check(left.Work.Contains(repaired) && repaired.Size == partly.Size, "ventana parcial");
            var lost = new Rectangle(5000, -2000, 400, 280);
            Check(main.Work.Contains(DisplayGeometry.Recover(new[] { main }, lost)), "ventana totalmente fuera");
            var duplicate = new MonitorGeometry(main.Bounds, main.Work, 1.5f, true);
            var notPrimary = new MonitorGeometry(main.Bounds, main.Work, 1, false);
            Check(DisplayGeometry.MonitorFor(new[] { notPrimary, duplicate }, new Rectangle(1, 1, 5, 5)) == 1 &&
                DisplayGeometry.MonitorFor(new[] { main, notPrimary }, new Rectangle(1, 1, 5, 5)) == 0, "cambio de primario en empate");
            var dpi125 = Screen(-1920, -200, 1920, 1080, 1.25f, false);
            var scaled = DisplayGeometry.AtCursor(new[] { main, dpi125 }, new Point(-1000, 0), size);
            Check(dpi125.Work.Contains(scaled) && scaled.Width == 950 && scaled.Height == 700, "DPI 125%");
            foreach (float dpi in new[] { 1f, 1.25f, 1.5f })
            {
                var work = Screen(-800, 0, 800, 640, dpi, true);
                float selected;
                var panel = Launcher.LayoutBounds(new[] { work }, new Point(-400, 200), 1, out selected);
                Check(selected == dpi && panel.Size == new Size(720, 540) &&
                    panel.Left == -760 && panel.Top == 30, "Límite L2 del 90% a cada DPI");
            }
        }
    }
}
