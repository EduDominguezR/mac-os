using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    sealed class WindowsTuning
    {
        internal const int Cpu = 0, Lid = 1, Saver = 2, Dim = 3, Display = 4, Sleep = 5, Extensions = 6;
        internal const string BackupName = "windows-settings-backup.tsv";
        const string Header = "MacDock.WindowsTuning/1";

        internal sealed class Option
        {
            internal readonly string Id, Title, Note;
            internal readonly Guid Group, Setting;
            internal Option(string id, string title, string note = null, string group = null, string setting = null)
            {
                Id = id; Title = title; Note = note;
                if (group != null) { Group = new Guid(group); Setting = new Guid(setting); }
            }
        }

        const string Video = "7516b95f-f776-4464-8c53-06167f40cc99";
        internal static readonly Option[] Options = {
            new Option("processor", "Procesador máximo", "Limita el rendimiento máximo. El 99 % puede reducir el rendimiento y no garantiza desactivar Turbo Boost.",
                "54533251-82be-4824-96c1-47b60b740d00", "bc5038f7-23e0-4960-96da-33abaf5935ec"),
            new Option("lid", "Al cerrar la tapa", "Solo se ofrecen acciones admitidas. Si eliges no hacer nada, el equipo puede seguir activo con la tapa cerrada.",
                "4f971e89-eebd-4455-a8de-9e59040e7347", "5ca83367-6e45-459f-a27b-476b1d01c936"),
            new Option("saver", "Umbral de ahorro de energía", "Porcentaje de batería que activa automáticamente el ahorro.",
                "de830923-a562-41af-a086-e3a2c6bad2da", "e69653ca-cf7f-4f05-aa73-cb833fa90ad4"),
            new Option("dim", "Atenuar pantalla", "Segundos de inactividad antes de bajar el brillo. 0 desactiva el plazo.",
                Video, "17aaa29b-8b43-4b94-aafe-35f64daaf1ee"),
            new Option("display", "Apagar pantalla", "Segundos de inactividad antes de apagar la pantalla. 0 desactiva el plazo.",
                Video, "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"),
            new Option("sleep", "Suspender", "Segundos de inactividad antes de suspender. 0 desactiva el plazo.",
                "238c9fa8-0aad-41ed-83f4-97be242c8f20", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da"),
            new Option("extensions", "Mostrar extensiones de archivos", "Afecta a cómo el Explorador presenta los nombres, no cambia los archivos.")
        };

        internal interface IBackend
        {
            Guid ActivePlan();
            string Unavailable(int id, bool battery);
            int LidActions(Guid plan);
            uint? Read(Guid plan, int id, bool battery);
            void Write(Guid plan, int id, bool battery, uint? value);
            void Activate(Guid plan);
        }

        internal sealed class State
        {
            internal Guid Plan;
            internal int Id, LidActions;
            internal bool Battery, CanRestore;
            internal uint? Value;
            internal string Unavailable;
        }

        readonly IBackend backend;
        readonly string backupPath;
        internal WindowsTuning(string directory, IBackend backend)
        {
            this.backend = backend;
            backupPath = Path.Combine(directory, BackupName);
        }

        internal State[] Read(bool battery)
        {
            var originals = Load();
            Guid plan = backend.ActivePlan();
            var states = new State[Options.Length];
            for (int id = 0; id < states.Length; id++)
            {
                var state = states[id] = new State { Plan = id == Extensions ? Guid.Empty : plan, Id = id,
                    Battery = id != Extensions && battery };
                state.Unavailable = id != Extensions && plan == Guid.Empty ? "Windows no informó de un plan activo." :
                    backend.Unavailable(id, state.Battery);
                if (state.Unavailable != null) continue;
                state.Value = backend.Read(state.Plan, id, state.Battery);
                if ((id != Extensions && !state.Value.HasValue) || !Valid(id, state.Value))
                {
                    state.Unavailable = "Windows no ofrece este valor en el plan o equipo actual.";
                    continue;
                }
                if (id == Lid)
                {
                    state.LidActions = backend.LidActions(plan);
                    if ((state.LidActions & 7) == 0) state.Unavailable = "Windows no informó de acciones de tapa disponibles.";
                }
                uint? original;
                state.CanRestore = originals.TryGetValue(Key(state.Plan, id, state.Battery), out original) &&
                    original != state.Value && (id != Lid || (state.LidActions & (1 << (int)original.Value)) != 0);
            }
            return states;
        }

        internal void Change(State state, uint? value, bool restore)
        {
            int id = state.Id;
            bool power = id != Extensions;
            EnsurePlan(state);
            if (state.Unavailable != null || backend.Unavailable(id, state.Battery) != null)
                throw new InvalidOperationException("El ajuste ya no está disponible. Vuelve a abrir la sección.");
            var current = backend.Read(state.Plan, id, state.Battery);
            if (current != state.Value || !Valid(id, current))
                throw new InvalidOperationException("El valor cambió en Windows. Vuelve a abrir la sección.");
            var originals = Load();
            string key = Key(state.Plan, id, state.Battery);
            if (restore && !originals.TryGetValue(key, out value)) throw new InvalidOperationException("No hay un original para restaurar.");
            if (!Valid(id, value) || (!restore && (!value.HasValue || id == Lid && value.Value > 2)) ||
                (id == Lid && (backend.LidActions(state.Plan) & (1 << (int)value.Value)) == 0))
                throw new ArgumentException("Windows no admite el valor seleccionado.");
            if (current == value) return;
            if (!originals.ContainsKey(key))
            {
                originals.Add(key, current);
                Save(originals);
            }
            EnsurePlan(state);
            backend.Write(state.Plan, id, state.Battery, value);
            try
            {
                EnsurePlan(state);
                if (power) backend.Activate(state.Plan);
                if (backend.Read(state.Plan, id, state.Battery) != value)
                    throw new InvalidOperationException("Windows no confirmó el valor.");
            }
            catch (Exception applyError)
            {
                try
                {
                    if (backend.Read(state.Plan, id, state.Battery) == value)
                    {
                        backend.Write(state.Plan, id, state.Battery, current);
                        if (power && backend.ActivePlan() == state.Plan) backend.Activate(state.Plan);
                    }
                }
                catch (Exception rollbackError)
                {
                    throw new InvalidOperationException("No se confirmó la reversión del cambio. El respaldo se conserva.",
                        new AggregateException(applyError, rollbackError));
                }
                throw;
            }
        }

        void EnsurePlan(State state)
        {
            if (state.Id != Extensions && (state.Plan == Guid.Empty || backend.ActivePlan() != state.Plan))
                throw new InvalidOperationException("El plan activo cambió. Vuelve a abrir la sección.");
        }

        static bool Valid(int id, uint? value)
        {
            if (!value.HasValue) return id == Extensions;
            return id == Extensions ? value.Value <= 1 : id == Lid ? value.Value <= 3 :
                (id != Cpu && id != Saver) || value.Value <= 100;
        }

        static string Key(Guid plan, int id, bool battery)
        {
            return plan.ToString("D") + "\t" + Options[id].Id + "\t" + (id == Extensions ? "user" : battery ? "dc" : "ac");
        }

        internal Action<IList<string>> PrepareRestore()
        {
            var originals = Load();
            return errors =>
            {
                foreach (var item in originals)
                {
                    var parts = item.Key.Split('\t');
                    int id = Array.FindIndex(Options, o => o.Id == parts[1]);
                    Guid plan = new Guid(parts[0]);
                    bool battery = parts[2] == "dc";
                    try
                    {
                        uint? current = backend.Read(plan, id, battery);
                        if (id != Extensions && !current.HasValue) throw new IOException("El plan o el valor original ya no está disponible.");
                        if (current != item.Value) backend.Write(plan, id, battery, item.Value);
                        if (id != Extensions && backend.ActivePlan() == plan) backend.Activate(plan);
                        if (backend.Read(plan, id, battery) != item.Value) throw new IOException("Windows no confirmó la restauración.");
                    }
                    catch (Exception ex) { errors.Add(Options[id].Title + " (" + parts[2] + "): " + ex.Message); }
                }
            };
        }

        Dictionary<string, uint?> Load()
        {
            var result = new Dictionary<string, uint?>(StringComparer.Ordinal);
            FileStream file;
            try { file = File.Open(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (FileNotFoundException) { return result; }
            catch (DirectoryNotFoundException) { return result; }
            using (file)
            using (var reader = new StreamReader(file, new UTF8Encoding(false, true), false))
            {
                if (file.Length > 65536 || reader.ReadLine() != Header) throw InvalidBackup();
                for (string line; (line = reader.ReadLine()) != null;)
                {
                    var parts = line.Split('\t');
                    Guid plan;
                    if (parts.Length != 4 || !Guid.TryParseExact(parts[0], "D", out plan)) throw InvalidBackup();
                    int id = Array.FindIndex(Options, o => o.Id == parts[1]);
                    bool battery = parts[2] == "dc";
                    if (id < 0 || (id == Extensions ? plan != Guid.Empty || parts[2] != "user" :
                        plan == Guid.Empty || !battery && (parts[2] != "ac" || id == Saver))) throw InvalidBackup();
                    uint number;
                    uint? value = null;
                    if (parts[3] != "-")
                    {
                        if (!uint.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out number)) throw InvalidBackup();
                        value = number;
                    }
                    string key = Key(plan, id, battery);
                    if (!Valid(id, value) || result.ContainsKey(key)) throw InvalidBackup();
                    result.Add(key, value);
                }
            }
            return result;
        }

        static InvalidDataException InvalidBackup()
        {
            return new InvalidDataException("El respaldo de Windows no es válido. No se modificó ningún ajuste.");
        }

        void Save(Dictionary<string, uint?> originals)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath));
            string temp = backupPath + "." + Guid.NewGuid().ToString("N") + ".nuevo";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                {
                    writer.WriteLine(Header);
                    foreach (var item in originals)
                        writer.WriteLine(item.Key + "\t" + (item.Value.HasValue ? item.Value.Value.ToString(CultureInfo.InvariantCulture) : "-"));
                    writer.Flush();
                    if (file.Length > 65536) throw new IOException("El respaldo de Windows superaría su tamaño permitido.");
                    file.Flush(true);
                }
                if (File.Exists(backupPath)) File.Replace(temp, backupPath, null);
                else File.Move(temp, backupPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal sealed class NativeBackend : IBackend
        {
            const string ExplorerAdvanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
            const string HideFileExt = "HideFileExt";
            [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr plan);
            [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid plan);
            [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
            [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
            [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);
            [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);
            [DllImport("powrprof.dll")] static extern uint PowerReadPossibleValue(IntPtr root, ref Guid group, ref Guid setting,
                out uint type, uint index, out uint value, ref uint size);
            [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
            [DllImport("shell32.dll")] static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
            [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool GetPwrCapabilities(out PowerCapabilities caps);
            [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool IsPwrSuspendAllowed();
            [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool IsPwrHibernateAllowed();

            // SYSTEM_POWER_CAPABILITIES, including the fields after the three BATTERY_REPORTING_SCALE entries.
            [StructLayout(LayoutKind.Explicit, Size = 76)]
            struct PowerCapabilities
            {
                [FieldOffset(2)] public byte LidPresent;
                [FieldOffset(10)] public byte VideoDimPresent;
                [FieldOffset(20)] public byte AoAc;
                [FieldOffset(30)] public byte SystemBatteriesPresent;
            }

            public Guid ActivePlan()
            {
                IntPtr ptr;
                uint error = PowerGetActiveScheme(IntPtr.Zero, out ptr);
                try { return error == 0 && ptr != IntPtr.Zero ? (Guid)Marshal.PtrToStructure(ptr, typeof(Guid)) : Guid.Empty; }
                finally { if (ptr != IntPtr.Zero) LocalFree(ptr); }
            }

            public string Unavailable(int id, bool battery)
            {
                if (id == Extensions) return null;
                if (id == Saver && !battery) return "El umbral automático solo se aplica con batería.";
                PowerCapabilities caps;
                if (!GetPwrCapabilities(out caps)) return "Windows no informó de las capacidades de energía.";
                if (battery && caps.SystemBatteriesPresent == 0) return "No se detecta una batería del sistema.";
                if (id == Lid && caps.LidPresent == 0) return "No se detecta una tapa.";
                if (id == Dim && caps.VideoDimPresent == 0) return "Windows no admite la atenuación en este equipo.";
                if (id == Sleep && caps.AoAc == 0 && !IsPwrSuspendAllowed()) return "La suspensión no está disponible.";
                return null;
            }

            public int LidActions(Guid plan)
            {
                int mask = 0;
                var option = Options[Lid];
                Guid group = option.Group, setting = option.Setting;
                for (uint index = 0; index < 16; index++)
                {
                    uint type, value, size = 4;
                    if (PowerReadPossibleValue(IntPtr.Zero, ref group, ref setting, out type, index, out value, ref size) != 0) break;
                    if (type == 4 && size == 4 && value <= 3) mask |= 1 << (int)value;
                }
                PowerCapabilities caps;
                if (!IsPwrSuspendAllowed() && (!GetPwrCapabilities(out caps) || caps.AoAc == 0)) mask &= ~2;
                if (!IsPwrHibernateAllowed()) mask &= ~4;
                return mask;
            }

            public uint? Read(Guid plan, int id, bool battery)
            {
                if (id == Extensions)
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(ExplorerAdvanced))
                    {
                        object existing = key == null ? null : key.GetValue(HideFileExt);
                        if (existing == null) return null;
                        if (!(existing is int) || key.GetValueKind(HideFileExt) != RegistryValueKind.DWord)
                            throw new InvalidDataException("El valor de extensiones no es un DWORD de Windows.");
                        return unchecked((uint)(int)existing);
                    }
                }
                var option = Options[id];
                return ReadPowerIndex(plan, option.Group, option.Setting, battery);
            }

            internal static uint? ReadPowerIndex(Guid plan, Guid group, Guid setting, bool battery)
            {
                uint value;
                uint error = battery ? PowerReadDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out value) :
                    PowerReadACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out value);
                return error == 0 ? (uint?)value : null;
            }

            public void Write(Guid plan, int id, bool battery, uint? value)
            {
                if (id == Extensions)
                {
                    if (value.HasValue)
                        using (var key = Registry.CurrentUser.CreateSubKey(ExplorerAdvanced)) key.SetValue(HideFileExt, (int)value.Value, RegistryValueKind.DWord);
                    else
                        using (var key = Registry.CurrentUser.OpenSubKey(ExplorerAdvanced, true))
                            if (key != null) key.DeleteValue(HideFileExt, false);
                    SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                var option = Options[id];
                WritePowerIndex(plan, option.Group, option.Setting, battery, value.Value);
            }

            internal static void WritePowerIndex(Guid plan, Guid group, Guid setting, bool battery, uint value)
            {
                RequireSuccess(battery ? PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, value) :
                    PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, value));
            }
            public void Activate(Guid plan) { RequireSuccess(PowerSetActiveScheme(IntPtr.Zero, ref plan)); }
            static void RequireSuccess(uint code) { if (code != 0) throw new Win32Exception((int)code); }
        }
    }

    sealed partial class Ajustes
    {
        const string WindowsSection = "Windows y energía";
        static readonly string[,] PreferenceLinks = {
            { "Aplicaciones de inicio", "ms-settings:startupapps" }, { "Preferencias gráficas", "ms-settings:display-advancedgraphics" },
            { "Sonido", "ms-settings:sound" }, { "Privacidad", "ms-settings:privacy" }, { "Notificaciones", "ms-settings:notifications" },
            { "Personalización", "ms-settings:personalization" }, { "Colores", "ms-settings:colors" },
            { "Portapapeles", "ms-settings:clipboard" }, { "Xbox Game Bar", "ms-settings:gaming-gamebar" },
            { "Pantalla de bloqueo", "ms-settings:lockscreen" }, { "Puntero del ratón", "ms-settings:easeofaccess-mousepointer" },
            { "Personalización de Inicio", "ms-settings:personalization-start" }
        };
        internal WindowsTuning WindowsTuningOverride { get; set; }
        bool windowsBattery = true;

        [DllImport("powrprof.dll")]
        static extern uint PowerReadFriendlyName(IntPtr root, ref Guid plan, IntPtr subgroup, IntPtr setting, byte[] buffer, ref uint size);

        string ActivePlanLabel(Guid plan)
        {
            if (plan == Guid.Empty) return "Windows no informó de un plan activo.";
            uint size = 0;
            if (WindowsTuningOverride == null)
            {
                uint result = PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if ((result == 0 || result == 234) && size >= 2 && size <= 4096)
                {
                    var bytes = new byte[size];
                    if (PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, bytes, ref size) == 0 && size <= bytes.Length)
                    {
                        string name = Encoding.Unicode.GetString(bytes, 0, (int)size).TrimEnd('\0');
                        if (name.Length > 0) return "Plan activo: " + name;
                    }
                }
            }
            return "Plan activo: " + plan.ToString("D");
        }

        void ShowWindowsTuning()
        {
            var tuning = WindowsTuningOverride ?? new WindowsTuning(Path.GetDirectoryName(configPath), new WindowsTuning.NativeBackend());
            var page = StorageCard();
            Action refresh = null;
            var source = new SettingsRadios(this, "Alimentación", new[] { "Batería", "Corriente" }, windowsBattery ? 0 : 1,
                v => { windowsBattery = v == 0; refresh(); }, RadioStyle.Segmented) { Height = ScalePx(32), Dock = DockStyle.Fill };
            var status = StorageLabel("Sin cambios de esta página en esta sesión.", true);
            var plan = StorageLabel("Leyendo el plan activo…", true);
            StorageRow(page, StorageLabel("Energía y batería", false), source);
            StorageRow(page, plan);
            StorageRow(page, status);
            var controls = StorageCard();
            controls.ColumnStyles[0].Width = 59;
            controls.ColumnStyles[1].Width = 41;
            refresh = () =>
            {
                controls.SuspendLayout();
                try
                {
                    while (controls.Controls.Count > 0) controls.Controls[0].Dispose();
                    controls.RowStyles.Clear(); controls.RowCount = 0;
                    var states = tuning.Read(windowsBattery);
                    plan.Text = ActivePlanLabel(states[0].Plan);
                    foreach (var state in states)
                        AddWindowsValue(controls, tuning, state, status, refresh);
                }
                catch (Exception ex)
                {
                    plan.Text = "No se pudo completar la lectura del plan.";
                    StorageRow(controls, StorageLabel("No se pudieron leer estos ajustes. " + ex.Message, true));
                }
                finally { controls.ResumeLayout(); }
            };
            refresh();
            var linkStatus = StorageLabel("Abre Configuración. MacDock no cambia estos ajustes por su cuenta.", true);
            int[][] groups = { new[] { 0, 1, 2, 4, 7, 8 }, new[] { 5, 6, 9, 10, 11 }, new[] { 3 } };
            string[] headings = { "Sistema y aplicaciones", "Personalización y accesibilidad", "Privacidad" };
            for (int group = 0; group < groups.Length; group++)
            {
                var links = StorageCard();
                if (group == 0)
                {
                    StorageRow(links, StorageLabel("Preferencias de Windows", false));
                    StorageRow(links, linkStatus);
                }
                StorageRow(links, StorageLabel(headings[group], true));
                foreach (int i in groups[group])
                {
                    string label = PreferenceLinks[i, 0], uri = PreferenceLinks[i, 1];
                    var button = StorageButton("Abrir");
                    button.AccessibleName = "Abrir " + label;
                    button.Click += (o, e) =>
                    {
                        try
                        {
                            if (!OpenWindowsPreference(uri, u => { using (Process.Start(new ProcessStartInfo(u) { UseShellExecute = true })) { } }))
                                linkStatus.Text = "Se abrió la página general de Configuración.";
                        }
                        catch (Exception) { linkStatus.Text = "No se pudo abrir Configuración de Windows."; }
                    };
                    StorageRow(links, StorageLabel(label, false), button);
                }
            }
        }

        internal static bool OpenWindowsPreference(string uri, Action<string> launch)
        {
            for (int i = 0; i < PreferenceLinks.GetLength(0); i++)
                if (string.Equals(uri, PreferenceLinks[i, 1], StringComparison.Ordinal))
                {
                    try { launch(uri); return true; }
                    catch (Win32Exception) { break; }
                    catch (InvalidOperationException) { break; }
                }
            launch("ms-settings:");
            return false;
        }

        ChoiceButton WindowsChoices(string name, string[] choices, Func<int> read, Action<int> change)
        {
            var option = new DockSetting { Title = name, Choices = choices, Read = read };
            var select = Popup(option);
            option.Apply = value => { change(value); select.Text = ChoiceText(option); };
            select.Dock = DockStyle.Fill;
            select.Height = ScalePx(32);
            select.Enabled = choices.Length != 0;
            return select;
        }

        void AddWindowsValue(TableLayoutPanel group, WindowsTuning tuning, WindowsTuning.State state, Label status, Action refresh)
        {
            var option = WindowsTuning.Options[state.Id];
            string titleText = option.Title;
            if (state.Id == WindowsTuning.Cpu || state.Id == WindowsTuning.Saver) titleText += " (%)";
            if (state.Unavailable != null)
            {
                StorageRow(group, StorageLabel(titleText, false), new Label { Text = "No disponible", ForeColor = secondary, AutoSize = true });
                StorageRow(group, StorageLabel(state.Unavailable, true));
                return;
            }
            Control editor;
            Func<uint?> read;
            if (state.Id == WindowsTuning.Lid || state.Id == WindowsTuning.Extensions)
            {
                var choices = state.Id == WindowsTuning.Lid ?
                    Enumerable.Range(0, 3).Where(i => (state.LidActions & (1 << i)) != 0).ToArray() : new[] { 0, 1 };
                string[] texts = state.Id == WindowsTuning.Lid ? new[] { "No hacer nada", "Suspender", "Hibernar" } : new[] { "Mostrar", "Ocultar" };
                int selected = state.Value.HasValue ? Array.IndexOf(choices, (int)state.Value.Value) : -1;
                var select = WindowsChoices(titleText, choices.Select(i => texts[i]).ToArray(), () => selected, v => selected = v);
                editor = select;
                read = () => selected < 0 ? (uint?)null : (uint)choices[selected];
            }
            else
            {
                var edit = new SettingsNumber(this, titleText, state.Id == WindowsTuning.Cpu || state.Id == WindowsTuning.Saver ? 100u : uint.MaxValue,
                    state.Value.Value) { Dock = DockStyle.Fill };
                editor = edit;
                read = () => edit.Value;
            }
            string note = option.Note;
            if (state.Id == WindowsTuning.Lid && read() == null) note += " Acción actual de Windows: " + state.Value + ".";
            if (state.Id == WindowsTuning.Extensions && !state.Value.HasValue) note += " No hay un valor explícito en Windows.";
            var description = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top, Margin = new Padding(0, ScalePx(5), ScalePx(8), ScalePx(5)) };
            var detail = StorageLabel(note, true);
            detail.MaximumSize = new Size(Math.Max(1, (int)((rows.Width - group.Padding.Horizontal) * .59) - ScalePx(16)), 0);
            description.Controls.Add(StorageLabel(titleText, false));
            description.Controls.Add(detail);
            var editors = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top, BackColor = card, Margin = new Padding(0, ScalePx(5), 0, ScalePx(5)) };
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var apply = StorageButton("Aplicar");
            apply.Primary = true;
            apply.AccessibleName = "Aplicar " + option.Title;
            Action<bool> change = restoring =>
            {
                if (restoring && MessageBox.Show(this, "¿Restaurar el valor original de «" + option.Title + "»?",
                    "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                try { tuning.Change(state, read(), restoring); status.Text = restoring ? "Valor original restaurado." : "Valor confirmado por Windows."; }
                catch (Exception ex) { status.Text = ex.Message; }
                refresh();
            };
            apply.Click += (o, e) => change(false);
            editors.Controls.Add(editor, 0, 0);
            editors.SetColumnSpan(editor, 2);
            editors.Controls.Add(apply, 0, 1);
            if (state.CanRestore)
            {
                var restore = StorageButton("Restaurar");
                restore.Discreet = true;
                restore.AccessibleName = "Restaurar " + option.Title;
                restore.Click += (o, e) => change(true);
                editors.Controls.Add(restore, 1, 1);
            }
            StorageRow(group, description, editors);
        }
    }
}
