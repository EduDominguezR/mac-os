using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace MacDock
{
    static partial class LegacySettings
    {
        sealed class InstallValue
        {
            internal string Group, Path, Name;
            internal InstallValue(string group, string path, string name)
            {
                Group = group; Path = Cv + path; Name = name;
            }
        }

        static readonly InstallValue[] InstalledValues = {
            new InstallValue("personalize", @"Themes\Personalize", "AppsUseLightTheme"),
            new InstallValue("personalize", @"Themes\Personalize", "SystemUsesLightTheme"),
            new InstallValue("personalize", @"Themes\Personalize", "EnableTransparency"),
            new InstallValue("advanced", @"Explorer\Advanced", "TaskbarAl"),
            new InstallValue("advanced", @"Explorer\Advanced", "ShowTaskViewButton"),
            new InstallValue("advanced", @"Explorer\Advanced", "TaskbarDa"),
            new InstallValue("advanced", @"Explorer\Advanced", "Start_IrisRecommendations"),
            new InstallValue("search", "Search", "SearchboxTaskbarMode"),
            new InstallValue("contentdelivery", "ContentDeliveryManager", "SubscribedContent-338388Enabled"),
            new InstallValue("contentdelivery", "ContentDeliveryManager", "SubscribedContent-338389Enabled"),
            new InstallValue("contentdelivery", "ContentDeliveryManager", "SystemPaneSuggestionsEnabled")
        };

        const string SetupFormat = "MacDock.Setup/1";
        const string LegacyTray = Cv + @"Explorer\StuckRects3";
        static readonly string[] LegacyExports = { "advanced.reg", "personalize.reg", "search.reg", "contentdelivery.reg", "stuckrects.reg" };

        internal static void ArchiveRestoredBackups(string directory, bool keepShellIcons = false)
        {
            var paths = new[] { LegacyBackup, WindowsTuning.BackupName, InstallerBackup }
                .Select(name => Path.Combine(directory, name)).ToList();
            if (!keepShellIcons) paths.Add(Path.Combine(directory, ShellIconRecovery.BackupName));
            if (!File.Exists(Path.Combine(directory, InstallerBackup)))
                paths.AddRange(LegacyExports.Select(name => Path.Combine(directory, "respaldo", name)));
            foreach (string path in paths)
                if (File.Exists(path)) File.Move(path, path + "." + Guid.NewGuid().ToString("N") + ".restaurado");
        }

        static void AddInstallRestore(Plan plan, InstallValue item, Original value)
        {
            plan.Add("Instalación (" + item.Name + ")", b => b.RegistryValue(item.Path, item.Name, value));
        }

        internal static Plan PrepareInstallerRestore(string directory)
        {
            var plan = new Plan();
            var entries = ReadJson(directory, InstallerBackup);
            if (entries != null)
            {
                if (entries.Length != InstalledValues.Length) throw Invalid(InstallerBackup);
                var seen = new HashSet<InstallValue>();
                foreach (var entry in entries)
                {
                    Shape(entry, "t", "path", "name", "existed", "kind", "value");
                    var item = InstalledValues.SingleOrDefault(x => Equal(x.Path, Text(entry["path"])) && Equal(x.Name, Text(entry["name"])));
                    if (item == null || Text(entry["t"]) != SetupFormat || !seen.Add(item)) throw Invalid(InstallerBackup);
                    AddInstallRestore(plan, item, ReadOriginal(entry, RegistryValueKind.DWord, item.Path, item.Name));
                }
                return plan;
            }

            string legacy = Path.Combine(directory, "respaldo");
            foreach (var group in InstalledValues.GroupBy(x => x.Group))
            {
                var data = LegacyReg(legacy, group.Key + ".reg", group.First().Path, group.Select(x => x.Name));
                if (data == null) continue;
                foreach (var item in group)
                {
                    Original value;
                    data.TryGetValue(item.Name, out value);
                    AddInstallRestore(plan, item, value);
                }
            }
            var tray = LegacyReg(legacy, "stuckrects.reg", LegacyTray, new[] { "Settings" });
            Original settings;
            if (tray != null && tray.TryGetValue("Settings", out settings))
                plan.Add("Configuración de la barra de tareas", b => b.RegistryValue(LegacyTray, "Settings", settings));
            return plan;
        }

        // Old exports contain whole subtrees. Read only the values MacDock backed up for its own changes.
        static Dictionary<string, Original> LegacyReg(string directory, string filename, string path, IEnumerable<string> names)
        {
            using (var input = OpenBackup(directory, filename, MaxBackup))
            {
                if (input == null) return null;
                using (var reader = new StreamReader(input, Encoding.Unicode, true))
                {
                    if (reader.ReadLine() != "Windows Registry Editor Version 5.00") throw Invalid(filename);
                    string root = "HKEY_CURRENT_USER\\" + path;
                    var results = new Dictionary<string, Original>(StringComparer.OrdinalIgnoreCase);
                    bool section = false, foundRoot = false;
                    for (string line; (line = reader.ReadLine()) != null;)
                    {
                        line = line.Trim();
                        if (line.Length == 0 || line[0] == ';') continue;
                        if (line[0] == '[')
                        {
                            if (!line.EndsWith("]", StringComparison.Ordinal)) throw Invalid(filename);
                            string key = line.Substring(1, line.Length - 2);
                            section = Equal(key, root);
                            if (!section && !key.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw Invalid(filename);
                            foundRoot |= section;
                            continue;
                        }
                        int border = line.IndexOf("\"=", StringComparison.Ordinal);
                        string name = line[0] == '"' && border > 0 ? line.Substring(1, border - 1) : "";
                        string value = section && names.Contains(name, StringComparer.OrdinalIgnoreCase) ? line.Substring(border + 2) : null;
                        while (line.EndsWith("\\", StringComparison.Ordinal))
                        {
                            line = reader.ReadLine();
                            if (line == null || line.TrimStart().StartsWith("[", StringComparison.Ordinal)) throw Invalid(filename);
                            line = line.Trim();
                            if (value != null) value = value.Substring(0, value.Length - 1) + line;
                        }
                        if (value == null) continue;
                        if (results.ContainsKey(name)) throw Invalid(filename);
                        uint number;
                        if (!Equal(path, LegacyTray) && value.Length == 14 && value.StartsWith("dword:", StringComparison.OrdinalIgnoreCase) &&
                            uint.TryParse(value.Substring(6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number))
                            results.Add(name, new Original(RegistryValueKind.DWord, unchecked((int)number)));
                        else if (Equal(path, LegacyTray) && value.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
                        {
                            byte[] bytes = value.Substring(4).Split(',').Select(x =>
                            {
                                byte n;
                                if (x.Length != 2 || !byte.TryParse(x, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n))
                                    throw Invalid(filename);
                                return n;
                            }).ToArray();
                            if (bytes.Length < 8 || bytes.Length > 256) throw Invalid(filename);
                            results.Add(name, new Original(RegistryValueKind.Binary, bytes));
                        }
                        else throw Invalid(filename);
                    }
                    if (!foundRoot) throw Invalid(filename);
                    return results;
                }
            }
        }
    }
}
