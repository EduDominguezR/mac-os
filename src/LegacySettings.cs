using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MacDock
{
    static partial class LegacySettings
    {
        const string Cv = @"Software\Microsoft\Windows\CurrentVersion\";
        const string Context = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
        const string Gpu = @"Software\Microsoft\DirectX\UserGpuPreferences";
        const string Startup = Cv + @"Explorer\StartupApproved\";
        const string Sounds = @"AppEvents\Schemes\Apps\";
        const int MaxBackup = 1024 * 1024;
        internal const string LegacyBackup = "ajustes-respaldo.json";
        internal const string InstallerBackup = "setup-settings-backup.json";

        internal sealed class Original
        {
            internal readonly RegistryValueKind Kind;
            internal readonly object Value;
            internal Original(RegistryValueKind kind, object value) { Kind = kind; Value = value; }
        }

        internal interface IRestore
        {
            void RegistryValue(string path, string name, Original value);
            void RemoveClassicContextMenu();
            void Power(Guid plan, Guid group, Guid setting, bool battery, uint value);
            void Dock(string key, string value);
            void Animations(int client, int minmax);
            void LockScreen(string original);
        }

        internal sealed class Plan
        {
            readonly List<Tuple<string, Action<IRestore>>> items = new List<Tuple<string, Action<IRestore>>>();
            internal bool NeedsActivePowerPlan, HasBlueMarker;
            internal Guid PowerPlan;

            internal void Add(string label, Action<IRestore> action) { items.Add(Tuple.Create(label, action)); }

            internal void Execute(IRestore backend, IList<string> errors)
            {
                foreach (var item in items)
                    try { item.Item2(backend); }
                    catch (Exception ex) { errors.Add(item.Item1 + ": " + ex.Message); }
            }
        }

        static readonly Dictionary<string, Dictionary<string, RegistryValueKind>> Rules = MakeRules();
        static readonly string[] DockKeys = { "AutoRefresh", "AppNap", "HotCorners", "MenuBar", "AutoTheme", "DynWall" };
        static readonly Guid AdaptiveBrightness = new Guid("fbd9aa66-9553-4097-ba44-ed6e9d65eab8");

        static Dictionary<string, Dictionary<string, RegistryValueKind>> MakeRules()
        {
            var rules = new Dictionary<string, Dictionary<string, RegistryValueKind>>(StringComparer.OrdinalIgnoreCase);
            Action<string, RegistryValueKind, string> allow = (path, kind, names) =>
            {
                Dictionary<string, RegistryValueKind> values;
                if (!rules.TryGetValue(path, out values)) rules.Add(path, values = new Dictionary<string, RegistryValueKind>(StringComparer.OrdinalIgnoreCase));
                foreach (string name in names.Split('|')) values.Add(name, kind);
            };
            var d = RegistryValueKind.DWord;
            var s = RegistryValueKind.String;
            allow(Cv + @"Explorer\Advanced", d, "HideFileExt|Start_Layout|Start_TrackDocs|Start_TrackProgs|Start_IrisRecommendations|Start_AccountNotifications|LaunchTo|UseCompactMode");
            allow(Cv + @"Explorer\Serialize", d, "StartupDelayInMSec|WaitForIdleState");
            allow(Cv + @"Themes\Personalize", d, "AppsUseLightTheme|SystemUsesLightTheme");
            allow(Cv + "ContentDeliveryManager", d, "SilentInstalledAppsEnabled|SoftLandingEnabled|SubscribedContent-310093Enabled|SubscribedContent-338393Enabled|" +
                "SubscribedContent-353694Enabled|SubscribedContent-353696Enabled|RotatingLockScreenEnabled|RotatingLockScreenOverlayEnabled");
            allow(Cv + "BackgroundAccessApplications", d, "GlobalUserDisabled");
            allow(Cv + "Search", d, "BackgroundAppGlobalToggle");
            allow(Cv + "GameDVR", d, "AppCaptureEnabled");
            allow(@"System\GameConfigStore", d, "GameDVR_Enabled");
            allow(Cv + "AdvertisingInfo", d, "Enabled");
            allow(Cv + "Privacy", d, "TailoredExperiencesWithDiagnosticDataEnabled");
            allow(Cv + "UserProfileEngagement", d, "ScoobeSystemSettingEnabled");
            string notifications = Cv + @"Notifications\Settings";
            allow(notifications, d, "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND|NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK");
            allow(notifications + @"\Windows.SystemToast.Suggested", d, "Enabled");
            allow(notifications + @"\Windows.SystemToast.HelloFace", d, "Enabled");
            allow(@"Software\Microsoft\Clipboard", d, "EnableClipboardHistory");
            allow(@"Control Panel\Desktop", s, "MenuShowDelay|WallPaper|WallpaperStyle|FontSmoothing");
            allow(@"Control Panel\Desktop", d, "AutoColorization|FontSmoothingType");
            allow(@"Control Panel\Cursors", d, "CursorBaseSize");
            allow(@"Control Panel\Cursors", s, "(default)");
            allow(@"Control Panel\Cursors", RegistryValueKind.ExpandString,
                "Arrow|Help|AppStarting|Wait|Crosshair|IBeam|NWPen|No|SizeNS|SizeWE|SizeNWSE|SizeNESW|SizeAll|UpArrow|Hand|Pin|Person");
            allow(@"Software\Microsoft\Windows\DWM", d, "AccentColor|ColorPrevalence");
            allow(Cv + @"Explorer\Accent", d, "AccentColorMenu|StartColorMenu");
            allow(Cv + @"Explorer\Accent", RegistryValueKind.Binary, "AccentPalette");
            allow(@"Software\Policies\Microsoft\Windows\Explorer", d, "HideRecommendedSection");
            allow(@"Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", d, "System.IsPinnedToNameSpaceTree");
            allow(@"Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", d, "System.IsPinnedToNameSpaceTree");
            allow(@"AppEvents\Schemes", s, "(default)");
            return rules;
        }

        static InvalidDataException Invalid(string what)
        {
            return new InvalidDataException("Respaldo no válido o no admitido: " + what + ".");
        }

        internal static FileStream OpenBackup(string directory, string filename, int maximum)
        {
            string path = Path.Combine(directory, filename);
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                    throw Invalid(filename);
                var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > maximum) { stream.Dispose(); throw Invalid(filename); }
                return stream;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        static Dictionary<string, object>[] ReadJson(string directory, string filename)
        {
            using (var stream = OpenBackup(directory, filename, MaxBackup))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), true))
                {
                    object data = new JavaScriptSerializer { MaxJsonLength = MaxBackup, RecursionLimit = 8 }.DeserializeObject(reader.ReadToEnd());
                    var single = data as Dictionary<string, object>;
                    var array = single != null ? new object[] { single } : data as object[];
                    if (array == null || array.Length > 4096) throw Invalid(filename);
                    var entries = new Dictionary<string, object>[array.Length];
                    for (int i = 0; i < array.Length; i++)
                        if ((entries[i] = array[i] as Dictionary<string, object>) == null) throw Invalid(filename);
                    return entries;
                }
            }
        }

        static void Shape(Dictionary<string, object> entry, params string[] fields)
        {
            if (entry.Count != fields.Length || fields.Any(key => !entry.ContainsKey(key))) throw Invalid("campos JSON");
        }

        static string Text(object value)
        {
            var text = value as string;
            if (text == null || text.Length > 4096 || text.IndexOf('\0') >= 0) throw Invalid("texto");
            return text;
        }

        static long Number(object value, long min, long max)
        {
            long result;
            if (value is int) result = (int)value;
            else if (value is long) result = (long)value;
            else throw Invalid("entero");
            if (result < min || result > max) throw Invalid("rango");
            return result;
        }

        static bool Flag(object value)
        {
            if (!(value is bool)) throw Invalid("booleano");
            return (bool)value;
        }

        static bool Equal(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static bool SafeSegment(string value)
        {
            return value.Length != 0 && value.Length <= 240 && value != "." && value != ".." &&
                value.All(c => !char.IsControl(c) && c != '\\' && c != '/' && c != ':');
        }

        static bool LocalPath(string path)
        {
            return Regex.IsMatch(path, @"^[A-Za-z]:\\[^<>""|?*\x00-\x1F]+$", RegexOptions.CultureInvariant) &&
                path.IndexOf(':', 2) < 0 && Equal(Path.GetFullPath(path), path.TrimEnd('\\'));
        }

        static RegistryValueKind AllowedKind(string path, string name)
        {
            Dictionary<string, RegistryValueKind> values;
            RegistryValueKind kind;
            if (Rules.TryGetValue(path, out values) && values.TryGetValue(name, out kind)) return kind;
            if (Equal(path, Gpu) && LocalPath(name) && Equal(Path.GetExtension(name), ".exe")) return RegistryValueKind.String;
            if ((Equal(path, Startup + "Run") || Equal(path, Startup + "StartupFolder")) && SafeSegment(name)) return RegistryValueKind.Binary;
            if (path.StartsWith(Sounds, StringComparison.OrdinalIgnoreCase) && name == "(default)")
            {
                var parts = path.Substring(Sounds.Length).Split('\\');
                if (parts.Length == 3 && SafeSegment(parts[0]) && SafeSegment(parts[1]) && Equal(parts[2], ".Current"))
                    return RegistryValueKind.String;
            }
            throw Invalid("destino de registro");
        }

        static Original ReadOriginal(Dictionary<string, object> entry, RegistryValueKind allowed, string key, string name)
        {
            object value = entry["value"];
            if (!Flag(entry["existed"]))
            {
                if (value != null || entry["kind"] != null) throw Invalid("valor ausente");
                return null;
            }
            var kind = Text(entry["kind"]);
            if (kind != allowed.ToString() && !(allowed == RegistryValueKind.ExpandString && kind == "String"))
                throw Invalid("tipo de registro");
            if (allowed == RegistryValueKind.DWord)
                return new Original(allowed, unchecked((int)Number(value, int.MinValue, uint.MaxValue)));
            if (allowed == RegistryValueKind.Binary)
            {
                var data = value as object[];
                if (data == null || data.Length > 65536) throw Invalid("valor binario");
                return new Original(allowed, data.Select(b => (byte)Number(b, 0, 255)).ToArray());
            }
            var text = Text(value);
            if ((Equal(key, @"Control Panel\Desktop") && Equal(name, "WallPaper") ||
                 Equal(key, @"Control Panel\Cursors") && name != "(default)" ||
                 key.StartsWith(Sounds, StringComparison.OrdinalIgnoreCase)) && text.Length != 0)
            {
                var expanded = Environment.ExpandEnvironmentVariables(text);
                if (!LocalPath(expanded)) throw Invalid("ruta de imagen, cursor o sonido");
            }
            return new Original(kind == "String" ? RegistryValueKind.String : allowed, text);
        }

        internal static Plan ReadPlan(string directory)
        {
            var plan = new Plan();
            var entries = ReadJson(directory, LegacyBackup);
            if (entries == null) return plan;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                var entry = entries[i];
                object rawId, rawType;
                if (!entry.TryGetValue("id", out rawId) || !entry.TryGetValue("t", out rawType)) throw Invalid("entrada sin tipo");
                string id = Text(rawId), type = Text(rawType);
                if (!seen.Add(id)) throw Invalid("identificador duplicado");
                string expected;
                switch (type)
                {
                    case "reg":
                        Shape(entry, "id", "t", "path", "name", "existed", "value", "kind");
                        string path = Text(entry["path"]), name = Text(entry["name"]);
                        if (!path.StartsWith(@"HKCU:\", StringComparison.OrdinalIgnoreCase)) throw Invalid("colmena de registro");
                        string key = path.Substring(6);
                        var original = ReadOriginal(entry, AllowedKind(key, name), key, name);
                        expected = "reg|" + path + "|" + name;
                        plan.Add("Registro (" + (name == "(default)" ? "predeterminado" : Path.GetFileName(name)) + ")",
                            b => b.RegistryValue(key, name == "(default)" ? "" : name, original));
                        break;
                    case "regkey":
                        Shape(entry, "id", "t", "path", "existed");
                        if (!Equal(Text(entry["path"]), @"HKCU:\" + Context) || Flag(entry["existed"])) throw Invalid("clave de menú contextual");
                        expected = "regkey|" + Text(entry["path"]);
                        plan.Add("Menú contextual", b => b.RemoveClassicContextMenu());
                        break;
                    case "power":
                        Shape(entry, "id", "t", "sub", "set", "dc", "value");
                        string sub = Text(entry["sub"]), set = Text(entry["set"]);
                        Guid group, setting;
                        if (!Guid.TryParseExact(sub, "D", out group) || !Guid.TryParseExact(set, "D", out setting)) throw Invalid("GUID de energía");
                        int option = Array.FindIndex(WindowsTuning.Options, x => x.Group == group && x.Setting == setting && x.Setting != Guid.Empty);
                        bool adaptive = setting == AdaptiveBrightness && group == WindowsTuning.Options[WindowsTuning.Dim].Group;
                        if (option < 0 && !adaptive) throw Invalid("ajuste de energía");
                        bool battery = Flag(entry["dc"]);
                        expected = "power|" + sub + "|" + set + "|" + battery;
                        if (entry["value"] == null)
                        {
                            plan.Add("Energía", b => { throw new IOException("El respaldo antiguo no contiene el índice original."); });
                            break;
                        }
                        var value = (uint)Number(entry["value"], 0, adaptive ? 1 : option == WindowsTuning.Lid ? 3 :
                            option == WindowsTuning.Cpu || option == WindowsTuning.Saver ? 100 : uint.MaxValue);
                        plan.NeedsActivePowerPlan = true;
                        plan.Add(adaptive ? "Brillo adaptativo" : WindowsTuning.Options[option].Title,
                            b => b.Power(plan.PowerPlan, group, setting, battery, value));
                        break;
                    case "dock":
                        Shape(entry, "id", "t", "key", "value");
                        string dockKey = Text(entry["key"]), dockValue = entry["value"] == null ? null : Text(entry["value"]);
                        if (!DockKeys.Contains(dockKey, StringComparer.OrdinalIgnoreCase) ||
                            (dockValue != null && dockValue != "0" && dockValue != "1")) throw Invalid("configuración del Dock");
                        expected = "dock|" + dockKey;
                        plan.Add("Config.ini (" + dockKey + ")", b => b.Dock(dockKey, dockValue));
                        break;
                    case "anim":
                        Shape(entry, "id", "t", "client", "minmax");
                        int client = (int)Number(entry["client"], 0, 1), minmax = (int)Number(entry["minmax"], 0, 1);
                        expected = type;
                        plan.Add("Animaciones de Windows", b => b.Animations(client, minmax));
                        break;
                    case "lock":
                        Shape(entry, "id", "t", "orig");
                        string image = Path.Combine(directory, "bloqueo-original.jpg");
                        if (!Equal(Text(entry["orig"]), image)) throw Invalid("ruta de imagen de bloqueo");
                        expected = type;
                        plan.Add("Pantalla de bloqueo", b => b.LockScreen(image));
                        break;
                    case "pin":
                        Shape(entry, "id", "t", "path");
                        string pin = Text(entry["path"]);
                        if (!LocalPath(pin)) throw Invalid("ruta de un favorito");
                        expected = "pin|" + pin;
                        plan.Add("Favorito de Explorer", b => { throw new IOException("No hay una restauración nativa segura para este favorito; conserva el respaldo."); });
                        break;
                    case "bags":
                        Shape(entry, "id", "t", "file");
                        if (!Equal(Text(entry["file"]), Path.Combine(directory, "vistas-carpetas-respaldo.reg")))
                            throw Invalid("ruta del respaldo de vistas");
                        expected = type;
                        plan.Add("Vistas de Explorer", b => { throw new IOException("El respaldo abarca un árbol completo de Explorer y no se importó."); });
                        break;
                    case "blue":
                        Shape(entry, "id", "t");
                        expected = type;
                        plan.HasBlueMarker = true;
                        break;
                    default: throw Invalid("tipo de entrada");
                }
                if (!Equal(id, expected)) throw Invalid("identificador de entrada");
            }
            return plan;
        }

        internal static bool Same(Original a, Original b)
        {
            if (a == null || b == null) return a == b;
            if (a.Kind != b.Kind) return false;
            var bytes = a.Value as byte[];
            return bytes == null ? object.Equals(a.Value, b.Value) : b.Value is byte[] && bytes.SequenceEqual((byte[])b.Value);
        }

        internal static Original ReadValue(RegistryKey hive, string path, string name)
        {
            using (var key = hive.OpenSubKey(path))
            {
                object value = key == null ? null : key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                return value == null ? null : new Original(key.GetValueKind(name), value);
            }
        }

        internal static void WriteValue(RegistryKey hive, string path, string name, Original value)
        {
            if (Same(ReadValue(hive, path, name), value)) return;
            if (value == null)
                using (var key = hive.OpenSubKey(path, true)) { if (key != null) key.DeleteValue(name, false); }
            else
                using (var key = hive.CreateSubKey(path)) key.SetValue(name, value.Value, value.Kind);
            if (!Same(ReadValue(hive, path, name), value)) throw new IOException("Windows no confirmó el valor de registro.");
        }

        internal static void AtomicText(string path, string value, Encoding encoding, bool replace)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".nuevo";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, encoding))
                {
                    writer.Write(value); writer.Flush(); stream.Flush(true);
                }
                if (replace && File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal sealed class NativeRestore : IRestore
        {
            readonly string directory;
            bool cursors, wallpaper, smoothing, registry;
            internal NativeRestore(string directory) { this.directory = directory; }

            [StructLayout(LayoutKind.Sequential)]
            struct AnimationInfo { internal int Size, Minimize; }
            [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiPtr(uint action, uint ui, IntPtr ptr, uint flags);
            [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiGet(uint action, uint ui, out int value, uint flags);
            [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiAnimation(uint action, uint ui, ref AnimationInfo info, uint flags);
            [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode)] static extern bool SpiString(uint action, uint ui, string value, uint flags);
            [DllImport("shell32.dll")] static extern void SHChangeNotify(uint eventId, uint flags, IntPtr first, IntPtr second);

            public void RegistryValue(string path, string name, Original original)
            {
                WriteValue(Registry.CurrentUser, path, name, original);
                registry = true;
                cursors |= Equal(path, @"Control Panel\Cursors");
                if (Equal(path, @"Control Panel\Desktop"))
                {
                    wallpaper |= Equal(name, "WallPaper") || Equal(name, "WallpaperStyle");
                    smoothing |= Equal(name, "FontSmoothingType") || Equal(name, "FontSmoothing");
                }
            }

            public void RemoveClassicContextMenu()
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Context, true))
                {
                    if (key == null) return;
                    string[] children = key.GetSubKeyNames();
                    if (key.ValueCount != 0 || children.Any(s => !Equal(s, "InprocServer32"))) throw Invalid("clave de menú con cambios ajenos");
                    using (var sub = key.OpenSubKey("InprocServer32"))
                        if (sub != null && (sub.SubKeyCount != 0 || sub.GetValueNames().Any(s => s.Length != 0) ||
                            (sub.ValueCount != 0 && !object.Equals(sub.GetValue(""), "")))) throw Invalid("servidor de menú con cambios ajenos");
                    key.DeleteSubKey("InprocServer32", false);
                }
                Registry.CurrentUser.DeleteSubKey(Context, false);
                registry = true;
            }

            public void Power(Guid plan, Guid group, Guid setting, bool battery, uint value)
            {
                var power = new WindowsTuning.NativeBackend();
                if (plan == Guid.Empty || power.ActivePlan() != plan) throw new IOException("El plan activo cambió o no está disponible.");
                uint? before = WindowsTuning.NativeBackend.ReadPowerIndex(plan, group, setting, battery);
                if (!before.HasValue) throw new IOException("Windows ya no ofrece el ajuste.");
                if (before.Value != value) WindowsTuning.NativeBackend.WritePowerIndex(plan, group, setting, battery, value);
                if (power.ActivePlan() != plan) throw new IOException("El plan activo cambió durante la restauración.");
                power.Activate(plan);
                if (WindowsTuning.NativeBackend.ReadPowerIndex(plan, group, setting, battery) != value)
                    throw new IOException("Windows no confirmó el valor de energía.");
            }

            public void Dock(string key, string value)
            {
                string path = Path.Combine(directory, "config.ini");
                string text = "";
                Encoding encoding = new UTF8Encoding(false, true);
                using (var input = OpenBackup(directory, "config.ini", MaxBackup))
                    if (input != null)
                    {
                        byte[] bytes;
                        using (var buffer = new MemoryStream()) { input.CopyTo(buffer); bytes = buffer.ToArray(); }
                        using (var reader = new StreamReader(new MemoryStream(bytes), encoding, true))
                            try { text = reader.ReadToEnd(); encoding = reader.CurrentEncoding; }
                            catch (DecoderFallbackException)
                            {
                                encoding = Encoding.Default;
                                text = encoding.GetString(bytes);
                            }
                    }
                string edited = Regex.Replace(text, @"(?im)^[ \t]*" + Regex.Escape(key) + @"[ \t]*=[^\r\n]*(?:\r?\n|$)", "");
                if (value != null)
                {
                    string newline = text.Contains("\r\n") || !text.Contains("\n") ? "\r\n" : "\n";
                    if (edited.Length > 0 && !edited.EndsWith("\n", StringComparison.Ordinal)) edited += newline;
                    edited += key + "=" + value + newline;
                }
                if (edited != text) AtomicText(path, edited, encoding, true);
            }

            public void Animations(int client, int minmax)
            {
                var info = new AnimationInfo { Size = 8, Minimize = minmax };
                if (!SpiPtr(0x1043, 0, new IntPtr(client), 3) || !SpiAnimation(0x49, 8, ref info, 3))
                    throw new IOException("Windows no aceptó las animaciones originales.");
                int actual;
                if (!SpiGet(0x1042, 0, out actual, 0) || (actual != 0) != (client != 0) ||
                    !SpiAnimation(0x48, 8, ref info, 0) || info.Minimize != minmax)
                    throw new IOException("Windows no confirmó las animaciones originales.");
            }

            public void LockScreen(string original)
            {
                var spotlight = ReadValue(Registry.CurrentUser, Cv + "ContentDeliveryManager", "RotatingLockScreenEnabled");
                if (spotlight != null && object.Equals(spotlight.Value, 1)) return;
                using (var input = OpenBackup(directory, "bloqueo-original.jpg", 32 * MaxBackup))
                {
                    if (input == null || input.Length == 0) throw new IOException("Falta la imagen original de bloqueo.");
                    var storage = Type.GetType("Windows.Storage.StorageFile, Windows, ContentType=WindowsRuntime", true);
                    var screen = Type.GetType("Windows.System.UserProfile.LockScreen, Windows, ContentType=WindowsRuntime", true);
                    var adapters = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")
                        .GetType("System.WindowsRuntimeSystemExtensions", true).GetMethods();
                    var read = adapters.Single(m => m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                        m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1").MakeGenericMethod(storage);
                    var operation = storage.GetMethod("GetFileFromPathAsync").Invoke(null, new object[] { original });
                    var load = WaitWinRt(read, operation);
                    var set = adapters.Single(m => m.Name == "AsTask" && !m.IsGenericMethod && m.GetParameters().Length == 1 &&
                        m.GetParameters()[0].ParameterType.Name == "IAsyncAction");
                    WaitWinRt(set, screen.GetMethod("SetImageFileAsync").Invoke(null, new[] { load.GetType().GetProperty("Result").GetValue(load, null) }));
                }
            }

            static Task WaitWinRt(MethodInfo adapter, object op)
            {
                var task = (Task)adapter.Invoke(null, new[] { op });
                if (!task.Wait(15000)) throw new IOException("Windows no confirmó la imagen de bloqueo a tiempo.");
                return task;
            }

            internal void Refresh(IList<string> errors)
            {
                if (cursors && !SpiPtr(0x57, 0, IntPtr.Zero, 3)) errors.Add("Windows no confirmó la recarga de cursores.");
                if (wallpaper)
                {
                    var value = ReadValue(Registry.CurrentUser, @"Control Panel\Desktop", "WallPaper");
                    if (value != null && !SpiString(0x14, 0, value.Value as string, 3)) errors.Add("Windows no confirmó el fondo de escritorio.");
                }
                if (smoothing)
                {
                    var value = ReadValue(Registry.CurrentUser, @"Control Panel\Desktop", "FontSmoothingType");
                    if (value != null && value.Value is int && !SpiPtr(0x200B, 0, new IntPtr((int)value.Value), 3))
                        errors.Add("Windows no confirmó el suavizado de texto.");
                }
                if (registry) { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); N.BroadcastSetting("ImmersiveColorSet"); }
            }
        }
    }
}
