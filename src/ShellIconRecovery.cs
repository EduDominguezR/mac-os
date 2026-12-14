using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace MacDock
{
    static class ShellIconRecovery
    {
        internal const string BackupName = "carpetas-azules-respaldo.xml";
        internal const string Argument = "--restore-shell-icons";
        const string RequestName = "shell-icons-recovery.request";
        const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
        static readonly string[] Names = { "3", "4" };
        static readonly XNamespace Clixml = "http://schemas.microsoft.com/powershell/2004/04";
        static readonly Guid PublicFolder = new Guid("dfdf76a2-c82a-4d63-906a-5644ac457385");
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(uint eventId, uint flags, IntPtr first, IntPtr second);

        internal sealed class Backup
        {
            internal string Digest;
            internal readonly LegacySettings.Original[] Values = new LegacySettings.Original[2];
        }

        static InvalidDataException Invalid() { return new InvalidDataException("El respaldo de Carpetas azules no es válido o no está admitido."); }

        internal static Backup Read(string directory)
        {
            using (var stream = LegacySettings.OpenBackup(directory, BackupName, 65536))
            {
                if (stream == null) return null;
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536
                }))
                {
                    var backup = Parse(XDocument.Load(reader).Root);
                    stream.Position = 0;
                    using (var sha = SHA256.Create()) backup.Digest = Convert.ToBase64String(sha.ComputeHash(stream));
                    return backup;
                }
            }
        }

        static Backup Parse(XElement root)
        {
            if (root == null || root.Name != Clixml + "Objs" || (string)root.Attribute("Version") != "1.1.0.1")
                throw Invalid();
            var containers = root.Elements().ToArray();
            if (containers.Length != 1 || containers[0].Name != Clixml + "Obj") throw Invalid();
            var list = Single(containers[0], "LST");
            var entries = list.Elements().ToArray();
            if (entries.Length != 2) throw Invalid();
            var backup = new Backup();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Name != Clixml + "Obj") throw Invalid();
                var fields = Single(entries[i], "MS").Elements().ToArray();
                if (fields.Length != 4) throw Invalid();
                var name = Property(fields, "Name"); var exists = Property(fields, "Exists");
                var kind = Property(fields, "Kind"); var value = Property(fields, "Value");
                if (Scalar(name, "S") != Names[i]) throw Invalid();
                string present = Scalar(exists, "B");
                if (present == "false")
                {
                    if (!Absent(kind, root) || !Absent(value, root)) throw Invalid();
                    continue;
                }
                if (present != "true") throw Invalid();
                string type = Scalar(kind, "I32");
                if (type != "1" && type != "2") throw Invalid();
                var original = Decode(Scalar(value, "S"));
                if (!TrustedIcon(original, type == "2")) throw Invalid();
                backup.Values[i] = new LegacySettings.Original(type == "1" ? RegistryValueKind.String : RegistryValueKind.ExpandString, original);
            }
            return backup;
        }

        static XElement Single(XElement node, string name)
        {
            var matches = node.Elements(Clixml + name).ToArray();
            if (matches.Length != 1) throw Invalid();
            return matches[0];
        }

        static XElement Property(XElement[] fields, string name)
        {
            var matches = fields.Where(x => (string)x.Attribute("N") == name).ToArray();
            if (matches.Length != 1) throw Invalid();
            return matches[0];
        }

        static string Scalar(XElement element, string type)
        {
            if (element.Name != Clixml + type || element.HasElements || element.Value.Length > 512) throw Invalid();
            return element.Value;
        }

        static bool Absent(XElement element, XElement root)
        {
            if (element.Name == Clixml + "Nil") return !element.HasElements && element.Value.Length == 0;
            if (element.Name == Clixml + "Ref" && !element.HasElements && element.Value.Length == 0)
            {
                string id = (string)element.Attribute("RefId");
                if (id == null) return false;
                var references = root.Descendants(Clixml + "Obj").Where(x => (string)x.Attribute("RefId") == id).ToArray();
                if (references.Length != 1) return false;
                element = references[0];
            }
            // Windows PowerShell serializes AutomationNull as a metadata-only object or a reference to it.
            return element.Name == Clixml + "Obj" && (string)element.Attribute("RefId") != null &&
                element.Elements().All(x => x.Name == Clixml + "TN" || x.Name == Clixml + "TNRef") &&
                element.Nodes().OfType<XText>().All(x => string.IsNullOrWhiteSpace(x.Value));
        }

        static string Decode(string value)
        {
            return System.Text.RegularExpressions.Regex.Replace(value, "_x([0-9a-fA-F]{4})_",
                part => ((char)int.Parse(part.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
        }

        internal static bool TrustedIcon(string icon, bool expand)
        {
            // The elevated flow only restores icon locations in fixed Windows modules, never a user DLL or UNC path.
            if (icon == "" || icon.Any(char.IsControl)) return icon == "";
            int split = icon.LastIndexOf(',');
            int index;
            if (split <= 0 || !int.TryParse(icon.Substring(split + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out index))
                return false;
            string path = icon.Substring(0, split);
            if (path.Length > 2 && path[0] == '"' && path[path.Length - 1] == '"') path = path.Substring(1, path.Length - 2);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (expand)
                if (path.StartsWith("%SystemRoot%\\", StringComparison.OrdinalIgnoreCase))
                    path = windows + path.Substring("%SystemRoot%".Length);
            if (string.Equals(path, Path.Combine(windows, "explorer.exe"), StringComparison.OrdinalIgnoreCase)) return true;
            return new[] { "shell32.dll", "imageres.dll", "moricons.dll" }.Any(name =>
                string.Equals(path, Path.Combine(Environment.SystemDirectory, name), StringComparison.OrdinalIgnoreCase));
        }

        static LegacySettings.Original MacDockIcon()
        {
            Guid id = PublicFolder;
            IntPtr ptr;
            int error = SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out ptr);
            try
            {
                if (error != 0 || ptr == IntPtr.Zero) throw new IOException("No se pudo identificar la carpeta pública de Windows.");
                return new LegacySettings.Original(RegistryValueKind.String, Path.Combine(Marshal.PtrToStringUni(ptr), @"MacDock\carpeta-azul.ico") + ",0");
            }
            finally { if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr); }
        }

        internal static bool NeedsRecovery(Backup backup, Func<string, LegacySettings.Original> read, LegacySettings.Original installed)
        {
            bool needed = false;
            for (int i = 0; i < Names.Length; i++)
            {
                var current = read(Names[i]);
                if (LegacySettings.Same(current, backup.Values[i])) continue;
                if (current == null || current.Kind != installed.Kind ||
                    !string.Equals(current.Value as string, (string)installed.Value, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Los iconos actuales no coinciden con los modificados por MacDock. No se sobrescribieron.");
                needed = true;
            }
            return needed;
        }

        internal static bool NeedsRecovery(Backup backup)
        {
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                return NeedsRecovery(backup, name => LegacySettings.ReadValue(machine, Key, name), MacDockIcon());
        }

        internal static void Request(string directory, Backup backup)
        {
            if (!NeedsRecovery(backup)) return;
            string request = Path.Combine(directory, RequestName);
            using (var process = Process.GetCurrentProcess())
                LegacySettings.AtomicText(request, process.Id.ToString(CultureInfo.InvariantCulture) + "\n" + backup.Digest, Encoding.ASCII, false);
            try
            {
                using (File.Open(Application.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, Argument) { UseShellExecute = true, Verb = "runas" }))
                    if (process == null || !process.WaitForExit(120000) || process.ExitCode != 0 || NeedsRecovery(backup))
                        throw new IOException("No se confirmó la restauración de Carpetas azules. Se conserva el respaldo.");
            }
            finally { File.Delete(request); }
        }

        internal static void RestoreFromSettings(IWin32Window owner)
        {
            if (!Setup.UserRegistration) return;
            try
            {
                var backup = Read(Program.DataDir);
                if (backup == null || !NeedsRecovery(backup))
                {
                    MessageBox.Show(owner, "No hay iconos de Explorer pendientes de restaurar.", "MacDock");
                    return;
                }
                if (MessageBox.Show(owner, "Se restaurarán los dos valores respaldados de los iconos de Explorer. Windows pedirá permiso de administrador. ¿Continuar?",
                    "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Request(Program.DataDir, backup);
                MessageBox.Show(owner, "Se restauraron los iconos de Explorer.", "MacDock");
            }
            catch (Exception ex) { Program.Log(ex); MessageBox.Show(owner, ex.Message, "MacDock"); }
        }

        internal static int RunElevated(string directory)
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 1;
                var backup = Read(directory);
                if (backup == null || !ValidRequest(directory, backup)) return 1;
                using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    var installed = MacDockIcon();
                    Func<string, LegacySettings.Original> read = name => LegacySettings.ReadValue(machine, Key, name);
                    if (NeedsRecovery(backup, read, installed))
                    {
                        for (int i = 0; i < Names.Length; i++)
                        {
                            if (!ValidRequest(directory, backup)) return 1;
                            NeedsRecovery(backup, read, installed);
                            LegacySettings.WriteValue(machine, Key, Names[i], backup.Values[i]);
                        }
                        if (NeedsRecovery(backup, read, installed)) return 1;
                        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                return 0;
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Restaurar Carpetas azules", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
        }

        static bool ValidRequest(string directory, Backup backup)
        {
            using (var file = LegacySettings.OpenBackup(directory, RequestName, 128))
            {
                if (file == null) return false;
                TimeSpan age = DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(directory, RequestName));
                if (age < TimeSpan.Zero || age > TimeSpan.FromMinutes(3)) return false;
                using (var reader = new StreamReader(file, Encoding.ASCII))
                {
                    int pid;
                    if (!int.TryParse(reader.ReadLine(), NumberStyles.None, CultureInfo.InvariantCulture, out pid) ||
                        reader.ReadToEnd() != backup.Digest) return false;
                    using (var caller = Process.GetProcessById(pid))
                    using (var self = Process.GetCurrentProcess())
                        return !caller.HasExited && caller.Id != self.Id &&
                            string.Equals(caller.MainModule.FileName, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }
}
