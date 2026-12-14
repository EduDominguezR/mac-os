using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // E2: reinicio con o sin privilegios solo para esta sesion. No guarda nada en config.ini,
    // no toca el autoarranque y no requiere manifiesto.
    static partial class AdminRestart
    {
        internal const string Argument = "--admin";

        [StructLayout(LayoutKind.Sequential)]
        struct TokenElevation { public int Elevated; }

        [StructLayout(LayoutKind.Sequential)]
        struct SidAndAttributes { public IntPtr Sid; public int Attributes; }

        [StructLayout(LayoutKind.Sequential)]
        struct TokenUser { public SidAndAttributes User; }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [DllImport("advapi32.dll")]
        static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int needed);
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")]
        static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        const int TokenQuery = 0x0008;
        const int TokenUserClass = 1;
        const int TokenElevationClass = 20;
        const int ProcessQueryLimited = 0x1000;

        internal static bool Elevated()
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out token)) return false;
            try
            {
                int size = Marshal.SizeOf(typeof(TokenElevation));
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int needed;
                    if (!GetTokenInformation(token, TokenElevationClass, buffer, size, out needed)) return false;
                    return ((TokenElevation)Marshal.PtrToStructure(buffer, typeof(TokenElevation))).Elevated != 0;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { CloseHandle(token); }
        }

        static string TokenSid(IntPtr token)
        {
            int size;
            GetTokenInformation(token, TokenUserClass, IntPtr.Zero, 0, out size);
            if (size <= 0) return null;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(token, TokenUserClass, buffer, size, out size)) return null;
                var user = (TokenUser)Marshal.PtrToStructure(buffer, typeof(TokenUser));
                return user.User.Sid == IntPtr.Zero ? null : new SecurityIdentifier(user.User.Sid).Value;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // El perfil que manda es el del shell de la sesion: si el token de MacDock es de otra
        // cuenta, HKCU y la configuracion guardada no coincidirian.
        internal static bool SameUser()
        {
            try
            {
                string mine = WindowsIdentity.GetCurrent().User.Value;
                IntPtr shell = GetShellWindow();
                if (shell == IntPtr.Zero) return true;
                uint pid;
                GetWindowThreadProcessId(shell, out pid);
                if (pid == 0 || pid == Process.GetCurrentProcess().Id) return true;
                IntPtr process = OpenProcess(ProcessQueryLimited, false, (int)pid);
                if (process == IntPtr.Zero) return true;
                try
                {
                    IntPtr token;
                    if (!OpenProcessToken(process, TokenQuery, out token)) return true;
                    try
                    {
                        string theirs = TokenSid(token);
                        return theirs == null || string.Equals(mine, theirs, StringComparison.OrdinalIgnoreCase);
                    }
                    finally { CloseHandle(token); }
                }
                finally { CloseHandle(process); }
            }
            catch { return true; }
        }

        internal static bool ValidPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path) ||
                !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            try { return File.Exists(path); }
            catch { return false; }
        }

        static string Arguments()
        {
            string text = Argument + " " + Process.GetCurrentProcess().Id;
            string real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock");
            if (!string.Equals(Program.DataDir.TrimEnd('\\'), real.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                text += " --datos \"" + Program.DataDir + "\"";
            return text;
        }

        static Process Launch(string exe, bool toAdmin, string arguments)
        {
#if E2_TEST
            return TestLaunch(exe, toAdmin, arguments);
#else
            if (toAdmin)
                return Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, Verb = "runas" });
            // Sin privilegios: el shell de la sesion inicia la copia estandar (MacDock esta elevado).
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + exe + "\" " + arguments) { UseShellExecute = true });
            return null;
#endif
        }

        static bool WaitForOtherInstance(int milliseconds)
        {
            int id = Process.GetCurrentProcess().Id;
            var clock = Stopwatch.StartNew();
            do
            {
                foreach (var process in Process.GetProcessesByName("MacDock"))
                    if (process.Id != id) return true;
                Thread.Sleep(100);
            } while (clock.ElapsedMilliseconds < milliseconds);
            return false;
        }

        // Sin interfaz, para poder probarlo en seco. El aviso al usuario lo pone ConfirmRestart.
        internal static bool RequestRestart(bool toAdmin, out string error)
        {
            error = null;
            string exe = Application.ExecutablePath;
            if (!ValidPath(exe))
            {
                error = "No se pudo validar la ruta de MacDock.exe.";
                return false;
            }
            Process child;
            try { child = Launch(exe, toAdmin, Arguments()); }
            catch (Win32Exception ex)
            {
                error = ex.NativeErrorCode == 1223
                    ? "Cancelaste el permiso de administrador. MacDock sigue abierto como estaba."
                    : "Windows no pudo reiniciar MacDock: " + ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = "Windows no pudo reiniciar MacDock: " + ex.Message;
                return false;
            }
            if (toAdmin)
            {
                if (child == null || child.WaitForExit(1500))
                {
                    error = "La nueva instancia se cerró al arrancar. MacDock sigue abierto como estaba.";
                    return false;
                }
                return true;
            }
            if (WaitForOtherInstance(2500)) return true;
            error = "El shell no inició la copia estándar. MacDock sigue abierto como estaba.";
            return false;
        }

        internal static bool ConfirmRestart(IWin32Window owner, bool toAdmin)
        {
            string text = toAdmin
                ? "Windows pedirá permiso de administrador (UAC).\n\nMacDock se cerrará y volverá a abrir con permisos de administrador hasta que lo cierres. No se guarda en la configuración y el autoarranque sigue siendo estándar. Un fallo con permisos de administrador afectaría a todo el equipo.\n\n¿Reiniciar ahora?"
                : "MacDock se cerrará y volverá a abrir con permisos estándar. No se guarda en la configuración.\n\n¿Reiniciar ahora?";
            if (MessageBox.Show(owner, text, "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            string error;
            if (RequestRestart(toAdmin, out error)) return true;
            if (!string.IsNullOrEmpty(error)) MessageBox.Show(owner, error, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        // La instancia nueva espera a que la actual cierre. El limite evita quedarse colgada si
        // el proceso padre no termina.
        internal static void WaitForParent(string value)
        {
            int pid;
            if (!int.TryParse(value, out pid) || pid <= 0) return;
            try
            {
                using (var parent = Process.GetProcessById(pid)) parent.WaitForExit(15000);
            }
            catch { }
        }
    }
}
