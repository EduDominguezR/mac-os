using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("MacDock")]
[assembly: System.Reflection.AssemblyProduct("MacDock")]
[assembly: System.Reflection.AssemblyCompany("MacDock")]
[assembly: System.Reflection.AssemblyDescription("MacDock para Windows")]
[assembly: System.Reflection.AssemblyVersion(MacDock.Setup.ReleaseVersion)]
[assembly: System.Reflection.AssemblyFileVersion(MacDock.Setup.ReleaseVersion)]
[assembly: System.Reflection.AssemblyInformationalVersion(MacDock.Setup.ReleaseVersion)]

namespace MacDock
{
    // Instalador / desinstalador integrado en el mismo .exe
    static class Setup
    {
        const string Title = "MacDock";
        internal const string ReleaseVersion = "3.7.0.0";
        const string LegacyRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock";
        const string RuntimeConfig = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n" +
            "  <startup><supportedRuntime version=\"v4.0\" sku=\".NETFramework,Version=v4.8\"/></startup>\r\n" +
            "  <runtime><gcConcurrent enabled=\"false\"/><legacyUnhandledExceptionPolicy enabled=\"1\"/></runtime>\r\n</configuration>\r\n";

        static string Dir { get { return Program.DataDir; } }
        static string Exe { get { return Path.Combine(Dir, "MacDock.exe"); } }
        static string UninstallCommand { get { return "\"" + Exe + "\" --uninstall"; } }
        static string TestStartupFolder
        {
            get
            {
#if PERF_TEST
                return Environment.GetEnvironmentVariable("MACDOCK_TEST_STARTUP_DIR");
#else
                return null;
#endif
            }
        }
        static bool TestStartup { get { return !string.IsNullOrEmpty(TestStartupFolder); } }
        internal static bool CanManageStartup { get { return UserRegistration || TestStartup; } }
        static string StartupFolder()
        {
            string over = TestStartupFolder;
            if (!string.IsNullOrEmpty(over)) { Directory.CreateDirectory(over); return over; }
            string path = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (string.IsNullOrEmpty(path)) throw new IOException("No se encontró la carpeta Inicio de Windows.");
            return path;
        }
        static string StartupLink { get { return Path.Combine(StartupFolder(), "MacDock.lnk"); } }
        internal enum AutoStartState { Disabled, Enabled, Stale }
        internal static bool UserRegistration { get { return SamePath(Dir,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Title)); } }

        static bool SamePath(string left, string right) { return string.Equals(left, right, StringComparison.OrdinalIgnoreCase); }

        static string KnownLink(Environment.SpecialFolder folder, string name)
        {
            string path = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(path)) throw new IOException("No se encontró la carpeta de Windows: " + folder);
            return Path.Combine(path, name);
        }

        internal static bool OwnsLink(string path, string target, string args)
        {
            string actual, arguments;
            return File.Exists(path) && Shell.TryReadLnk(path, out actual, out arguments) &&
                SamePath(actual, target) && arguments == args;
        }

        internal static void UpdateLink(string path, string target, string args, bool enabled, bool replace = false)
        {
            if (OwnsLink(path, target, args))
            {
                if (!enabled) File.Delete(path);
                return;
            }
            if (!enabled) return;
            if (File.Exists(path))
            {
                if (!replace) throw new IOException("Se conservó un acceso directo existente: " + path);
                DeleteLink(path);
            }
            Shell.CreateLnkArgs(path, target, args);
        }

        static void DeleteLink(string path)
        {
            if (!File.Exists(path)) return;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("No se modificó un acceso directo que es un vínculo: " + path);
            File.Delete(path);
        }

        static bool Registered()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstKey))
                return k != null && SamePath(k.GetValue("InstallLocation") as string, Dir) &&
                    SamePath(k.GetValue("UninstallString") as string, UninstallCommand);
        }

        static void RequireMaintenance()
        {
            if (!UserRegistration) throw new IOException("No se permite instalar o desinstalar con --datos.");
            if (N.FindWindow(null, "MacDockWindow") != IntPtr.Zero)
                throw new IOException("Cierra MacDock antes de continuar.");
            if (Directory.Exists(Dir) && (File.GetAttributes(Dir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("La carpeta de MacDock no puede ser un vínculo de carpetas.");
        }

        static void RemoveLegacyRun()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(LegacyRunKey, true))
                if (k != null && SamePath(k.GetValue(Title) as string, "\"" + Exe + "\""))
                    k.DeleteValue(Title, false);
        }

        internal static AutoStartState AutoStartStatus()
        {
            if (!CanManageStartup) return AutoStartState.Disabled;
            string link = StartupLink;
            if (File.Exists(link))
            {
                string target, args;
                if (!Shell.TryReadLnk(link, out target, out args)) return AutoStartState.Stale;
                return SamePath(target, Application.ExecutablePath) && args.Length == 0
                    ? AutoStartState.Enabled : AutoStartState.Stale;
            }
            if (!SamePath(Application.ExecutablePath, Exe)) return AutoStartState.Disabled;
            using (var k = Registry.CurrentUser.OpenSubKey(LegacyRunKey))
                return k != null && SamePath(k.GetValue(Title) as string, "\"" + Exe + "\"")
                    ? AutoStartState.Enabled : AutoStartState.Disabled;
        }

        internal static string AutoStartTarget()
        {
            if (!CanManageStartup) return null;
            string link = StartupLink;
            if (!File.Exists(link)) return null;
            string target, args;
            return Shell.TryReadLnk(link, out target, out args) ? target : "?";
        }

        internal static bool AutoStartLinkExists()
        {
            return CanManageStartup && File.Exists(StartupLink);
        }

        static void RequireStartup()
        {
            if (!CanManageStartup)
                throw new InvalidOperationException("«Iniciar con Windows» no está disponible con --datos: " +
                    "esta copia usa una carpeta de datos aislada y no se modifica el Inicio real.");
        }

        internal static void SetAutoStart(bool enabled)
        {
            RequireStartup();
            if (!enabled) { RemoveAutoStart(); return; }
            RepairAutoStart();
        }

        internal static void RepairAutoStart()
        {
            RequireStartup();
            string link = StartupLink;
            DeleteLink(link);
            Shell.CreateLnkArgs(link, Application.ExecutablePath, "");
            if (SamePath(Application.ExecutablePath, Exe)) RemoveLegacyRun();
        }

        internal static void RemoveAutoStart()
        {
            RequireStartup();
            DeleteLink(StartupLink);
            if (SamePath(Application.ExecutablePath, Exe)) RemoveLegacyRun();
        }

        public static void Install()
        {
            if (MessageBox.Show(
                "Instalar MacDock para este usuario, sin permisos de administrador.\n\n" +
                "Se conservan tu configuración y tus respaldos. El instalador no aplica ajustes de Windows.\n\n" +
                "¿Continuar?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            bool autoStart = MessageBox.Show("¿Iniciar MacDock al entrar en Windows?\n\n" +
                "Puedes cambiarlo después en Ajustes de MacDock > General.", Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            try
            {
                RequireMaintenance();
                bool registered = Registered();
                using (var k = Registry.CurrentUser.OpenSubKey(UninstKey))
                    if (k != null && !registered) throw new IOException("Se conservó una entrada de desinstalación no reconocida.");
                bool updating = File.Exists(Exe);
                if (updating && (!registered || !IsInstalledBinary()))
                    throw new IOException("Se conservó un MacDock.exe no reconocido en la carpeta de destino.");
                Directory.CreateDirectory(Dir);

                string self = Application.ExecutablePath;
                if (!SamePath(self, Exe))
                {
                    string staged = Path.Combine(Dir, Path.GetRandomFileName());
                    bool created = false;
                    try
                    {
                        using (var input = File.OpenRead(self))
                        using (var output = File.Open(staged, FileMode.CreateNew))
                        {
                            created = true;
                            input.CopyTo(output);
                        }
                        if (updating) File.Replace(staged, Exe, null);
                        else File.Move(staged, Exe);
                    }
                    finally { if (created) File.Delete(staged); }
                }
                if (!File.Exists(Exe + ".config"))
                    using (var file = File.Open(Exe + ".config", FileMode.CreateNew))
                    using (var writer = new StreamWriter(file)) writer.Write(RuntimeConfig);
                using (var k = Registry.CurrentUser.CreateSubKey(UninstKey))
                {
                    k.SetValue("DisplayName", "MacDock (dock estilo Mac)");
                    k.SetValue("DisplayVersion", ReleaseVersion);
                    k.SetValue("Publisher", "MacDock");
                    k.SetValue("DisplayIcon", Exe);
                    k.SetValue("InstallLocation", Dir);
                    k.SetValue("UninstallString", UninstallCommand);
                    k.SetValue("MacDockSha256", BinaryHash());
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)((new FileInfo(Exe).Length + 1023) / 1024), RegistryValueKind.DWord);
                }

                UpdateLink(StartupLink, Exe, "", autoStart, true);
                RemoveLegacyRun();
                MenuLinks(true);
                MessageBox.Show("MacDock está instalado. Ábrelo desde el menú Inicio.",
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Program.Log(ex);
                MessageBox.Show("No se pudo completar la instalacion:\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static bool IsInstalledBinary()
        {
            if ((File.GetAttributes(Exe) & FileAttributes.ReparsePoint) != 0) return false;
            var info = FileVersionInfo.GetVersionInfo(Exe);
            if (info.ProductName != Title || !SamePath(info.OriginalFilename, "MacDock.exe")) return false;
            using (var k = Registry.CurrentUser.OpenSubKey(UninstKey))
            {
                var hash = k == null ? null : k.GetValue("MacDockSha256") as string;
                return hash == null || SamePath(hash, BinaryHash());
            }
        }

        static string BinaryHash()
        {
            using (var stream = File.OpenRead(Exe))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        static void MenuLinks(bool enabled)
        {
            const Environment.SpecialFolder menu = Environment.SpecialFolder.Programs;
            UpdateLink(KnownLink(menu, "MacDock.lnk"), Exe, "", enabled);
            UpdateLink(KnownLink(menu, "Desinstalar MacDock.lnk"), Exe, "--uninstall", enabled);
            UpdateLink(KnownLink(menu, "Finder de MacDock.lnk"), Exe, "--finder", enabled);
            UpdateLink(KnownLink(menu, "Finder.lnk"), Exe, "--finder", false);
        }

        public static void Uninstall()
        {
            if (MessageBox.Show(
                "Se quitará MacDock y se intentará restaurar la configuración respaldada de Windows.\n" +
                "Si algún ajuste no se puede restaurar, se conservarán los respaldos.\n\n" +
                "Continuar?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            try
            {
                RequireMaintenance();
                if (!Registered()) throw new IOException("No se encontró una instalación de MacDock para este usuario.");
                bool iconsPending;
                if (!RestoreSettings(out iconsPending)) return;
                DeleteLink(StartupLink);
                RemoveLegacyRun();
                MenuLinks(false);

                string config = Exe + ".config";
                if (File.Exists(config) && (File.GetAttributes(config) & FileAttributes.ReparsePoint) == 0 &&
                    File.ReadAllText(config) == RuntimeConfig) File.Delete(config);
                if (!SamePath(Application.ExecutablePath, Exe) && File.Exists(Exe) && IsInstalledBinary()) File.Delete(Exe);
                Registry.CurrentUser.DeleteSubKeyTree(UninstKey, false);
                string remaining = File.Exists(Exe) ? "\n\nMacDock.exe se conservó. Puedes revisar el archivo y borrarlo manualmente." : "";
                string icons = iconsPending ? "\n\nSe conservó el respaldo de los iconos antiguos del equipo; no se restauraron durante la desinstalación." : "";
                MessageBox.Show("MacDock se quitó del inicio. Se conservaron tus archivos de configuración." + remaining + icons,
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Program.Log(ex);
                MessageBox.Show("Hubo un problema al desinstalar:\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static bool RestoreSettings(out bool iconsPending)
        {
            iconsPending = false;
            try
            {
                var power = new WindowsTuning.NativeBackend();
                var native = new WindowsTuning(Dir, power).PrepareRestore();
                var legacy = LegacySettings.ReadPlan(Dir);
                var installed = LegacySettings.PrepareInstallerRestore(Dir);
                var icons = ShellIconRecovery.Read(Dir);
                if (icons == null && legacy.HasBlueMarker) throw new IOException("Falta el respaldo de Carpetas azules.");
                if (legacy.NeedsActivePowerPlan)
                {
                    legacy.PowerPlan = power.ActivePlan();
                    if (legacy.PowerPlan == Guid.Empty) throw new IOException("No se encontró el plan activo para restaurar la energía.");
                    if (MessageBox.Show("El respaldo de energía anterior no identifica su plan. ¿Restaurar los índices en el plan activo ahora?",
                        Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
                }
                if (icons != null)
                    try { iconsPending = ShellIconRecovery.NeedsRecovery(icons); }
                    catch (Exception ex) { iconsPending = true; Program.Log(ex); }
                var errors = new List<string>();
                var target = new LegacySettings.NativeRestore(Dir);
                native(errors);
                legacy.Execute(target, errors);
                installed.Execute(target, errors);
                target.Refresh(errors);
                if (errors.Count != 0)
                {
                    OfferUninstallRescue(string.Join("\n", errors.GetRange(0, Math.Min(8, errors.Count))) +
                        (errors.Count > 8 ? "\nOtros ajustes pendientes: " + (errors.Count - 8) : ""));
                    return false;
                }
                LegacySettings.ArchiveRestoredBackups(Dir, iconsPending);
                return true;
            }
            catch (Exception ex) { OfferUninstallRescue(ex.Message); return false; }
        }

        static void OfferUninstallRescue(string reason)
        {
            if (MessageBox.Show(reason + "\n\nSe conservaron los respaldos y la opcion Desinstalar." +
                "\n\nDesactivar el inicio automatico de MacDock y dejarlo cerrado para reintentar despues?",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            DeleteLink(StartupLink);
            RemoveLegacyRun();
        }
    }
}
